# Runs inside Blender. Downloads Sketchfab models (with the MCP add-on's stored key), tidies them for Jibbers
# (long axis lengthwise, base on the snow, sane scale) and exports FBX into the Unity project's Rail Library.
# Expects globals: LIST (json path), START, COUNT, OUT_ROOT, LOG (json path), TMP (dir)
import bpy, json, os, re, urllib.request, urllib.error, zipfile, time, mathutils

FOLDER = {"Rails": "Rails", "Boxes": "Boxes", "Ledges": "Ledges", "Tubes": "Tubes", "Skatepark": "Skatepark"}
DEFAULT_SIZE = {"Rails": 6.0, "Boxes": 6.0, "Ledges": 3.0, "Tubes": 4.0, "Skatepark": 6.0}

def key():
    a = bpy.context.preferences.addons.get("blender_mcp")
    k = getattr(a.preferences, "sketchfab_api_key", "") if a else ""
    return k or getattr(bpy.context.scene, "blendermcp_sketchfab_api_key", "")

def get(url, auth=True):
    for attempt in range(4):
        req = urllib.request.Request(url, headers={"User-Agent": "blender-mcp-batch", **({"Authorization": "Token " + key()} if auth else {})})
        try:
            return urllib.request.urlopen(req, timeout=60)
        except urllib.error.HTTPError as e:
            if e.code != 429 or attempt == 3: raise
            time.sleep(min(float(e.headers.get("Retry-After") or 40), 90))   # Sketchfab rate limit: wait and retry

COLLS = lambda: (bpy.data.objects, bpy.data.meshes, bpy.data.materials, bpy.data.images, bpy.data.armatures, bpy.data.actions,
                 bpy.data.cameras, bpy.data.lights, bpy.data.textures, bpy.data.node_groups, bpy.data.collections)
BEFORE = {id(c): set(d.name for d in c) for c in COLLS()}   # never touch anything that was already in this Blender file
def clear():
    # only what this batch imported: objects in the batch scene, then data blocks that didn't exist before
    for o in list(BATCH.objects): bpy.data.objects.remove(o, do_unlink=True)
    for c in COLLS():
        if c is bpy.data.objects: continue
        old = BEFORE_N[c.rna_type.identifier if hasattr(c, "rna_type") else str(c)]
        for d in list(c):
            if d.name not in old and d.users == 0: c.remove(d)

def cached(uid):
    g = os.path.join(TMP, uid + ".glb")
    if os.path.exists(g): return g, os.path.getsize(g)
    d = os.path.join(TMP, uid)
    gl = [os.path.join(rt, fn) for rt, _, fs in os.walk(d) for fn in fs if fn.endswith(".gltf")] if os.path.isdir(d) else []
    return (gl[0], 0) if gl else (None, 0)

def process(m):
    path, size = cached(m["uid"])
    if path is None: path, size = download(m)
    if not path.endswith((".glb", ".gltf")): return path
    return tidy(m, path, size)

def download(m):
    info = json.load(get(f"https://api.sketchfab.com/v3/models/{m['uid']}/download"))
    pick = info.get("glb") or info.get("gltf")
    if not pick: return "no glb/gltf download", 0
    size = pick.get("size", 0)
    if size > 80e6: return f"skipped, {size/1e6:.0f} MB", 0
    ext = ".glb" if "glb" in info else ".zip"
    path = os.path.join(TMP, m["uid"] + ext)
    with get(pick["url"], auth=False) as r, open(path, "wb") as f: f.write(r.read())
    if ext == ".zip":
        d = os.path.join(TMP, m["uid"]); zipfile.ZipFile(path).extractall(d)
        gl = [os.path.join(rt, fn) for rt, _, fs in os.walk(d) for fn in fs if fn.endswith(".gltf")]
        if not gl: return "zip without gltf", 0
        path = gl[0]
    return path, size

def tidy(m, path, size):
    clear()
    bpy.ops.import_scene.gltf(filepath=path)
    meshes = [o for o in BATCH.objects if o.type == "MESH"]
    if not meshes: return "no meshes"
    for o in list(bpy.data.objects):
        if o.type != "MESH": continue
    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes: o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    # bake parents' transforms into the meshes, then merge into one object
    for o in meshes:
        mw = o.matrix_world.copy(); o.parent = None; o.matrix_world = mw
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if len(meshes) > 1: bpy.ops.object.join()
    ob = bpy.context.view_layer.objects.active
    for o in list(BATCH.objects):
        if o != ob: bpy.data.objects.remove(o, do_unlink=True)
    ob.name = m["name"][:40]
    vs = [v.co for v in ob.data.vertices]
    mn = mathutils.Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs)))
    mx = mathutils.Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
    dim = mx - mn
    # long things modelled standing on end: lay them down along Y
    pre = mathutils.Matrix.Identity(4)
    if m["cat"] in ("Rails", "Tubes", "Ledges", "Boxes") and dim.z > 2 * max(dim.x, dim.y):
        pre = mathutils.Matrix.Rotation(1.5707963, 4, "X")
        ob.data.transform(pre); ob.data.update()
        vs = [v.co for v in ob.data.vertices]
        mn = mathutils.Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs)))
        mx = mathutils.Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
        dim = mx - mn
    MAX_H, MAX_L = {"Rails": (2.5, 20), "Boxes": (1.5, 12), "Ledges": (1.5, 12), "Tubes": (2.5, 15), "Skatepark": (4, 25)}[m["cat"]]
    s = 1.0
    if max(dim) < 0.25: s = DEFAULT_SIZE[m["cat"]] / max(dim)
    if dim.z * s > MAX_H or max(dim.x, dim.y) * s > MAX_L: s = min(MAX_H / dim.z if dim.z > 0 else s, MAX_L / max(dim.x, dim.y))
    rot = mathutils.Matrix.Rotation(1.5707963, 4, "Z") if dim.x > dim.y else mathutils.Matrix.Identity(4)
    centre = mathutils.Vector(((mn.x + mx.x) / 2, (mn.y + mx.y) / 2, mn.z))
    ob.data.transform(mathutils.Matrix.Scale(s, 4) @ rot @ mathutils.Matrix.Translation(-centre))
    ob.data.update()
    safe = re.sub(r"[^A-Za-z0-9 _\-]", "", m["name"]).strip()[:48] or "model"
    out_dir = os.path.join(OUT_ROOT, FOLDER[m["cat"]], "Sketchfab")
    os.makedirs(out_dir, exist_ok=True)
    out = os.path.join(out_dir, f"{safe} {m['uid'][:6]}.fbx")
    bpy.ops.object.select_all(action="DESELECT"); ob.select_set(True)
    bpy.ops.export_scene.fbx(filepath=out, use_selection=True, object_types={"MESH"}, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", bake_space_transform=True, path_mode="COPY", embed_textures=True,
                             mesh_smooth_type="FACE")
    d2 = dim * s
    return f"ok {os.path.basename(out)} {size/1e6:.1f}MB {d2.x:.1f}x{d2.y:.1f}x{d2.z:.1f}m"

ORIG = bpy.context.window.scene
BATCH = bpy.data.scenes.get("SketchfabBatch") or bpy.data.scenes.new("SketchfabBatch")
BEFORE_N = {}
for c in COLLS():
    BEFORE_N[c.rna_type.identifier if hasattr(c, "rna_type") else str(c)] = set(d.name for d in c)
bpy.context.window.scene = BATCH
items = json.load(open(LIST, encoding="utf8"))[START:START + COUNT]
log = json.load(open(LOG, encoding="utf8")) if os.path.exists(LOG) else {}
os.makedirs(TMP, exist_ok=True)
LAST = [0.0]
for m in items:
    if ONLY is not None:
        if m["uid"] not in ONLY: continue
    elif m["uid"] in log and log[m["uid"]]["status"].startswith(("ok", "skipped")): continue
    t = time.time()
    gap = time.time() - LAST[0]
    if gap < 6: time.sleep(6 - gap)
    LAST[0] = time.time()
    try: st = process(m)
    except Exception as e: st = "error " + str(e)[:150]
    log[m["uid"]] = dict(status=st, name=m["name"], author=m["author"], license=m["license"], url=m["url"], cat=m["cat"])
    print(f"{m['i']} {m['name'][:30]!r}: {st} ({time.time()-t:.0f}s)")
    json.dump(log, open(LOG, "w", encoding="utf8"), indent=0, ensure_ascii=False)
try: clear()
finally:
    bpy.context.window.scene = ORIG
    bpy.data.scenes.remove(BATCH)
