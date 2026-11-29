# Find jumps in the dumped Shredsauce terrains: a kicker (surface really rising in the downhill direction)
# ending at a lip, then a deck or gap, a knuckle and a landing steeper than 14 deg. Measures each one.
import sys, struct, json, numpy as np
from scipy import ndimage as nd

def load(p):
    d = open(p, 'rb').read()
    r = struct.unpack_from('<i', d, 0)[0]; sx, sy, sz, px, py, pz = struct.unpack_from('<6f', d, 4)
    H = np.frombuffer(d, '<f4', r * r, 28).reshape(r, r)
    return H[::2, ::2].astype(np.float64), (px, py, pz)

T = lambda deg: np.tan(np.radians(deg))

def measure(Hs, cx, cz, dx, dz):
    S = np.arange(-50, 110.01, 0.5)
    prof = nd.map_coordinates(Hs, [cz + dz * S, cx + dx * S], order=1, mode='nearest')
    sl = np.gradient(prof, 0.5)
    il = int(np.argmin(np.abs(S)))
    # snap to the top of the rise within +-3 m
    w = range(il - 6, il + 7)
    il = max(w, key=lambda i: prof[i])
    if sl[il - 2] < T(6): return None
    # kicker start: walk back while the surface still rises
    k = il - 1
    while k > 0 and sl[k] > T(3): k -= 1
    kLen = (il - k) * 0.5
    lipH = prof[il]
    lipHeight = lipH - prof[k]
    lipAng = np.degrees(np.arctan(np.median(sl[max(il - 3, k + 1):il]) if il - k > 1 else sl[il - 1]))
    # run-in angle: the 12 m before the kicker
    r0 = max(k - 24, 0)
    runAng = -np.degrees(np.arctan((prof[k] - prof[r0]) / max((k - r0) * 0.5, 0.5)))
    # landing: first 4 m stretch steeper than 14 deg down, starting below the lip
    j = il + 1; kn = None
    while j < len(S) - 8:
        if (sl[j:j + 8] < -T(14)).all(): kn = j; break
        j += 1
    if kn is None: return None
    deck = prof[il + 1:kn + 1] if kn > il + 1 else prof[il:il + 1]
    drop = lipH - deck.min()
    knH = lipH - prof[kn]
    e = kn
    while e < len(S) - 1 and sl[e] < -T(9): e += 1
    landLen = (e - kn) * 0.5
    landAng = -np.degrees(np.arctan(np.median(sl[kn:e])))
    landDrop = prof[kn] - prof[e]
    # out-run angle after the landing
    o1 = min(e + 20, len(S) - 1)
    outAng = -np.degrees(np.arctan((prof[o1] - prof[e]) / max((o1 - e) * 0.5, 0.5)))
    lo, hi = max(k - 20, 0), min(e + 20, len(S))
    return dict(kickerLen=kLen, lipHeight=lipHeight, lipAngle=lipAng, runInAngle=runAng,
                knuckleDist=(kn - il) * 0.5, deckDrop=drop, knuckleDrop=knH,
                landingLen=landLen, landingAngle=landAng, landingDrop=landDrop, outrunAngle=outAng,
                lipT=float(S[il]), profileStart=float(S[lo]),
                profile=[round(float(v - lipH), 2) for v in prof[lo:hi]])

def scan(name, path):
    H, org = load(path)
    Hs = nd.gaussian_filter(H, 0.6)
    base = nd.gaussian_filter(H, 25)
    gz, gx = np.gradient(base)
    gn = np.hypot(gx, gz) + 1e-9
    ux, uz = -gx / gn, -gz / gn
    n = H.shape[0]
    Z, X = np.mgrid[0:n, 0:n].astype(np.float64)
    at = lambda s: nd.map_coordinates(Hs, [Z + uz * s, X + ux * s], order=1, mode='nearest')
    h0 = Hs; hb = at(-1.5); ha = at(1.0)
    rise = (h0 - hb) / 1.5; after = (ha - h0) / 1.0
    lip = (rise > T(8)) & (rise < T(50)) & (after < rise * 0.35) & (gn > T(2))
    lab, _ = nd.label(nd.binary_dilation(lip, iterations=1))
    out = []
    for i, sl_ in enumerate(nd.find_objects(lab), 1):
        m = lab[sl_] == i
        zz, xx = np.nonzero(m); zz = zz + sl_[0].start; xx = xx + sl_[1].start
        cz, cx = zz.mean(), xx.mean(); iz, ix = int(round(cz)), int(round(cx))
        dx, dz = ux[iz, ix], uz[iz, ix]
        across = (xx - cx) * (-dz) + (zz - cz) * dx
        width = across.max() - across.min() + 1
        if width < 3: continue
        mm = measure(Hs, cx, cz, dx, dz)
        if mm is None: continue
        cx += dx * mm['lipT']; cz += dz * mm['lipT']
        ok = (2 <= mm['kickerLen'] <= 40 and 0.6 <= mm['lipHeight'] <= 12 and 8 <= mm['lipAngle'] <= 48
              and mm['landingLen'] >= 8 and 14 <= mm['landingAngle'] <= 45 and mm['knuckleDist'] <= 60
              and mm['knuckleDrop'] < 15)
        mm.update(map=name, ok=bool(ok), width=float(width),
                  x=float(cx + org[0]), z=float(cz + org[2]), y=float(Hs[int(cz), int(cx)] + org[1]),
                  dirX=float(dx), dirZ=float(dz))
        out.append({k: (round(v, 2) if isinstance(v, float) else v) for k, v in mm.items()})
    return out

d = sys.argv[1]; allj = []
for name in ['ChillSesh', 'Olympic2018', 'MooseMtn', 'RockARail']:
    js = scan(name, f'{d}/{name}.hgt'); allj += js
    good = [j for j in js if j['ok']]
    print(f'{name}: {len(js)} candidates, {len(good)} jumps')
    for j in good:
        print('   ', {k: j[k] for k in ('x', 'z', 'width', 'kickerLen', 'lipHeight', 'lipAngle', 'runInAngle', 'knuckleDist', 'deckDrop', 'landingLen', 'landingAngle', 'landingDrop')})
json.dump(allj, open(f'{d}/jumps.json', 'w'), indent=0)
