// Jump Placer: click in the Scene view to put a jump (kicker, deck, knuckle, landing) into the terrain.
// Shapes come from ShredsauceJumpLibrary.json: 193 jumps measured from the ported Shredsauce maps
// (Chill Sesh, Olympic 2018, Moose Mtn, Rock A Rail) plus Small / Medium / Large / XL medians of them.
// Menu: Tools > Shredsauce > Jump Placer. Every Apply is one Undo step (Ctrl+Z). Nothing is saved for you.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public class ShredsauceJumpPlacer : EditorWindow
{
    [Serializable]
    public class JumpShape
    {
        public string name = "Custom", map;
        public float width = 12f, kickerLen = 9f, lipHeight = 2.6f, lipAngle = 17f, knuckleDist = 6f, deckDrop = 0.3f;
        public float landingLen = 30f, landingAngle = 24f, runInAngle = 8f;
        public float x, y, z, profileStart;
        public float[] profile;
        public int count;
        public JumpShape Copy() { var c = (JumpShape)MemberwiseClone(); return c; }
    }
    [Serializable] class Library { public List<JumpShape> presets = new List<JumpShape>(); public List<JumpShape> references = new List<JumpShape>(); }

    const float Step = 0.25f;
    static Library lib;

    [SerializeField] JumpShape shape = new JumpShape();
    [SerializeField] string source = "Custom";
    [SerializeField] bool kicker = true, landing = true, gap;
    [SerializeField] bool kickerOnly;          // just the run-up and lip, with a short back face down to the snow
    [SerializeField] float backFace = 1.5f;
    [SerializeField] float sideBlend = 4f, outrun = 14f, knuckleRound = 3f, yaw;
    [SerializeField] bool autoAim = true, placing, hasAnchor;
    [SerializeField] Vector3 anchor, aim = Vector3.forward;
    Vector2 scroll;
    bool hoverValid; Vector3 hover;

    [MenuItem("Tools/Shredsauce/Jump Placer")]
    static void Open() => GetWindow<ShredsauceJumpPlacer>("Jump Placer");

    static Library Lib
    {
        get
        {
            if (lib != null) return lib;
            var guid = AssetDatabase.FindAssets("ShredsauceJumpLibrary").FirstOrDefault();
            var path = guid != null ? AssetDatabase.GUIDToAssetPath(guid) : null;
            lib = path != null && File.Exists(path) ? JsonUtility.FromJson<Library>(File.ReadAllText(path)) : new Library();
            return lib;
        }
    }

    void OnEnable() { SceneView.duringSceneGui += OnScene; if (source == "Custom" && Lib.presets.Count > 1) Use(Lib.presets[1]); }
    void OnDisable() { SceneView.duringSceneGui -= OnScene; }

    void Use(JumpShape s)
    {
        shape = s.Copy(); source = s.name;
        gap = s.deckDrop > 1.5f && s.knuckleDist > 4f;
        kicker = landing = true;
        Repaint(); SceneView.RepaintAll();
    }

    // ---------------------------------------------------------------- window

    void OnGUI()
    {
        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.LabelField("Shape", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("From", source, EditorStyles.wordWrappedMiniLabel);
        using (new EditorGUILayout.HorizontalScope())
        {
            foreach (var p in Lib.presets)
                if (GUILayout.Button(p.name.Replace("Shredsauce ", "").Split(' ')[0])) Use(p);
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button($"Pick a Shredsauce jump ({Lib.references.Count})..."))
            {
                var m = new GenericMenu();
                foreach (var r in Lib.references.OrderBy(r => r.map).ThenBy(r => r.lipHeight))
                {
                    var rr = r;
                    m.AddItem(new GUIContent($"{r.map}/{r.lipHeight:0.0} m lip - {r.name}"), source == r.name, () => Use(rr));
                }
                m.ShowAsContext();
            }
            if (GUILayout.Button("Random", GUILayout.Width(70)) && Lib.references.Count > 0)
                Use(Lib.references[UnityEngine.Random.Range(0, Lib.references.Count)]);
        }
        if (Lib.references.Count == 0) EditorGUILayout.HelpBox("ShredsauceJumpLibrary.json not found, only Custom shapes.", MessageType.Warning);

        EditorGUI.BeginChangeCheck();
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Parts", EditorStyles.boldLabel);
        var oldCol = GUI.color;
        if (kickerOnly) GUI.color = new Color(1f, 0.85f, 0.3f);
        kickerOnly = GUILayout.Toggle(kickerOnly, kickerOnly ? "Kicker only: ON (just the kicker, no deck or landing)" : "Kicker only", "Button", GUILayout.Height(24));
        GUI.color = oldCol;
        if (kickerOnly) kicker = true;
        using (new EditorGUI.DisabledScope(kickerOnly))
        using (new EditorGUILayout.HorizontalScope())
        {
            kicker = GUILayout.Toggle(kicker, "Kicker", "Button");
            gap = GUILayout.Toggle(gap, "Gap (no deck)", "Button");
            landing = GUILayout.Toggle(landing, "Landing", "Button");
        }
        shape.width = EditorGUILayout.Slider("Width", shape.width, 2f, 60f);
        using (new EditorGUI.DisabledScope(!kicker))
        {
            shape.kickerLen = EditorGUILayout.Slider("Kicker length", shape.kickerLen, 1f, 50f);
            shape.lipHeight = EditorGUILayout.Slider("Lip height", shape.lipHeight, 0.2f, 15f);
            shape.lipAngle = EditorGUILayout.Slider("Lip angle", shape.lipAngle, 0f, 50f);
        }
        if (kickerOnly)
            backFace = EditorGUILayout.Slider(new GUIContent("Back face", "How far past the lip it drops back down to the snow (short = a sharp edge)."), backFace, 0.3f, 10f);
        using (new EditorGUI.DisabledScope(kickerOnly))
        {
            shape.knuckleDist = EditorGUILayout.Slider(gap ? "Gap length" : "Deck length", shape.knuckleDist, 0f, 80f);
            shape.deckDrop = EditorGUILayout.Slider("Knuckle below lip", shape.deckDrop, -3f, 10f);
        }
        using (new EditorGUI.DisabledScope(!landing || kickerOnly))
        {
            shape.landingLen = EditorGUILayout.Slider("Landing length", shape.landingLen, 2f, 120f);
            shape.landingAngle = EditorGUILayout.Slider("Landing angle", shape.landingAngle, 5f, 45f);
            knuckleRound = EditorGUILayout.Slider("Knuckle rounding", knuckleRound, 0f, 10f);
        }
        sideBlend = EditorGUILayout.Slider("Side slope", sideBlend, 0.5f, 20f);
        outrun = EditorGUILayout.Slider("Blend into hill", outrun, 2f, 40f);
        bool changed = EditorGUI.EndChangeCheck();
        if (changed && !source.EndsWith("(edited)")) source += " (edited)";

        DrawGraph(GUILayoutUtility.GetRect(10, 150, GUILayout.ExpandWidth(true)));

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Place", EditorStyles.boldLabel);
        var old = GUI.color;
        if (placing) GUI.color = Color.yellow;
        if (GUILayout.Button(placing ? "Click the lip spot in the Scene view... (Esc cancels)" : "Pick lip spot in Scene view", GUILayout.Height(26)))
        {
            placing = !placing;
            if (placing && SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Focus();
        }
        GUI.color = old;
        EditorGUI.BeginChangeCheck();
        autoAim = EditorGUILayout.Toggle(new GUIContent("Aim down the fall line", "Off: drag the arrow handle in the Scene view to aim."), autoAim);
        yaw = EditorGUILayout.Slider("Turn", yaw, -90f, 90f);
        if (hasAnchor) anchor = EditorGUILayout.Vector3Field("Lip position", anchor);
        changed |= EditorGUI.EndChangeCheck();

        using (new EditorGUI.DisabledScope(!hasAnchor))
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Apply to terrain", GUILayout.Height(30))) Apply();
            if (GUILayout.Button("Clear", GUILayout.Width(70), GUILayout.Height(30))) { hasAnchor = false; placing = false; }
        }
        EditorGUILayout.HelpBox("Pick a shape, click where the lip goes, check the preview (red = lip, orange = knuckle, green = landing), then Apply. " +
                                "Ctrl+Z undoes an Apply. Save the scene yourself when you're happy.", MessageType.None);
        EditorGUILayout.EndScrollView();
        if (changed) SceneView.RepaintAll();
    }

    // side view: the Shredsauce original (grey) and what will be built on a hill of the same run-in angle (green)
    void DrawGraph(Rect r)
    {
        if (Event.current.type != EventType.Repaint) return;
        EditorGUI.DrawRect(r, new Color(0.13f, 0.13f, 0.13f));
        float run = Mathf.Tan(shape.runInAngle * Mathf.Deg2Rad);
        float K = kicker ? shape.kickerLen : 0f;
        float c = -(kicker ? shape.lipHeight : 0f) - run * K;
        Func<float, float> ground = s => -run * s + c;
        var prof = BuildProfile(ground, out float s0);
        var lines = new List<(Color col, List<Vector2> pts)>();
        var built = new List<Vector2>();
        for (int i = 0; i < prof.Length; i++) built.Add(new Vector2(s0 + i * Step, prof[i]));
        var hill = new List<Vector2> { new Vector2(s0 - 10, ground(s0 - 10)), new Vector2(s0 + prof.Length * Step + 10, ground(s0 + prof.Length * Step + 10)) };
        lines.Add((new Color(1, 1, 1, 0.15f), hill));
        if (shape.profile != null && shape.profile.Length > 1 && !source.EndsWith("(edited)"))
        {
            var refp = new List<Vector2>();
            for (int i = 0; i < shape.profile.Length; i++) refp.Add(new Vector2(shape.profileStart + i * 0.5f, shape.profile[i]));
            lines.Add((new Color(0.75f, 0.75f, 0.75f, 0.9f), refp));
        }
        lines.Add((new Color(0.3f, 1f, 0.4f), built));
        float xmin = lines.SelectMany(l => l.pts).Min(p => p.x), xmax = lines.SelectMany(l => l.pts).Max(p => p.x);
        float ymin = lines.SelectMany(l => l.pts).Min(p => p.y), ymax = lines.SelectMany(l => l.pts).Max(p => p.y);
        float sc = Mathf.Min((r.width - 16) / Mathf.Max(xmax - xmin, 1), (r.height - 16) / Mathf.Max(ymax - ymin, 1));
        Vector3 P(Vector2 v) => new Vector3(r.x + 8 + (v.x - xmin) * sc, r.yMax - 8 - (v.y - ymin) * sc);
        foreach (var (col, pts) in lines) { Handles.color = col; Handles.DrawAAPolyLine(2f, pts.Select(P).ToArray()); }
        GUI.Label(new Rect(r.x + 4, r.y + 2, r.width, 16), shape.profile != null && !source.EndsWith("(edited)") ? "grey: Shredsauce original   green: what gets built" : "green: what gets built (same scale both ways)", EditorStyles.miniLabel);
    }

    // ---------------------------------------------------------------- shape

    static float Hermite(float y0, float m0, float y1, float m1, float u)
    {
        float u2 = u * u, u3 = u2 * u;
        return (2 * u3 - 3 * u2 + 1) * y0 + (u3 - 2 * u2 + u) * m0 + (-2 * u3 + 3 * u2) * y1 + (u3 - u2) * m1;
    }

    // Centre-line heights from the kicker start to where it rejoins the hill, every Step metres.
    // s is metres along the aim direction, 0 at the lip. ground(s) is the untouched terrain under the line.
    float[] BuildProfile(Func<float, float> ground, out float sStart)
    {
        if (kickerOnly)
        {
            // run-up curving up to the lip, then a short back face straight down to the snow
            float k = Mathf.Max(shape.kickerLen, 0.5f), bf = Mathf.Max(backFace, 0.3f);
            float tLip = Mathf.Tan(shape.lipAngle * Mathf.Deg2Rad);
            sStart = -k;
            float g0 = ground(-k), lip = ground(0) + shape.lipHeight;      // lip height = above the snow under the lip
            float m0 = Mathf.Min(ground(-k + 0.5f) - ground(-k - 0.5f), 0f);
            int cnt = Mathf.CeilToInt((k + bf) / Step) + 1;
            var ky = new float[cnt];
            for (int i = 0; i < cnt; i++)
            {
                float s = -k + i * Step;
                ky[i] = s < 0f ? Hermite(g0, m0 * k, lip, tLip * k, (s + k) / k)
                               : Mathf.Lerp(lip, ground(s), Mathf.SmoothStep(0, 1, Mathf.Clamp01(s / bf)));
            }
            return ky;
        }
        float K = kicker ? Mathf.Max(shape.kickerLen, 0.5f) : 0f;
        float D = Mathf.Max(shape.knuckleDist, 0f);
        float L = landing ? Mathf.Max(shape.landingLen, 1f) : 0f;
        float R = landing ? Mathf.Min(knuckleRound, L * 0.5f) : 0f;
        float T = Mathf.Max(outrun, 1f);
        float tanLip = Mathf.Tan(shape.lipAngle * Mathf.Deg2Rad), tanLand = Mathf.Tan(shape.landingAngle * Mathf.Deg2Rad);
        Func<float, float> slope = s => (ground(s + 0.5f) - ground(s - 0.5f));
        sStart = -K;
        float y0 = ground(-K);
        float lipY = kicker ? y0 + shape.lipHeight : ground(0);
        float knY = lipY - shape.deckDrop;
        // the landing stops where it meets the hill, so a gentle slope doesn't get a pit dug into it
        if (landing)
            for (float u = R + Step; u < L; u += Step)
                if (knY - tanLand * (u - R * 0.5f) <= ground(D + u)) { L = u; break; }
        float landEnd = D + L;
        float yEnd = landing ? knY - tanLand * (L - R * 0.5f) : knY;
        float mEnd = landing ? -tanLand : 0f;
        float sEnd = landEnd + T;
        float gEnd = ground(sEnd), mg = slope(sEnd);
        int n = Mathf.CeilToInt((sEnd - sStart) / Step) + 1;
        var y = new float[n];
        for (int i = 0; i < n; i++)
        {
            float s = sStart + i * Step;
            float h;
            if (s < 0f && K > 0f)
                h = Hermite(y0, Mathf.Min(slope(-K), 0f) * K, lipY, tanLip * K, (s + K) / K);
            else if (s < D)
            {
                if (gap) h = Mathf.Min(ground(s), knY - 1f);
                else h = Mathf.Lerp(lipY, knY, Mathf.SmoothStep(0, 1, Mathf.Clamp01(s / Mathf.Min(1.5f, D + 1e-3f))));
                if (gap && kicker && s < 1f) h = Mathf.Lerp(lipY, h, s);     // the lip's front face
            }
            else if (s < landEnd)
            {
                float u = s - D;
                h = u < R ? knY - tanLand * u * u / (2 * R) : knY - tanLand * (u - R * 0.5f);
            }
            else
                h = Hermite(yEnd, mEnd * T, gEnd, mg * T, Mathf.Clamp01((s - landEnd) / T));
            y[i] = h;
        }
        return y;
    }

    // ---------------------------------------------------------------- terrain

    static Terrain TerrainAt(Vector3 p)
    {
        foreach (var t in Terrain.activeTerrains)
        {
            var o = t.transform.position; var sz = t.terrainData.size;
            if (p.x >= o.x && p.z >= o.z && p.x <= o.x + sz.x && p.z <= o.z + sz.z) return t;
        }
        return null;
    }
    static float GroundAt(Vector3 p)
    {
        var t = TerrainAt(p);
        return t != null ? t.SampleHeight(p) + t.transform.position.y : float.NaN;
    }

    Vector3 Dir()
    {
        var d = aim;
        if (autoAim)
        {
            float e = 4f;
            float gx = GroundAt(anchor + Vector3.right * e) - GroundAt(anchor - Vector3.right * e);
            float gz = GroundAt(anchor + Vector3.forward * e) - GroundAt(anchor - Vector3.forward * e);
            d = new Vector3(-gx, 0, -gz);
            if (float.IsNaN(d.x) || float.IsNaN(d.z) || d.sqrMagnitude < 1e-4f)
                d = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.camera.transform.forward : Vector3.forward;
        }
        d.y = 0; if (d.sqrMagnitude < 1e-6f) d = Vector3.forward;
        return Quaternion.Euler(0, yaw, 0) * d.normalized;
    }

    float[] ProfileAt(Vector3 lip, Vector3 dir, out float s0)
    {
        return BuildProfile(s =>
        {
            float g = GroundAt(lip + dir * s);
            return float.IsNaN(g) ? lip.y : g;
        }, out s0);
    }

    void Apply()
    {
        var dir = Dir(); var side = new Vector3(dir.z, 0, -dir.x);
        var prof = ProfileAt(anchor, dir, out float s0);
        float sEnd = s0 + (prof.Length - 1) * Step;
        float half = shape.width * 0.5f, reach = half + sideBlend;
        const float endFade = 3f;
        var corners = new[] { anchor + dir * s0 + side * reach, anchor + dir * s0 - side * reach, anchor + dir * sEnd + side * reach, anchor + dir * sEnd - side * reach };
        float minX = corners.Min(c => c.x), maxX = corners.Max(c => c.x), minZ = corners.Min(c => c.z), maxZ = corners.Max(c => c.z);
        var touched = Terrain.activeTerrains.Where(t =>
        {
            var o = t.transform.position; var sz = t.terrainData.size;
            return maxX >= o.x && minX <= o.x + sz.x && maxZ >= o.z && minZ <= o.z + sz.z;
        }).ToList();
        if (touched.Count == 0) { Debug.LogWarning("[Jump Placer] No terrain under the jump."); return; }
        Undo.RegisterCompleteObjectUndo(touched.Select(t => (UnityEngine.Object)t.terrainData).ToArray(), "Place jump");
        int cells = 0;
        foreach (var t in touched)
        {
            var td = t.terrainData; var o = t.transform.position; var sz = td.size;
            int res = td.heightmapResolution;
            float cx = sz.x / (res - 1), cz = sz.z / (res - 1);
            int x0 = Mathf.Clamp(Mathf.FloorToInt((minX - o.x) / cx), 0, res - 1), x1 = Mathf.Clamp(Mathf.CeilToInt((maxX - o.x) / cx), 0, res - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((minZ - o.z) / cz), 0, res - 1), z1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - o.z) / cz), 0, res - 1);
            int w = x1 - x0 + 1, hgt = z1 - z0 + 1;
            var H = td.GetHeights(x0, z0, w, hgt);
            for (int iz = 0; iz < hgt; iz++)
                for (int ix = 0; ix < w; ix++)
                {
                    var p = new Vector3(o.x + (x0 + ix) * cx, 0, o.z + (z0 + iz) * cz) - anchor;
                    float s = p.x * dir.x + p.z * dir.z, tt = Mathf.Abs(p.x * side.x + p.z * side.z);
                    if (s < s0 || s > sEnd || tt > reach) continue;
                    float fi = (s - s0) / Step; int i = Mathf.Min((int)fi, prof.Length - 2);
                    float target = Mathf.Lerp(prof[i], prof[i + 1], fi - i);
                    float a = tt <= half ? 1f : 1f - Mathf.SmoothStep(0, 1, (tt - half) / sideBlend);
                    a *= Mathf.SmoothStep(0, 1, Mathf.Clamp01(Mathf.Min(s - s0, sEnd - s) / endFade));
                    if (a <= 0f) continue;
                    float baseH = H[iz, ix] * sz.y + o.y;
                    H[iz, ix] = Mathf.Clamp01((Mathf.Lerp(baseH, target, a) - o.y) / sz.y);
                    cells++;
                }
            td.SetHeights(x0, z0, H);
            EditorUtility.SetDirty(td);
        }
        Debug.Log($"[Jump Placer] Built \"{source}\" at {anchor} ({cells} terrain cells on {touched.Count} terrain(s)). Ctrl+Z to undo.");
        hasAnchor = false;
        SceneView.RepaintAll();
    }

    // ---------------------------------------------------------------- scene view

    void OnScene(SceneView sv)
    {
        var e = Event.current;
        if (placing)
        {
            HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
            hoverValid = false;
            var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            float best = float.MaxValue;
            foreach (var t in Terrain.activeTerrains)
            {
                var col = t.GetComponent<TerrainCollider>();
                if (col != null && col.Raycast(ray, out var hit, 100000f) && hit.distance < best) { best = hit.distance; hover = hit.point; hoverValid = true; }
            }
            if (e.type == EventType.MouseMove) sv.Repaint();
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { placing = false; e.Use(); Repaint(); }
            if (e.type == EventType.MouseDown && e.button == 0 && !e.alt && hoverValid)
            {
                anchor = hover; hasAnchor = true; placing = false;
                e.Use(); Repaint();
            }
            if (hoverValid && e.type == EventType.Repaint) DrawPreview(hover, 0.5f);
            return;
        }
        if (!hasAnchor) return;

        EditorGUI.BeginChangeCheck();
        var np = Handles.PositionHandle(anchor, Quaternion.LookRotation(Dir()));
        if (EditorGUI.EndChangeCheck())
        {
            float g = GroundAt(np);
            anchor = new Vector3(np.x, float.IsNaN(g) ? np.y : g, np.z);
            Repaint();
        }
        var dir = Dir();
        var tip = anchor + dir * 12f + Vector3.up * 2f;
        Handles.color = Color.cyan;
        Handles.DrawAAPolyLine(4f, anchor + Vector3.up * 2f, tip);
        EditorGUI.BeginChangeCheck();
        var nt = Handles.FreeMoveHandle(tip, HandleUtility.GetHandleSize(tip) * 0.12f, Vector3.zero, Handles.SphereHandleCap);
        if (EditorGUI.EndChangeCheck())
        {
            var d = nt - anchor; d.y = 0;
            if (d.sqrMagnitude > 0.01f) { autoAim = false; yaw = 0; aim = d.normalized; Repaint(); }
        }
        if (e.type == EventType.Repaint) DrawPreview(anchor, 1f);
    }

    void DrawPreview(Vector3 lip, float alpha)
    {
        if (TerrainAt(lip) == null) return;
        var savedAnchor = anchor; anchor = lip;
        var dir = Dir(); anchor = savedAnchor;
        var side = new Vector3(dir.z, 0, -dir.x);
        var prof = ProfileAt(lip, dir, out float s0);
        float half = shape.width * 0.5f;
        Vector3 At(float s, float t, float h) => new Vector3(lip.x, 0, lip.z) + dir * s + side * t + Vector3.up * (h + 0.05f);
        float Prof(float s) { float fi = Mathf.Clamp((s - s0) / Step, 0, prof.Length - 1.001f); int i = (int)fi; return Mathf.Lerp(prof[i], prof[i + 1], fi - i); }
        Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;
        foreach (float t in new[] { -half, 0f, half })
        {
            var pts = new Vector3[prof.Length];
            for (int i = 0; i < prof.Length; i++) pts[i] = At(s0 + i * Step, t, prof[i]);
            Handles.color = new Color(1, 1, 1, (t == 0 ? 0.9f : 0.6f) * alpha);
            Handles.DrawAAPolyLine(t == 0 ? 3f : 2f, pts);
        }
        void Rib(float s, Color c, string label)
        {
            Handles.color = new Color(c.r, c.g, c.b, alpha);
            float h = Prof(s);
            Handles.DrawAAPolyLine(4f, At(s, -half, h), At(s, half, h));
            if (label != null) Handles.Label(At(s, half, h) + Vector3.up, label, EditorStyles.whiteMiniLabel);
        }
        float D = Mathf.Max(shape.knuckleDist, 0f);
        if (kicker) Rib(s0, Color.white, null);
        Rib(0f, Color.red, kicker ? $"lip {shape.lipHeight:0.0} m @ {shape.lipAngle:0}°" : "start");
        if (kickerOnly) { Rib(-shape.kickerLen, Color.white, $"kicker {shape.kickerLen:0.#} m"); return; }
        Rib(D, new Color(1f, 0.6f, 0f), D > 0.5f ? $"knuckle {D:0} m" : null);
        if (landing) Rib(D + shape.landingLen, Color.green, $"landing {shape.landingLen:0} m @ {shape.landingAngle:0}°");
        Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;
    }
}
