using BepInEx.Configuration;
using ILLGAMES.Unity;
using UnityEngine;
using UnityEngine.Rendering;
using NV = System.Numerics.Vector3;
using V2 = System.Numerics.Vector2;

namespace ALMMD;

internal sealed class MapStageOptions
{
    public readonly ConfigEntry<StageMaterial> Material;
    public readonly ConfigEntry<StageShape> Shape;
    public readonly ConfigEntry<HandPropKind> HandProp;
    public readonly ConfigEntry<PropHand> HoldingHand;
    public readonly ConfigEntry<bool> LockBottleGrip;
    public readonly ConfigEntry<bool> HideObstacles;
    public readonly ConfigEntry<bool>[] Lanterns;
    public MapStageOptions(ConfigFile config, int mapId)
    {
        string section = $"Stage.Map{mapId:D2}";
        Material = config.Bind(section, "Material", StageMaterial.None, "Stage surface in this map.");
        Shape = config.Bind(section, "Shape", StageShape.Square, "Flat stage footprint in this map.");
        HandProp = config.Bind(section, "HandProp", HandPropKind.None, "Item held by each dancer on this map.");
        HoldingHand = config.Bind(section, "HoldingHand", PropHand.Right, "Hand used to hold the selected item.");
        LockBottleGrip = config.Bind(section, "LockBottleGrip", false, "Use the native drinking pose for the fingers holding the bottle.");
        Lanterns = StageLanterns.Directions.Select(direction => config.Bind(section, "Lantern" + direction, false,
            "Place a floor lantern at this edge, relative to dancer facing. Also works with no stage.")).ToArray();
        if (MapObstacles.Supports(mapId)) HideObstacles = config.Bind(section, "HideObstacles", false, "Hide this map's dance obstacles and their shadows during selection and dancing.");
    }
}

internal sealed class DanceStage : IDisposable
{
    internal const float DeckDepth = 2f;
    private readonly Transform map;
    private readonly MapObstacles obstacles;
    private readonly StageLanterns lanterns = new();
    public readonly MapStageOptions Options;
    private GameObject root;
    private Mesh mesh;
    private StageTopCollision topCollision;
    private Material[] wood, stone;
    private readonly List<AssetBundle> bundles = new();
    private StageGround ground;
    private Vector3 surface;
    private Quaternion rotation;
    private bool placed, preparing;
    private float radius = 15f;
    public Vector3 TopPosition => surface + (Options.Material.Value == StageMaterial.None ? Vector3.zero : Vector3.up * DeckDepth);
    public DanceStage(int mapId, Transform mapRoot)
    {
        map = mapRoot; Options = DanceSettings.StageForMap(mapId);
        obstacles = new MapObstacles(mapId, mapRoot);
        obstacles.SetHidden(Options.HideObstacles?.Value == true);
    }

    public void Place(Vector3 point, Quaternion facing)
    { surface = point; rotation = facing; placed = true; Rebuild(); }
    public void ClearPlacement() { placed = preparing = false; if (root) root.SetActive(false); lanterns.Dispose(); }
    public void BeginPreprocessing() { preparing = true; UpdateLanterns(); }
    private void UpdateLanterns()
    {
        if (preparing && placed) lanterns.Update(Options, TopPosition, rotation, radius);
        else lanterns.Hide();
    }
    public void Enforce() => obstacles.Enforce();
    public void OptionsChanged()
    {
        obstacles.SetHidden(Options.HideObstacles?.Value == true);
        ground?.Dispose(); ground = null;
        Rebuild();
    }
    public void FitToDance(float halfSize)
    {
        radius = halfSize; Rebuild();
        Plugin.Logger.LogInfo($"Dance stage: {Options.Material.Value}/{Options.Shape.Value}, radius or half-side={radius / DanceFormation.WorldUnitsPerMetre:F3}m (furthest foot + 0.5m).");
    }

    private Material[] Materials(StageMaterial kind)
    {
        if (kind == StageMaterial.Wood && wood != null) return wood;
        if (kind == StageMaterial.Stone && stone != null) return stone;
        string index = kind == StageMaterial.Wood ? "02" : "05";
        string[] names = kind == StageMaterial.Wood ? new[] { "yuka00", "heri00", "hasira00" } : new[] { "yuka01", "step00" };
        foreach (string name in names)
            foreach (string suffix in new[] { "", "nm" })
                if (!CommonLib.LoadAsset<Texture2D>($"ma/te/c/000_08/{index}.unity3d", $"t_al_m{index}_{name}{suffix}_00", false, "lib000_08"))
                    throw new InvalidOperationException("Could not load native stage texture: " + name + suffix);
        using var stream = typeof(DanceStage).Assembly.GetManifestResourceStream($"ALMMD.Stage{kind}.unity3d");
        using var memory = new MemoryStream(); stream.CopyTo(memory);
        var bundle = AssetBundle.LoadFromMemory(memory.ToArray());
        if (!bundle) throw new InvalidOperationException("Could not load native stage materials: " + kind);
        bundles.Add(bundle);
        // Character loading unloads unused assets. Keep the unselected surface
        // alive while it is cached only in managed code; Dispose releases it.
        Material Copy(string name) => new(bundle.LoadAsset<Material>($"m_al_m{index}_{name}_00"))
            { hideFlags = HideFlags.DontUnloadUnusedAsset };
        var top = Copy(names[0]); var edge = Copy(names[1]);
        var post = Copy(kind == StageMaterial.Wood ? names[2] : names[0]);
        var result = new[] { top, edge, post };
        if (kind == StageMaterial.Wood) wood = result; else stone = result;
        return result;
    }

    private void Rebuild()
    {
        var kind = Options.Material.Value;
        if (!placed) { if (root) root.SetActive(false); lanterns.Hide(); return; }
        UpdateLanterns();
        if (kind == StageMaterial.None) { if (root) root.SetActive(false); return; }
        var materials = Materials(kind);
        if (!root)
        {
            // Layer 8 is the native map rendering layer. The separate Obi top
            // contact uses Ignore Raycast so placement still targets the map.
            root = new GameObject("AL MMD dance stage"); root.layer = 8;
            root.AddComponent<MeshFilter>(); var renderer = root.AddComponent<MeshRenderer>();
            // Native map surfaces use URP rendering layer 2. Layer 1 is the
            // character lighting path and loses the map's character shadows.
            renderer.renderingLayerMask = 2; renderer.receiveShadows = true;
        }
        root.SetActive(true); root.transform.SetPositionAndRotation(TopPosition, rotation);
        ground ??= new StageGround(map);
        var vertices = new List<Vector3>(); var uv = new List<Vector2>();
        var faces = new[] { new List<int>(), new List<int>(), new List<int>() };
        void Triangle(int sub, Vector3 a, Vector3 b, Vector3 c, Vector2 ua, Vector2 ub, Vector2 uc)
        {
            int first = vertices.Count; vertices.Add(a); vertices.Add(b); vertices.Add(c); uv.Add(ua); uv.Add(ub); uv.Add(uc);
            faces[sub].Add(first); faces[sub].Add(first + 1); faces[sub].Add(first + 2);
        }
        var top = StageGeometry.Top(kind, Options.Shape.Value);
        for (int i = 0; i < top.Length; i += 3)
        {
            Vector3 P(int j) => new(top[j].Position.X * radius, 0, top[j].Position.Z * radius);
            Vector2 U(int j) => new(top[j].UV.X, top[j].UV.Y);
            Triangle(0, P(i), P(i + 1), P(i + 2), U(i), U(i + 1), U(i + 2));
        }
        int missed = 0;
        float Bottom(V2 p)
        {
            var world = TopPosition + rotation * new Vector3(p.X, 0, p.Y);
            if (!ground.TryBottom(world, out float bottom)) missed++;
            return Mathf.Min(-DeckDepth, bottom - TopPosition.y);
        }
        var perimeter = StageGeometry.Boundary(Options.Shape.Value, radius);
        var supports = StageGeometry.Supports(Options.Shape.Value, radius);
        float stoneBottom = -DeckDepth;
        if (kind == StageMaterial.Stone)
        {
            foreach (var p in supports) stoneBottom = Mathf.Min(stoneBottom, Bottom(p));
            for (int i = 0; i < perimeter.Length; i++)
            {
                var a = perimeter[i]; var b = perimeter[(i + 1) % perimeter.Length];
                int steps = Math.Max(1, (int)Math.Ceiling(V2.Distance(a, b) / 10f));
                for (int j = 0; j <= steps; j++) stoneBottom = Mathf.Min(stoneBottom, Bottom(V2.Lerp(a, b, j / (float)steps)));
            }
        }
        for (int i = 0; i < perimeter.Length; i++)
        {
            var a = perimeter[i]; var b = perimeter[(i + 1) % perimeter.Length];
            float bottom = kind == StageMaterial.Stone ? stoneBottom : -DeckDepth;
            var ta = new Vector3(a.X, 0, a.Y); var tb = new Vector3(b.X, 0, b.Y);
            var ba = new Vector3(a.X, bottom, a.Y); var bb = new Vector3(b.X, bottom, b.Y);
            float length = V2.Distance(a, b) / 10f, depth = -bottom / 10f;
            Triangle(1, ta, tb, bb, new(0, 0), new(length, 0), new(length, depth));
            Triangle(1, ta, bb, ba, new(0, 0), new(length, depth), new(0, depth));
            Triangle(1, ba, bb, new Vector3(0, bottom, 0), Vector2.zero, Vector2.one, Vector2.zero);
        }
        if (kind == StageMaterial.Wood)
        {
            var post = StageGeometry.Post;
            foreach (var p in supports)
            {
                float bottom = Bottom(p);
                // Bury the whole native post cross-section on a slope.
                foreach (var corner in new[] { new V2(-.564f,-.564f), new V2(.564f,-.564f), new V2(.564f,.564f), new V2(-.564f,.564f) })
                    bottom = Mathf.Min(bottom, Bottom(p + corner));
                float length = -DeckDepth - bottom;
                for (int i = 0; i < post.Count; i += 3)
                {
                    Vector3 P(int j) => new(p.X + post[j].Position.X, -DeckDepth + post[j].Position.Y * length, p.Y + post[j].Position.Z);
                    Vector2 U(int j) => new(post[j].UV.X, post[j].UV.Y);
                    Triangle(2, P(i), P(i + 1), P(i + 2), U(i), U(i + 1), U(i + 2));
                }
            }
        }
        var next = new Mesh { name = "AL MMD flat stage and grounded supports", indexFormat = IndexFormat.UInt32 };
        next.vertices = vertices.ToArray(); next.uv = uv.ToArray(); next.subMeshCount = 3;
        for (int i = 0; i < faces.Length; i++) next.SetTriangles(faces[i].ToArray(), i);
        next.RecalculateNormals(); next.RecalculateTangents(); next.RecalculateBounds();
        root.GetComponent<MeshFilter>().sharedMesh = next;
        root.GetComponent<MeshRenderer>().sharedMaterials = materials;
        if (mesh) UnityEngine.Object.Destroy(mesh); mesh = next;
        topCollision ??= new StageTopCollision(root.transform);
        topCollision.Update(Options.Shape.Value, radius);
        if (missed > 0) Plugin.Logger.LogWarning($"Stage supports: {missed} rays outside modelled solid ground; extended below the map's lowest geometry.");
    }

    public void Dispose()
    {
        lanterns.Dispose();
        obstacles.Dispose(); ground?.Dispose(); ground = null;
        topCollision?.Dispose(); topCollision = null;
        if (root) { root.SetActive(false); UnityEngine.Object.Destroy(root); } root = null;
        if (mesh) UnityEngine.Object.Destroy(mesh); mesh = null;
        foreach (var materials in new[] { wood, stone }) if (materials != null) foreach (var m in materials) if (m) UnityEngine.Object.Destroy(m);
        wood = stone = null;
        foreach (var bundle in bundles) if (bundle) bundle.Unload(true);
        bundles.Clear();
    }
}
