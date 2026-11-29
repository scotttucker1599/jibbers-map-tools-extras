// Builds the "Jibbers Terrain Park" map: a 1 km valley with a park run down the middle.
//   Jump line (left):   five Shredsauce-sized jumps, made with the Jump Placer's measured shapes.
//   Rail line (middle): twelve of the game's rails and boxes, set to the slope.
//   Jib line (right):   tubes, banana and spine boxes, picnic tables.
// Plus spawns at the top of each line, trees on the valley sides, rock showing on steep faces, piste signs.
// Menu: Tools > Jibbers > Build Terrain Park (into a new scene). Batch: -executeMethod TerrainParkBuilder.BatchBuild
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jibbers.MapTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class TerrainParkBuilder
{
    const string Dir = "Assets/TerrainPark";
    const float Size = 1024f, MaxH = 400f;
    const int Res = 2049;                      // 0.5 m cells
    const float JumpX = -55f, RailX = 5f, JibX = 55f;

    // ---------------------------------------------------------------- the hill

    // Slope angle (degrees) by distance down the valley: gentle start area, a ~13 deg park, flat run-out.
    static float SlopeAt(float z) =>
        z > 420 ? 3f : z > 370 ? Mathf.Lerp(13f, 3f, (z - 370) / 50f)
        : z > -260 ? 13f : z > -330 ? Mathf.Lerp(2f, 13f, (z + 330) / 70f) : 2f;

    static float[] centreLine;                 // height of the valley floor along z, 0.5 m steps from -512

    static float Floor(float z)
    {
        float f = Mathf.Clamp((z + Size / 2) / 0.5f, 0, centreLine.Length - 1.001f);
        int i = (int)f; return Mathf.Lerp(centreLine[i], centreLine[i + 1], f - i);
    }

    static float Height(float x, float z)
    {
        float floor = Floor(z);
        float ax = Mathf.Abs(x);
        // valley sides: flat park corridor out to 110 m, then rising banks, then mountains to the edges
        float bank = ax < 110 ? 0 : Mathf.Pow((ax - 110) / 290f, 1.6f) * 95f;
        float n1 = Mathf.PerlinNoise(x * 0.004f + 13.1f, z * 0.004f + 7.7f);
        float n2 = Mathf.PerlinNoise(x * 0.015f + 3.3f, z * 0.015f + 1.9f);
        float wild = Mathf.SmoothStep(0, 1, (ax - 95) / 80f);          // 0 in the park, 1 on the sides
        float noise = (n1 - 0.5f) * 60f * wild + (n2 - 0.5f) * 8f * wild + (n2 - 0.5f) * 0.6f;
        // a ridge across the very top so the start sits in a bowl
        float back = z > 450 ? Mathf.Pow((z - 450) / 62f, 2f) * 40f : 0;
        return floor + bank * (0.8f + 0.4f * n1) + noise + back;
    }

    // ---------------------------------------------------------------- build

    [MenuItem("Tools/Jibbers/Build Terrain Park (new scene)")]
    static void Menu()
    {
        if (!EditorUtility.DisplayDialog("Build Terrain Park", "Builds the terrain park into a new scene (your open scenes stay open). Continue?", "Build", "Cancel")) return;
        Debug.Log(Build(false));
    }

    public static void BatchBuild()
    {
        var a = Environment.GetCommandLineArgs();
        string Arg(string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
        Debug.Log(Build(true));
        var exporter = UnityEngine.Object.FindFirstObjectByType<MapExporter>();
        exporter.Export();
        Debug.Log("[TerrainPark] exported");
        bool saved = EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), Dir + "/TerrainPark.unity");
        Debug.Log("[TerrainPark] scene saved: " + saved);
        var shots = Arg("-tpShots");
        if (shots != null) Screenshots(shots);
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        var parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    static string Build(bool batch)
    {
        EnsureFolder(Dir);
        bool onlyUntitled = SceneManager.sceneCount == 1 && string.IsNullOrEmpty(SceneManager.GetSceneAt(0).path);
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, onlyUntitled ? NewSceneMode.Single : NewSceneMode.Additive);
        SceneManager.SetActiveScene(scene);

        var sun = new GameObject("Directional Light").AddComponent<Light>();
        sun.type = LightType.Directional; sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.Euler(45, 150, 0);
        var cam = new GameObject("Main Camera").AddComponent<Camera>();
        cam.tag = "MainCamera"; cam.farClipPlane = 5000;

        var root = new GameObject("TerrainPark");

        // ---- terrain heights
        int n = Mathf.CeilToInt(Size / 0.5f) + 1;
        centreLine = new float[n];
        centreLine[0] = 25f;
        for (int i = 1; i < n; i++)
        {
            float z = -Size / 2 + i * 0.5f;
            centreLine[i] = centreLine[i - 1] + Mathf.Tan(SlopeAt(z - 0.25f) * Mathf.Deg2Rad) * 0.5f;
        }
        var td = new TerrainData { heightmapResolution = Res };
        td.size = new Vector3(Size, MaxH, Size);
        var h = new float[Res, Res];
        float cell = Size / (Res - 1);
        for (int z = 0; z < Res; z++)
            for (int x = 0; x < Res; x++)
                h[z, x] = Mathf.Clamp01(Height(-Size / 2 + x * cell, -Size / 2 + z * cell) / MaxH);
        td.SetHeights(0, 0, h);

        // trees on the valley sides (not too steep, not in the park)
        var treePrefab = Resources.Load<GameObject>("MapObjects/Placeholders/tree_spruce_placeholder");
        var trees = new List<TreeInstance>();
        if (treePrefab != null)
        {
            td.treePrototypes = new[] { new TreePrototype { prefab = treePrefab } };
            var rng = new System.Random(7);
            for (int tries = 0; tries < 20000 && trees.Count < 1400; tries++)
            {
                float x = (float)rng.NextDouble() * (Size - 20) - (Size / 2 - 10), z = (float)rng.NextDouble() * (Size - 20) - (Size / 2 - 10);
                float ax = Mathf.Abs(x);
                if (ax < 135 && z > -470) continue;                          // keep the park and run-out clear
                float clump = Mathf.PerlinNoise(x * 0.02f + 50, z * 0.02f + 20);
                if (clump < 0.45f) continue;                                 // trees grow in clumps
                float gx = Height(x + 2, z) - Height(x - 2, z), gz = Height(x, z + 2) - Height(x, z - 2);
                if (Mathf.Atan(Mathf.Sqrt(gx * gx + gz * gz) / 4f) * Mathf.Rad2Deg > 32) continue;
                trees.Add(new TreeInstance
                {
                    prototypeIndex = 0, position = new Vector3((x + Size / 2) / Size, 0, (z + Size / 2) / Size),
                    widthScale = 0.8f + (float)rng.NextDouble() * 0.5f, heightScale = 0.8f + (float)rng.NextDouble() * 0.6f,
                    rotation = (float)rng.NextDouble() * Mathf.PI * 2, color = Color.white, lightmapColor = Color.white,
                });
            }
            td.SetTreeInstances(trees.ToArray(), true);
        }
        AssetDatabase.DeleteAsset(Dir + "/Terrain.asset");
        AssetDatabase.CreateAsset(td, Dir + "/Terrain.asset");

        var tgo = Terrain.CreateTerrainGameObject(td);
        tgo.name = "Terrain";
        tgo.transform.SetParent(root.transform, false);
        tgo.transform.position = new Vector3(-Size / 2, 0, -Size / 2);
        var terrain = tgo.GetComponent<Terrain>();
        terrain.heightmapPixelError = 3;
        var objects = new GameObject("Objects").transform;
        objects.SetParent(tgo.transform, false);
        objects.SetAsFirstSibling();

        // ---- jumps, using the Jump Placer and the Shredsauce library
        string jumps = PlaceJumps(terrain);

        // ---- snow mask: rock shows through on faces steeper than ~38 deg
        var snowMat = AssetDatabase.LoadAssetAtPath<Material>("Packages/fun.jibbers.map-tools/Materials/SnowTerrain.mat");
        Texture2D mask = null;
        if (snowMat != null)
        {
            int m = 1024; var px = new Color[m * m];
            for (int z = 0; z < m; z++)
                for (int x = 0; x < m; x++)
                {
                    float wx = -Size / 2 + (x + 0.5f) * Size / m, wz = -Size / 2 + (z + 0.5f) * Size / m;
                    var p = new Vector3(wx, 0, wz);
                    float steep = Vector3.Angle(td.GetInterpolatedNormal((x + 0.5f) / m, (z + 0.5f) / m), Vector3.up);
                    float snow = 1f - Mathf.SmoothStep(0, 1, (steep - 34f) / 10f);
                    snow = Mathf.Max(snow, 1f - Mathf.SmoothStep(0, 1, (Mathf.Abs(wx) - 110f) / 20f));   // the park (jump faces) is all snow
                    px[(m - 1 - z) * m + x] = new Color(snow, 0, 0, 0);     // the shader samples v = 1 - terrain v
                }
            mask = new Texture2D(m, m, TextureFormat.RGBA32, false, true) { name = "TerrainPark_SnowMask", wrapMode = TextureWrapMode.Clamp };
            mask.SetPixels(px); mask.Apply();
            AssetDatabase.DeleteAsset(Dir + "/SnowMask.asset");
            AssetDatabase.CreateAsset(mask, Dir + "/SnowMask.asset");
            var tmat = new Material(snowMat) { name = "TerrainPark_Terrain" };
            tmat.SetTexture("_SnowMask", mask);
            if (tmat.HasProperty("_SnowMask4Channel")) tmat.SetFloat("_SnowMask4Channel", 0f);
            AssetDatabase.DeleteAsset(Dir + "/TerrainMaterial.mat");
            AssetDatabase.CreateAsset(tmat, Dir + "/TerrainMaterial.mat");
            terrain.materialTemplate = tmat;
        }

        // ---- rails, boxes and jibs (the game swaps these placeholders for its real models)
        int placed = 0;
        var railLine = new[] { "flat_box", "rail_long", "rainbow_box", "flat_down_flat_rail", "down_flat_tube", "up_down_box",
                               "street_kinked_rail", "wave_rail_4", "s-rail", "whaletail_rail", "c_rail_wide", "quad_kink_rail" };
        var jibLine = new[] { "tube_long", "banana_box", "t_box", "picnic_table_long", "spine_box", "table_tube",
                              "battleship_box", "rainbow_rail_small", "teardrop_tube", "up_down_tube" };
        placed += PlaceLine(terrain, objects, railLine, RailX, 330f, 47f);
        placed += PlaceLine(terrain, objects, jibLine, JibX, 320f, 55f);

        // signs and lights along the park
        foreach (var (id, x, z, yaw) in new[] {
            ("sign_billboard", 0f, 412f, 180f), ("sign_piste", -32f, 395f, 180f), ("sign_piste", 30f, 395f, 180f),
            ("snowcannon", -95f, 250f, 120f), ("snowcannon", 95f, 60f, -120f), ("snowcannon", -95f, -120f, 120f) })
            if (Place(terrain, objects, id, new Vector3(x, 0, z), Quaternion.Euler(0, yaw, 0), false) != null) placed++;
        for (float z = 360; z > -300; z -= 90)
            foreach (float x in new[] { -88f, 88f })
                if (Place(terrain, objects, "floodlight", new Vector3(x, 0, z), Quaternion.Euler(0, x < 0 ? 90 : -90, 0), false) != null) placed++;

        // ---- spawns: one per line at the top, plus a start overlooking the whole park
        var spawns = new GameObject("Spawns").transform;
        spawns.SetParent(root.transform, false);
        void Spawn(string name, float x, float z, float kmh)
        {
            var p = new Vector3(x, 0, z); p.y = terrain.SampleHeight(p) + 1.2f;
            var go = new GameObject(name);
            go.transform.SetParent(spawns, false);
            go.transform.SetPositionAndRotation(p, Quaternion.LookRotation(Vector3.back));
            var sp = go.AddComponent<MapSpawnPoint>();
            sp.forwardVelocity = kmh > 0; sp.speedKmh = kmh;
        }
        Spawn("Start", 0f, 430f, 0f);
        Spawn("Jump line", JumpX, 380f, 15f);
        Spawn("Rail line", RailX, 365f, 12f);
        Spawn("Jib line", JibX, 360f, 12f);

        // ---- exporter
        var exporter = root.AddComponent<MapExporter>();
        var so = new SerializedObject(exporter);
        so.FindProperty("mapName").stringValue = "Jibbers Terrain Park";
        so.FindProperty("idOverride").stringValue = "jibbers-terrain-park";
        so.FindProperty("camStartPosition").vector3Value = new Vector3(0, Floor(430) + 25, 470);
        so.FindProperty("overrideTime").boolValue = true;
        so.FindProperty("rawTime").boolValue = false;
        so.FindProperty("dayTimeHours").floatValue = 13f;
        so.ApplyModifiedPropertiesWithoutUndo();
        exporter.chunks = new List<MapTerrainChunk> { new MapTerrainChunk { export = true, terrain = terrain, mapObjectContainer = objects, snowMask = mask } };

        var top = new Vector3(0, Floor(430), 430);
        cam.transform.position = top + new Vector3(0, 30, 50);
        cam.transform.LookAt(new Vector3(0, Floor(150), 150));

        AssetDatabase.SaveAssets();
        return $"[TerrainPark] built: {trees.Count} trees, {placed} objects, jumps: {jumps}";
    }

    // the Jump Placer's own code, driven from here, so the jumps are the same shapes you'd place by hand
    static string PlaceJumps(Terrain terrain)
    {
        var T = Type.GetType("ShredsauceJumpPlacer") ?? AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("ShredsauceJumpPlacer")).FirstOrDefault(t => t != null);
        if (T == null) return "Jump Placer not found, no jumps";
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
        var w = ScriptableObject.CreateInstance(T);
        var lib = T.GetProperty("Lib", F).GetValue(null);
        var presets = (System.Collections.IList)lib.GetType().GetField("presets").GetValue(lib);
        if (presets.Count < 4) return "jump library missing";
        // Small, Medium, Large, XL presets; lips placed so each landing has run-out before the next kicker
        var plan = new[] { (1, 335f), (2, 245f), (3, 140f), (2, 25f), (1, -85f), (0, -165f) };
        var names = new List<string>();
        foreach (var (pi, z) in plan)
        {
            T.GetMethod("Use", F).Invoke(w, new[] { presets[pi] });
            var lip = new Vector3(JumpX, 0, z); lip.y = terrain.SampleHeight(lip) + terrain.transform.position.y;
            T.GetField("anchor", F).SetValue(w, lip);
            T.GetField("hasAnchor", F).SetValue(w, true);
            T.GetField("autoAim", F).SetValue(w, false);
            T.GetField("aim", F).SetValue(w, Vector3.back);
            T.GetMethod("Apply", F).Invoke(w, null);
            names.Add(((ShredsauceJumpPlacer.JumpShape)presets[pi]).name.Split(' ')[1]);
        }
        UnityEngine.Object.DestroyImmediate(w);
        return string.Join(", ", names);
    }

    static int PlaceLine(Terrain terrain, Transform parent, string[] ids, float x, float zStart, float spacing)
    {
        int count = 0; float z = zStart;
        foreach (var id in ids)
        {
            if (Place(terrain, parent, id, new Vector3(x, 0, z), Quaternion.identity, true) != null) count++;
            z -= spacing;
        }
        return count;
    }

    // puts a game object placeholder on the snow; alongSlope pitches it to run straight down the fall line
    static GameObject Place(Terrain terrain, Transform parent, string id, Vector3 p, Quaternion yaw, bool alongSlope)
    {
        var prefab = Resources.Load<GameObject>($"MapObjects/Placeholders/{id}_placeholder");
        if (prefab == null) { Debug.LogWarning("[TerrainPark] no placeholder for " + id); return null; }
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        go.transform.SetParent(parent, false);
        float G(float zz) => terrain.SampleHeight(new Vector3(p.x, 0, zz)) + terrain.transform.position.y;
        p.y = G(p.z);
        Quaternion rot = yaw;
        if (alongSlope)
        {
            float slope = (G(p.z + 3) - G(p.z - 3)) / 6f;          // rise per metre toward +z (uphill)
            var fwd = new Vector3(0, -slope, -1).normalized;        // straight down the hill
            var up = (Vector3.up - fwd * Vector3.Dot(Vector3.up, fwd)).normalized;
            rot = Quaternion.LookRotation(fwd, up);
        }
        go.transform.SetPositionAndRotation(p, rot);
        go.name = id;
        return go;
    }

    // ---------------------------------------------------------------- screenshots for checking

    static void Screenshots(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var cam = Camera.main;
        var terrain = UnityEngine.Object.FindFirstObjectByType<Terrain>();
        float G(float x, float z) => terrain.SampleHeight(new Vector3(x, 0, z));
        var views = new (string name, Vector3 pos, Vector3 look)[]
        {
            ("overview", new Vector3(0, G(0, 480) + 160, 600), new Vector3(0, G(0, 0), 0)),
            ("top", new Vector3(0, G(0, 430) + 12, 455), new Vector3(0, G(0, 250), 250)),
            ("jumps", new Vector3(JumpX - 45, G(JumpX, 220) + 18, 220), new Vector3(JumpX, G(JumpX, 160), 150)),
            ("rails", new Vector3(RailX + 30, G(RailX, 300) + 8, 300), new Vector3(RailX, G(RailX, 250), 240)),
            ("jibs", new Vector3(JibX + 28, G(JibX, 260) + 7, 262), new Vector3(JibX, G(JibX, 215), 205)),
        };
        var rt = new RenderTexture(1280, 720, 24);
        foreach (var v in views)
        {
            cam.transform.position = v.pos; cam.transform.LookAt(v.look);
            cam.targetTexture = rt; cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply();
            File.WriteAllBytes(Path.Combine(outDir, v.name + ".png"), tex.EncodeToPNG());
            RenderTexture.active = null; cam.targetTexture = null;
        }
        Debug.Log("[TerrainPark] screenshots in " + outDir);
    }
}
