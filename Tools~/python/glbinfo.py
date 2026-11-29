import sys, json, struct, os, glob
def info(p):
    b = open(p,'rb').read(); n = struct.unpack('<I', b[12:16])[0]; j = json.loads(b[20:20+n])
    tris = 0
    for m in j.get('meshes',[]):
        for pr in m['primitives']:
            if 'indices' in pr: tris += j['accessors'][pr['indices']]['count']//3
    return dict(nodes=len(j.get('nodes',[])), meshes=len(j.get('meshes',[])), mats=[m.get('name') for m in j.get('materials',[])],
                imgs=len(j.get('images',[])), tris=tris, kb=len(b)//1024, names=[nd.get('name') for nd in j.get('nodes',[])][:6])
for p in sys.argv[1:]:
    for f in sorted(glob.glob(p)):
        try: print(os.path.basename(f), info(f))
        except Exception as e: print(f, 'ERR', e)
