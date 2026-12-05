using UnityEngine;

namespace ALMMD;

internal sealed class MapObstacles : IDisposable
{
    private readonly RestoreScope restore = new();
    private readonly Transform map;
    private readonly int mapId;
    private bool hidden;
    private FountainFloor fountainFloor;
    private readonly List<GameObject> hiddenObjects = new();
    private readonly List<Renderer> unbakedWater = new();
    public static bool Supports(int id) => id is 0 or 2 or 3 or 4 or 5 or 10;
    public MapObstacles(int id, Transform root) { mapId = id; map = root; }
    private static string BaseName(string name)
    {
        int suffix = name.IndexOf(" (", StringComparison.Ordinal);
        return suffix < 0 ? name : name[..suffix];
    }

    internal static bool IsObstacle(int id, string name) => id switch {
        0 => name is "o_al_m00_parasol00_00" or "o_al_m00_parasol01_00" or "o_al_m00_bchair00_00" or "o_al_m00_mat00_00",
        2 => name is "o_al_m02_step00_00" or "o_al_m02_tesuri00_00" or "o_al_m02_saku00_01" or
            "o_al_m02_step00_00_col" or "o_al_m02_tesuri00_00_col" or "o_al_m02_saku00_01_col" or
            "p_al_m02_table00_00" or "p_al_m02_bask00_00",
        3 => name is "p_al_m03_table00_00" or "p_al_m03_bench00_00" or "p_al_m00_table01_00" or
            "p_al_m00_chair00_00" or "p_al_m00_parasol00_00" or "p_al_m00_parasol01_00" or
            "o_al_m03_ten00_00" or "o_al_m03_ten00_01" or "o_al_m03_ten01_00" or "p_al_m03_dram00_00",
        4 => name is "o_al_m04_saku00_00" or "o_al_m04_saku01_00" or "o_al_m04_saku02_00" or
            "o_al_m04_saku03_00" or "p_al_m04_bench00_00",
        5 => name is "p_al_m05_fountain00_00" or "o_al_m05_fountain00a_00" or "p_al_m05_cart00_00",
        10 => name is "p_al_m10_bed00_00" or "p_al_m10_dai00_00",
        _ => false
    };

    public void SetHidden(bool value)
    {
        value &= Supports(mapId);
        if (hidden == value) return;
        fountainFloor?.Dispose(); fountainFloor = null;
        hiddenObjects.Clear(); unbakedWater.Clear();
        restore.Restore(); hidden = value;
        if (!hidden || !map) return;
        var targets = new HashSet<Transform>();
        foreach (var t in map.GetComponentsInChildren<Transform>(true))
        {
            if (!IsObstacle(mapId, BaseName(t.name))) continue;
            // Native furniture groups own tabletop accessories and their lights.
            bool group = mapId is 3 or 5 or 10 || (mapId == 2 && t.name.StartsWith("p_al_m02_", StringComparison.Ordinal));
            targets.Add(group && t.parent && t.parent.name.StartsWith("GameObject_gp", StringComparison.Ordinal) ? t.parent : t);
        }
        var collisionNames = new HashSet<string>(targets.Select(t => t.name));
        // Pool groups can also contain a side table or a lamp. Keep those meshes,
        // but remove the separate camera/cloth blockers of the hidden furniture.
        if (mapId == 0)
            foreach (var t in targets)
                if (t.parent && t.parent.name.StartsWith("GameObject_gp", StringComparison.Ordinal)) collisionNames.Add(t.parent.name);
        foreach (var name in collisionNames)
        {
            // The maps also keep separate collision/Obi copies of these groups.
            foreach (var copy in map.GetComponentsInChildren<Transform>(true))
                if (copy.name == name + "_obi" || copy.name == name + "_col") targets.Add(copy);
        }
        if (mapId == 3) ShoppingClearance.Add(map, targets);
        if (mapId == 5)
        {
            foreach (string path in new[] { "effect00_map05/effect_gp00",
                "effect00_map05/effect00_morning/effect_gp00mon", "effect00_map05/effect00_evening/effect_gp00eve", "effect00_map05/effect00_night/effect_gp00nyt" })
            { var t = map.Find(path); if (t) targets.Add(t); }
            foreach (var light in map.GetComponentsInChildren<Light>(true))
                if (light.name is "Point Light Funsui" or "Spot Light Funsui") targets.Add(light.transform);
        }
        // Deactivating each selected object also removes its attached lights.
        // Nearby lanterns under a parasol belong to the remaining scenery.
        var removedLamps = targets.SelectMany(t => t.GetComponentsInChildren<Transform>(true))
            .Where(t => BaseName(t.name) is "p_al_m03_ramp00_00" or "p_al_m00_lamp00_00" or "o_al_m00_lamp00_00"
                or "p_al_m00_candol00_00" or "p_al_m01_fire00_00")
            .Distinct().SelectMany(t => t.GetComponentsInChildren<Renderer>(true)).Select(r => r.bounds).ToArray();
        foreach (var light in map.GetComponentsInChildren<Light>(true))
            if (light.type != LightType.Directional && removedLamps.Any(b => b.Contains(light.transform.position))) targets.Add(light.transform);
        foreach (var t in targets)
        {
            bool active = t.gameObject.activeSelf; var obj = t.gameObject;
            restore.Add(() => { if (obj) obj.SetActive(active); }); obj.SetActive(false);
            hiddenObjects.Add(obj);
        }
        if (mapId == 5) fountainFloor = new FountainFloor(map);
        // The only native baked map here is the pool water's Lake Polygon.
        // It can retain the removed parasols even after their real casters vanish.
        if (mapId == 0)
            foreach (var renderer in map.GetComponentsInChildren<Renderer>(true))
                if (renderer.lightmapIndex >= 0 && renderer.lightmapIndex < 65534 && StageGround.IsWater(renderer.transform))
                {
                    int index = renderer.lightmapIndex; var scale = renderer.lightmapScaleOffset;
                    restore.Add(() => { if (renderer) { renderer.lightmapIndex = index; renderer.lightmapScaleOffset = scale; } });
                    renderer.lightmapIndex = -1;
                    unbakedWater.Add(renderer);
                }
        Physics.SyncTransforms();
        Plugin.Logger.LogInfo($"Map obstacles: map={mapId}, hidden roots={targets.Count}; geometry, colliders, attached effects and baked water shadows hidden.");
    }
    public void Enforce()
    {
        foreach (var obj in hiddenObjects) if (obj && obj.activeSelf) obj.SetActive(false);
        foreach (var renderer in unbakedWater) if (renderer && renderer.lightmapIndex >= 0) renderer.lightmapIndex = -1;
    }
    public void Dispose()
    {
        fountainFloor?.Dispose(); fountainFloor = null;
        hiddenObjects.Clear(); unbakedWater.Clear();
        restore.Restore(); hidden = false;
    }
}
