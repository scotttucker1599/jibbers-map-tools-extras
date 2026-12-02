// Jump Placer: click in the Scene view to put a jump (kicker, deck, knuckle, landing) into the terrain.
// Shapes come from JibbersJumpLibrary.json: 193 jumps measured from the ported reference maps
// (Chill Sesh, Olympic 2018, Moose Mtn, Rock A Rail) plus Small / Medium / Large / XL medians of them.
// Menu: Tools > Jibbers > Jump Placer. Every Apply is one Undo step (Ctrl+Z). Nothing is saved for you.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public class JibbersJumpPlacer : EditorWindow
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
    // terrain fix: blend the start and end into the snow with no step or bump, and smooth the seams afterwards
    [SerializeField] bool seamless = true, autoFix = true;
    [SerializeField] float edgeBlend = 5f, fixStrength = 0.7f;
    [SerializeField] bool hasLast;
    [SerializeField] Vector3 lastAnchor, lastDir;
    [SerializeField] float lastS0, lastSEnd, lastReach;
    // auto lip: size the lip (angle, height, kicker length) for the rider's speed at the lip
    [SerializeField] bool autoLip = true;
    [SerializeField] float speedKmh = 45f;
    string autoInfo; MessageType autoInfoType;
    const float G = 9.81f;
    Vector2 scroll;
    bool hoverValid; Vector3 hover;

    [MenuItem("Tools/Jibbers/Jump Placer")]
    static void Open() => GetWindow<JibbersJumpPlacer>("Jump Placer");

    static Library Lib
    {
        get
        {
            if (lib != null) return lib;
            var guid = AssetDatabase.FindAssets("JibbersJumpLibrary").FirstOrDefault();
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
                if (GUILayout.Button(p.name.Replace("Park ", "").Split(' ')[0])) Use(p);
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button($"Pick a measured jump ({Lib.references.Count})..."))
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
        if (Lib.references.Count == 0) EditorGUILayout.HelpBox("JibbersJumpLibrary.json not found, only Custom shapes.", MessageType.Warning);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Speed", EditorStyles.boldLabel);
        EditorGUI.BeginChangeCheck();
        speedKmh = EditorGUILayout.Slider(new GUIContent("Speed at the lip (km/h)", "How fast riders hit the lip. Also draws the flight path (yellow) in the graph and the Scene view."), speedKmh, 10f, 100f);
        autoLip = EditorGUILayout.Toggle(new GUIContent("Auto lip for speed",
            "Sizes the lip for this speed: the lip angle lands riders about a third of the way down the landing, and the kicker is long enough for a smooth ride-up at that speed. Untick to set the lip yourself."), autoLip);
        if (EditorGUI.EndChangeCheck()) SceneView.RepaintAll();
        if (autoLip) { AutoLip(); EditorGUILayout.HelpBox(autoInfo, autoInfoType); }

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
        using (new EditorGUI.DisabledScope(!kicker || autoLip))
        {
            float kl = EditorGUILayout.Slider("Kicker length", shape.kickerLen, 1f, 50f);
            float lh = EditorGUILayout.Slider("Lip height", shape.lipHeight, 0.2f, 15f);
            if (!autoLip) { shape.kickerLen = kl; shape.lipHeight = lh; }
        }
        using (new EditorGUI.DisabledScope(!kicker || (autoLip && AutoAngle)))
        {
            float la = EditorGUILayout.Slider("Lip angle", shape.lipAngle, 0f, 50f);
            if (!(autoLip && AutoAngle)) shape.lipAngle = la;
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
        EditorGUILayout.LabelField("Terrain fix", EditorStyles.boldLabel);
        EditorGUI.BeginChangeCheck();
        seamless = EditorGUILayout.Toggle(new GUIContent("Seamless start & end",
            "The start and end of the jump follow the snow (across the slope too) and fade into it, so there's no step, bump or dip where the jump meets the hill."), seamless);
        using (new EditorGUI.DisabledScope(!seamless))
            edgeBlend = EditorGUILayout.Slider(new GUIContent("Edge blend", "How many metres the start and end take to fade into the snow. Longer = smoother."), edgeBlend, 1f, 15f);
        autoFix = EditorGUILayout.Toggle(new GUIContent("Smooth seams after Apply", "Runs Fix terrain right after Apply (same Undo step)."), autoFix);
        fixStrength = EditorGUILayout.Slider(new GUIContent("Fix strength", "How hard Fix terrain smooths the seams. It only touches a band around the start, end and sides, never the kicker or landing."), fixStrength, 0.1f, 1f);
        changed |= EditorGUI.EndChangeCheck();
        using (new EditorGUI.DisabledScope(!hasAnchor && !hasLast))
            if (GUILayout.Button(new GUIContent(hasAnchor ? "Fix terrain (around the preview)" : "Fix terrain (last jump)",
                "Smooths out bumps and steps where the jump meets the snow. With a preview up it fixes there: put the preview on an older jump's lip to fix that one."), GUILayout.Height(26)))
                FixHere();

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
                                "Ctrl+Z undoes an Apply. Bumps where the jump meets the snow? Press Fix terrain. Save the scene yourself when you're happy.", MessageType.None);
        EditorGUILayout.EndScrollView();
        if (changed) SceneView.RepaintAll();
    }

    // side view: the measured original (grey) and what will be built on a hill of the same run-in angle (green)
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
        // the flight off the lip at the set speed, until it comes down onto the built shape
        if (kicker)
        {
            float v = Mathf.Max(speedKmh, 5f) / 3.6f, tanT = Mathf.Tan(shape.lipAngle * Mathf.Deg2Rad);
            float B(float s) { float fi = Mathf.Clamp((s - s0) / Step, 0, prof.Length - 1.001f); int i = (int)fi; return Mathf.Lerp(prof[i], prof[i + 1], fi - i); }
            float lipY = B(0f), sMax = s0 + (prof.Length - 1) * Step;
            var arc = new List<Vector2>();
            for (float s = 0f; s <= sMax; s += 0.25f)
            {
                float h = lipY + Flight(v, tanT, s);
                arc.Add(new Vector2(s, Mathf.Max(h, B(s))));
                if (s > 0.5f && h <= B(s)) break;
            }
            lines.Add((new Color(1f, 0.85f, 0.2f), arc));
        }
        float xmin = lines.SelectMany(l => l.pts).Min(p => p.x), xmax = lines.SelectMany(l => l.pts).Max(p => p.x);
        float ymin = lines.SelectMany(l => l.pts).Min(p => p.y), ymax = lines.SelectMany(l => l.pts).Max(p => p.y);
        float sc = Mathf.Min((r.width - 16) / Mathf.Max(xmax - xmin, 1), (r.height - 16) / Mathf.Max(ymax - ymin, 1));
        Vector3 P(Vector2 v) => new Vector3(r.x + 8 + (v.x - xmin) * sc, r.yMax - 8 - (v.y - ymin) * sc);
        foreach (var (col, pts) in lines) { Handles.color = col; Handles.DrawAAPolyLine(2f, pts.Select(P).ToArray()); }
        GUI.Label(new Rect(r.x + 4, r.y + 2, r.width, 16), shape.profile != null && !source.EndsWith("(edited)") ? "grey: measured original   green: what gets built   yellow: flight" : "green: what gets built   yellow: flight at the set speed (same scale both ways)", EditorStyles.miniLabel);
    }

    // ---------------------------------------------------------------- auto lip for speed

    // the lip angle is worked out from the landing; with no landing (kicker only, or no landing) you still set it yourself
    bool AutoAngle => !kickerOnly && landing;

    // height above the lip after flying s metres (no air drag), leaving the lip at speed v with slope tanT
    static float Flight(float v, float tanT, float s) => s * tanT - G * s * s * (1f + tanT * tanT) / (2f * v * v);

    // how steeply the hill drops in the aim direction (tan), from the terrain if a lip spot is picked
    float RunSlope()
    {
        if (hasAnchor)
        {
            var d = Dir();
            float a = GroundAt(anchor - d * 5f), b = GroundAt(anchor + d * 5f);
            if (!float.IsNaN(a) && !float.IsNaN(b)) return Mathf.Max(0f, (a - b) / 10f);
        }
        return Mathf.Tan(shape.runInAngle * Mathf.Deg2Rad);
    }

    void AutoLip()
    {
        float v = Mathf.Max(speedKmh, 5f) / 3.6f, run = RunSlope();
        float tanT = Mathf.Tan(shape.lipAngle * Mathf.Deg2Rad);
        string warn = null; float sweet = 0f;
        if (AutoAngle)
        {
            // aim for the sweet spot, a third of the way down the landing (past the knuckle rounding)
            float D = Mathf.Max(shape.knuckleDist, 0f), L = Mathf.Max(shape.landingLen, 1f), Rk = Mathf.Min(knuckleRound, L * 0.5f);
            float tanLand = Mathf.Tan(shape.landingAngle * Mathf.Deg2Rad);
            float u = Mathf.Max(L / 3f, Rk);
            sweet = D + u;
            float yt = -shape.deckDrop - tanLand * (u - Rk * 0.5f);
            // sweet*T - a*(1+T^2) = yt  ->  a*T^2 - sweet*T + (a + yt) = 0, take the lower angle
            float a = G * sweet * sweet / (2f * v * v);
            float disc = sweet * sweet - 4f * a * (a + yt);
            float deg;
            if (disc < 0f) { deg = 40f; warn = $"Too slow: {speedKmh:0} km/h can't reach the landing's sweet spot even with a 40° lip. Go faster, or shorten the {(gap ? "gap" : "deck")}."; }
            else deg = Mathf.Atan((sweet - Mathf.Sqrt(disc)) / (2f * a)) * Mathf.Rad2Deg;
            if (deg > 40f) { deg = 40f; warn = warn ?? $"Slow for this jump: needs more than a 40° lip at {speedKmh:0} km/h. Go faster, or shorten the {(gap ? "gap" : "deck")}."; }
            if (deg < 3f) { deg = 3f; warn = $"Too fast: {speedKmh:0} km/h flies past the sweet spot even off a flat lip. Lengthen the {(gap ? "gap" : "deck")} or the landing, or go slower."; }
            shape.lipAngle = deg;
            tanT = Mathf.Tan(deg * Mathf.Deg2Rad);
        }
        // a smooth transition: the curve is gentle enough that riders feel at most ~1.2 g pushing them into the kicker
        float radius = Mathf.Max(v * v / (1.2f * G), 3f);
        float K = Mathf.Clamp(radius * (Mathf.Atan(tanT) + Mathf.Atan(run)), 1f, 50f);
        shape.kickerLen = K;
        // the kicker's natural height for that curve (kicker only measures from the snow under the lip, the rest from the kicker start)
        // (on a hill steeper than the lip the lip can end up below the kicker's start, so no lower limit there)
        float lf = LipStraight(K), rise = (K - lf) * (tanT - run) * 0.5f + lf * tanT;     // curve, then the straight lip
        float tall = rise + run * K;                                                         // above the hill under the lip
        shape.lipHeight = kickerOnly ? Mathf.Clamp(tall, 0.2f, 15f) : Mathf.Clamp(rise, -15f, 15f);
        autoInfo = $"At {speedKmh:0} km/h: {shape.lipAngle:0}° lip, {tall:0.0} m above the hill, {K:0.#} m kicker" +
                   (!AutoAngle ? ". Set the lip angle yourself (no landing to aim for)." : warn == null ? $", lands about {sweet:0} m out (a third of the way down the landing)." : ".");
        if (warn != null) autoInfo += "\n" + warn;
        autoInfoType = warn != null ? MessageType.Warning : MessageType.Info;
    }

    // ---------------------------------------------------------------- shape

    // the last bit of a kicker before the lip is straight, at the lip angle, so the terrain grid can't round the lip off
    static float LipStraight(float K) => Mathf.Min(1f, 0.25f * K);

    // kicker height at s (s from -K to 0, 0 = lip): a smooth curve from the snow (slope m0) up into a short straight lip
    static float Kick(float y0, float m0, float lipY, float tanLip, float K, float s)
    {
        float lf = LipStraight(K), kc = K - lf;
        if (s >= -lf) return lipY + tanLip * s;
        return Hermite(y0, m0 * kc, lipY - tanLip * lf, tanLip * kc, Mathf.Clamp01((s + K) / kc));
    }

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
                ky[i] = s < 0f ? Kick(g0, m0, lip, tLip, k, s)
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
                h = Kick(y0, Mathf.Min(slope(-K), 0f), lipY, tanLip, K, s);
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
            {
                h = Hermite(yEnd, mEnd * T, gEnd, mg * T, Mathf.Clamp01((s - landEnd) / T));
                if (seamless) h = Mathf.Max(h, ground(s));       // the run-out never digs a trench below the hill
            }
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
        if (autoLip) AutoLip();
        var dir = Dir(); var side = new Vector3(dir.z, 0, -dir.x);
        var prof = ProfileAt(anchor, dir, out float s0);
        float sEnd = s0 + (prof.Length - 1) * Step;
        float half = shape.width * 0.5f, reach = half + sideBlend;
        float endFade = seamless ? Mathf.Max(edgeBlend, 0.5f) : 3f;
        int group = Undo.GetCurrentGroup();
        // the untouched snow along the centre line, so the ends can follow the real snow across the slope
        float[] gc = null;
        if (seamless)
        {
            gc = new float[prof.Length];
            for (int i = 0; i < prof.Length; i++) { float g = GroundAt(anchor + dir * (s0 + i * Step)); gc[i] = float.IsNaN(g) ? prof[i] : g; }
        }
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
                    float baseH = H[iz, ix] * sz.y + o.y;
                    float fromEnd = Mathf.Min(s - s0, sEnd - s);
                    if (seamless)
                    {
                        // near the ends the jump is a height added on top of the snow here (not one flat height across),
                        // so where it fades out it meets the hill exactly, even on a side slope or bumpy snow
                        float onTop = baseH + (target - Mathf.Lerp(gc[i], gc[i + 1], fi - i));
                        // (on the centre line onTop == target, so the kicker and lip keep their exact shape)
                        target = Mathf.Lerp(onTop, target, Mathf.SmoothStep(0, 1, Mathf.Clamp01(fromEnd / endFade)));
                    }
                    float a = tt <= half ? 1f : 1f - Mathf.SmoothStep(0, 1, (tt - half) / sideBlend);
                    // seamless: the shape already starts and ends on the snow, so only a 1 m fade (a long one would eat a short kicker)
                    a *= Mathf.SmoothStep(0, 1, Mathf.Clamp01(fromEnd / (seamless ? 1f : endFade)));
                    if (a <= 0f) continue;
                    H[iz, ix] = Mathf.Clamp01((Mathf.Lerp(baseH, target, a) - o.y) / sz.y);
                    cells++;
                }
            td.SetHeights(x0, z0, H);
            EditorUtility.SetDirty(td);
        }
        hasLast = true; lastAnchor = anchor; lastDir = dir; lastS0 = s0; lastSEnd = sEnd; lastReach = reach;
        string fixedMsg = "";
        if (autoFix) { fixedMsg = ", seams smoothed"; FixTerrain(anchor, dir, s0, sEnd, reach, false); Undo.CollapseUndoOperations(group); }
        Debug.Log($"[Jump Placer] Built \"{source}\" at {anchor} ({cells} terrain cells on {touched.Count} terrain(s){fixedMsg}). Ctrl+Z to undo.");
        hasAnchor = false;
        SceneView.RepaintAll();
    }

    // Fix terrain: around the preview if there is one (so older jumps can be fixed too), else the last jump built
    void FixHere()
    {
        if (hasAnchor)
        {
            var dir = Dir();
            var prof = ProfileAt(anchor, dir, out float s0);
            FixTerrain(anchor, dir, s0, s0 + (prof.Length - 1) * Step, shape.width * 0.5f + sideBlend, true);
        }
        else if (hasLast) FixTerrain(lastAnchor, lastDir, lastS0, lastSEnd, lastReach, true);
        SceneView.RepaintAll();
    }

    // Smooths a band around the jump's outline (mostly the start and end, half as much along the sides),
    // taking out the steps, bumps and dips where the jump meets the snow. The middle of the jump is left alone.
    void FixTerrain(Vector3 anc, Vector3 dir, float s0, float sEnd, float reach, bool log)
    {
        var side = new Vector3(dir.z, 0, -dir.x);
        float band = Mathf.Max(edgeBlend, 1f) + 1f, ext = band + 2f;
        float inStart = Mathf.Clamp(-s0 * 0.4f, 0.5f, band), inEnd = Mathf.Clamp(sEnd * 0.4f, 0.5f, band), inSide = Mathf.Clamp(sideBlend * 0.6f, 0.5f, band);
        var corners = new[] { anc + dir * (s0 - ext) + side * (reach + ext), anc + dir * (s0 - ext) - side * (reach + ext),
                              anc + dir * (sEnd + ext) + side * (reach + ext), anc + dir * (sEnd + ext) - side * (reach + ext) };
        float minX = corners.Min(c => c.x), maxX = corners.Max(c => c.x), minZ = corners.Min(c => c.z), maxZ = corners.Max(c => c.z);
        var touched = Terrain.activeTerrains.Where(t =>
        {
            var o = t.transform.position; var sz = t.terrainData.size;
            return maxX >= o.x && minX <= o.x + sz.x && maxZ >= o.z && minZ <= o.z + sz.z;
        }).ToList();
        if (touched.Count == 0) { if (log) Debug.LogWarning("[Jump Placer] No terrain there to fix."); return; }
        Undo.RegisterCompleteObjectUndo(touched.Select(t => (UnityEngine.Object)t.terrainData).ToArray(), "Fix jump terrain");
        float[] k = { 1, 4, 6, 4, 1 };
        int cells = 0;
        foreach (var t in touched)
        {
            var td = t.terrainData; var o = t.transform.position; var sz = td.size;
            int res = td.heightmapResolution;
            float cx = sz.x / (res - 1), cz = sz.z / (res - 1);
            int x0 = Mathf.Clamp(Mathf.FloorToInt((minX - o.x) / cx), 0, res - 1), x1 = Mathf.Clamp(Mathf.CeilToInt((maxX - o.x) / cx), 0, res - 1);
            int z0 = Mathf.Clamp(Mathf.FloorToInt((minZ - o.z) / cz), 0, res - 1), z1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - o.z) / cz), 0, res - 1);
            int w = x1 - x0 + 1, l = z1 - z0 + 1;
            if (w < 5 || l < 5) continue;
            var H = td.GetHeights(x0, z0, w, l);
            var M = new float[l, w];
            bool any = false;
            for (int iz = 2; iz < l - 2; iz++)
                for (int ix = 2; ix < w - 2; ix++)
                {
                    int gx = x0 + ix, gz = z0 + iz;
                    if (gx == 0 || gz == 0 || gx == res - 1 || gz == res - 1) continue;      // keep terrain tile edges matching their neighbours
                    var p = new Vector3(o.x + gx * cx, 0, o.z + gz * cz) - anc;
                    float s = p.x * dir.x + p.z * dir.z, tt = Mathf.Abs(p.x * side.x + p.z * side.z);
                    // inside the jump the band stops well short of the lip and the top of the jump, so their shape is kept
                    float ends = Mathf.Max(1f - Mathf.SmoothStep(0, 1, Mathf.Abs(s - s0) / (s < s0 ? band : inStart)),
                                           1f - Mathf.SmoothStep(0, 1, Mathf.Abs(s - sEnd) / (s > sEnd ? band : inEnd)));
                    ends *= 1f - Mathf.SmoothStep(0, 1, Mathf.Max(0f, tt - reach) / band);
                    float sides = 0.5f * (1f - Mathf.SmoothStep(0, 1, Mathf.Abs(tt - reach) / (tt > reach ? band : inSide)));
                    sides *= 1f - Mathf.SmoothStep(0, 1, Mathf.Max(0f, Mathf.Max(s0 - s, s - sEnd)) / band);
                    float m = Mathf.Clamp01(Mathf.Max(ends, sides) * fixStrength);
                    if (m > 0.001f) { M[iz, ix] = m; any = true; }
                }
            if (!any) continue;
            var B = (float[,])H.Clone();
            for (int pass = 0; pass < 4; pass++)
            {
                for (int iz = 2; iz < l - 2; iz++)
                    for (int ix = 2; ix < w - 2; ix++)
                    {
                        float m = M[iz, ix]; if (m <= 0f) continue;
                        float sum = 0f;
                        for (int dz = -2; dz <= 2; dz++)
                            for (int dx = -2; dx <= 2; dx++) sum += k[dz + 2] * k[dx + 2] * H[iz + dz, ix + dx];
                        B[iz, ix] = Mathf.Lerp(H[iz, ix], sum / 256f, m);
                    }
                var tmp = H; H = B; B = tmp;
                Array.Copy(H, B, H.Length);
            }
            for (int iz = 0; iz < l; iz++) for (int ix = 0; ix < w; ix++) if (M[iz, ix] > 0f) cells++;
            td.SetHeights(x0, z0, H);
            EditorUtility.SetDirty(td);
        }
        if (log) Debug.Log($"[Jump Placer] Fixed the terrain around the jump ({cells} cells smoothed). Ctrl+Z to undo.");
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
        if (kicker)
        {
            // flight path at the set speed, down to where it meets the jump (or the hill past it)
            float v = Mathf.Max(speedKmh, 5f) / 3.6f, tanT = Mathf.Tan(shape.lipAngle * Mathf.Deg2Rad), lipH = Prof(0f);
            float sEndP = s0 + (prof.Length - 1) * Step;
            var arc = new List<Vector3>();
            for (float s = 0f; s < 150f; s += 0.5f)
            {
                float h = lipH + Flight(v, tanT, s);
                float g = s <= sEndP ? Prof(s) : GroundAt(lip + dir * s);
                if (float.IsNaN(g)) break;
                if (s > 0.5f && h <= g) { arc.Add(At(s, 0f, g)); Handles.color = new Color(1f, 0.85f, 0.2f, alpha); Handles.Label(At(s, 0f, g) + Vector3.up * 1.5f, $"lands {s:0} m @ {speedKmh:0} km/h", EditorStyles.whiteMiniLabel); break; }
                arc.Add(At(s, 0f, h));
            }
            Handles.color = new Color(1f, 0.85f, 0.2f, alpha);
            if (arc.Count > 1) Handles.DrawAAPolyLine(3f, arc.ToArray());
        }
        if (kicker) Rib(s0, Color.white, null);
        Rib(0f, Color.red, kicker ? $"lip {shape.lipHeight:0.0} m @ {shape.lipAngle:0}°" : "start");
        if (kickerOnly) { Rib(-shape.kickerLen, Color.white, $"kicker {shape.kickerLen:0.#} m"); return; }
        Rib(D, new Color(1f, 0.6f, 0f), D > 0.5f ? $"knuckle {D:0} m" : null);
        if (landing) Rib(D + shape.landingLen, Color.green, $"landing {shape.landingLen:0} m @ {shape.landingAngle:0}°");
        Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;
    }
}
