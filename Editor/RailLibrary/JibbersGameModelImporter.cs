// Turns the game's own map objects (ripped with AssetRipper, converted by glb2jib.py into GameModelsSrc/) into
// prefabs for the Object Placer: textured meshes, the game's convex collider hulls where it had them (auto colliders
// otherwise), and Jibbers settings (rail/snow/generic).
// Menu: Tools > Jibbers > Import Game Models. Output: Assets/JibbersRailLibrary/Game (the "Game" tab in the Object Placer).
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jibbers.MapTools;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class JibbersGameModelImporter
{
    public const string OutDir = "Assets/JibbersRailLibrary/Game";
    const string TexDir = OutDir + "/Textures";
    static string SrcDir => Path.GetFullPath(Path.Combine(Application.dataPath, "../GameModelsSrc"));

    [System.Serializable] class MatInfo { public string name, tex, normal, emissive, alpha; public float[] color; public float metallic, smoothness; }
    [System.Serializable] class ModelInfo { public string name; public MatInfo[] materials; }

    [MenuItem("Tools/Jibbers/Import Game Models")]
    static void Menu()
    {
        if (!Directory.Exists(SrcDir)) { EditorUtility.DisplayDialog("Import Game Models", "Can't find " + SrcDir, "OK"); return; }
        int n = Directory.GetFiles(SrcDir, "*.jgm").Length;
        if (!EditorUtility.DisplayDialog("Import Game Models", $"Make {n} prefabs from the game's map objects into {OutDir}?\n(Existing ones there are replaced.)", "Import", "Cancel")) return;
        Debug.Log(ImportAll(true));
    }

    public static string ImportAll(bool progress = false)
    {
        Directory.CreateDirectory(OutDir + "/Meshes"); Directory.CreateDirectory(OutDir + "/Materials");
        AssetDatabase.Refresh();
        var files = Directory.GetFiles(SrcDir, "*.jgm").OrderBy(f => f).ToArray();
        var mats = new Dictionary<string, Material>();
        int done = 0, hullCols = 0, autoCols = 0;
        for (int i = 0; i < files.Length; i++)
        {
            string name = Path.GetFileNameWithoutExtension(files[i]);
            if (progress && EditorUtility.DisplayCancelableProgressBar("Import Game Models", name, i / (float)files.Length)) break;
            try
            {
                var info = JsonUtility.FromJson<ModelInfo>(File.ReadAllText(Path.Combine(SrcDir, name + ".json")));
                int h = Build(name, files[i], info, mats);
                if (h > 0) hullCols++; else autoCols++;
                done++;
            }
            catch (System.Exception e) { Debug.LogWarning($"[Game Models] {name}: {e.Message}"); }
        }
        if (progress) EditorUtility.ClearProgressBar();
        AssetDatabase.SaveAssets();
        return $"[Game Models] {done} prefabs in {OutDir} ({hullCols} with the game's own collider hulls, {autoCols} with auto colliders, {mats.Count} materials).";
    }

    static Material MaterialFor(MatInfo m, Dictionary<string, Material> cache)
    {
        string key = (m.name + "_" + Path.GetFileNameWithoutExtension(m.tex ?? "")).Trim('_');
        key = string.Concat(key.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_'));
        if (cache.TryGetValue(key, out var mat)) return mat;
        string path = $"{OutDir}/Materials/{key}.mat";
        mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
        mat.shader = shader;
        var col = m.color != null && m.color.Length == 4 ? new Color(m.color[0], m.color[1], m.color[2], m.color[3]) : Color.white;
        Texture2D tex = string.IsNullOrEmpty(m.tex) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/{m.tex}");
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
        mat.mainTexture = tex; mat.color = col;
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", Mathf.Clamp01(m.smoothness));
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", Mathf.Clamp01(m.metallic));
        EditorUtility.SetDirty(mat);
        return cache[key] = mat;
    }

    static SurfaceType SurfaceOf(string id)
    {
        id = id.ToLower();
        if (id.Contains("kicker") && !id.Contains("rail") || id.Contains("landing") || id.Contains("halfpipe")) return SurfaceType.Snow;
        if (id.Contains("spine") && !id.Contains("box")) return SurfaceType.Snow;
        string[] generic = { "chairlift", "tbar", "ropetow", "floodlight", "sign_", "snowcannon", "tree_", "ball" };
        if (generic.Any(id.Contains)) return SurfaceType.Generic;
        return SurfaceType.Jib;
    }

    static int Build(string name, string jgm, ModelInfo info, Dictionary<string, Material> mats)
    {
        string meshPath = $"{OutDir}/Meshes/{name}.asset";
        var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
        var hulls = new List<Mesh>();
        var subMats = new List<Material>();
        using (var r = new BinaryReader(File.OpenRead(jgm)))
        {
            int nSub = r.ReadInt32(), nHull = r.ReadInt32();
            var P = new List<Vector3>(); var N = new List<Vector3>(); var UV = new List<Vector2>(); var tris = new List<int[]>();
            for (int s = 0; s < nSub; s++)
            {
                int mi = r.ReadInt32(), nv = r.ReadInt32(), b = P.Count;
                for (int k = 0; k < nv; k++) P.Add(new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
                for (int k = 0; k < nv; k++) N.Add(new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
                for (int k = 0; k < nv; k++) UV.Add(new Vector2(r.ReadSingle(), r.ReadSingle()));
                int ni = r.ReadInt32(); var idx = new int[ni];
                for (int k = 0; k < ni; k++) idx[k] = r.ReadInt32() + b;
                tris.Add(idx);
                subMats.Add(mi >= 0 && mi < info.materials.Length ? MaterialFor(info.materials[mi], mats) : MaterialFor(new MatInfo { name = "Default" }, mats));
            }
            mesh.SetVertices(P); mesh.SetNormals(N); mesh.SetUVs(0, UV);
            mesh.subMeshCount = tris.Count;
            for (int s = 0; s < tris.Count; s++) mesh.SetTriangles(tris[s], s);
            mesh.RecalculateBounds(); mesh.RecalculateTangents();
            for (int hI = 0; hI < nHull; hI++)
            {
                int nv = r.ReadInt32(); var hp = new Vector3[nv];
                for (int k = 0; k < nv; k++) hp[k] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                int ni = r.ReadInt32(); var idx = new int[ni];
                for (int k = 0; k < ni; k++) idx[k] = r.ReadInt32();
                if (nv < 4) continue;
                var hm = new Mesh { name = $"{name}_hull{hI}" }; hm.vertices = hp; hm.triangles = idx; hm.RecalculateBounds();
                hulls.Add(hm);
            }
        }
        AssetDatabase.DeleteAsset(meshPath);
        AssetDatabase.CreateAsset(mesh, meshPath);
        foreach (var hm in hulls) AssetDatabase.AddObjectToAsset(hm, meshPath);

        var root = new GameObject(name);
        var vis = new GameObject("Mesh"); vis.transform.SetParent(root.transform, false);
        vis.AddComponent<MeshFilter>().sharedMesh = mesh;
        vis.AddComponent<MeshRenderer>().sharedMaterials = subMats.ToArray();
        var surface = SurfaceOf(name);
        int cols;
        if (hulls.Count > 0)
        {
            var holder = new GameObject(JibbersAutoCollider.ColliderRootName).transform; holder.SetParent(root.transform, false);
            for (int k = 0; k < hulls.Count; k++)
            {
                var g = new GameObject("Hull" + k); g.transform.SetParent(holder, false);
                var mc = g.AddComponent<MeshCollider>(); mc.sharedMesh = hulls[k]; mc.convex = true;
            }
            cols = hulls.Count;
        }
        else
        {
            var kind = surface == SurfaceType.Snow ? JibbersAutoCollider.Kind.Ramp
                     : surface == SurfaceType.Generic || name.Contains("tube") ? JibbersAutoCollider.Kind.Solid : JibbersAutoCollider.Kind.Rail;
            // big ramps (the 150 m halfpipe, the big landing) get coarser hull columns, about 1500 at most
            var bs = mesh.bounds.size;
            float cell = Mathf.Max(0.75f, Mathf.Sqrt(bs.x * bs.z / 1500f));
            cols = JibbersAutoCollider.Build(root, kind, m => AssetDatabase.AddObjectToAsset(m, meshPath), cell);
        }
        JibbersAutoCollider.SetupJib(root, surface, cols);
        string prefabPath = $"{OutDir}/{name}.prefab";
        PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);
        return hulls.Count;
    }
}
