using Obi;
using UnityEngine;

namespace ALMMD;

// Obi consumes the shape independently of Unity's physics layers. Keep this
// liquid-only surface out of placement raycasts and character collision.
internal sealed class StageTopCollision : IDisposable
{
    private readonly GameObject root;
    private readonly Mesh mesh;
    private readonly MeshCollider collider;
    private readonly ObiCollider obi;
    private readonly ObiCollisionMaterial material;
    private StageShape? shape;

    internal StageTopCollision(Transform parent)
    {
        root = new GameObject("AL MMD stage top contact");
        root.SetActive(false); root.layer = 2; // Ignore Raycast.
        root.transform.SetParent(parent, false);
        mesh = new Mesh { name = "AL MMD liquid contact surface" };
        collider = root.AddComponent<MeshCollider>();
        collider.excludeLayers = ~0;
        obi = root.AddComponent<ObiCollider>();
        obi.sourceCollider = collider;
        obi.Filter = ObiUtils.MakeFilter(ObiUtils.CollideWithEverything, 0);
        // Same coefficients as the native HScene Ground / MediumFriction.
        material = ScriptableObject.CreateInstance<ObiCollisionMaterial>();
        material.name = "AL MMD ground friction";
        material.dynamicFriction = .1f; material.staticFriction = 0;
        material.stickiness = material.stickDistance = material.rollingFriction = 0;
        material.frictionCombine = material.stickinessCombine = (Oni.MaterialCombineMode)0;
        material.rollingContacts = false; material.UpdateMaterial();
        obi.CollisionMaterial = material;
    }

    internal void Update(StageShape next, float radius)
    {
        if (shape != next)
        {
            var vertices = next == StageShape.Square
                ? new[] { new Vector3(-1, 0, -1), new Vector3(1, 0, -1), new Vector3(1, 0, 1), new Vector3(-1, 0, 1) }
                : Enumerable.Range(0, 6).Select(i => {
                    float angle = i * Mathf.PI / 3;
                    return new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                }).ToArray();
            var triangles = new int[(vertices.Length - 2) * 3];
            for (int i = 1; i < vertices.Length - 1; i++)
            {
                int first = (i - 1) * 3;
                triangles[first] = 0; triangles[first + 1] = i + 1; triangles[first + 2] = i;
            }
            collider.sharedMesh = null;
            mesh.Clear(); mesh.vertices = vertices; mesh.triangles = triangles;
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            collider.sharedMesh = mesh;
            obi.Tracker?.TryCast<ObiMeshShapeTracker>()?.UpdateMeshData();
            shape = next;
        }
        // Reuse the unit mesh when the fitted dance area changes size.
        root.transform.localScale = new(radius, 1, radius);
        root.SetActive(true);
    }

    public void Dispose()
    {
        root.SetActive(false); UnityEngine.Object.Destroy(root);
        UnityEngine.Object.Destroy(mesh); UnityEngine.Object.Destroy(material);
    }
}
