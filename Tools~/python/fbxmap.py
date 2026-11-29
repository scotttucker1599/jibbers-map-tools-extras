# Rasterise the user's FBX surface (x5) into a heightmap + coverage mask, fill the rest smoothly.
import sys, math, numpy as np, json
from scipy import ndimage as nd
exec(open('tools/fbxread.py').read().split("o = 27; top = []")[0].replace("d = open(sys.argv[1], 'rb').read()", "d = open(sys.argv[1],'rb').read()"))
o = 27; top = []
while o < len(d) - 200:
    n, o = node(o)
    if n is None: break
    top.append(n)
find = lambda n, name: [k for k in n[2] if k[0] == name]
objs = [n for n in top if n[0] == 'Objects'][0]
g = [k for k in objs[2] if k[0] == 'Geometry'][0]
mdl = [k for k in objs[2] if k[0] == 'Model' and k[1][2] == 'Mesh'][0]
P = {p[1][0]: p[1][4:] for p in find(find(mdl, 'Properties70')[0], 'P')}
v = np.array(find(g, 'Vertices')[0][1][0]).reshape(-1, 3)
pv = find(g, 'PolygonVertexIndex')[0][1][0]
polys = []; cur = []
for i in pv:
    if i < 0: cur.append(-i - 1); polys.append(cur); cur = []
    else: cur.append(i)
def R(ax, deg):
    c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
    return {'x': np.array([[1,0,0],[0,c,-s],[0,s,c]]), 'y': np.array([[c,0,s],[0,1,0],[-s,0,c]]), 'z': np.array([[c,-s,0],[s,c,0],[0,0,1]])}[ax]
rx, ry, rz = P['Lcl Rotation']; S = np.array(P['Lcl Scaling']); T = np.array(P['Lcl Translation'])
M = R('z', rz) @ R('y', ry) @ R('x', rx)            # FBX default XYZ order: X first
w = (M @ (v * S).T).T + T                           # FBX space, Y up, centimetres
w /= 100.0
w[:, 0] *= -1                                       # Unity flips X on FBX import
SCALE = float(sys.argv[3])
c = (w.min(0) + w.max(0)) / 2
w = (w - [c[0], w[:, 1].min(), c[2]]) * SCALE
print('scaled extents', w.min(0).round(1), w.max(0).round(1))
size = float(math.ceil((max(np.ptp(w[:, 0]), np.ptp(w[:, 2])) + 260) / 100) * 100)
res = 2049; cell = size / (res - 1)
base = 40.0                                         # metres of ground under the lowest point
H = np.full((res, res), np.nan); mask = np.zeros((res, res), bool)
def tri(a, b, c):
    xs = [p[0] for p in (a, b, c)]; zs = [p[2] for p in (a, b, c)]
    i0, i1 = int((min(xs) + size/2) / cell), int((max(xs) + size/2) / cell) + 1
    j0, j1 = int((min(zs) + size/2) / cell), int((max(zs) + size/2) / cell) + 1
    X, Z = np.meshgrid(np.arange(i0, i1 + 1) * cell - size/2, np.arange(j0, j1 + 1) * cell - size/2)
    den = (b[2]-c[2])*(a[0]-c[0]) + (c[0]-b[0])*(a[2]-c[2])
    if abs(den) < 1e-9: return
    l1 = ((b[2]-c[2])*(X-c[0]) + (c[0]-b[0])*(Z-c[2])) / den
    l2 = ((c[2]-a[2])*(X-c[0]) + (a[0]-c[0])*(Z-c[2])) / den
    l3 = 1 - l1 - l2
    inside = (l1 >= -1e-6) & (l2 >= -1e-6) & (l3 >= -1e-6)
    y = l1*a[1] + l2*b[1] + l3*c[1] + base
    sub = H[j0:j1+1, i0:i1+1]; ms = mask[j0:j1+1, i0:i1+1]
    upd = inside & (np.isnan(sub) | (y > sub))
    sub[upd] = y[upd]; ms[inside] = True
for p in polys:
    for k in range(1, len(p) - 1): tri(w[p[0]], w[p[k]], w[p[k+1]])
print('covered %', round(mask.mean() * 100, 1))
# fill outside: smooth harmonic extension on a coarse grid, gently easing down to the edges
f = 8; cr = (res - 1) // f + 1
Hc = H[::f, ::f].copy(); mc = mask[::f, ::f].copy()
known = np.nan_to_num(Hc, nan=0)
cur = np.where(mc, known, np.nanmean(H))
for it in range(4000):
    av = (np.roll(cur, 1, 0) + np.roll(cur, -1, 0) + np.roll(cur, 1, 1) + np.roll(cur, -1, 1)) / 4
    cur = np.where(mc, known, av)
dist = nd.distance_transform_edt(~mc) * f * cell
fill = cur - np.clip(dist - 20, 0, None) * 0.08           # ground falls away gently far from the runs
fill = nd.gaussian_filter(fill, 1.0)
up = nd.zoom(fill, (res / cr, res / cr), order=3)[:res, :res]
# feather the join over 6 m so the runs' edges blend into the ground
d_full = nd.distance_transform_edt(~mask) * cell
a = np.clip(d_full / 6.0, 0, 1)
out = np.where(mask, H, up)
# just outside the runs, start from the run's own edge height and ease into the fill over 10 m (no steps)
_, (iz, ix) = nd.distance_transform_edt(~mask, return_indices=True)
edge = H[iz, ix]
a = np.clip(d_full / 10.0, 0, 1); a = a * a * (3 - 2 * a)
out = np.where(mask, H, (1 - a) * edge + a * up)
out = np.clip(out, 1, None)
hmax = float(math.ceil((out.max() + 20) / 50) * 50)
np.save(sys.argv[2] + '_heights.npy', out.astype(np.float32)); np.save(sys.argv[2] + '_mask.npy', mask)
json.dump(dict(size=size, res=res, height=hmax, top=[float(x) for x in w[np.argmax(w[:,1])]]), open(sys.argv[2] + '_info.json', 'w'))
print('terrain', size, 'm, height', hmax, 'top vertex', w[np.argmax(w[:,1])].round(1))
from PIL import Image
gz, gx = np.gradient(out, cell)
sh = np.clip(0.55 + (gx * 0.5 - gz * 0.5), 0, 1)
img = np.stack([sh*255, sh*255, np.where(mask, sh*255*0.75 + 60, sh*255)], -1).clip(0, 255).astype(np.uint8)
Image.fromarray(img[::-1]).resize((1024, 1024)).save(sys.argv[2] + '_preview.png')

# ---- smooth the jagged raster edge (only a thin band each side of the runs' edges)
band = (d_full > 0) & (d_full < 3)
inner = mask & (nd.distance_transform_edt(mask) * cell < 1.5)
sm = nd.gaussian_filter(out, 1.2)
out = np.where(band | inner, sm, out)
# ---- spawns: high points of the runs, at least 80 m apart, facing down their slope
hm = np.where(mask, out, -1e9)
peaks = (hm == nd.maximum_filter(hm, size=int(60 / cell))) & mask
pz, px = np.nonzero(peaks)
order = np.argsort(-out[pz, px])
spawns = []
gz2, gx2 = np.gradient(nd.gaussian_filter(out, 6), cell)
for k in order:
    z, x = pz[k], px[k]
    wx, wz = x * cell - size / 2, z * cell - size / 2
    if any(math.hypot(wx - s[0], wz - s[2]) < 80 for s in spawns): continue
    dx, dz = -gx2[z, x], -gz2[z, x]
    nrm = math.hypot(dx, dz) or 1
    # step 6 m inside the run so the spawn isn't on the very edge
    spawns.append([float(wx), float(out[z, x]), float(wz), float(dx / nrm), float(dz / nrm)])
    if len(spawns) >= 8: break
info = json.load(open(sys.argv[2] + '_info.json')); info['spawns'] = spawns
json.dump(info, open(sys.argv[2] + '_info.json', 'w'))
out.astype('<f4').tofile(sys.argv[2] + '_heights.r32'); mask.astype(np.uint8).tofile(sys.argv[2] + '_mask.u8')
print('spawns', [[round(c, 1) for c in s[:3]] for s in spawns])
for i, s in enumerate(spawns):
    print(i, 'height', round(s[1], 1), 'drop to lowest run point', round(s[1] - out[mask].min(), 1))
