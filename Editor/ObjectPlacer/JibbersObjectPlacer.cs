// Object Placer: a browser of every Jibbers park object (the game's 100+ rails, boxes, tubes, spines, props)
// plus every prefab and model in your project. Click one, click the snow, and it's placed on the slope.
// Rails, boxes and tubes get a snow LIP sculpted onto the terrain at their start, automatically, so you can
// ollie straight on. "Re-lip selected" rebuilds lips after you move or rotate a rail.
// Menu: Tools > Jibbers > Object Placer. Every placement (object + lip) is one Undo step.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jibbers.MapTools;
using UnityEditor;
using UnityEngine;

public class JibbersObjectPlacer : EditorWindow
{
    class Item { public string name, category; public GameObject prefab; public bool builtIn; public CustomMapObject cmo; }

    static readonly string[] Categories = { "All", "Rails", "Boxes", "Tubes", "Ledges", "Skatepark", "Spines", "Street", "Shredsauce", "Game", "Props", "Lifts", "My assets" };
    const string LibraryRoot = "Assets/JibbersRailLibrary/";
    static List<Item> items;

    [SerializeField] int category;
    [SerializeField] string search = "";
    [SerializeField] string selectedName;
    [SerializeField] bool followSlope = true, autoAim = true, autoLip = true, randomYaw;
    [SerializeField] float yaw, heightOffset, scale = 1f;
    [SerializeField] float lipLength = 4f, lipBelowTop = 0.12f, lipGap = 0.25f, lipMargin = 0.6f, lipSide = 1.5f;
    [SerializeField] SurfaceType myAssetSurface = SurfaceType.Jib;
    [SerializeField] bool placing;
    // fence mode: click points, copies of the object are laid end to end along the line
    [SerializeField] bool fenceMode, fenceStretch = true, fenceFlip, fenceClosed;
    [SerializeField] float fenceGap;
    [SerializeField] List<Vector3> fencePts = new List<Vector3>();
    [SerializeField] float thumb = 72f;
    Vector2 scroll, gridScroll;
    bool hoverValid; RaycastHit hover;

    [MenuItem("Tools/Jibbers/Object Placer")]
    static void Open() => GetWindow<JibbersObjectPlacer>("Object Placer");

    void OnEnable() { SceneView.duringSceneGui += OnScene; items = null; }
    void OnDisable() { SceneView.duringSceneGui -= OnScene; placing = false; }
    void OnProjectChange() { items = null; Repaint(); }

    // ---------------------------------------------------------------- the asset list

    static string CategoryOf(string id)
    {
        id = id.ToLower();
        if (id.Contains("chairlift") || id.Contains("tbar") || id.Contains("ropetow")) return "Lifts";
        if (id.Contains("spine")) return "Spines";
        if (id.StartsWith("street") || id.Contains("stairs") || id.Contains("bike_rack")) return "Street";
        if (id.Contains("tube")) return "Tubes";
        if (id.Contains("box")) return "Boxes";
        if (id.Contains("rail") || id.Contains("dfd") || id.Contains("shotgun") || id.Contains("flat_down") || id.Contains("down_flat")) return "Rails";
        return "Props";
    }
    // Library models without settings of their own (the Sketchfab downloads) take them from their tab
    static SurfaceType? LibrarySurface(Item it) => it.builtIn || it.cmo != null ? (SurfaceType?)null
        : it.category == "Rails" || it.category == "Boxes" || it.category == "Tubes" || it.category == "Ledges" ? SurfaceType.Jib
        : it.category == "Skatepark" ? SurfaceType.Snow : (SurfaceType?)null;
    SurfaceType SurfaceFor(Item it) => it.cmo != null ? it.cmo.surfaceType : LibrarySurface(it) ?? myAssetSurface;
    bool JibItem(Item it) => it.builtIn ? IsJib(it.category) : SurfaceFor(it) == SurfaceType.Jib;
    static bool IsJib(string category) => category == "Rails" || category == "Boxes" || category == "Tubes" || category == "Street";

    static List<Item> Items
    {
        get
        {
            if (items != null) return items;
            items = new List<Item>();
            foreach (var go in Resources.LoadAll<GameObject>("MapObjects/Placeholders").OrderBy(g => g.name))
            {
                string id = go.GetComponent<MapObject>()?.id ?? go.name.Replace("_placeholder", "");
                items.Add(new Item { name = id, category = CategoryOf(id), prefab = go, builtIn = true });
            }
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab t:Model", new[] { "Assets" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.Contains("/Editor/")) continue;
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null || go.GetComponentsInChildren<Renderer>(true).Length == 0) continue;
                // the generated Rail Library sorts itself by folder (Rails, Boxes, Tubes, Ledges, Shredsauce)
                string cat = path.StartsWith(LibraryRoot) ? path.Substring(LibraryRoot.Length).Split('/')[0] : "My assets";
                if (!Categories.Contains(cat)) cat = "My assets";
                items.Add(new Item { name = Path.GetFileNameWithoutExtension(path), category = cat, prefab = go, cmo = go.GetComponent<CustomMapObject>() });
            }
            return items;
        }
    }

    Item Selected => Items.FirstOrDefault(i => i.name == selectedName);

    // ---------------------------------------------------------------- window

    void OnGUI()
    {
        var sel = Selected;
        using (new EditorGUILayout.HorizontalScope())
        {
            search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
            thumb = GUILayout.HorizontalSlider(thumb, 48f, 128f, GUILayout.Width(70));
        }
        category = GUILayout.SelectionGrid(category, Categories, 6, EditorStyles.miniButton);
        var list = Items.Where(i => (category == 0 || i.category == Categories[category]) &&
                                    (string.IsNullOrEmpty(search) || i.name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
        EditorGUILayout.LabelField($"{list.Count} of {Items.Count} objects", EditorStyles.miniLabel);

        // thumbnail grid
        float viewH = Mathf.Max(160, position.height * 0.45f);
        gridScroll = EditorGUILayout.BeginScrollView(gridScroll, GUILayout.Height(viewH));
        int cols = Mathf.Max(1, (int)((position.width - 20) / (thumb + 6)));
        bool loading = false;
        AssetPreview.SetPreviewTextureCacheSize(Mathf.Max(256, cols * 40));
        float rowH = thumb + 14 + 2;
        int rows = (list.Count + cols - 1) / cols;
        int firstRow = Mathf.Clamp((int)(gridScroll.y / rowH) - 1, 0, Mathf.Max(rows - 1, 0));
        int lastRow = Mathf.Min(rows - 1, firstRow + (int)(viewH / rowH) + 3);
        GUILayout.Space(firstRow * rowH);
        for (int r = firstRow; r <= lastRow; r++)
        {
            using (new EditorGUILayout.HorizontalScope())
                for (int c = 0; c < cols && r * cols + c < list.Count; c++)
                {
                    var it = list[r * cols + c];
                    var rect = GUILayoutUtility.GetRect(thumb, thumb + 14, GUILayout.Width(thumb));
                    var tex = AssetPreview.GetAssetPreview(it.prefab);
                    if (tex == null) { loading |= AssetPreview.IsLoadingAssetPreview(it.prefab.GetInstanceID()); tex = AssetPreview.GetMiniThumbnail(it.prefab); }
                    bool on = it.name == selectedName;
                    if (on) EditorGUI.DrawRect(rect, new Color(0.25f, 0.5f, 1f, 0.5f));
                    if (GUI.Button(new Rect(rect.x + 2, rect.y + 2, thumb - 4, thumb - 4), tex))
                    {
                        selectedName = it.name;
                        placing = true;
                        SceneView.lastActiveSceneView?.Focus();
                    }
                    GUI.Label(new Rect(rect.x, rect.y + thumb - 2, thumb, 16), it.name, EditorStyles.centeredGreyMiniLabel);
                }
        }
        GUILayout.Space(Mathf.Max(0, rows - 1 - lastRow) * rowH);
        EditorGUILayout.EndScrollView();
        if (loading) Repaint();

        scroll = EditorGUILayout.BeginScrollView(scroll);
        var old = GUI.color;
        if (placing) GUI.color = Color.yellow;
        using (new EditorGUI.DisabledScope(sel == null))
            if (GUILayout.Button(sel == null ? "Pick an object above"
                    : placing && fenceMode ? $"Fence of {sel.name}: click points, Enter builds (Backspace = undo point, Esc stops)"
                    : placing ? $"Placing {sel.name}: click the snow (Esc stops, [ ] turn)"
                    : fenceMode ? $"Draw a fence of {sel.name}" : $"Place {sel.name}", GUILayout.Height(28)))
            { placing = !placing; if (placing) SceneView.lastActiveSceneView?.Focus(); }
        GUI.color = old;

        int mode = GUILayout.Toolbar(fenceMode ? 1 : 0, new[] { "Single", "Fence" });
        if ((mode == 1) != fenceMode) { fenceMode = mode == 1; SceneView.RepaintAll(); }
        if (fenceMode)
        {
            EditorGUILayout.LabelField("Fence", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Click points along the snow; copies of the object are laid end to end between them, following the ground.", EditorStyles.wordWrappedMiniLabel);
            fenceGap = EditorGUILayout.Slider(new GUIContent("Gap", "Space between copies (negative overlaps them)."), fenceGap, -1f, 10f);
            using (new EditorGUI.DisabledScope(sel != null && sel.builtIn))
                fenceStretch = EditorGUILayout.Toggle(new GUIContent("Stretch to fit", "Stretch the copies a little so each stretch of fence ends exactly on your points. (The game's own objects keep their size.)"), fenceStretch);
            fenceFlip = EditorGUILayout.Toggle(new GUIContent("Flip every other", "Turn every second copy round (alternating panels)."), fenceFlip);
            fenceClosed = EditorGUILayout.Toggle(new GUIContent("Close the loop", "Join the last point back to the first."), fenceClosed);
            int copies = sel != null && fencePts.Count > 1 ? FenceLayout(sel, fencePts).Count : 0;
            EditorGUILayout.LabelField($"{fencePts.Count} point(s), {copies} copies", EditorStyles.miniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(sel == null || fencePts.Count < 2))
                    if (GUILayout.Button("Build fence", GUILayout.Height(24))) BuildFence(sel);
                using (new EditorGUI.DisabledScope(fencePts.Count == 0))
                {
                    if (GUILayout.Button("Undo point", GUILayout.Width(80), GUILayout.Height(24))) { fencePts.RemoveAt(fencePts.Count - 1); SceneView.RepaintAll(); }
                    if (GUILayout.Button("Clear", GUILayout.Width(50), GUILayout.Height(24))) { fencePts.Clear(); SceneView.RepaintAll(); }
                }
            }
            EditorGUILayout.Space();
        }
        EditorGUILayout.LabelField("Placing", EditorStyles.boldLabel);
        followSlope = EditorGUILayout.Toggle(new GUIContent("Follow slope", "Tilt it to run straight down the fall line."), followSlope);
        autoAim = EditorGUILayout.Toggle(new GUIContent("Face downhill", "Off: it faces the way of 'Turn' only."), autoAim);
        randomYaw = EditorGUILayout.Toggle("Random turn", randomYaw);
        using (new EditorGUI.DisabledScope(randomYaw)) yaw = EditorGUILayout.Slider("Turn", yaw, -180f, 180f);
        heightOffset = EditorGUILayout.FloatField("Height offset", heightOffset);
        using (new EditorGUI.DisabledScope(sel != null && sel.builtIn))
            scale = EditorGUILayout.FloatField(new GUIContent("Scale", "The game's own objects keep their size."), Mathf.Max(0.01f, scale));
        if (sel != null && !sel.builtIn && sel.cmo == null && LibrarySurface(sel) == null)
            myAssetSurface = (SurfaceType)EditorGUILayout.EnumPopup(new GUIContent("Your model is", "Jib = rail/box, gets a lip."), myAssetSurface);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Lip (rails, boxes, tubes)", EditorStyles.boldLabel);
        autoLip = EditorGUILayout.Toggle(new GUIContent("Auto lip", "Sculpt a snow lip up to the start of every rail, box or tube you place."), autoLip);
        lipLength = EditorGUILayout.Slider("Length", lipLength, 1f, 15f);
        lipBelowTop = EditorGUILayout.Slider(new GUIContent("Below rail top", "How far the lip edge sits under the top of the rail."), lipBelowTop, -0.3f, 1.5f);
        lipGap = EditorGUILayout.Slider(new GUIContent("Gap to rail", "Space between the lip edge and the rail's start."), lipGap, 0f, 3f);
        lipMargin = EditorGUILayout.Slider(new GUIContent("Extra width", "Each side, beyond the rail's width."), lipMargin, 0f, 3f);
        lipSide = EditorGUILayout.Slider("Side slope", lipSide, 0.3f, 5f);
        using (new EditorGUI.DisabledScope(Selection.gameObjects.Length == 0))
            if (GUILayout.Button($"Re-lip selected ({Selection.gameObjects.Length})")) RelipSelection();
        EditorGUILayout.HelpBox("Click a thumbnail, then click the snow to drop copies (Esc stops). The lip is built at the uphill end. " +
                                "Moved a rail? Select it and Re-lip (Ctrl+Z first if you want the old lip gone). Save the scene yourself.", MessageType.None);
        EditorGUILayout.EndScrollView();
        if (GUI.changed) SceneView.RepaintAll();
    }

    void OnSelectionChange() => Repaint();

    // ---------------------------------------------------------------- terrain helpers

    static Terrain TerrainAt(Vector3 p) => Terrain.activeTerrains.FirstOrDefault(t =>
    {
        var o = t.transform.position; var s = t.terrainData.size;
        return p.x >= o.x && p.z >= o.z && p.x <= o.x + s.x && p.z <= o.z + s.z;
    });
    static float Ground(Vector3 p) { var t = TerrainAt(p); return t != null ? t.SampleHeight(p) + t.transform.position.y : float.NaN; }

    Quaternion RotationAt(Vector3 p, Item it)
    {
        var dir = Vector3.forward;
        if (autoAim)
        {
            float gx = Ground(p + Vector3.right * 3) - Ground(p - Vector3.right * 3), gz = Ground(p + Vector3.forward * 3) - Ground(p - Vector3.forward * 3);
            var d = new Vector3(-gx, 0, -gz);
            if (!float.IsNaN(d.x) && !float.IsNaN(d.z) && d.sqrMagnitude > 1e-4f) dir = d.normalized;
        }
        dir = Quaternion.Euler(0, randomYaw ? UnityEngine.Random.Range(0f, 360f) : yaw, 0) * dir;
        if (!followSlope) return Quaternion.LookRotation(dir, Vector3.up);
        float a = Ground(p + dir * 3), b = Ground(p - dir * 3);
        var fwd = float.IsNaN(a) || float.IsNaN(b) ? dir : new Vector3(dir.x, (a - b) / 6f, dir.z).normalized;
        var up = (Vector3.up - fwd * Vector3.Dot(Vector3.up, fwd)).normalized;
        return Quaternion.LookRotation(fwd, up);
    }

    static Transform ContainerFor(Terrain t, bool mapObject)
    {
        if (t == null) return null;
        foreach (var ex in FindObjectsByType<MapExporter>(FindObjectsSortMode.None))
            if (ex.chunks != null)
                foreach (var c in ex.chunks)
                    if (c != null && c.terrain == t && c.mapObjectContainer != null) return c.mapObjectContainer;
        if (t.transform.childCount > 0 && t.transform.GetChild(0).name.ToLower().Contains("objects")) return t.transform.GetChild(0);
        if (!mapObject) return t.transform;
        // the game's objects are only exported from a container: make one the exporter will find
        var go = new GameObject("Objects");
        Undo.RegisterCreatedObjectUndo(go, "Create Objects container");
        Undo.SetTransformParent(go.transform, t.transform, "Create Objects container");
        go.transform.localPosition = Vector3.zero; go.transform.SetAsFirstSibling();
        foreach (var ex in FindObjectsByType<MapExporter>(FindObjectsSortMode.None))
            if (ex.chunks != null)
                foreach (var c in ex.chunks)
                    if (c != null && c.terrain == t) { Undo.RecordObject(ex, "Set container"); c.mapObjectContainer = go.transform; }
        return go.transform;
    }

    // bounds of an object in its own space, from its meshes
    static Bounds LocalBounds(GameObject go)
    {
        var inv = go.transform.worldToLocalMatrix; Bounds? b = null;
        foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var m = inv * mf.transform.localToWorldMatrix; var mb = mf.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var p = m.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2f - 1)));
                if (b == null) b = new Bounds(p, Vector3.zero); else { var x = b.Value; x.Encapsulate(p); b = x; }
            }
        }
        return b ?? new Bounds(Vector3.zero, Vector3.one);
    }

    // ---------------------------------------------------------------- placing

    GameObject PlaceAt(Item it, Vector3 p, Quaternion rot, bool ownUndoGroup = true, bool lip = true, Transform parentOverride = null, Vector3? scaleOverride = null)
    {
        if (ownUndoGroup) Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        var go = (GameObject)PrefabUtility.InstantiatePrefab(it.prefab);
        if (go == null) { go = Instantiate(it.prefab); go.name = it.prefab.name; }
        Undo.RegisterCreatedObjectUndo(go, "Place " + it.name);
        var up = rot * Vector3.up;
        go.transform.SetPositionAndRotation(p + up * heightOffset, rot);
        if (!it.builtIn) go.transform.localScale = scaleOverride ?? it.prefab.transform.localScale * scale;
        var parent = parentOverride != null ? parentOverride : ContainerFor(TerrainAt(p), it.builtIn);
        if (parent != null) Undo.SetTransformParent(go.transform, parent, "Place " + it.name);
        if (it.builtIn) go.name = it.name;
        else
        {
            JibbersObjectInserterReadWrite(go);
            var cmo = go.GetComponent<CustomMapObject>();
            if (cmo == null) { cmo = Undo.AddComponent<CustomMapObject>(go); cmo.surfaceType = SurfaceFor(it); }
            // the exporter drops non-convex mesh colliders, so build boxes from the model's shape instead
            if (go.GetComponentsInChildren<Collider>(true).Length == 0)
            {
                var kind = JibbersAutoCollider.KindFor(cmo.surfaceType, it.category);
                int n = JibbersAutoCollider.Build(go, kind == JibbersAutoCollider.Kind.Ramp ? JibbersAutoCollider.Kind.Solid : kind);
                cmo.intendedUpMethod = n > 1 ? IntendedUpMethod.PerBodyYUpZForward : IntendedUpMethod.LocalBody;
            }
        }
        if (lip && autoLip && JibItem(it)) BuildLip(go);
        if (ownUndoGroup) { Undo.CollapseUndoOperations(group); Undo.SetCurrentGroupName("Place " + it.name); }
        return go;
    }

    static void JibbersObjectInserterReadWrite(GameObject go)
    {
        foreach (var path in go.GetComponentsInChildren<MeshFilter>(true).Select(m => m.sharedMesh).Where(m => m != null && !m.isReadable)
                     .Select(AssetDatabase.GetAssetPath).Where(p => !string.IsNullOrEmpty(p)).Distinct())
            if (AssetImporter.GetAtPath(path) is ModelImporter mi && !mi.isReadable) { mi.isReadable = true; mi.SaveAndReimport(); }
    }

    void RelipSelection()
    {
        Undo.IncrementCurrentGroup(); int g = Undo.GetCurrentGroup();
        int n = 0;
        foreach (var go in Selection.gameObjects) if (!EditorUtility.IsPersistent(go) && BuildLip(go)) n++;
        Undo.CollapseUndoOperations(g); Undo.SetCurrentGroupName("Re-lip");
        Debug.Log($"[Object Placer] Built {n} lip(s).");
    }

    // The lip: a snow ramp on the terrain rising to just under the rail's top, ending a little before its start.
    // Built at whichever end of the rail is uphill (the end you ride in from).
    struct LipShape { public Vector3 edge, dir; public float top, width, length; }

    bool LipFor(GameObject go, out LipShape lip)
    {
        lip = default;
        var b = LocalBounds(go);
        var tr = go.transform;
        // the rail runs along its longest horizontal axis
        bool alongZ = b.size.z >= b.size.x;
        Vector3 axis = alongZ ? Vector3.forward : Vector3.right;
        Vector3 endA = b.center - Vector3.Scale(axis, b.extents), endB = b.center + Vector3.Scale(axis, b.extents);
        endA.y = endB.y = b.max.y;
        Vector3 wa = tr.TransformPoint(endA), wb = tr.TransformPoint(endB);
        float ga = Ground(wa), gb = Ground(wb);
        if (float.IsNaN(ga) || float.IsNaN(gb)) return false;
        var entry = ga >= gb ? wa : wb; var exit = ga >= gb ? wb : wa;
        var dir = entry - exit; dir.y = 0;
        if (dir.sqrMagnitude < 1e-4f) return false;
        dir.Normalize();
        float railW = (alongZ ? b.size.x : b.size.z) * (alongZ ? tr.lossyScale.x : tr.lossyScale.z);
        lip = new LipShape
        {
            edge = entry + dir * lipGap, dir = dir, top = entry.y - lipBelowTop,
            width = railW + lipMargin * 2, length = lipLength,
        };
        return true;
    }

    bool BuildLip(GameObject go)
    {
        if (!LipFor(go, out var lip)) return false;
        var side = new Vector3(lip.dir.z, 0, -lip.dir.x);
        float half = lip.width * 0.5f, reach = half + lipSide;
        var corners = new[] { lip.edge + side * reach, lip.edge - side * reach, lip.edge + lip.dir * lip.length + side * reach, lip.edge + lip.dir * lip.length - side * reach,
                              lip.edge - lip.dir * 0.6f + side * reach, lip.edge - lip.dir * 0.6f - side * reach };
        float minX = corners.Min(c => c.x), maxX = corners.Max(c => c.x), minZ = corners.Min(c => c.z), maxZ = corners.Max(c => c.z);
        var hit = Terrain.activeTerrains.Where(t =>
        {
            var o = t.transform.position; var s = t.terrainData.size;
            return maxX >= o.x && minX <= o.x + s.x && maxZ >= o.z && minZ <= o.z + s.z;
        }).ToList();
        if (hit.Count == 0) return false;
        float g0 = Ground(lip.edge);
        float rise = lip.top - g0;
        if (rise <= 0.05f) return false;                               // rail already sits at snow level
        Undo.RegisterCompleteObjectUndo(hit.Select(t => (UnityEngine.Object)t.terrainData).ToArray(), "Lip");
        foreach (var t in hit)
        {
            var td = t.terrainData; var o = t.transform.position; var s = td.size; int res = td.heightmapResolution;
            float cx = s.x / (res - 1), cz = s.z / (res - 1);
            int x0 = Mathf.Clamp(Mathf.FloorToInt((minX - o.x) / cx), 0, res - 1), x1 = Mathf.Clamp(Mathf.CeilToInt((maxX - o.x) / cx), 0, res - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((minZ - o.z) / cz), 0, res - 1), z1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - o.z) / cz), 0, res - 1);
            int w = x1 - x0 + 1, l = z1 - z0 + 1;
            var H = td.GetHeights(x0, z0, w, l);
            for (int iz = 0; iz < l; iz++)
                for (int ix = 0; ix < w; ix++)
                {
                    var d = new Vector3(o.x + (x0 + ix) * cx, 0, o.z + (z0 + iz) * cz) - new Vector3(lip.edge.x, 0, lip.edge.z);
                    float sAlong = Vector3.Dot(d, lip.dir), tAcross = Mathf.Abs(Vector3.Dot(d, side));
                    if (tAcross > reach || sAlong > lip.length || sAlong < -0.6f) continue;
                    float ground = H[iz, ix] * s.y + o.y;
                    // concave ramp: gentle where it leaves the slope, steepest at the edge, like a park lip
                    float u = Mathf.Clamp01(sAlong / lip.length);
                    float target = ground + rise * Mathf.Pow(1f - u, 1.7f);
                    if (sAlong < 0) target = Mathf.Lerp(ground + rise, ground, Mathf.Clamp01(-sAlong / 0.6f));   // the lip's front face
                    float a = tAcross <= half ? 1f : 1f - Mathf.SmoothStep(0, 1, (tAcross - half) / lipSide);
                    if (target <= ground || a <= 0) continue;                // lips only add snow
                    H[iz, ix] = Mathf.Clamp01((Mathf.Lerp(ground, target, a) - o.y) / s.y);
                }
            td.SetHeights(x0, z0, H);
            EditorUtility.SetDirty(td);
        }
        return true;
    }

    // ---------------------------------------------------------------- fences

    // where every copy goes: each stretch between two points gets whole copies laid end to end along it
    List<(Vector3 pos, Quaternion rot, Vector3 scale)> FenceLayout(Item it, List<Vector3> pts)
    {
        var res = new List<(Vector3, Quaternion, Vector3)>();
        var b = LocalBounds(it.prefab);
        bool alongZ = b.size.z >= b.size.x;
        var baseScale = it.builtIn ? Vector3.one : it.prefab.transform.localScale * scale;
        float unit = alongZ ? b.size.z * baseScale.z : b.size.x * baseScale.x;
        if (unit < 0.05f) return res;
        var pre = alongZ ? Quaternion.identity : Quaternion.Euler(0, -90, 0);       // long axis -> forward
        float centreOff = alongZ ? b.center.z * baseScale.z : b.center.x * baseScale.x;
        bool stretch = fenceStretch && !it.builtIn;
        var path = new List<Vector3>(pts);
        if (fenceClosed && pts.Count > 2) path.Add(pts[0]);
        int idx = 0;
        for (int k = 0; k + 1 < path.Count; k++)
        {
            var A = path[k]; var B = path[k + 1];
            var dir = B - A; dir.y = 0; float len = dir.magnitude;
            if (len < 0.05f) continue;
            dir /= len;
            float step = Mathf.Max(unit + fenceGap, 0.05f);
            int n = stretch ? Mathf.Max(1, Mathf.RoundToInt(len / step)) : Mathf.Max(1, Mathf.FloorToInt((len + fenceGap) / step));
            float k2 = stretch ? Mathf.Max(0.05f, (len / n - fenceGap) / unit) : 1f;
            float pieceLen = unit * k2, used = n * pieceLen + (n - 1) * fenceGap, start = (len - used) / 2f;
            for (int i = 0; i < n; i++, idx++)
            {
                float t = start + i * (pieceLen + fenceGap) + pieceLen / 2f;
                var c = A + dir * t;
                var e0 = c - dir * pieceLen / 2f; var e1 = c + dir * pieceLen / 2f;
                float g0 = Ground(e0), g1 = Ground(e1);
                if (float.IsNaN(g0) || float.IsNaN(g1)) continue;
                var fwd = followSlope ? new Vector3(dir.x * pieceLen, g1 - g0, dir.z * pieceLen).normalized : dir;
                var up = (Vector3.up - fwd * Vector3.Dot(Vector3.up, fwd)).normalized;
                bool flip = fenceFlip && idx % 2 == 1;
                var rot = Quaternion.LookRotation(fwd, up) * pre * (flip ? Quaternion.Euler(0, 180, 0) : Quaternion.identity);
                var sc = baseScale;
                if (stretch) { if (alongZ) sc.z *= k2; else sc.x *= k2; }
                // keep the piece centred on its stretch even if the model's pivot isn't in its middle
                var pos = new Vector3(c.x, (g0 + g1) / 2f, c.z) - fwd * (centreOff * k2 * (flip ? -1 : 1)) + up * heightOffset;
                res.Add((pos, rot, sc));
            }
        }
        return res;
    }

    GameObject BuildFence(Item it)
    {
        var layout = FenceLayout(it, fencePts);
        if (layout.Count == 0) { Debug.LogWarning("[Object Placer] Fence needs at least two points on the terrain."); return null; }
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        var container = ContainerFor(TerrainAt(fencePts[0]), it.builtIn);
        var holder = new GameObject($"Fence ({it.name})");
        Undo.RegisterCreatedObjectUndo(holder, "Build fence");
        if (container != null) Undo.SetTransformParent(holder.transform, container, "Build fence");
        foreach (var (pos, rot, sc) in layout)
            PlaceAt(it, pos, rot, ownUndoGroup: false, lip: false, parentOverride: holder.transform, scaleOverride: sc);
        Undo.CollapseUndoOperations(group);
        Undo.SetCurrentGroupName("Build fence");
        Debug.Log($"[Object Placer] Fence of {layout.Count} x {it.name} along {fencePts.Count} points. Ctrl+Z removes it.");
        fencePts.Clear();
        Selection.activeGameObject = holder;
        Repaint(); SceneView.RepaintAll();
        return holder;
    }

    // ---------------------------------------------------------------- scene view

    void OnScene(SceneView sv)
    {
        var it = Selected;
        if (!placing || it == null) return;
        var e = Event.current;
        HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
        if (e.type == EventType.KeyDown)
        {
            if (e.keyCode == KeyCode.Escape) { placing = false; e.Use(); Repaint(); return; }
            if (e.keyCode == KeyCode.LeftBracket) { yaw = Mathf.Repeat(yaw - 15f + 180f, 360f) - 180f; e.Use(); Repaint(); }
            if (e.keyCode == KeyCode.RightBracket) { yaw = Mathf.Repeat(yaw + 15f + 180f, 360f) - 180f; e.Use(); Repaint(); }
        }
        var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
        hoverValid = false; float best = float.MaxValue;
        foreach (var t in Terrain.activeTerrains)
        {
            var c = t.GetComponent<TerrainCollider>();
            if (c != null && c.Raycast(ray, out var h, 1e6f) && h.distance < best) { best = h.distance; hover = h; hoverValid = true; }
        }
        if (e.type == EventType.MouseMove) sv.Repaint();
        if (fenceMode) { FenceScene(e, it); return; }
        if (!hoverValid) return;

        bool r = randomYaw; randomYaw = false;
        var rot = RotationAt(hover.point, it);
        randomYaw = r;
        if (e.type == EventType.Repaint)
        {
            var b = LocalBounds(it.prefab);
            var s = it.builtIn ? Vector3.one : it.prefab.transform.localScale * scale;
            bool jib = JibItem(it);
            Handles.color = jib ? new Color(1f, 0.55f, 0.1f) : Color.cyan;
            Handles.matrix = Matrix4x4.TRS(hover.point + rot * Vector3.up * heightOffset, rot, s);
            Handles.DrawWireCube(b.center, b.size);
            Handles.matrix = Matrix4x4.identity;
            // where the lip will go: the uphill end
            if (autoLip && jib)
            {
                var axis = b.size.z >= b.size.x ? Vector3.forward : Vector3.right;
                Vector3 ea = hover.point + rot * Vector3.Scale(b.center - Vector3.Scale(axis, b.extents), s);
                Vector3 eb = hover.point + rot * Vector3.Scale(b.center + Vector3.Scale(axis, b.extents), s);
                var entry = Ground(ea) >= Ground(eb) ? ea : eb; var exit = entry == ea ? eb : ea;
                var dir = entry - exit; dir.y = 0; dir.Normalize();
                var side = new Vector3(dir.z, 0, -dir.x) * ((b.size.z >= b.size.x ? b.size.x : b.size.z) * 0.5f + lipMargin);
                var a0 = entry + dir * lipGap; var a1 = a0 + dir * lipLength;
                a0.y = Ground(a0) + 0.1f; a1.y = Ground(a1) + 0.1f;
                Handles.color = new Color(0.4f, 0.9f, 1f);
                Handles.DrawAAPolyLine(3f, a0 + side, a1 + side, a1 - side, a0 - side, a0 + side);
                Handles.Label(a1, "lip", EditorStyles.whiteMiniLabel);
            }
            Handles.Label(hover.point + Vector3.up * 2.5f, it.name, EditorStyles.whiteMiniLabel);
        }
        if (e.type == EventType.MouseDown && e.button == 0 && !e.alt)
        {
            var go = PlaceAt(it, hover.point, RotationAt(hover.point, it));
            Selection.activeGameObject = go;
            e.Use();
        }
    }

    void FenceScene(Event e, Item it)
    {
        if (e.type == EventType.KeyDown)
        {
            if ((e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) && fencePts.Count > 1) { BuildFence(it); e.Use(); return; }
            if (e.keyCode == KeyCode.Backspace && fencePts.Count > 0) { fencePts.RemoveAt(fencePts.Count - 1); e.Use(); Repaint(); }
        }
        if (hoverValid && e.type == EventType.MouseDown && e.button == 0 && !e.alt)
        { fencePts.Add(hover.point); e.Use(); Repaint(); }
        if (e.type != EventType.Repaint) return;
        var pts = new List<Vector3>(fencePts);
        if (hoverValid) pts.Add(hover.point);                 // rubber band to the mouse
        Handles.color = new Color(1f, 0.85f, 0.2f);
        for (int i = 0; i + 1 < pts.Count; i++) Handles.DrawAAPolyLine(3f, pts[i] + Vector3.up * 0.2f, pts[i + 1] + Vector3.up * 0.2f);
        foreach (var p in fencePts) Handles.SphereHandleCap(0, p, Quaternion.identity, HandleUtility.GetHandleSize(p) * 0.08f, EventType.Repaint);
        if (pts.Count < 2) return;
        var b = LocalBounds(it.prefab);
        Handles.color = new Color(0.4f, 0.9f, 1f, 0.9f);
        foreach (var (pos, rot, sc) in FenceLayout(it, pts))
        {
            Handles.matrix = Matrix4x4.TRS(pos, rot, sc);
            Handles.DrawWireCube(b.center, b.size);
        }
        Handles.matrix = Matrix4x4.identity;
    }

    // for the batch test
    public static int TestFence(string id, Vector3[] pts, bool stretch, float gap)
    {
        var w = CreateInstance<JibbersObjectPlacer>();
        var it = Items.FirstOrDefault(i => i.name == id);
        if (it == null) { DestroyImmediate(w); return -1; }
        w.fenceStretch = stretch; w.fenceGap = gap;
        w.fencePts = pts.Select(p => new Vector3(p.x, Ground(p), p.z)).ToList();
        var go = w.BuildFence(it);
        int n = go != null ? go.transform.childCount : 0;
        DestroyImmediate(w);
        return n;
    }
    public static int TestPlace(string id, Vector3 p, bool lip)
    {
        var w = CreateInstance<JibbersObjectPlacer>();
        var it = Items.FirstOrDefault(i => i.name == id);
        if (it == null) { DestroyImmediate(w); return -1; }
        w.autoLip = lip;
        p.y = Ground(p);
        var go = w.PlaceAt(it, p, w.RotationAt(p, it));
        DestroyImmediate(w);
        return go != null ? 1 : 0;
    }
    public static int ItemCount() => Items.Count;
}
