using NatureManufacture.RAM;
using UnityEngine;

namespace ALMMD;

// Same physics/mesh query used by location picking, but water is deliberately
// excluded: pillars and stone walls must reach the solid bottom beneath it.
internal sealed class StageGround : IDisposable
{
    private readonly Transform map;
    private sealed class Surface { public Renderer Source; public MeshFilter Filter; public MeshCollider Query; }
    private readonly List<Surface> queries = new();
    private readonly List<Bounds> bounds = new();
    private readonly Dictionary<int, Mesh> readable = new();
    public StageGround(Transform root)
    {
        map = root;
        foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            var renderer = filter.GetComponent<Renderer>();
            if (!renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy || !filter.sharedMesh || !IsGround(filter.transform) || IsWater(filter.transform) ||
                renderer.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) continue;
            bounds.Add(renderer.bounds);
            queries.Add(new Surface { Source = renderer, Filter = filter });
        }
    }

    internal static bool IsWater(Transform transform)
    {
        if (transform.GetComponentInParent<LakePolygon>() || transform.GetComponentInParent<RamSpline>()) return true;
        var renderer = transform.GetComponent<Renderer>();
        if (renderer)
            foreach (var material in renderer.sharedMaterials)
                if (material && material.shader)
                {
                    string shader = material.shader.name;
                    if (shader.Contains("Water", StringComparison.OrdinalIgnoreCase) || shader.Contains("Ocean", StringComparison.OrdinalIgnoreCase) ||
                        shader.Contains("River", StringComparison.OrdinalIgnoreCase)) return true;
                }
        return false;
    }

    private bool IsGround(Transform transform)
    {
        for (var t = transform; t && t != map; t = t.parent)
            if (t.name.StartsWith("GameObject_gp", StringComparison.Ordinal) || t.name == "tree" || t.name.Contains("shadow", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    public bool TryBottom(Vector3 top, out float bottom)
    {
        var ray = new Ray(top - Vector3.up * .01f, Vector3.down);
        float distance = float.PositiveInfinity;
        foreach (var hit in Physics.RaycastAll(ray, float.PositiveInfinity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            if (hit.collider && hit.collider.transform.IsChildOf(map) && IsGround(hit.collider.transform) && !IsWater(hit.collider.transform)) distance = Mathf.Min(distance, hit.distance);
        foreach (var entry in queries)
        {
            if (!entry.Source || !entry.Source.enabled || !entry.Source.gameObject.activeInHierarchy) continue;
            var b = entry.Source.bounds;
            if (top.x < b.min.x || top.x > b.max.x || top.z < b.min.z || top.z > b.max.z || b.min.y > top.y) continue;
            if (!entry.Query)
            {
                var obj = new GameObject("AL MMD solid surface query"); obj.layer = 2;
                obj.transform.SetParent(entry.Filter.transform, false);
                var source = entry.Filter.sharedMesh;
                if (!source.isReadable)
                {
                    int id = source.GetInstanceID();
                    if (!readable.TryGetValue(id, out var copy)) readable.Add(id, copy = StageReadableMesh.Copy(source));
                    source = copy;
                }
                entry.Query = obj.AddComponent<MeshCollider>(); entry.Query.enabled = false; entry.Query.sharedMesh = source;
            }
            entry.Query.enabled = true;
            try
            {
                Physics.SyncTransforms();
                if (entry.Query.Raycast(ray, out var hit, distance)) distance = hit.distance;
            }
            finally { entry.Query.enabled = false; }
        }
        bool found = !float.IsPositiveInfinity(distance);
        // Outside the modelled seabed, use the map's lowest geometry and report
        // the missing surface instead of silently treating water as solid ground.
        bottom = (found ? ray.origin.y - distance : bounds.Select(b => b.min.y).DefaultIfEmpty(top.y).Min()) - 1f;
        return found;
    }

    public void Dispose()
    {
        foreach (var entry in queries) if (entry.Query) UnityEngine.Object.Destroy(entry.Query.gameObject);
        queries.Clear(); bounds.Clear();
        foreach (var mesh in readable.Values) if (mesh) UnityEngine.Object.Destroy(mesh);
        readable.Clear();
    }
}
