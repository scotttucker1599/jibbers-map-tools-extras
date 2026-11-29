# minimal binary FBX reader: prints objects, meshes (vertex/face counts, bounds) and model transforms
import struct, zlib, sys
d = open(sys.argv[1], 'rb').read()
assert d[:20] == b'Kaydara FBX Binary  ', 'not binary FBX'
ver = struct.unpack_from('<I', d, 23)[0]; big = ver >= 7500
def node(o):
    if big: end, np_, pl = struct.unpack_from('<QQQ', d, o); o += 24
    else: end, np_, pl = struct.unpack_from('<III', d, o); o += 12
    nl = d[o]; name = d[o+1:o+1+nl].decode(); o += 1 + nl
    if end == 0: return None, o
    props = []
    for _ in range(np_):
        t = chr(d[o]); o += 1
        if t in 'YCIFDL':
            fmt = {'Y':'<h','C':'<?','I':'<i','F':'<f','D':'<d','L':'<q'}[t]; props.append(struct.unpack_from(fmt, d, o)[0]); o += struct.calcsize(fmt)
        elif t in 'fdlib':
            n, enc, cl = struct.unpack_from('<III', d, o); o += 12
            raw = d[o:o+cl]; o += cl
            if enc: raw = zlib.decompress(raw)
            fmt = {'f':'f','d':'d','l':'q','i':'i','b':'?'}[t]; props.append(list(struct.unpack('<%d%s' % (n, fmt), raw)))
        elif t in 'SR':
            n = struct.unpack_from('<I', d, o)[0]; o += 4; v = d[o:o+n]; o += n; props.append(v.decode('utf8','replace') if t == 'S' else v)
    kids = []
    while o < end:
        k, o = node(o)
        if k is None: break
        kids.append(k)
    return (name, props, kids), end
o = 27; top = []
while o < len(d) - 200:
    n, o = node(o)
    if n is None: break
    top.append(n)
def find(n, name): return [k for k in n[2] if k[0] == name]
gs = [n for n in top if n[0] == 'GlobalSettings']
if gs:
    for p in find(find(gs[0], 'Properties70')[0], 'P'):
        if p[1][0] in ('UpAxis', 'UpAxisSign', 'FrontAxis', 'CoordAxis', 'UnitScaleFactor', 'OriginalUnitScaleFactor'): print('global', p[1][0], p[1][-1])
objs = [n for n in top if n[0] == 'Objects'][0]
for k in objs[2]:
    if k[0] == 'Geometry':
        v = find(k, 'Vertices')[0][1][0]; pv = find(k, 'PolygonVertexIndex')[0][1][0]
        xs, ys, zs = v[0::3], v[1::3], v[2::3]
        print('Geometry', k[1][1].split('\x00')[0], 'verts', len(v)//3, 'polys', sum(1 for i in pv if i < 0),
              'min', (round(min(xs),2), round(min(ys),2), round(min(zs),2)), 'max', (round(max(xs),2), round(max(ys),2), round(max(zs),2)))
    elif k[0] == 'Model':
        props = {p[1][0]: p[1][4:] for p in find(find(k, 'Properties70')[0], 'P')} if find(k, 'Properties70') else {}
        print('Model', k[1][1].split('\x00')[0], k[1][2], {key: [round(x, 3) for x in props[key]] for key in ('Lcl Translation', 'Lcl Rotation', 'Lcl Scaling') if key in props})
    elif k[0] == 'Material':
        print('Material', k[1][1].split('\x00')[0])
