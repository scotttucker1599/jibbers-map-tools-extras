# Turn detected jumps into a reference library: strict filter, de-duplicate, size classes with median shapes.
import json, sys, numpy as np
d = sys.argv[1]; out = sys.argv[2]
js = json.load(open(f'{d}/jumps.json'))
good = [j for j in js if 3 <= j['kickerLen'] <= 30 and 1.0 <= j['lipHeight'] <= 10 and 10 <= j['lipAngle'] <= 42
        and j['width'] >= 4 and 10 <= j['landingLen'] <= 90 and j['landingDrop'] >= 3 and 15 <= j['landingAngle'] <= 40
        and j['knuckleDist'] <= 50 and j['deckDrop'] < 8 and -12 <= j['runInAngle'] <= 35
        and max(j['profile'][int(round((j['lipT'] - j['profileStart']) / 0.5)) + 2:]) <= 0.3]
good.sort(key=lambda j: -j['lipHeight'] * j['width'])
keep = []
for j in good:
    if any(k['map'] == j['map'] and np.hypot(k['x'] - j['x'], k['z'] - j['z']) < 12 for k in keep): continue
    keep.append(j)
for m in ['ChillSesh', 'Olympic2018', 'MooseMtn', 'RockARail']:
    a = sorted([j for j in keep if j['map'] == m], key=lambda j: (-j['z'], j['x']))
    for i, j in enumerate(a, 1):
        j['kind'] = 'Gap' if j['deckDrop'] > 1.5 and j['knuckleDist'] > 4 else 'Table' if j['knuckleDist'] > 4 else 'Kicker'
        j['name'] = f"{m} {i} ({j['kind']}, {j['lipHeight']:.1f} m lip, {j['knuckleDist']:.0f} m deck)"
    print(m, len(a))
P = ['width', 'kickerLen', 'lipHeight', 'lipAngle', 'knuckleDist', 'deckDrop', 'landingLen', 'landingAngle']
classes = [('Small', 1.0, 2.0), ('Medium', 2.0, 3.5), ('Large', 3.5, 6.0), ('XL', 6.0, 99)]
presets = []
for nm, lo, hi in classes:
    a = [j for j in keep if lo <= j['lipHeight'] < hi]
    p = {k: round(float(np.median([j[k] for j in a])), 2) for k in P}
    p['deckDrop'] = round(float(np.median([max(j['deckDrop'], 0) for j in a])), 2)
    p['name'] = f'Shredsauce {nm} (median of {len(a)})'; p['count'] = len(a)
    presets.append(p); print(p)
refs = [dict({k: j[k] for k in P}, name=j['name'], map=j['map'], x=j['x'], y=j['y'], z=j['z'], runInAngle=j['runInAngle'],
             profile=j['profile'], profileStart=round(j['profileStart'] - j['lipT'], 2)) for j in keep]
for r in refs: r['deckDrop'] = max(r['deckDrop'], 0)
json.dump(dict(presets=presets, references=refs), open(out, 'w'), separators=(',', ':'))
print('refs', len(refs))
