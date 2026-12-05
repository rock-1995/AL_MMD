using UnityEngine;

namespace ALMMD;

// The plaza floor has an open ring underneath the fountain. Close that ring
// while the fountain is hidden, continuing the surrounding plaza's tile pattern.
internal sealed class FountainFloor : IDisposable
{
    private GameObject root;
    private Mesh mesh;
    public FountainFloor(Transform map)
    {
        var source = map.Find("o_al_m05_fountain00_00/o_al_m05_yuka00_00");
        var original = source.GetComponent<MeshFilter>().sharedMesh;
        var readable = original.isReadable ? original : StageReadableMesh.Copy(original);
        try
        {
            var positions = readable.vertices; var sourceUv = readable.uv; var sourceTriangles = readable.GetTriangles(0);
            int ai = sourceTriangles[0], bi = sourceTriangles[1], ci = sourceTriangles[2];
            var a = positions[ai]; var ab = positions[bi] - a; var ac = positions[ci] - a;
            var ua = sourceUv[ai]; var ub = sourceUv[bi] - ua; var uc = sourceUv[ci] - ua;
            float positionDeterminant = ab.x * ac.z - ab.z * ac.x;
            float uvDeterminant = ub.x * uc.y - ub.y * uc.x;
            Vector2 ToUv(Vector3 p)
            {
                p -= a;
                return ua + ub * ((p.x * ac.z - p.z * ac.x) / positionDeterminant)
                    + uc * ((ab.x * p.z - ab.z * p.x) / positionDeterminant);
            }
            Vector3 ToPosition(Vector2 p)
            {
                p -= ua;
                return a + ab * ((p.x * uc.y - p.y * uc.x) / uvDeterminant)
                    + ac * ((ub.x * p.y - ub.y * p.x) / uvDeterminant) + Vector3.up * .01f;
            }
            // The native inner edge is at radius 21.7; the next ring starts at 53.
            var edge = Enumerable.Range(0, positions.Length)
                .Where(i => new Vector2(positions[i].x, positions[i].z).sqrMagnitude < 22f * 22f)
                .OrderBy(i => Mathf.Atan2(positions[i].z, positions[i].x)).ToArray();
            // Cover the native contact-shadow ring too. UV translations by one
            // tile period keep the original grout alignment and texel density.
            var circle = edge.Select(i => ToUv(new(positions[i].x * (24.5f / 21.7f), positions[i].y, positions[i].z * (24.5f / 21.7f)))).ToList();
            var vertices = new List<Vector3>(); var uv = new List<Vector2>(); var triangles = new List<int>();
            int minX = Mathf.FloorToInt(circle.Min(p => p.x) * 10), maxX = Mathf.CeilToInt(circle.Max(p => p.x) * 10);
            int minY = Mathf.FloorToInt(circle.Min(p => p.y) * 10), maxY = Mathf.CeilToInt(circle.Max(p => p.y) * 10);
            for (int x = minX; x < maxX; x++) for (int y = minY; y < maxY; y++)
            {
                var polygon = Clip(circle, 0, x * .1f, 1);
                polygon = Clip(polygon, 0, (x + 1) * .1f, -1);
                polygon = Clip(polygon, 1, y * .1f, 1);
                polygon = Clip(polygon, 1, (y + 1) * .1f, -1);
                if (polygon.Count < 3) continue;
                var offset = TileOffset(polygon); int first = vertices.Count;
                foreach (var p in polygon) { vertices.Add(ToPosition(p)); uv.Add(p + offset); }
                for (int i = 1; i + 1 < polygon.Count; i++)
                { triangles.Add(first); triangles.Add(first + i + 1); triangles.Add(first + i); }
            }
            mesh = new Mesh { name = "AL MMD plaza floor beneath hidden fountain" };
            mesh.vertices = vertices.ToArray(); mesh.uv = uv.ToArray(); mesh.triangles = triangles.ToArray();
            mesh.RecalculateNormals(); mesh.RecalculateTangents(); mesh.RecalculateBounds();
            root = new GameObject("AL MMD cleared fountain floor"); root.layer = source.gameObject.layer;
            root.transform.SetParent(source, false);
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            var nativeRenderer = source.GetComponent<Renderer>(); var renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = nativeRenderer.sharedMaterial;
            renderer.renderingLayerMask = nativeRenderer.renderingLayerMask; renderer.receiveShadows = true;
            root.AddComponent<MeshCollider>().sharedMesh = mesh;
        }
        finally { if (readable != original) UnityEngine.Object.Destroy(readable); }
    }
    private static List<Vector2> Clip(List<Vector2> source, int axis, float limit, float sign)
    {
        var result = new List<Vector2>();
        for (int i = 0; i < source.Count; i++)
        {
            var a = source[i]; var b = source[(i + 1) % source.Count];
            float da = ((axis == 0 ? a.x : a.y) - limit) * sign, db = ((axis == 0 ? b.x : b.y) - limit) * sign;
            if (da >= 0) result.Add(a);
            if (da * db < 0) result.Add(Vector2.LerpUnclamped(a, b, da / (da - db)));
        }
        return result;
    }
    private static Vector2 TileOffset(List<Vector2> polygon)
    {
        var low = new Vector2(polygon.Min(p => p.x), polygon.Min(p => p.y));
        var high = new Vector2(polygon.Max(p => p.x), polygon.Max(p => p.y));
        float score = float.PositiveInfinity; var result = Vector2.zero;
        for (int x = -4; x <= 4; x++) for (int y = -4; y <= 4; y++)
        {
            float candidateScore = x * x + y * y;
            if (candidateScore >= score) continue;
            var offset = new Vector2(x, y) * .2f;
            var min = low + offset - Vector2.one * .5f; var max = high + offset - Vector2.one * .5f;
            var near = new Vector2(Mathf.Clamp(0, min.x, max.x), Mathf.Clamp(0, min.y, max.y));
            var far = new Vector2(Mathf.Max(Mathf.Abs(min.x), Mathf.Abs(max.x)), Mathf.Max(Mathf.Abs(min.y), Mathf.Abs(max.y)));
            // Intact paving in this native atlas lies between the two rims.
            if (near.sqrMagnitude < .205f * .205f || far.sqrMagnitude > .425f * .425f) continue;
            score = candidateScore; result = offset;
        }
        if (float.IsPositiveInfinity(score)) throw new InvalidOperationException("No intact plaza tile for fountain floor patch.");
        return result;
    }
    public void Dispose()
    {
        if (root) { root.SetActive(false); UnityEngine.Object.Destroy(root); } root = null;
        if (mesh) UnityEngine.Object.Destroy(mesh); mesh = null;
    }
}
