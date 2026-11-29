// Batch helper: dumps each ported Shredsauce terrain's heights (float32, row-major [z][x], metres) so the
// jumps in them can be measured. Opens the scenes read-only and never saves them.
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ShredsauceJumpSampler
{
    public static void Dump()
    {
        string outDir = null;
        var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-ssOut") outDir = args[i + 1];
        foreach (var name in new[] { "ChillSesh", "Olympic2018", "MooseMtn", "RockARail" })
        {
            EditorSceneManager.OpenScene($"Assets/ShredsaucePort/{name}/Shredsauce_{name}.unity", OpenSceneMode.Single);
            var t = Object.FindFirstObjectByType<Terrain>();
            var td = t.terrainData; int r = td.heightmapResolution;
            var h = td.GetHeights(0, 0, r, r);
            using (var w = new BinaryWriter(File.Create(Path.Combine(outDir, name + ".hgt"))))
            {
                w.Write(r); w.Write(td.size.x); w.Write(td.size.y); w.Write(td.size.z);
                w.Write(t.transform.position.x); w.Write(t.transform.position.y); w.Write(t.transform.position.z);
                for (int z = 0; z < r; z++) for (int x = 0; x < r; x++) w.Write(h[z, x] * td.size.y);
            }
            Debug.Log($"[JumpSampler] {name} res {r} size {td.size}");
        }
    }
}

// Batch self-test for the Jump Placer: builds one jump into the Olympic port terrain (in memory only, the
// scene is not saved) and writes the centre-line heights before/after to -ssOut/placer_test.csv.
public static class ShredsauceJumpPlacerTest
{
    // Puts a terrain back exactly as ShredsauceJumpSampler.Dump wrote it (heights are metres = normalised * 1024).
    public static void Restore()
    {
        string file = null, scene = null;
        var a = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < a.Length - 1; i++) { if (a[i] == "-ssHgt") file = a[i + 1]; if (a[i] == "-ssScene") scene = a[i + 1]; }
        EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
        var td = Object.FindFirstObjectByType<Terrain>().terrainData;
        using (var r = new System.IO.BinaryReader(System.IO.File.OpenRead(file)))
        {
            int res = r.ReadInt32(); r.ReadSingle(); float sy = r.ReadSingle(); for (int i = 0; i < 4; i++) r.ReadSingle();
            if (res != td.heightmapResolution) throw new System.Exception("resolution mismatch");
            var h = new float[res, res];
            for (int z = 0; z < res; z++) for (int x = 0; x < res; x++) h[z, x] = r.ReadSingle() / sy;
            td.SetHeights(0, 0, h);
        }
        EditorUtility.SetDirty(td);
        AssetDatabase.SaveAssets();
        Debug.Log("[PlacerTest] restored " + AssetDatabase.GetAssetPath(td));
    }

    public static void Run()
    {
        string outDir = null; string refName = null;
        var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++) { if (args[i] == "-ssOut") outDir = args[i + 1]; if (args[i] == "-ssRef") refName = args[i + 1]; }
        EditorSceneManager.OpenScene("Assets/ShredsaucePort/Olympic2018/Shredsauce_Olympic2018.unity", OpenSceneMode.Single);
        var w = ScriptableObject.CreateInstance<ShredsauceJumpPlacer>();
        var T = typeof(ShredsauceJumpPlacer);
        var F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
        var lib = T.GetProperty("Lib", F).GetValue(null);
        var refs = (System.Collections.IList)lib.GetType().GetField("references").GetValue(lib);
        var presets = (System.Collections.IList)lib.GetType().GetField("presets").GetValue(lib);
        object pick = presets[2];
        foreach (var r in refs) if (refName != null && ((ShredsauceJumpPlacer.JumpShape)r).name.StartsWith(refName)) pick = r;
        T.GetMethod("Use", F).Invoke(w, new[] { pick });
        var lip = new Vector3(0f, 0f, -960f);   // on the Olympic slope
        var t = Terrain.activeTerrains[0];
        var copy = Object.Instantiate(t.terrainData);       // never touch the saved terrain asset
        t.terrainData = copy; t.GetComponent<TerrainCollider>().terrainData = copy;
        lip.y = t.SampleHeight(lip) + t.transform.position.y;
        T.GetField("anchor", F).SetValue(w, lip);
        T.GetField("hasAnchor", F).SetValue(w, true);
        var dir = (Vector3)T.GetMethod("Dir", F).Invoke(w, null);
        var sb = new System.Text.StringBuilder("s,before\n");
        var before = new System.Collections.Generic.List<float>();
        for (float s = -40; s <= 120; s += 0.5f) { var p = lip + dir * s; before.Add(t.SampleHeight(p) + t.transform.position.y); }
        T.GetMethod("Apply", F).Invoke(w, null);
        sb.Clear(); sb.AppendLine("s,before,after,side_before,side_after");
        int k = 0;
        var side = new Vector3(dir.z, 0, -dir.x);
        for (float s = -40; s <= 120; s += 0.5f, k++)
        {
            var p = lip + dir * s;
            sb.AppendLine($"{s},{before[k]},{t.SampleHeight(p) + t.transform.position.y},0,{t.SampleHeight(p + side * 8) + t.transform.position.y}");
        }
        System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, "placer_test.csv"), sb.ToString());
        Debug.Log($"[PlacerTest] shape {((ShredsauceJumpPlacer.JumpShape)pick).name} dir {dir} lip {lip}");
        // top-down height patch for a visual check
        var td = t.terrainData; int res = td.heightmapResolution; float cell = td.size.x / (res - 1);
        int cx = Mathf.RoundToInt((lip.x - t.transform.position.x) / cell), cz = Mathf.RoundToInt((lip.z - t.transform.position.z) / cell);
        int x0 = Mathf.Max(cx - 160, 0), z0 = Mathf.Max(cz - 120, 0);
        var h = td.GetHeights(x0, z0, 320, 400);
        using (var bw = new System.IO.BinaryWriter(System.IO.File.Create(System.IO.Path.Combine(outDir, "placer_patch.bin"))))
        { bw.Write(320); bw.Write(400); bw.Write(cell); foreach (var v in h) bw.Write(v * td.size.y); }
    }
}
