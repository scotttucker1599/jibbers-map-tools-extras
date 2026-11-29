// Builds Jibbers-friendly colliders from a model's own shape. The Map Exporter only accepts CONVEX mesh colliders,
// and a convex hull of a handrail is a solid wedge, so instead:
//   Rail  - thin boxes that follow the top (grind) surface along the length, kinks and slopes included.
//   Solid - boxes slice by slice along the length, from the bottom to the top surface (ledges, tubes, logs, benches).
//   Ramp  - convex pieces on a 0.75 m grid, each a column under the surface (quarter pipes, banks, landings).
// Used by the Rail Library importer (Sketchfab models), the Object Placer and the Object Inserter.
// Tools > Jibbers > Fix Colliders replaces non-convex mesh colliders in open scenes and in the Rail Library.
using System.Collections.Generic;
using System.Linq;
using Jibbers.MapTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class JibbersAutoCollider
{
    public enum Kind { Rail, Solid, Ramp }
    public const string ColliderRootName = "AutoColliders";

    public static Kind KindFor(SurfaceType surface, string category)
    {
        if (category == "Skatepark" || surface == SurfaceType.Snow) return Kind.Ramp;
        if (category == "Rails" || category == "Boxes") return Kind.Rail;
        if (category == "Ledges" || category == "Tubes") return Kind.Solid;
        return surface == SurfaceType.Jib ? Kind.Rail : Kind.Solid;
    }

    // surface samples of every mesh under root, in root space
    static List<Vector3> Sample(GameObject root, float step = 0.12f, int cap = 80000)
    {
        var pts = new List<Vector3>();
        var inv = root.transform.worldToLocalMatrix;
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = mf.sharedMesh; if (mesh == null) continue;
            var m = inv * mf.transform.localToWorldMatrix;
            var v = mesh.vertices; var t = mesh.triangles;
            foreach (var p in v) pts.Add(m.MultiplyPoint3x4(p));
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                Vector3 a = m.MultiplyPoint3x4(v[t[i]]), b = m.MultiplyPoint3x4(v[t[i + 1]]), c = m.MultiplyPoint3x4(v[t[i + 2]]);
                float lab = (b - a).magnitude, lac = (c - a).magnitude;
                int nu = Mathf.Min(60, Mathf.CeilToInt(lab / step)), nv = Mathf.Min(60, Mathf.CeilToInt(lac / step));
                if (nu * nv <= 1) continue;
                for (int iu = 0; iu <= nu; iu++)
                    for (int iv = 0; iu * nv + iv * nu <= nu * nv && iv <= nv; iv++)
                        pts.Add(a + (b - a) * (iu / (float)nu) + (c - a) * (iv / (float)nv));
            }
        }
        if (pts.Count > cap) { var rng = new System.Random(1); pts = pts.OrderBy(_ => rng.Next()).Take(cap).ToList(); }
        return pts;
    }

    struct Box { public float s0, s1, a, w, yTop0, yTop1, thick; }

    // Adds colliders under root/AutoColliders. assetCtx (optional) stores generated hull meshes inside an imported model.
    public static int Build(GameObject root, Kind kind, System.Action<Mesh> keepMesh = null, float rampCell = 0.75f)
    {
        var pts = Sample(root);
        if (pts.Count == 0) return 0;
        var old = root.transform.Find(ColliderRootName);
        if (old != null) Object.DestroyImmediate(old.gameObject);
        var holder = new GameObject(ColliderRootName).transform;
        holder.SetParent(root.transform, false);

        Vector3 mn = pts.Aggregate(Vector3.Min), mx = pts.Aggregate(Vector3.Max);
        bool alongZ = mx.z - mn.z >= mx.x - mn.x;
        Vector3 L = alongZ ? Vector3.forward : Vector3.right, A = alongZ ? Vector3.right : Vector3.back;
        float S(Vector3 p) => alongZ ? p.z : p.x;
        float Ac(Vector3 p) => alongZ ? p.x : -p.z;
        float sMin = S(mn), sMax = S(mx); if (!alongZ) { }
        sMin = pts.Min(S); sMax = pts.Max(S);
        int made = 0;

        if (kind == Kind.Ramp)
        {
            float cell = Mathf.Max(0.25f, rampCell);
            float aMin = pts.Min(Ac), aMax = pts.Max(Ac), yMin = mn.y;
            var cells = new Dictionary<(int, int), List<Vector3>>();
            foreach (var p in pts)
            {
                var k = ((int)((S(p) - sMin) / cell), (int)((Ac(p) - aMin) / cell));
                if (!cells.TryGetValue(k, out var l)) cells[k] = l = new List<Vector3>();
                l.Add(p);
            }
            foreach (var kv in cells)
            {
                var cp = kv.Value;
                if (cp.Count > 120) { var rng = new System.Random(kv.Key.Item1 * 977 + kv.Key.Item2); cp = cp.OrderBy(_ => rng.Next()).Take(120).ToList(); }
                var verts = new List<Vector3>(cp);
                foreach (var p in cp) verts.Add(new Vector3(p.x, yMin, p.z));       // a solid column down to the base
                var mesh = new Mesh { name = $"hull_{kv.Key.Item1}_{kv.Key.Item2}" };
                mesh.SetVertices(verts);
                var tris = new List<int>();
                for (int i = 1; i + 1 < verts.Count; i++) { tris.Add(0); tris.Add(i); tris.Add(i + 1); }
                mesh.SetTriangles(tris, 0); mesh.RecalculateBounds();
                keepMesh?.Invoke(mesh);
                var g = new GameObject("Hull" + made); g.transform.SetParent(holder, false);
                var mc = g.AddComponent<MeshCollider>(); mc.sharedMesh = mesh; mc.convex = true;
                made++;
            }
            return made;
        }

        // Rail / Solid: slices along the length
        const float slice = 0.5f, bin = 0.1f;
        float band = kind == Kind.Rail ? 0.1f : 0.12f;
        var boxes = new List<Box>();
        for (float s0 = sMin; s0 < sMax - 1e-4f; s0 += slice)
        {
            float s1 = Mathf.Min(s0 + slice, sMax + 1e-3f);
            var sp = pts.Where(p => S(p) >= s0 && S(p) <= s1).ToList();
            if (sp.Count == 0) continue;
            // the top envelope: highest point per 10 cm bin, keep points within 'band' of it
            var topBy = new Dictionary<int, float>();
            foreach (var p in sp) { int b = (int)((S(p) - s0) / bin); topBy[b] = topBy.TryGetValue(b, out var t) ? Mathf.Max(t, p.y) : p.y; }
            var top = sp.Where(p => p.y >= topBy[(int)((S(p) - s0) / bin)] - band).ToList();
            // keep the widest connected strip near the top (a rail, not the far side of a wide object)
            float n = top.Count, ms = top.Average(S), my = top.Average(p => p.y);
            float sxx = top.Sum(p => (S(p) - ms) * (S(p) - ms)), sxy = top.Sum(p => (S(p) - ms) * (p.y - my));
            float k = sxx > 1e-4f ? sxy / sxx : 0f;
            float res = top.Max(p => p.y - (my + k * (S(p) - ms)));
            float yTop0 = my + k * (s0 - ms) + res, yTop1 = my + k * (s1 - ms) + res;
            float a0 = top.Min(Ac), a1 = top.Max(Ac);
            if (kind == Kind.Solid) { a0 = sp.Min(Ac); a1 = sp.Max(Ac); }
            float thick = kind == Kind.Rail ? Mathf.Max(0.06f, Mathf.Min(band + res, 0.2f)) : Mathf.Max(0.06f, (yTop0 + yTop1) / 2 - sp.Min(p => p.y));
            boxes.Add(new Box { s0 = s0, s1 = s1, a = (a0 + a1) / 2, w = Mathf.Max(0.05f, a1 - a0), yTop0 = yTop0, yTop1 = yTop1, thick = thick });
        }
        // merge neighbours that line up
        var merged = new List<Box>();
        foreach (var b in boxes)
        {
            if (merged.Count > 0)
            {
                var p = merged[merged.Count - 1];
                float kp = (p.yTop1 - p.yTop0) / (p.s1 - p.s0), kb = (b.yTop1 - b.yTop0) / (b.s1 - b.s0);
                bool line = Mathf.Abs(Mathf.Atan(kp) - Mathf.Atan(kb)) * Mathf.Rad2Deg < 3f && Mathf.Abs(p.yTop1 - b.yTop0) < 0.04f && Mathf.Abs(b.s0 - p.s1) < 0.05f;
                if (line && Mathf.Abs(p.a - b.a) < 0.05f && Mathf.Abs(p.w - b.w) < 0.06f && Mathf.Abs(p.thick - b.thick) < 0.1f)
                { p.s1 = b.s1; p.yTop1 = b.yTop1; p.thick = Mathf.Max(p.thick, b.thick); merged[merged.Count - 1] = p; continue; }
            }
            merged.Add(b);
        }
        foreach (var b in merged)
        {
            var top0 = L * b.s0 + A * b.a + Vector3.up * b.yTop0;
            var top1 = L * b.s1 + A * b.a + Vector3.up * b.yTop1;
            var dir = (top1 - top0).normalized;
            var up = (Vector3.up - dir * Vector3.Dot(Vector3.up, dir)).normalized;
            var g = new GameObject("Col" + made); g.transform.SetParent(holder, false);
            g.transform.localPosition = (top0 + top1) / 2 - up * b.thick / 2;
            g.transform.localRotation = Quaternion.LookRotation(dir, up);
            g.AddComponent<BoxCollider>().size = new Vector3(b.w, b.thick, (top1 - top0).magnitude + 0.01f);
            made++;
        }
        return made;
    }

    public static void SetupJib(GameObject root, SurfaceType surface, int colliders)
    {
        var cmo = root.GetComponent<CustomMapObject>() ?? root.AddComponent<CustomMapObject>();
        cmo.surfaceType = surface;
        cmo.intendedUpMethod = colliders > 1 ? IntendedUpMethod.PerBodyYUpZForward : IntendedUpMethod.LocalBody;
    }

    // ---------------------------------------------------------------- fixing what's already there

    [MenuItem("Tools/Jibbers/Fix Colliders (scenes + Rail Library)")]
    public static void FixAll()
    {
        int scene = 0, prefabs = 0;
        // open scenes: objects whose mesh colliders aren't convex get auto colliders instead
        foreach (var cmo in Object.FindObjectsByType<CustomMapObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var bad = cmo.GetComponentsInChildren<MeshCollider>(true).Where(c => !c.convex).ToList();
            if (bad.Count == 0) continue;
            foreach (var c in bad) Undo.DestroyObjectImmediate(c);
            if (cmo.GetComponentsInChildren<Collider>(true).Length == 0)
            {
                var kind = KindFor(cmo.surfaceType, null);
                Undo.RegisterFullObjectHierarchyUndo(cmo.gameObject, "Fix colliders");
                int n = Build(cmo.gameObject, kind == Kind.Ramp ? Kind.Solid : kind);   // scene objects: boxes only (hull meshes need an asset)
                Undo.RecordObject(cmo, "Fix colliders");
                cmo.intendedUpMethod = n > 1 ? IntendedUpMethod.PerBodyYUpZForward : IntendedUpMethod.LocalBody;
            }
            EditorSceneManager.MarkSceneDirty(cmo.gameObject.scene);
            scene++;
        }
        // library prefabs with non-convex mesh colliders (Shredsauce halfpipe, landing, C-box)
        foreach (var path in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/JibbersRailLibrary" }).Select(AssetDatabase.GUIDToAssetPath))
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!asset.GetComponentsInChildren<MeshCollider>(true).Any(c => !c.convex)) continue;
            var go = PrefabUtility.LoadPrefabContents(path);
            foreach (var c in go.GetComponentsInChildren<MeshCollider>(true).Where(c => !c.convex).ToList()) Object.DestroyImmediate(c);
            var cmo = go.GetComponent<CustomMapObject>();
            var surface = cmo != null ? cmo.surfaceType : SurfaceType.Generic;
            foreach (var m in AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().Where(m => m.name.StartsWith("hull_")).ToList()) Object.DestroyImmediate(m, true);
            var hulls = new List<Mesh>();
            int n = Build(go, KindFor(surface, null), hulls.Add);
            if (cmo != null) cmo.intendedUpMethod = n > 1 ? IntendedUpMethod.PerBodyYUpZForward : IntendedUpMethod.LocalBody;
            PrefabUtility.SaveAsPrefabAsset(go, path);
            PrefabUtility.UnloadPrefabContents(go);
            if (hulls.Count > 0)
            {
                foreach (var h in hulls) AssetDatabase.AddObjectToAsset(h, path);
                // re-point the saved prefab's hull colliders at the stored meshes
                go = PrefabUtility.LoadPrefabContents(path);
                var cols = go.GetComponentsInChildren<MeshCollider>(true).Where(c => c.convex).ToList();
                for (int i = 0; i < cols.Count && i < hulls.Count; i++) cols[i].sharedMesh = hulls[i];
                PrefabUtility.SaveAsPrefabAsset(go, path);
                PrefabUtility.UnloadPrefabContents(go);
            }
            prefabs++;
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[Fix Colliders] fixed {scene} scene object(s) and {prefabs} library prefab(s). Scenes are not saved for you.");
    }
}

// Sketchfab models in the Rail Library: Read/Write, colliders and Jibbers surface settings at import,
// from the tab folder they're in (Rails/Boxes = grind boxes, Ledges/Tubes = solid slices, Skatepark = ramp hulls).
public class RailLibraryModelImport : AssetPostprocessor
{
    public override uint GetVersion() => 2;

    static string Category(string path)
    {
        const string root = "Assets/JibbersRailLibrary/";
        return path.StartsWith(root) && path.Contains("/Sketchfab/") ? path.Substring(root.Length).Split('/')[0] : null;
    }

    void OnPreprocessModel()
    {
        if (Category(assetPath) == null) return;
        var mi = (ModelImporter)assetImporter;
        mi.isReadable = true;
        mi.addCollider = false;
    }

    void OnPostprocessModel(GameObject root)
    {
        var cat = Category(assetPath);
        if (cat == null) return;
        var surface = cat == "Skatepark" ? SurfaceType.Snow : SurfaceType.Jib;
        var kind = JibbersAutoCollider.KindFor(surface, cat);
        int n = JibbersAutoCollider.Build(root, kind, m => context.AddObjectToAsset(m.name + "_" + System.Guid.NewGuid().ToString("N").Substring(0, 6), m));
        JibbersAutoCollider.SetupJib(root, surface, n);
    }
}
