// Generates the Rail Library used by the Object Placer: ~1150 park features (rails, boxes, tubes, ledges in
// 12 shapes, 4 lengths, 2 heights, 2 colours) with grind colliders and Jibbers jib settings, plus the real
// Shredsauce rails/boxes/props when their extracted data is given (-rlShred <prefabs_unity.json> -rlShredTex <dir>).
// Menu: Tools > Jibbers > Generate Rail Library. Batch: -executeMethod RailLibraryGenerator.Batch
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jibbers.MapTools;
using UnityEditor;
using UnityEngine;

public static class RailLibraryGenerator
{
    public const string Root = "Assets/JibbersRailLibrary";

    enum Section { RoundRail, SquareRail, Tube, Box, WideBox, Ledge }
    enum Shape { Flat, Down, FlatDown, DownFlat, DownFlatDown, UpDown, Rainbow, DoubleKink, Wave3, Wave4, CRail, SRail }

    static readonly (string name, Color col)[] Palette =
    {
        ("Steel", new Color(0.62f, 0.64f, 0.67f)), ("Black", new Color(0.08f, 0.08f, 0.09f)), ("Yellow", new Color(0.98f, 0.8f, 0.1f)),
        ("Red", new Color(0.85f, 0.12f, 0.1f)), ("Blue", new Color(0.12f, 0.35f, 0.85f)), ("Green", new Color(0.15f, 0.65f, 0.25f)),
        ("Orange", new Color(1f, 0.45f, 0.05f)), ("White", new Color(0.93f, 0.93f, 0.93f)), ("Pink", new Color(0.95f, 0.35f, 0.65f)),
        ("Rust", new Color(0.45f, 0.24f, 0.13f)),
    };
    static readonly float[] Lengths = { 6f, 9f, 13f, 18f };
    static readonly (string name, float h)[] Heights = { ("Low", 0.45f), ("High", 0.9f) };

    [MenuItem("Tools/Jibbers/Generate Rail Library")]
    static void Menu()
    {
        if (!EditorUtility.DisplayDialog("Rail Library", $"Generate ~1150 rails, boxes, tubes and ledges into {Root}? (Takes a few minutes.)", "Generate", "Cancel")) return;
        Debug.Log(Generate(null, null));
    }

    public static void Batch()
    {
        var a = Environment.GetCommandLineArgs();
        string Arg(string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
        Debug.Log(Generate(Arg("-rlShred"), Arg("-rlShredTex")));
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        var parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    static Shader Lit => Shader.Find("Custom/CustomObjectLit") ?? Shader.Find("Universal Render Pipeline/Lit");

    static Material MakeMat(string name, Color c, float smooth, Texture2D tex = null)
    {
        string path = $"{Root}/Materials/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        m = new Material(Lit) { name = name };
        m.SetColor("_BaseColor", c);
        if (tex != null) m.SetTexture("_BaseMap", tex);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    public static string Generate(string shredJson, string shredTex)
    {
        EnsureFolder(Root + "/Materials"); EnsureFolder(Root + "/Meshes");
        foreach (var c in new[] { "Rails", "Boxes", "Tubes", "Ledges", "Shredsauce" }) EnsureFolder($"{Root}/{c}");
        var postMat = MakeMat("Posts", new Color(0.22f, 0.22f, 0.24f), 0.3f);
        var mats = Palette.Select(p => MakeMat(p.name, p.col, 0.55f)).ToArray();
        int made = 0;
        try
        {
            AssetDatabase.StartAssetEditing();
            foreach (Section sec in Enum.GetValues(typeof(Section)))
                foreach (Shape sh in Enum.GetValues(typeof(Shape)))
                    foreach (var L in Lengths)
                        foreach (var (hn, h) in Heights)
                            for (int v = 0; v < 2; v++)
                            {
                                int ci = Math.Abs((int)sec * 7 + (int)sh * 3 + (int)L + v * 5) % Palette.Length;
                                MakeFeature(sec, sh, L, hn, h, ci, mats[ci], postMat);
                                made++;
                            }
        }
        finally { AssetDatabase.StopAssetEditing(); }
        int shred = 0;
        if (!string.IsNullOrEmpty(shredJson) && File.Exists(shredJson)) shred = MakeShredsauce(shredJson, shredTex);
        AssetDatabase.SaveAssets();
        return $"[RailLibrary] generated {made} features + {shred} Shredsauce objects in {Root}";
    }

    // ---------------------------------------------------------------- shapes

    static string ShapeName(Shape s) => s switch
    {
        Shape.FlatDown => "Flat-Down", Shape.DownFlat => "Down-Flat", Shape.DownFlatDown => "Down-Flat-Down", Shape.UpDown => "Up-Down",
        Shape.DoubleKink => "Double Kink", Shape.Wave3 => "Wave 3", Shape.Wave4 => "Wave 4", Shape.CRail => "C", Shape.SRail => "S", _ => s.ToString(),
    };
    static string SectionName(Section s) => s switch
    {
        Section.RoundRail => "Rail", Section.SquareRail => "Flat Bar", Section.Tube => "Tube", Section.Box => "Box", Section.WideBox => "Wide Box", _ => "Ledge",
    };
    static string Folder(Section s) => s == Section.RoundRail || s == Section.SquareRail ? "Rails" : s == Section.Tube ? "Tubes" : s == Section.Ledge ? "Ledges" : "Boxes";

    // centre line of the top surface; t = 0 is the entry (local -Z, uphill when placed facing downhill)
    static Vector3 Centre(Shape sh, float L, float h, float t)
    {
        float drop = Mathf.Min(L * 0.32f, 2.4f), z = -L / 2 + t * L, x = 0, y = h;
        float Ramp(float a, float b) => Mathf.Clamp01((t - a) / (b - a));
        switch (sh)
        {
            case Shape.Down: y = h + drop * (1 - t); break;
            case Shape.FlatDown: y = h + drop * (1 - Ramp(0.4f, 1f)); break;
            case Shape.DownFlat: y = h + drop * (1 - Ramp(0f, 0.6f)); break;
            case Shape.DownFlatDown: y = h + drop * (1 - Ramp(0.3f, 0.7f)); break;            // flat, down, flat (a "DFD")
            case Shape.UpDown: y = h + drop * 0.6f * (1 - Mathf.Abs(2 * t - 1)); break;
            case Shape.Rainbow: y = h + Mathf.Min(L * 0.12f, 1.4f) * Mathf.Sin(Mathf.PI * t); break;
            case Shape.DoubleKink: y = h + drop * (1 - 0.5f * Ramp(0.15f, 0.4f) - 0.5f * Ramp(0.6f, 0.85f)); break;
            case Shape.Wave3: y = h + 0.25f * (1 - Mathf.Cos(2 * Mathf.PI * 3 * t)); break;
            case Shape.Wave4: y = h + 0.25f * (1 - Mathf.Cos(2 * Mathf.PI * 4 * t)); break;
            case Shape.CRail: x = Mathf.Min(L * 0.18f, 2.5f) * Mathf.Sin(Mathf.PI * t); break;
            case Shape.SRail: x = Mathf.Min(L * 0.1f, 1.5f) * Mathf.Sin(2 * Mathf.PI * t); break;
        }
        return new Vector3(x, y, z);
    }

    // cross-section outline in (right, up) around the top-centre point, counter-clockwise; depth = how far it reaches down
    static Vector2[] Outline(Section s, float depthToGround, out float width, out float depth)
    {
        Vector2[] Rect(float w, float d) => new[] { new Vector2(w / 2, 0), new Vector2(-w / 2, 0), new Vector2(-w / 2, -d), new Vector2(w / 2, -d) };
        Vector2[] Circle(float r, int n) => Enumerable.Range(0, n).Select(i => new Vector2(Mathf.Cos(i * 2 * Mathf.PI / n + Mathf.PI / 2) * r, Mathf.Sin(i * 2 * Mathf.PI / n + Mathf.PI / 2) * r - r)).ToArray();
        switch (s)
        {
            case Section.RoundRail: width = depth = 0.07f; return Circle(0.035f, 12);
            case Section.SquareRail: width = depth = 0.07f; return Rect(0.07f, 0.07f);
            case Section.Tube: width = depth = 0.42f; return Circle(0.21f, 16);
            case Section.Box: width = 0.5f; depth = 0.2f; return Rect(0.5f, 0.2f);
            case Section.WideBox: width = 1.0f; depth = 0.25f; return Rect(1.0f, 0.25f);
            default: width = 0.6f; depth = depthToGround; return Rect(0.6f, depthToGround);
        }
    }

    class MeshBuilder
    {
        public List<Vector3> v = new List<Vector3>(); public List<Vector2> uv = new List<Vector2>();
        public List<int>[] sub = { new List<int>(), new List<int>() };
        public void Quad(int s, int a, int b, int c, int d) { sub[s].AddRange(new[] { a, b, c, a, c, d }); }
    }

    static void Sweep(MeshBuilder mb, int sub, List<Vector3> pts, List<(Vector3 r, Vector3 u)> frames, Func<int, Vector2[]> outlineAt, bool caps)
    {
        int n = outlineAt(0).Length;
        float along = 0;
        var rings = new List<int>();
        for (int i = 0; i < pts.Count; i++)
        {
            if (i > 0) along += Vector3.Distance(pts[i], pts[i - 1]);
            var o = outlineAt(i);
            rings.Add(mb.v.Count);
            for (int k = 0; k <= n; k++)       // duplicate seam vertex for clean uvs
            {
                var p = o[k % n];
                mb.v.Add(pts[i] + frames[i].r * p.x + frames[i].u * p.y);
                mb.uv.Add(new Vector2(k / (float)n, along));
            }
        }
        for (int i = 0; i + 1 < pts.Count; i++)
            for (int k = 0; k < n; k++)
            {
                int a = rings[i] + k, b = rings[i] + k + 1, c = rings[i + 1] + k + 1, d = rings[i + 1] + k;
                mb.Quad(sub, a, b, c, d);
            }
        if (!caps) return;
        foreach (var (ri, flip) in new[] { (0, true), (pts.Count - 1, false) })
        {
            int c0 = mb.v.Count; var o = outlineAt(ri);
            var centre = pts[ri] + frames[ri].u * o.Average(p => p.y);
            mb.v.Add(centre); mb.uv.Add(Vector2.zero);
            for (int k = 0; k < n; k++)
            {
                int a = rings[ri] + k, b = rings[ri] + k + 1;
                if (flip) mb.sub[sub].AddRange(new[] { c0, b, a }); else mb.sub[sub].AddRange(new[] { c0, a, b });
            }
        }
    }

    static void Post(MeshBuilder mb, Vector3 top, float size)
    {
        var bottom = new Vector3(top.x, -0.3f, top.z);
        if (top.y <= bottom.y + 0.05f) return;
        var pts = new List<Vector3> { bottom, top };
        var fr = new List<(Vector3, Vector3)> { (Vector3.right, Vector3.back), (Vector3.right, Vector3.back) };
        var sq = new[] { new Vector2(size / 2, size / 2), new Vector2(-size / 2, size / 2), new Vector2(-size / 2, -size / 2), new Vector2(size / 2, -size / 2) };
        Sweep(mb, 1, pts, fr, _ => sq, false);
    }

    static void MakeFeature(Section sec, Shape sh, float L, string hn, float h, int ci, Material mat, Material postMat)
    {
        string name = $"{ShapeName(sh)} {SectionName(sec)} {L:0}m {hn} {Palette[ci].name}";
        string folder = $"{Root}/{Folder(sec)}";
        int steps = Mathf.Max(2, Mathf.CeilToInt(L / 0.25f));
        var pts = new List<Vector3>();
        for (int i = 0; i <= steps; i++) pts.Add(Centre(sh, L, h, i / (float)steps));
        var frames = new List<(Vector3 r, Vector3 u)>();
        for (int i = 0; i < pts.Count; i++)
        {
            var t = (pts[Mathf.Min(i + 1, pts.Count - 1)] - pts[Mathf.Max(i - 1, 0)]).normalized;
            var r = Vector3.Cross(Vector3.up, t).normalized;
            frames.Add((r, Vector3.Cross(t, r)));
        }
        var mb = new MeshBuilder();
        Outline(sec, 0, out float width, out float depth);
        Sweep(mb, 0, pts, frames, i => Outline(sec, pts[i].y + 0.3f, out _, out _), sec != Section.RoundRail);
        if (sec != Section.Ledge)
        {
            int nPosts = Mathf.Max(2, Mathf.RoundToInt(L / 2.5f) + 1);
            for (int k = 0; k < nPosts; k++)
            {
                int i = Mathf.RoundToInt(Mathf.Lerp(1, pts.Count - 2, k / (nPosts - 1f)));
                var under = pts[i] + frames[i].u * -depth;
                if (sec == Section.Box || sec == Section.WideBox)
                { Post(mb, under + frames[i].r * (width / 2 - 0.06f), 0.06f); Post(mb, under - frames[i].r * (width / 2 - 0.06f), 0.06f); }
                else Post(mb, under, sec == Section.Tube ? 0.1f : 0.05f);
            }
        }
        var mesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(mb.v); mesh.SetUVs(0, mb.uv);
        mesh.subMeshCount = 2; mesh.SetTriangles(mb.sub[0], 0); mesh.SetTriangles(mb.sub[1], 1);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        string meshPath = $"{Root}/Meshes/{name}.asset";
        AssetDatabase.DeleteAsset(meshPath);
        AssetDatabase.CreateAsset(mesh, meshPath);

        var go = new GameObject(name);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = new[] { mat, postMat };
        // grind colliders: one box per straight run of the top surface
        var cols = new GameObject("Colliders").transform; cols.SetParent(go.transform, false);
        int start = 0, nCol = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            bool end = i == pts.Count - 1;
            var d0 = (pts[start + 1] - pts[start]).normalized; var d1 = end ? d0 : (pts[i + 1] - pts[i]).normalized;
            if (!end && Vector3.Angle(d0, d1) < 0.5f && Vector3.Distance(pts[start], pts[i + 1]) < 4f) continue;
            var a = pts[start]; var b = pts[i];
            var dir = (b - a).normalized; var r = Vector3.Cross(Vector3.up, dir).normalized; var up = Vector3.Cross(dir, r);
            float colDepth = sec == Section.Ledge ? Mathf.Min(a.y, b.y) + 0.3f : depth;
            var c = new GameObject("Col" + nCol++);
            c.transform.SetParent(cols, false);
            c.transform.SetPositionAndRotation((a + b) / 2 - up * colDepth / 2, Quaternion.LookRotation(dir, up));
            c.AddComponent<BoxCollider>().size = new Vector3(width, colDepth, Vector3.Distance(a, b) + 0.02f);
            start = i;
        }
        var cmo = go.AddComponent<CustomMapObject>();
        cmo.surfaceType = SurfaceType.Jib;
        cmo.intendedUpMethod = nCol <= 1 ? IntendedUpMethod.LocalBody : IntendedUpMethod.PerBodyYUpZForward;
        PrefabUtility.SaveAsPrefabAsset(go, $"{folder}/{name}.prefab");
        UnityEngine.Object.DestroyImmediate(go);
    }

    // ---------------------------------------------------------------- Shredsauce models

    [Serializable] class SPart { public float[] v; public float[] uv; public int[] f; public string tex; }
    [Serializable] class SCol { public float[] c; public float[] r; public float[] s; }
    [Serializable] class SPrefab { public string name; public List<SPart> parts; public List<SCol> cols; public bool meshCol; }
    [Serializable] class SSet { public List<SPrefab> prefabs; }

    static int MakeShredsauce(string json, string texDir)
    {
        var set = JsonUtility.FromJson<SSet>(File.ReadAllText(json));
        string folder = Root + "/Shredsauce";
        EnsureFolder(folder + "/Textures");
        int made = 0;
        var seen = new HashSet<string>();
        foreach (var p in set.prefabs)
        {
            string shortName = p.name.Substring(p.name.LastIndexOf('/') + 1);
            if (p.name.Contains("/letters/") || p.name.Contains("shinylightcube") || !seen.Add(shortName)) continue;
            bool jib = p.name.StartsWith("Objects/Rails/") || shortName == "bigcylinder" || shortName == "cbox";
            bool snow = p.name.Contains("/Pipe/") || p.name.Contains("/Landings/");
            var mesh = new Mesh { name = "Shredsauce " + shortName, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var subs = new List<List<int>>(); var mats = new List<Material>();
            foreach (var part in p.parts)
            {
                int b = v.Count;
                for (int i = 0; i < part.v.Length / 3; i++)
                {
                    v.Add(new Vector3(part.v[i * 3], part.v[i * 3 + 1], part.v[i * 3 + 2]));
                    uv.Add(i * 2 + 1 < part.uv.Length ? new Vector2(part.uv[i * 2], part.uv[i * 2 + 1]) : Vector2.zero);
                }
                subs.Add(part.f.Select(f => b + f).ToList());
                Texture2D tex = null;
                if (!string.IsNullOrEmpty(part.tex) && texDir != null)
                {
                    string dst = $"{folder}/Textures/{part.tex}";
                    if (!File.Exists(dst) && File.Exists(Path.Combine(texDir, part.tex))) { File.Copy(Path.Combine(texDir, part.tex), dst); AssetDatabase.ImportAsset(dst); }
                    tex = AssetDatabase.LoadAssetAtPath<Texture2D>(dst);
                }
                mats.Add(MakeMat("Shredsauce " + (string.IsNullOrEmpty(part.tex) ? "plain" : Path.GetFileNameWithoutExtension(part.tex)), Color.white, 0.2f, tex));
            }
            mesh.SetVertices(v); mesh.SetUVs(0, uv);
            mesh.subMeshCount = subs.Count;
            for (int i = 0; i < subs.Count; i++) mesh.SetTriangles(subs[i], i);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            string meshPath = $"{Root}/Meshes/Shredsauce {shortName}.asset";
            AssetDatabase.DeleteAsset(meshPath); AssetDatabase.CreateAsset(mesh, meshPath);
            var go = new GameObject(shortName);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = mats.ToArray();
            if (p.meshCol) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            else
            {
                int k = 0;
                foreach (var c in p.cols)
                {
                    var cg = new GameObject("Col" + k++); cg.transform.SetParent(go.transform, false);
                    cg.transform.localPosition = new Vector3(c.c[0], c.c[1], c.c[2]);
                    var q = new Quaternion(c.r[0], c.r[1], c.r[2], c.r[3]);
                    cg.transform.localRotation = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w > 0.5f ? q.normalized : Quaternion.identity;
                    cg.AddComponent<BoxCollider>().size = new Vector3(c.s[0], c.s[1], c.s[2]);
                }
            }
            var cmo = go.AddComponent<CustomMapObject>();
            cmo.surfaceType = jib ? SurfaceType.Jib : snow ? SurfaceType.Snow : SurfaceType.Generic;
            cmo.intendedUpMethod = p.cols.Count > 1 ? IntendedUpMethod.PerBodyYUpZForward : IntendedUpMethod.LocalBody;
            PrefabUtility.SaveAsPrefabAsset(go, $"{folder}/Shredsauce {shortName}.prefab");
            UnityEngine.Object.DestroyImmediate(go);
            made++;
        }
        return made;
    }
}
