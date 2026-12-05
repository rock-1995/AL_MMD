using ILLGAMES.Unity;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ALMMD;

internal sealed class StageLanterns : IDisposable
{
    internal static readonly string[] Directions = { "Front", "FrontRight", "Right", "BackRight", "Back", "BackLeft", "Left", "FrontLeft" };
    private static readonly Vector3[] Offsets = { new(0,0,1), new(1,0,1), new(1,0,0), new(1,0,-1),
        new(0,0,-1), new(-1,0,-1), new(-1,0,0), new(-1,0,1) };
    private GameObject root;
    private readonly GameObject[] lamps = new GameObject[8];
    private AssetBundle bundle;
    private Mesh frame, glow;
    private Material frameMaterial, glowMaterial;

    private void Load()
    {
        if (bundle) return;
        foreach (string texture in new[] { "t_al_m00_tetu00_00", "t_al_m00_tetu00nm_00", "t_al_m00_tetu00em_00" })
            if (!CommonLib.LoadAsset<Texture2D>("ma/te/c/000_08/00.unity3d", texture, false, "lib000_08"))
                throw new InvalidOperationException("Could not load native floor lantern texture: " + texture);
        using var stream = typeof(StageLanterns).Assembly.GetManifestResourceStream("ALMMD.StageLantern.unity3d");
        using var memory = new MemoryStream(); stream.CopyTo(memory);
        bundle = AssetBundle.LoadFromMemory(memory.ToArray());
        if (!bundle) throw new InvalidOperationException("Could not load native floor lantern assets");
        frame = bundle.LoadAsset<Mesh>("o_al_m00_lamp00_00");
        glow = bundle.LoadAsset<Mesh>("o_al_m00_lamp00a_00");
        frameMaterial = bundle.LoadAsset<Material>("m_al_m00_tetu00_00");
        glowMaterial = bundle.LoadAsset<Material>("m_al_m00_tetu00_03");
    }

    private GameObject Create(int index)
    {
        var lamp = new GameObject("AL MMD floor lantern " + Directions[index]); lamp.layer = 8;
        lamp.transform.SetParent(root.transform, false);
        void Part(GameObject obj, Mesh mesh, Material material, ShadowCastingMode shadows)
        {
            obj.layer = 8; obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            renderer.renderingLayerMask = 2; renderer.receiveShadows = true; renderer.shadowCastingMode = shadows;
        }
        Part(lamp, frame, frameMaterial, ShadowCastingMode.On);
        var inside = new GameObject("Native lantern glow"); inside.transform.SetParent(lamp.transform, false);
        inside.transform.localPosition = new(0, 3.71300745f, 0);
        Part(inside, glow, glowMaterial, ShadowCastingMode.Off);
        var lightObject = new GameObject("Lantern ground light"); lightObject.layer = 8;
        lightObject.transform.SetParent(lamp.transform, false); lightObject.transform.localPosition = new(0, 1.58f, 0);
        var light = lightObject.AddComponent<Light>(); light.type = LightType.Point;
        // Same warmth, range and intensity as the pool's large floor lantern.
        light.color = new(1, .9482689f, .8066038f); light.intensity = 10; light.range = 12;
        light.shadows = LightShadows.None; light.cullingMask = 400; light.bounceIntensity = 0;
        var data = light.GetComponent<UniversalAdditionalLightData>() ?? lightObject.AddComponent<UniversalAdditionalLightData>();
        data.renderingLayers = 14;
        return lamp;
    }

    public void Update(MapStageOptions options, Vector3 position, Quaternion rotation, float radius)
    {
        if (!options.Lanterns.Any(entry => entry.Value)) { Hide(); return; }
        Load();
        if (!root) { root = new GameObject("AL MMD floor lanterns"); root.layer = 8; }
        root.transform.SetPositionAndRotation(position, rotation); root.SetActive(true);
        var bounds = frame.bounds;
        float halfWidth = Mathf.Max(Mathf.Abs(bounds.min.x), Mathf.Abs(bounds.max.x));
        float halfDepth = Mathf.Max(Mathf.Abs(bounds.min.z), Mathf.Abs(bounds.max.z));
        float inset = options.Shape.Value == StageShape.Round ? Mathf.Sqrt(halfWidth * halfWidth + halfDepth * halfDepth) : Mathf.Max(halfWidth, halfDepth);
        for (int i = 0; i < lamps.Length; i++)
        {
            if (!options.Lanterns[i].Value) { if (lamps[i]) lamps[i].SetActive(false); continue; }
            if (!lamps[i]) lamps[i] = Create(i);
            var direction = options.Shape.Value == StageShape.Round ? Offsets[i].normalized : Offsets[i];
            lamps[i].transform.localPosition = direction * (radius - inset);
            lamps[i].SetActive(true);
        }
    }

    public void Hide() { if (root) root.SetActive(false); }
    public void Dispose()
    {
        if (root) { root.SetActive(false); UnityEngine.Object.Destroy(root); } root = null;
        Array.Clear(lamps, 0, lamps.Length);
        if (bundle) bundle.Unload(true); bundle = null;
        frame = glow = null; frameMaterial = glowMaterial = null;
    }
}
