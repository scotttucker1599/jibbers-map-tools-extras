// Object Inserter: pick a model or prefab, choose Rail / Snow / Generic, then click in the Scene view to drop
// copies onto the map. Each copy gets a Jibbers CustomMapObject with that surface type, gets colliders, and is
// put under the terrain it lands on, so the MapExporter picks it up. Meshes are switched to Read/Write
// (the exporter needs that). Menu: Tools > Jibbers > Object Inserter. Ctrl+Z undoes each placement.
using System.Collections.Generic;
using System.Linq;
using Jibbers.MapTools;
using UnityEditor;
using UnityEngine;

public class JibbersObjectInserter : EditorWindow
{
    enum Kind { Rail, Snow, Generic }
    enum ColliderMode { Auto, ShapedBoxes, BoxCollider, KeepOnly }

    [SerializeField] GameObject source;
    [SerializeField] Kind kind = Kind.Rail;
    [SerializeField] ColliderMode colliderMode = ColliderMode.Auto;
    [SerializeField] IntendedUpMethod upMethod = IntendedUpMethod.LocalBody;
    [SerializeField] bool canStabilize = true, canRotate = true, canMagnetize = true;
    [SerializeField] bool alignToSurface, randomYaw;
    [SerializeField] float yaw, scale = 1f, heightOffset;
    [SerializeField] bool placing;
    Vector2 scroll;
    bool hoverValid; RaycastHit hover;
    Bounds srcBounds; GameObject boundsFor;

    static readonly string[] KindLabels = { "Rail / Jib", "Snow", "Generic" };

    [MenuItem("Tools/Jibbers/Object Inserter")]
    static void Open() => GetWindow<JibbersObjectInserter>("Object Inserter");

    void OnEnable() => SceneView.duringSceneGui += OnScene;
    void OnDisable() { SceneView.duringSceneGui -= OnScene; placing = false; }

    static SurfaceType Surface(Kind k) => k == Kind.Rail ? SurfaceType.Jib : k == Kind.Snow ? SurfaceType.Snow : SurfaceType.Generic;

    // ---------------------------------------------------------------- window

    void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.LabelField("Object", EditorStyles.boldLabel);
        source = (GameObject)EditorGUILayout.ObjectField("Model / prefab", source, typeof(GameObject), true);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("What is it?", EditorStyles.boldLabel);
        kind = (Kind)GUILayout.Toolbar((int)kind, KindLabels, GUILayout.Height(26));
        EditorGUILayout.LabelField(kind == Kind.Rail ? "Grindable: skis lock on and slide (rails, boxes, ledges, tubes)."
                                 : kind == Kind.Snow ? "Rides like snow (kickers, snow decks, landings)."
                                 : "Solid, not grindable (walls, buildings, props).", EditorStyles.wordWrappedMiniLabel);
        if (kind == Kind.Rail)
        {
            EditorGUI.indentLevel++;
            int idx = Mathf.Max(0, System.Array.IndexOf(JibIntentions.MenuOrder, upMethod));
            idx = EditorGUILayout.Popup(new GUIContent("Intended up", "How the game works out 'up' and the grind direction on this rail."),
                idx, JibIntentions.MenuOrder.Select(m => new GUIContent(JibIntentions.Label(m))).ToArray());
            upMethod = JibIntentions.MenuOrder[idx];
            EditorGUILayout.LabelField(JibIntentions.Describe(upMethod), EditorStyles.wordWrappedMiniLabel);
            canStabilize = EditorGUILayout.Toggle("Can stabilize", canStabilize);
            canRotate = EditorGUILayout.Toggle("Can rotate", canRotate);
            canMagnetize = EditorGUILayout.Toggle("Can magnetize", canMagnetize);
            EditorGUI.indentLevel--;
        }
        colliderMode = (ColliderMode)EditorGUILayout.EnumPopup(new GUIContent("Colliders",
            "Auto: keep the object's own colliders, or build shaped boxes if it has none.\nShapedBoxes / BoxCollider: replace them.\nKeepOnly: never add any."), colliderMode);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Placing", EditorStyles.boldLabel);
        alignToSurface = EditorGUILayout.Toggle("Tilt to surface", alignToSurface);
        randomYaw = EditorGUILayout.Toggle("Random turn", randomYaw);
        using (new EditorGUI.DisabledScope(randomYaw)) yaw = EditorGUILayout.Slider("Turn", yaw, -180f, 180f);
        scale = EditorGUILayout.FloatField("Scale", Mathf.Max(0.01f, scale));
        heightOffset = EditorGUILayout.FloatField("Height offset", heightOffset);

        EditorGUILayout.Space();
        bool isAsset = source != null && EditorUtility.IsPersistent(source);
        using (new EditorGUI.DisabledScope(source == null))
        {
            var old = GUI.color;
            if (placing) GUI.color = Color.yellow;
            if (GUILayout.Button(placing ? "Placing: click in the Scene view (Esc to stop)" : "Place in Scene view", GUILayout.Height(30)))
            {
                placing = !placing;
                if (placing) { EnsureReadable(source); SceneView.lastActiveSceneView?.Focus(); }
            }
            GUI.color = old;
        }
        if (source != null && !isAsset)
            EditorGUILayout.HelpBox("That's an object in the scene: placing makes copies of it. Use a prefab or model from the Project window to keep a link to the asset.", MessageType.None);

        using (new EditorGUI.DisabledScope(Selection.gameObjects.Length == 0))
            if (GUILayout.Button($"Set selected ({Selection.gameObjects.Length}) to {KindLabels[(int)kind]}"))
                ApplyToSelection();

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox("Objects go under the terrain they land on (its 'Objects' container if it has one) so the Map Exporter includes them. " +
                                "Every imported model is set to Read/Write automatically. Ctrl+Z undoes a placement.", MessageType.None);
        if (GUILayout.Button("Make every model in the project Read/Write")) ReadWriteImport.FixAllModels();
        EditorGUILayout.EndScrollView();
    }

    void OnSelectionChange() => Repaint();

    // ---------------------------------------------------------------- setup of one object

    void Setup(GameObject go)
    {
        var cmo = go.GetComponent<CustomMapObject>();
        if (cmo == null) cmo = Undo.AddComponent<CustomMapObject>(go);
        Undo.RecordObject(cmo, "Set surface");
        cmo.surfaceType = Surface(kind);
        if (kind == Kind.Rail)
        {
            cmo.intendedUpMethod = upMethod;
            cmo.canStabilize = canStabilize; cmo.canRotate = canRotate; cmo.canMagnetize = canMagnetize;
        }
        EditorUtility.SetDirty(cmo);

        // a tag that names another surface would override this one in the exporter, so clear it
        foreach (var col in go.GetComponentsInChildren<Collider>(true))
            if (System.Enum.TryParse<SurfaceType>(col.gameObject.tag, out var t) && t != cmo.surfaceType)
            { Undo.RecordObject(col.gameObject, "Clear tag"); col.gameObject.tag = "Untagged"; }

        var existing = go.GetComponentsInChildren<Collider>(true);
        bool replace = colliderMode == ColliderMode.ShapedBoxes || colliderMode == ColliderMode.BoxCollider;
        if (replace) foreach (var c in existing) Undo.DestroyObjectImmediate(c);
        if (colliderMode == ColliderMode.KeepOnly || (colliderMode == ColliderMode.Auto && existing.Length > 0)) return;

        if (colliderMode == ColliderMode.BoxCollider)
        {
            var b = LocalBounds(go);
            var box = Undo.AddComponent<BoxCollider>(go);
            box.center = b.center; box.size = b.size;
            return;
        }
        // the exporter drops non-convex mesh colliders: build boxes that follow the model instead
        Undo.RegisterFullObjectHierarchyUndo(go, "Add colliders");
        var autoKind = kind == Kind.Rail ? JibbersAutoCollider.Kind.Rail : JibbersAutoCollider.Kind.Solid;
        int made = JibbersAutoCollider.Build(go, autoKind);
        if (kind == Kind.Rail) cmo.intendedUpMethod = made > 1 ? IntendedUpMethod.PerBodyYUpZForward : upMethod;
    }

    static Bounds LocalBounds(GameObject go)
    {
        var inv = go.transform.worldToLocalMatrix;
        Bounds? b = null;
        foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var m = inv * mf.transform.localToWorldMatrix;
            var mb = mf.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var p = m.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2f - 1)));
                if (b == null) b = new Bounds(p, Vector3.zero); else { var bb = b.Value; bb.Encapsulate(p); b = bb; }
            }
        }
        return b ?? new Bounds(Vector3.zero, Vector3.one);
    }

    // turn on Read/Write for every model file the object's meshes come from
    public static void EnsureReadable(GameObject go)
    {
        if (go == null) return;
        var meshes = go.GetComponentsInChildren<MeshFilter>(true).Select(m => m.sharedMesh)
            .Concat(go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(s => s.sharedMesh))
            .Concat(go.GetComponentsInChildren<MeshCollider>(true).Select(c => c.sharedMesh));
        foreach (var path in meshes.Where(m => m != null && !m.isReadable).Select(AssetDatabase.GetAssetPath).Where(p => !string.IsNullOrEmpty(p)).Distinct())
            if (AssetImporter.GetAtPath(path) is ModelImporter mi && !mi.isReadable)
            {
                mi.isReadable = true; mi.SaveAndReimport();
                Debug.Log($"[Object Inserter] Turned on Read/Write for {path}");
            }
    }

    // ---------------------------------------------------------------- parenting

    static Terrain TerrainUnder(Vector3 p)
    {
        Terrain best = null; float bestDy = float.MaxValue;
        foreach (var t in Terrain.activeTerrains)
        {
            var o = t.transform.position; var sz = t.terrainData.size;
            if (p.x < o.x || p.z < o.z || p.x > o.x + sz.x || p.z > o.z + sz.z) continue;
            float dy = Mathf.Abs(t.SampleHeight(p) + o.y - p.y);
            if (dy < bestDy) { bestDy = dy; best = t; }
        }
        return best;
    }

    static Transform ContainerFor(Terrain t)
    {
        if (t == null) return null;
        foreach (var ex in Object.FindObjectsByType<MapExporter>(FindObjectsSortMode.None))
            if (ex.chunks != null)
                foreach (var c in ex.chunks)
                    if (c != null && c.terrain == t && c.mapObjectContainer != null) return c.mapObjectContainer;
        if (t.transform.childCount > 0 && t.transform.GetChild(0).name.ToLower().Contains("objects")) return t.transform.GetChild(0);
        return t.transform;   // the exporter also collects objects placed straight under the terrain
    }

    // ---------------------------------------------------------------- placing

    GameObject Spawn(Vector3 pos, Vector3 normal)
    {
        EnsureReadable(source);
        GameObject go;
        if (EditorUtility.IsPersistent(source) && PrefabUtility.GetPrefabAssetType(source) != PrefabAssetType.NotAPrefab)
            go = (GameObject)PrefabUtility.InstantiatePrefab(source);
        else
        {
            go = Instantiate(source);
            go.name = source.name;
        }
        Undo.RegisterCreatedObjectUndo(go, "Insert " + source.name);
        float y = randomYaw ? Random.Range(0f, 360f) : yaw;
        var up = alignToSurface ? normal : Vector3.up;
        go.transform.SetPositionAndRotation(pos + up * heightOffset,
            Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0, y, 0));
        go.transform.localScale = source.transform.localScale * scale;
        var parent = ContainerFor(TerrainUnder(pos));
        if (parent != null) Undo.SetTransformParent(go.transform, parent, "Insert " + source.name);
        Setup(go);
        return go;
    }

    void ApplyToSelection()
    {
        foreach (var go in Selection.gameObjects)
        {
            if (EditorUtility.IsPersistent(go)) continue;
            EnsureReadable(go);
            Setup(go);
            var t = TerrainUnder(go.transform.position);
            if (t != null && !go.transform.IsChildOf(t.transform))
            {
                var parent = ContainerFor(t);
                if (parent != null && go.transform.parent != parent) Undo.SetTransformParent(go.transform, parent, "Move under terrain");
            }
        }
        Debug.Log($"[Object Inserter] Set {Selection.gameObjects.Length} object(s) to {KindLabels[(int)kind]}.");
    }

    void OnScene(SceneView sv)
    {
        if (!placing || source == null) return;
        var e = Event.current;
        HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
        if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { placing = false; e.Use(); Repaint(); return; }

        var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
        hoverValid = Physics.Raycast(ray, out hover, 100000f, ~0, QueryTriggerInteraction.Ignore);
        if (!hoverValid)
        {
            // terrains without colliders still count
            foreach (var t in Terrain.activeTerrains)
            {
                var c = t.GetComponent<TerrainCollider>();
                if (c != null && c.Raycast(ray, out var h, 100000f)) { hover = h; hoverValid = true; break; }
            }
        }
        if (e.type == EventType.MouseMove) sv.Repaint();

        if (hoverValid && e.type == EventType.Repaint)
        {
            if (boundsFor != source) { srcBounds = LocalBounds(source); boundsFor = source; }
            var up = alignToSurface ? hover.normal : Vector3.up;
            var rot = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0, randomYaw ? 0 : yaw, 0);
            var s = Vector3.Scale(source.transform.localScale, Vector3.one * scale);
            Handles.color = kind == Kind.Rail ? new Color(1f, 0.5f, 0f) : kind == Kind.Snow ? Color.cyan : Color.white;
            Handles.matrix = Matrix4x4.TRS(hover.point + up * heightOffset, rot, s);
            Handles.DrawWireCube(srcBounds.center, srcBounds.size);
            Handles.matrix = Matrix4x4.identity;
            Handles.DrawLine(hover.point, hover.point + up * 2f);
            Handles.Label(hover.point + up * 2.2f, $"{source.name} ({KindLabels[(int)kind]})", EditorStyles.whiteMiniLabel);
        }
        if (hoverValid && e.type == EventType.MouseDown && e.button == 0 && !e.alt)
        {
            var go = Spawn(hover.point, hover.normal);
            Selection.activeGameObject = go;
            e.Use();
        }
    }
}

// Every model imported into Assets is set to Read/Write: the Jibbers Map Exporter can't export meshes without it.
public class ReadWriteImport : AssetPostprocessor
{
    void OnPreprocessModel()
    {
        if (!assetPath.StartsWith("Assets/")) return;
        var mi = (ModelImporter)assetImporter;
        if (!mi.isReadable) mi.isReadable = true;
    }

    public static void FixAllModels()
    {
        var fixedPaths = new List<string>();
        foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { "Assets" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetImporter.GetAtPath(path) is ModelImporter mi && !mi.isReadable)
            {
                mi.isReadable = true; mi.SaveAndReimport(); fixedPaths.Add(path);
            }
        }
        Debug.Log(fixedPaths.Count == 0 ? "[Read/Write] Every model was already Read/Write."
                                        : $"[Read/Write] Turned on Read/Write for {fixedPaths.Count} model(s):\n" + string.Join("\n", fixedPaths));
    }
}
