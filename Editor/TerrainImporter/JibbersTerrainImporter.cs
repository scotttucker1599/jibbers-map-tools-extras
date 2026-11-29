// Terrain Importer: load a heightmap (PNG / JPG / EXR / 16-bit RAW) or an existing TerrainData and put it anywhere:
//   - "New terrain": a new Terrain wherever you click, set up for the Jibbers Map Exporter, or
//   - "Stamp into terrain": blend it into the terrain you already have (replace, raise, max or min), rotated and scaled.
// Menu: Tools > Jibbers > Terrain Importer. Every Place is one Undo step (Ctrl+Z). Scenes are never saved for you.
// Drop this one file in any Editor folder; it has no other dependencies.
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public class JibbersTerrainImporter : EditorWindow
{
    enum Source { ImageFile, Raw16File, TerrainData }
    enum Output { NewTerrain, StampIntoTerrain }
    enum StampMode { Replace, Raise, Max, Min }

    [SerializeField] Source source;
    [SerializeField] string filePath = "";
    [SerializeField] TerrainData sourceData;
    [SerializeField] int rawRes;
    [SerializeField] bool rawBigEndian, flipVertical, invert;
    [SerializeField] Output output;
    [SerializeField] StampMode stampMode = StampMode.Replace;
    [SerializeField] float width = 500f, length = 500f, height = 100f, yOffset, rotation, edgeBlend = 0.15f;
    [SerializeField] bool baseAtBottom = true;
    [SerializeField] int newRes = 513;
    [SerializeField] bool placing, hasPos;
    [SerializeField] Vector3 pos;
    Vector2 scroll;

    float[,] src;            // loaded heights 0..1, [row (z), col (x)]
    string srcInfo = "nothing loaded";
    Texture2D previewTex;

    [MenuItem("Tools/Jibbers/Terrain Importer")]
    static void Open() => GetWindow<JibbersTerrainImporter>("Terrain Importer");

    void OnEnable() => SceneView.duringSceneGui += OnScene;
    void OnDisable() { SceneView.duringSceneGui -= OnScene; placing = false; }

    // ---------------------------------------------------------------- loading

    void Load()
    {
        src = null; srcInfo = "nothing loaded";
        try
        {
            if (source == Source.TerrainData)
            {
                if (sourceData == null) return;
                int r = sourceData.heightmapResolution;
                src = sourceData.GetHeights(0, 0, r, r);
                if (width <= 0 || length <= 0) { width = sourceData.size.x; length = sourceData.size.z; }
                srcInfo = $"{sourceData.name}: {r}x{r}, {sourceData.size.x:0} x {sourceData.size.z:0} m, {sourceData.size.y:0} m tall";
            }
            else if (source == Source.Raw16File)
            {
                var b = File.ReadAllBytes(filePath);
                int n = b.Length / 2, res = rawRes > 0 ? rawRes : Mathf.RoundToInt(Mathf.Sqrt(n));
                if (res * res != n) { srcInfo = $"RAW size doesn't match {res}x{res} 16-bit. Set the resolution."; return; }
                src = new float[res, res];
                for (int i = 0; i < n; i++)
                {
                    int v = rawBigEndian ? (b[i * 2] << 8) | b[i * 2 + 1] : b[i * 2] | (b[i * 2 + 1] << 8);
                    src[i / res, i % res] = v / 65535f;
                }
                srcInfo = $"{Path.GetFileName(filePath)}: {res}x{res} 16-bit RAW";
            }
            else
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBAFloat, false, true);
                if (!tex.LoadImage(File.ReadAllBytes(filePath))) { srcInfo = "Couldn't read that image (PNG, JPG or EXR)."; DestroyImmediate(tex); return; }
                var px = tex.GetPixels();
                int w = tex.width, h = tex.height;
                float lo = float.MaxValue, hi = float.MinValue;
                src = new float[h, w];
                for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                    {
                        var c = px[z * w + x];
                        float v = c.r;                    // greyscale heightmaps: red = green = blue
                        src[z, x] = v; lo = Mathf.Min(lo, v); hi = Mathf.Max(hi, v);
                    }
                if (hi > 1f || lo < 0f)                   // EXR in real units: normalise
                    for (int z = 0; z < h; z++) for (int x = 0; x < w; x++) src[z, x] = (src[z, x] - lo) / Mathf.Max(hi - lo, 1e-6f);
                srcInfo = $"{Path.GetFileName(filePath)}: {w}x{h} ({tex.format})";
                DestroyImmediate(tex);
            }
            if (src != null && (flipVertical || invert))
            {
                int h = src.GetLength(0), w = src.GetLength(1);
                var o = new float[h, w];
                for (int z = 0; z < h; z++) for (int x = 0; x < w; x++)
                    { float v = src[flipVertical ? h - 1 - z : z, x]; o[z, x] = invert ? 1f - v : v; }
                src = o;
            }
        }
        catch (Exception e) { src = null; srcInfo = "Error: " + e.Message; }
        MakePreview();
        SceneView.RepaintAll();
    }

    void MakePreview()
    {
        if (previewTex != null) DestroyImmediate(previewTex);
        if (src == null) return;
        int h = src.GetLength(0), w = src.GetLength(1), n = 128;
        previewTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        var px = new Color[n * n];
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            { float v = Sample(x / (n - 1f), y / (n - 1f)); px[y * n + x] = new Color(v, v, v); }
        previewTex.SetPixels(px); previewTex.Apply();
    }

    float Sample(float u, float v)
    {
        int h = src.GetLength(0), w = src.GetLength(1);
        float fx = Mathf.Clamp01(u) * (w - 1), fz = Mathf.Clamp01(v) * (h - 1);
        int x0 = Mathf.Min((int)fx, w - 2), z0 = Mathf.Min((int)fz, h - 2);
        if (w < 2 || h < 2) return src[0, 0];
        float tx = fx - x0, tz = fz - z0;
        return Mathf.Lerp(Mathf.Lerp(src[z0, x0], src[z0, x0 + 1], tx), Mathf.Lerp(src[z0 + 1, x0], src[z0 + 1, x0 + 1], tx), tz);
    }

    // ---------------------------------------------------------------- window

    void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.LabelField("1. Heightmap", EditorStyles.boldLabel);
        EditorGUI.BeginChangeCheck();
        source = (Source)GUILayout.Toolbar((int)source, new[] { "Image", "RAW 16-bit", "TerrainData" });
        if (source == Source.TerrainData)
            sourceData = (TerrainData)EditorGUILayout.ObjectField("Terrain data", sourceData, typeof(TerrainData), false);
        else
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                filePath = EditorGUILayout.TextField("File", filePath);
                if (GUILayout.Button("...", GUILayout.Width(28)))
                {
                    var p = source == Source.ImageFile
                        ? EditorUtility.OpenFilePanelWithFilters("Heightmap image", "", new[] { "Images", "png,jpg,jpeg,exr", "All", "*" })
                        : EditorUtility.OpenFilePanelWithFilters("16-bit RAW heightmap", "", new[] { "RAW", "raw,r16", "All", "*" });
                    if (!string.IsNullOrEmpty(p)) filePath = p;
                }
            }
            if (source == Source.Raw16File)
            {
                rawRes = EditorGUILayout.IntField(new GUIContent("Resolution", "0 = work it out from the file size"), rawRes);
                rawBigEndian = EditorGUILayout.Toggle("Big-endian (Mac)", rawBigEndian);
            }
        }
        flipVertical = EditorGUILayout.Toggle("Flip vertically", flipVertical);
        invert = EditorGUILayout.Toggle("Invert (white = low)", invert);
        bool srcChanged = EditorGUI.EndChangeCheck();
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Load", GUILayout.Width(80)) || (srcChanged && source == Source.TerrainData)) Load();
            EditorGUILayout.LabelField(srcInfo, EditorStyles.wordWrappedMiniLabel);
        }
        if (previewTex != null)
        {
            var r = GUILayoutUtility.GetRect(128, 128, GUILayout.ExpandWidth(false));
            EditorGUI.DrawPreviewTexture(r, previewTex);
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("2. Size", EditorStyles.boldLabel);
        width = Mathf.Max(1f, EditorGUILayout.FloatField("Width (X, m)", width));
        length = Mathf.Max(1f, EditorGUILayout.FloatField("Length (Z, m)", length));
        height = EditorGUILayout.FloatField(new GUIContent("Height (m)", "White in the heightmap is this many metres above black."), height);
        if (source == Source.TerrainData && sourceData != null && GUILayout.Button("Use the terrain data's own size"))
        { width = sourceData.size.x; length = sourceData.size.z; height = sourceData.size.y; }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("3. Put it", EditorStyles.boldLabel);
        output = (Output)GUILayout.Toolbar((int)output, new[] { "New terrain", "Stamp into terrain" });
        if (output == Output.NewTerrain)
        {
            newRes = EditorGUILayout.IntPopup("Heightmap resolution", newRes, new[] { "129", "257", "513", "1025", "2049", "4097" }, new[] { 129, 257, 513, 1025, 2049, 4097 });
            EditorGUILayout.LabelField("Rotation: new terrains are always lined up with the world axes (a Unity limit).", EditorStyles.wordWrappedMiniLabel);
        }
        else
        {
            stampMode = (StampMode)EditorGUILayout.EnumPopup(new GUIContent("Mode",
                "Replace: the ground becomes the heightmap.\nRaise: the heightmap is added on top of the ground.\nMax: only where it's higher.\nMin: only where it's lower (dig)."), stampMode);
            rotation = EditorGUILayout.Slider("Rotation", rotation, -180f, 180f);
            edgeBlend = EditorGUILayout.Slider(new GUIContent("Edge blend", "How much of the edge fades into the existing ground."), edgeBlend, 0f, 0.5f);
        }
        baseAtBottom = EditorGUILayout.Toggle(new GUIContent("Black sits at the click", "On: the lowest point sits at the clicked height. Off: the clicked height is the middle."), baseAtBottom);
        yOffset = EditorGUILayout.FloatField("Height offset (m)", yOffset);

        using (new EditorGUI.DisabledScope(src == null))
        {
            var old = GUI.color; if (placing) GUI.color = Color.yellow;
            if (GUILayout.Button(placing ? "Click in the Scene view (Esc cancels)" : "Pick spot in Scene view", GUILayout.Height(26)))
            { placing = !placing; if (placing) SceneView.lastActiveSceneView?.Focus(); }
            GUI.color = old;
        }
        if (hasPos) pos = EditorGUILayout.Vector3Field("Centre", pos);
        using (new EditorGUI.DisabledScope(src == null || !hasPos))
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(output == Output.NewTerrain ? "Create terrain" : "Stamp", GUILayout.Height(30)))
            { if (output == Output.NewTerrain) CreateTerrain(); else Stamp(); }
            if (GUILayout.Button("Clear", GUILayout.Width(70), GUILayout.Height(30))) hasPos = false;
        }
        EditorGUILayout.HelpBox("Load a heightmap, set its size, click where its centre goes (drag the handle to move it), then Create or Stamp. " +
                                "Ctrl+Z undoes it. Save the scene yourself.", MessageType.None);
        EditorGUILayout.EndScrollView();
        if (GUI.changed) SceneView.RepaintAll();
    }

    // ---------------------------------------------------------------- building

    float BaseY => pos.y + yOffset - (baseAtBottom ? 0f : height * 0.5f);

    static Terrain TerrainAt(Vector3 p) => Terrain.activeTerrains.FirstOrDefault(t =>
    {
        var o = t.transform.position; var s = t.terrainData.size;
        return p.x >= o.x && p.z >= o.z && p.x <= o.x + s.x && p.z <= o.z + s.z;
    });

    void CreateTerrain()
    {
        int res = newRes;
        var td = new TerrainData { heightmapResolution = res };
        // the terrain's own height range must hold every point; put its base at the lowest
        float baseY = BaseY;
        td.size = new Vector3(width, Mathf.Max(height, 1f), length);
        var h = new float[res, res];
        for (int z = 0; z < res; z++) for (int x = 0; x < res; x++)
            h[z, x] = Mathf.Clamp01(Sample(x / (res - 1f), z / (res - 1f)) * height / td.size.y);
        td.SetHeights(0, 0, h);

        var template = Terrain.activeTerrains.FirstOrDefault(t => t != null);
        if (template != null)
        {
            td.terrainLayers = template.terrainData.terrainLayers;
            td.treePrototypes = template.terrainData.treePrototypes;
        }
        string folder = "Assets/ImportedTerrains";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets", "ImportedTerrains");
        string name = source == Source.TerrainData && sourceData != null ? sourceData.name : Path.GetFileNameWithoutExtension(filePath);
        string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{(string.IsNullOrEmpty(name) ? "Terrain" : name)}.asset");
        AssetDatabase.CreateAsset(td, path);

        var go = Terrain.CreateTerrainGameObject(td);
        go.name = Path.GetFileNameWithoutExtension(path);
        go.transform.position = new Vector3(pos.x - width * 0.5f, baseY, pos.z - length * 0.5f);
        var terrain = go.GetComponent<Terrain>();
        if (template != null)
        {
            terrain.materialTemplate = template.materialTemplate;
            terrain.heightmapPixelError = template.heightmapPixelError;
            terrain.basemapDistance = template.basemapDistance;
        }
        Undo.RegisterCreatedObjectUndo(go, "Create terrain");

        // the Jibbers Map Exporter auto-imports terrains under it, with their first child named "...Objects" as the object container
        var exporter = FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).FirstOrDefault(m => m.GetType().Name == "MapExporter");
        if (exporter != null) Undo.SetTransformParent(go.transform, exporter.transform, "Create terrain");
        var objects = new GameObject("Objects");
        Undo.RegisterCreatedObjectUndo(objects, "Create terrain");
        Undo.SetTransformParent(objects.transform, go.transform, "Create terrain");
        objects.transform.localPosition = Vector3.zero;

        Selection.activeGameObject = go;
        Debug.Log($"[Terrain Importer] Created {go.name} ({res}x{res}, {width} x {length} x {height} m) at {go.transform.position}; data saved to {path}." +
                  (exporter != null ? $" Put under {exporter.name}: re-run its Auto Import to add the new chunk." : " No MapExporter in the scene, so add it to one yourself."));
        hasPos = false;
    }

    void Stamp()
    {
        var q = Quaternion.Euler(0, rotation, 0);
        var ax = q * Vector3.right; var az = q * Vector3.forward;
        float hw = width * 0.5f, hl = length * 0.5f;
        var corners = new[] { -1, 1 }.SelectMany(a => new[] { -1, 1 }.Select(b => pos + ax * hw * a + az * hl * b)).ToArray();
        float minX = corners.Min(c => c.x), maxX = corners.Max(c => c.x), minZ = corners.Min(c => c.z), maxZ = corners.Max(c => c.z);
        var hit = Terrain.activeTerrains.Where(t =>
        {
            var o = t.transform.position; var s = t.terrainData.size;
            return maxX >= o.x && minX <= o.x + s.x && maxZ >= o.z && minZ <= o.z + s.z;
        }).ToList();
        if (hit.Count == 0) { Debug.LogWarning("[Terrain Importer] No terrain under that spot."); return; }
        Undo.RegisterCompleteObjectUndo(hit.Select(t => (UnityEngine.Object)t.terrainData).ToArray(), "Stamp heightmap");
        float baseY = BaseY; int cells = 0, clipped = 0;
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
                    var d = new Vector3(o.x + (x0 + ix) * cx - pos.x, 0, o.z + (z0 + iz) * cz - pos.z);
                    float u = Vector3.Dot(d, ax) / width + 0.5f, v = Vector3.Dot(d, az) / length + 0.5f;
                    if (u < 0 || u > 1 || v < 0 || v > 1) continue;
                    float edge = Mathf.Min(Mathf.Min(u, 1 - u), Mathf.Min(v, 1 - v));
                    float a = edgeBlend > 0 ? Mathf.SmoothStep(0, 1, Mathf.Clamp01(edge / edgeBlend)) : 1f;
                    float ground = H[iz, ix] * s.y + o.y;
                    float val = Sample(u, v) * height;
                    float target = stampMode == StampMode.Raise ? ground + val + yOffset
                                 : stampMode == StampMode.Max ? Mathf.Max(ground, baseY + val)
                                 : stampMode == StampMode.Min ? Mathf.Min(ground, baseY + val)
                                 : baseY + val;
                    float hNew = Mathf.Lerp(ground, target, a);
                    float n = (hNew - o.y) / s.y;
                    if (n < 0f || n > 1f) clipped++;
                    H[iz, ix] = Mathf.Clamp01(n);
                    cells++;
                }
            td.SetHeights(x0, z0, H);
            EditorUtility.SetDirty(td);
        }
        Debug.Log($"[Terrain Importer] Stamped {cells} cells on {hit.Count} terrain(s)." +
                  (clipped > 0 ? $" {clipped} cells hit the terrain's height limit (raise its height or lower the stamp)." : "") + " Ctrl+Z to undo.");
        hasPos = false;
    }

    // ---------------------------------------------------------------- scene view

    void OnScene(SceneView sv)
    {
        var e = Event.current;
        if (placing)
        {
            HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { placing = false; e.Use(); Repaint(); return; }
            var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            Vector3? p = null;
            if (Physics.Raycast(ray, out var hit, 1e6f)) p = hit.point;
            else if (new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float dist)) p = ray.GetPoint(dist);
            if (e.type == EventType.MouseMove) sv.Repaint();
            if (p != null && e.type == EventType.Repaint) DrawOutline(p.Value, 0.5f);
            if (p != null && e.type == EventType.MouseDown && e.button == 0 && !e.alt)
            { pos = p.Value; hasPos = true; placing = false; e.Use(); Repaint(); }
            return;
        }
        if (!hasPos) return;
        EditorGUI.BeginChangeCheck();
        var np = Handles.PositionHandle(pos, Quaternion.Euler(0, output == Output.StampIntoTerrain ? rotation : 0, 0));
        if (EditorGUI.EndChangeCheck()) { pos = np; Repaint(); }
        if (e.type == EventType.Repaint) DrawOutline(pos, 1f);
    }

    void DrawOutline(Vector3 c, float alpha)
    {
        if (src == null) return;
        var q = Quaternion.Euler(0, output == Output.StampIntoTerrain ? rotation : 0, 0);
        var ax = q * Vector3.right; var az = q * Vector3.forward;
        float baseY = c.y + yOffset - (baseAtBottom ? 0f : height * 0.5f);
        Vector3 P(float u, float v)
        {
            var w = c + ax * (u - 0.5f) * width + az * (v - 0.5f) * length;
            float val = Sample(u, v) * height;
            if (output == Output.StampIntoTerrain && stampMode == StampMode.Raise)
            {
                var t = TerrainAt(w);
                float g = t != null ? t.SampleHeight(w) + t.transform.position.y : c.y;
                return new Vector3(w.x, g + val + yOffset, w.z);
            }
            return new Vector3(w.x, baseY + val, w.z);
        }
        Handles.zTest = UnityEngine.Rendering.CompareFunction.LessEqual;
        const int n = 24;
        Handles.color = new Color(0.3f, 0.9f, 1f, 0.35f * alpha);
        for (int i = 0; i <= n; i++)
        {
            var row = new Vector3[n + 1]; var col = new Vector3[n + 1];
            for (int j = 0; j <= n; j++) { row[j] = P(j / (float)n, i / (float)n); col[j] = P(i / (float)n, j / (float)n); }
            Handles.DrawAAPolyLine(1.5f, row); Handles.DrawAAPolyLine(1.5f, col);
        }
        Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;
        Handles.color = new Color(1f, 0.85f, 0.2f, alpha);
        var ground = new[] { c + ax * -width / 2 + az * -length / 2, c + ax * width / 2 + az * -length / 2, c + ax * width / 2 + az * length / 2, c + ax * -width / 2 + az * length / 2 };
        Handles.DrawAAPolyLine(3f, ground[0], ground[1], ground[2], ground[3], ground[0]);
        Handles.Label(c + Vector3.up * 2, $"{width:0} x {length:0} m, {height:0} m tall", EditorStyles.whiteMiniLabel);
    }
}
