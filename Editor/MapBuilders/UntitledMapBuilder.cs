// Builds the map from Documents\Untitled.fbx at 5x: its surface becomes the snow runs, the ground around them is
// filled in smoothly, with trees off the runs, rock on steep faces, and spawns at the top of the runs.
// The heights were made from the FBX outside Unity (Data/map_heights.r32, map_mask.u8, map_info.json).
// Menu: Tools > Jibbers > Build Untitled Map (new scene). Batch: -executeMethod UntitledMapBuilder.BatchBuild
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jibbers.MapTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class UntitledMapBuilder
{
    const string Dir = "Assets/UntitledMap";
    [Serializable] class Info { public float size, height; public int res; public List<SpawnRow> spawnRows; public float[][] spawns; }
    [Serializable] class SpawnRow { public float[] v; }

    [MenuItem("Tools/Jibbers/Build Untitled Map (new scene)")]
    static void Menu() { if (EditorUtility.DisplayDialog("Untitled Map", "Build the map into a new scene?", "Build", "Cancel")) Debug.Log(Build()); }

    public static void BatchBuild()
    {
        var a = Environment.GetCommandLineArgs();
        string Arg(string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
        Debug.Log(Build());
        UnityEngine.Object.FindFirstObjectByType<MapExporter>().Export();
        Debug.Log("[UntitledMap] exported");
        Debug.Log("[UntitledMap] scene saved: " + EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), Dir + "/UntitledMap.unity"));
        var shots = Arg("-umShots"); if (shots != null) Screenshots(shots);
    }

    static string Build()
    {
        // tiny json read (JsonUtility can't do nested arrays)
        string json = File.ReadAllText(Dir + "/Data/map_info.json");
        float Num(string key) { int i = json.IndexOf("\"" + key + "\""); int c = json.IndexOf(':', i) + 1; int e = json.IndexOfAny(new[] { ',', '}' }, c); return float.Parse(json.Substring(c, e - c).Trim(), System.Globalization.CultureInfo.InvariantCulture); }
        float size = Num("size"), maxH = Num("height"); int res = (int)Num("res");
        var spawns = new List<float[]>();
        int si = json.IndexOf("\"spawns\"");
        if (si >= 0)
        {
            string arr = json.Substring(json.IndexOf('[', si) + 1);
            foreach (var part in arr.Split(new[] { "]" }, StringSplitOptions.RemoveEmptyEntries))
            {
                var nums = part.Trim(' ', ',', '[', ']', '}').Split(',').Where(x => x.Trim().Length > 0)
                    .Select(x => float.Parse(x.Trim(), System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                if (nums.Length == 5) spawns.Add(nums);
            }
        }
        var raw = File.ReadAllBytes(Dir + "/Data/map_heights.r32");
        var maskRaw = File.ReadAllBytes(Dir + "/Data/map_mask.u8");

        bool onlyUntitled = SceneManager.sceneCount == 1 && string.IsNullOrEmpty(SceneManager.GetSceneAt(0).path);
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, onlyUntitled ? NewSceneMode.Single : NewSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        var sun = new GameObject("Directional Light").AddComponent<Light>();
        sun.type = LightType.Directional; sun.shadows = LightShadows.Soft; sun.transform.rotation = Quaternion.Euler(45, 150, 0);
        var cam = new GameObject("Main Camera").AddComponent<Camera>(); cam.tag = "MainCamera"; cam.farClipPlane = 5000;
        var root = new GameObject("UntitledMap");

        var td = new TerrainData { heightmapResolution = res };
        td.size = new Vector3(size, maxH, size);
        var h = new float[res, res];
        for (int z = 0; z < res; z++)
            for (int x = 0; x < res; x++)
                h[z, x] = Mathf.Clamp01(BitConverter.ToSingle(raw, (z * res + x) * 4) / maxH);
        td.SetHeights(0, 0, h);
        float cell = size / (res - 1);
        bool Run(int z, int x) => maskRaw[z * res + x] != 0;

        // trees: off the runs (12 m+), not too steep, in clumps
        var dist = new float[res, res];
        var treePrefab = Resources.Load<GameObject>("MapObjects/Placeholders/tree_spruce_placeholder");
        var trees = new List<TreeInstance>();
        if (treePrefab != null)
        {
            td.treePrototypes = new[] { new TreePrototype { prefab = treePrefab } };
            var rng = new System.Random(11);
            for (int t = 0; t < 40000 && trees.Count < 2500; t++)
            {
                float u = (float)rng.NextDouble(), v = (float)rng.NextDouble();
                int x = (int)(u * (res - 1)), z = (int)(v * (res - 1));
                bool near = false;
                int r = Mathf.CeilToInt(12 / cell);
                for (int dz = -r; dz <= r && !near; dz += 4) for (int dx = -r; dx <= r && !near; dx += 4)
                    { int zz = z + dz, xx = x + dx; if (zz >= 0 && xx >= 0 && zz < res && xx < res && Run(zz, xx)) near = true; }
                if (near) continue;
                if (Mathf.PerlinNoise(u * 25 + 3, v * 25 + 7) < 0.42f) continue;
                if (td.GetSteepness(u, v) > 32) continue;
                trees.Add(new TreeInstance { prototypeIndex = 0, position = new Vector3(u, 0, v), widthScale = 0.8f + (float)rng.NextDouble() * 0.5f,
                    heightScale = 0.8f + (float)rng.NextDouble() * 0.6f, rotation = (float)rng.NextDouble() * 6.28f, color = Color.white, lightmapColor = Color.white });
            }
            td.SetTreeInstances(trees.ToArray(), true);
        }
        AssetDatabase.DeleteAsset(Dir + "/Terrain.asset");
        AssetDatabase.CreateAsset(td, Dir + "/Terrain.asset");
        var tgo = Terrain.CreateTerrainGameObject(td);
        tgo.name = "Terrain"; tgo.transform.SetParent(root.transform, false);
        tgo.transform.position = new Vector3(-size / 2, 0, -size / 2);
        var terrain = tgo.GetComponent<Terrain>(); terrain.heightmapPixelError = 3;
        var objects = new GameObject("Objects").transform; objects.SetParent(tgo.transform, false); objects.SetAsFirstSibling();

        // snow everywhere on the runs; rock shows on steep faces off them
        var snowMat = AssetDatabase.LoadAssetAtPath<Material>("Packages/fun.jibbers.map-tools/Materials/SnowTerrain.mat");
        Texture2D mask = null;
        if (snowMat != null)
        {
            int m = 1024; var px = new Color[m * m];
            for (int z = 0; z < m; z++)
                for (int x = 0; x < m; x++)
                {
                    float u = (x + 0.5f) / m, v = (z + 0.5f) / m;
                    float snow = 1f - Mathf.SmoothStep(0, 1, (td.GetSteepness(u, v) - 36f) / 10f);
                    if (Run((int)(v * (res - 1)), (int)(u * (res - 1)))) snow = 1f;
                    px[(m - 1 - z) * m + x] = new Color(snow, 0, 0, 0);
                }
            mask = new Texture2D(m, m, TextureFormat.RGBA32, false, true) { name = "UntitledMap_SnowMask", wrapMode = TextureWrapMode.Clamp };
            mask.SetPixels(px); mask.Apply();
            AssetDatabase.DeleteAsset(Dir + "/SnowMask.asset"); AssetDatabase.CreateAsset(mask, Dir + "/SnowMask.asset");
            var tmat = new Material(snowMat) { name = "UntitledMap_Terrain" };
            tmat.SetTexture("_SnowMask", mask);
            if (tmat.HasProperty("_SnowMask4Channel")) tmat.SetFloat("_SnowMask4Channel", 0f);
            AssetDatabase.DeleteAsset(Dir + "/TerrainMaterial.mat"); AssetDatabase.CreateAsset(tmat, Dir + "/TerrainMaterial.mat");
            terrain.materialTemplate = tmat;
        }

        var spawnRoot = new GameObject("Spawns").transform; spawnRoot.SetParent(root.transform, false);
        int n = 0;
        foreach (var s in spawns)
        {
            var dir = new Vector3(s[3], 0, s[4]); if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
            var p = new Vector3(s[0], 0, s[2]) + dir.normalized * 6f;      // a few metres in from the very top
            p.y = terrain.SampleHeight(p) + 1.2f;
            var go = new GameObject(n == 0 ? "Start" : $"Top {n + 1}"); go.transform.SetParent(spawnRoot, false);
            go.transform.SetPositionAndRotation(p, Quaternion.LookRotation(dir.normalized));
            var sp = go.AddComponent<MapSpawnPoint>(); sp.forwardVelocity = true; sp.speedKmh = 10f;
            n++;
        }

        var exporter = root.AddComponent<MapExporter>();
        var so = new SerializedObject(exporter);
        so.FindProperty("mapName").stringValue = "Untitled Map";
        so.FindProperty("idOverride").stringValue = "untitled-map";
        var top = spawns.Count > 0 ? new Vector3(spawns[0][0], spawns[0][1], spawns[0][2]) : Vector3.zero;
        so.FindProperty("camStartPosition").vector3Value = top + new Vector3(0, 30, 0);
        so.FindProperty("overrideTime").boolValue = true; so.FindProperty("rawTime").boolValue = false;
        so.FindProperty("dayTimeHours").floatValue = 13f;
        so.ApplyModifiedPropertiesWithoutUndo();
        exporter.chunks = new List<MapTerrainChunk> { new MapTerrainChunk { export = true, terrain = terrain, mapObjectContainer = objects, snowMask = mask } };
        cam.transform.position = top + new Vector3(60, 60, 0); cam.transform.LookAt(Vector3.zero);
        AssetDatabase.SaveAssets();
        return $"[UntitledMap] built: {size} m terrain, {trees.Count} trees, {n} spawns";
    }

    static void Screenshots(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var cam = Camera.main; var t = UnityEngine.Object.FindFirstObjectByType<Terrain>();
        float G(float x, float z) => t.SampleHeight(new Vector3(x, 0, z));
        var sp = UnityEngine.Object.FindObjectsByType<MapSpawnPoint>(FindObjectsSortMode.None).OrderBy(s => s.name).ToArray();
        var views = new List<(string, Vector3, Vector3)> { ("overview", new Vector3(-650, 520, 0), new Vector3(0, 80, 0)), ("top_down", new Vector3(0, 1100, -1), new Vector3(0, 0, 0)) };
        foreach (var s in sp) views.Add(("spawn_" + s.name.Replace(' ', '_'), s.transform.position + Vector3.up * 2 - s.transform.forward * 8, s.transform.position + s.transform.forward * 60 - Vector3.up * 10));
        var rt = new RenderTexture(1600, 900, 24);
        foreach (var (name, pos, look) in views)
        {
            cam.transform.position = pos; cam.transform.LookAt(look); cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
            var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply();
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
        }
        RenderTexture.active = null; cam.targetTexture = null;
    }
}
