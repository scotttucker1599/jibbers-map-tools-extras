# Converts the ripped Jibbers map objects (.glb from AssetRipper) into simple files the Unity importer reads:
#   OUT/<name>.jgm   binary mesh in Unity space (one submesh per material, plus the game's convex collider hulls)
#   OUT/<name>.json  materials (texture file names, colours)
#   TEX/<hash>.png   textures, shared between models
# usage: python -I glb2jib.py SRC_DIR OUT_DIR TEX_DIR
import sys, os, json, struct, hashlib, math

SRC, OUT, TEX = sys.argv[1:4]
os.makedirs(OUT, exist_ok=True); os.makedirs(TEX, exist_ok=True)
CT = {5120: 'b', 5121: 'B', 5122: 'h', 5123: 'H', 5125: 'I', 5126: 'f'}
NC = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}

def mat_mul(a, b): return [[sum(a[i][k] * b[k][j] for k in range(4)) for j in range(4)] for i in range(4)]
def trs(n):
    if 'matrix' in n:
        m = n['matrix']; return [[m[c * 4 + r] for c in range(4)] for r in range(4)]
    t = n.get('translation', [0, 0, 0]); x, y, z, w = n.get('rotation', [0, 0, 0, 1]); s = n.get('scale', [1, 1, 1])
    r = [[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
         [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
         [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]]
    return [[r[i][0] * s[0], r[i][1] * s[1], r[i][2] * s[2], t[i]] for i in range(3)] + [[0, 0, 0, 1]]

def convert(path):
    b = open(path, 'rb').read()
    jl = struct.unpack('<I', b[12:16])[0]; j = json.loads(b[20:20 + jl])
    off = 20 + jl; bin_ = b[off + 8: off + 8 + struct.unpack('<I', b[off:off + 4])[0]] if off < len(b) else b''

    def acc(i):
        a = j['accessors'][i]; bv = j['bufferViews'][a['bufferView']]
        nc = NC[a['type']]; fmt = CT[a['componentType']]; sz = struct.calcsize(fmt)
        stride = bv.get('byteStride') or sz * nc; start = bv.get('byteOffset', 0) + a.get('byteOffset', 0)
        out = []
        for k in range(a['count']):
            v = struct.unpack_from('<' + fmt * nc, bin_, start + k * stride)
            out.append(v if nc > 1 else v[0])
        return out

    name = os.path.splitext(os.path.basename(path))[0]
    # textures: write each embedded image once (by content hash)
    imgs = []
    for im in j.get('images', []):
        bv = j['bufferViews'][im['bufferView']]; data = bin_[bv.get('byteOffset', 0): bv.get('byteOffset', 0) + bv['byteLength']]
        ext = '.jpg' if im.get('mimeType') == 'image/jpeg' else '.png'
        fn = hashlib.sha1(data).hexdigest()[:12] + ext
        p = os.path.join(TEX, fn)
        if not os.path.exists(p): open(p, 'wb').write(data)
        imgs.append(fn)
    def tex(t): return imgs[j['textures'][t['index']]['source']] if t and 'source' in j['textures'][t['index']] else ''
    mats = []
    for m in j.get('materials', []):
        pbr = m.get('pbrMetallicRoughness', {})
        mats.append(dict(name=m.get('name') or 'mat', tex=tex(pbr.get('baseColorTexture')), normal=tex(m.get('normalTexture')),
                         emissive=tex(m.get('emissiveTexture')), color=pbr.get('baseColorFactor', [1, 1, 1, 1]),
                         emissiveColor=m.get('emissiveFactor', [0, 0, 0]) + [1], metallic=pbr.get('metallicFactor', 0.0) if 'metallicFactor' in pbr else 0.0,
                         smoothness=1 - pbr.get('roughnessFactor', 0.5) if 'roughnessFactor' in pbr else 0.3,
                         alpha=m.get('alphaMode', 'OPAQUE'), cutoff=m.get('alphaCutoff', 0.5), doubleSided=m.get('doubleSided', False)))

    subs = {}        # material index -> [pos, nrm, uv, idx]
    hulls = []       # convex collider meshes from the game: [pos, idx]
    def walk(ni, parent, colliderBranch):
        n = j['nodes'][ni]; nm = (n.get('name') or '').lower()
        m = mat_mul(parent, trs(n))
        col = colliderBranch or 'collider' in nm or 'hull' in nm
        if 'mesh' in n:
            for pr in j['meshes'][n['mesh']]['primitives']:
                if pr.get('mode', 4) != 4 or 'POSITION' not in pr['attributes']: continue
                at = pr['attributes']; P = acc(at['POSITION'])
                I = acc(pr['indices']) if 'indices' in pr else list(range(len(P)))
                mi = pr.get('material', -1); mname = mats[mi]['name'] if mi >= 0 else ''
                # glTF (right-handed) -> Unity: mirror X, flip winding, flip V
                wp = [(-(m[0][0] * x + m[0][1] * y + m[0][2] * z + m[0][3]), m[1][0] * x + m[1][1] * y + m[1][2] * z + m[1][3],
                       m[2][0] * x + m[2][1] * y + m[2][2] * z + m[2][3]) for x, y, z in P]
                det = (m[0][0] * (m[1][1] * m[2][2] - m[1][2] * m[2][1]) - m[0][1] * (m[1][0] * m[2][2] - m[1][2] * m[2][0]) + m[0][2] * (m[1][0] * m[2][1] - m[1][1] * m[2][0]))
                tri = [I[k:k + 3] for k in range(0, len(I) - 2, 3)]
                tri = [(a, c, bb) for a, bb, c in tri] if det > 0 else [tuple(t) for t in tri]
                if col or (mname == 'Lit' and 'TEXCOORD_0' not in at):
                    if col: hulls.append((wp, [i for t in tri for i in t]))
                    continue
                N = acc(at['NORMAL']) if 'NORMAL' in at else [(0, 1, 0)] * len(P)
                # normals: inverse-transpose of the 3x3 (fine for the uniform/axis scales used here)
                wn = []
                for x, y, z in N:
                    nx, ny, nz = (m[0][0] * x + m[0][1] * y + m[0][2] * z, m[1][0] * x + m[1][1] * y + m[1][2] * z, m[2][0] * x + m[2][1] * y + m[2][2] * z)
                    l = math.sqrt(nx * nx + ny * ny + nz * nz) or 1
                    wn.append((-nx / l, ny / l, nz / l))
                UV = acc(at['TEXCOORD_0']) if 'TEXCOORD_0' in at else [(0, 0)] * len(P)
                uv = [(u, 1 - v) for u, v in UV]
                s = subs.setdefault(mi, [[], [], [], []]); base = len(s[0])
                s[0] += wp; s[1] += wn; s[2] += uv; s[3] += [base + i for t in tri for i in t]
        for c in n.get('children', []): walk(c, m, col)
    I4 = [[1, 0, 0, 0], [0, 1, 0, 0], [0, 0, 1, 0], [0, 0, 0, 1]]
    for r in j['scenes'][j.get('scene', 0)]['nodes']: walk(r, I4, False)
    if not subs: return None
    with open(os.path.join(OUT, name + '.jgm'), 'wb') as f:
        f.write(struct.pack('<ii', len(subs), len(hulls)))
        for mi, (P, N, UV, I) in subs.items():
            f.write(struct.pack('<ii', mi, len(P)))
            for v in P: f.write(struct.pack('<3f', *v))
            for v in N: f.write(struct.pack('<3f', *v))
            for v in UV: f.write(struct.pack('<2f', *v))
            f.write(struct.pack('<i', len(I))); f.write(struct.pack('<%di' % len(I), *I))
        for P, I in hulls:
            f.write(struct.pack('<i', len(P)))
            for v in P: f.write(struct.pack('<3f', *v))
            f.write(struct.pack('<i', len(I))); f.write(struct.pack('<%di' % len(I), *I))
    json.dump(dict(name=name, materials=mats), open(os.path.join(OUT, name + '.json'), 'w'), indent=1)
    return sum(len(s[3]) // 3 for s in subs.values()), len(hulls), len(mats)

ok = 0
for fn in sorted(os.listdir(SRC)):
    if not fn.endswith('.glb'): continue
    try:
        r = convert(os.path.join(SRC, fn))
        print(fn, r if r else 'no visible mesh, skipped'); ok += bool(r)
    except Exception as e:
        print(fn, 'ERROR', e)
print('converted', ok)
