using UnityEngine;

namespace ALMMD;

internal static class ShoppingClearance
{
    private static bool OverlapsGround(Bounds a, Bounds b) =>
        a.min.x <= b.max.x && a.max.x >= b.min.x && a.min.z <= b.max.z && a.max.z >= b.min.z;

    private static bool IsRock(string name) => name.StartsWith("p_al_m01_rock", StringComparison.Ordinal)
        || name.StartsWith("p_al_m01_Lrock", StringComparison.Ordinal);

    public static void Add(Transform map, HashSet<Transform> targets)
    {
        // The native outdoor tables, seats and their shade define the area.
        // Include trees whose crowns overhang it, not just trunks inside it.
        var furniture = targets.SelectMany(t => t.GetComponentsInChildren<Renderer>(true)).ToArray();
        var area = furniture[0].bounds;
        foreach (var renderer in furniture) area.Encapsulate(renderer.bounds);
        var groups = new HashSet<string>();
        int plants = 0, rocks = 0, torches = 0;
        var vegetation = map.Find("tree");
        foreach (var t in map.GetComponentsInChildren<Transform>(true))
        {
            bool plant = t.parent && t.IsChildOf(vegetation) && (t.parent.name.StartsWith("TreeObject_gp", StringComparison.Ordinal)
                || t.parent.name.StartsWith("GrassObject_gp", StringComparison.Ordinal) || t.parent.name == "billboard");
            bool rock = IsRock(t.name);
            bool torch = t.name.StartsWith("p_al_m01_fire00_00", StringComparison.Ordinal);
            if ((!plant && !rock && !torch) || !t.GetComponentsInChildren<Renderer>(true).Any(r => OverlapsGround(r.bounds, area))) continue;
            targets.Add(t);
            if (t.parent) groups.Add(t.parent.name);
            if (plant) plants++; else if (rock) rocks++; else torches++;
        }
        // Tree groups can span the whole map, and their camera blockers are
        // separate siblings. Remove only the blockers intersecting this area.
        foreach (var collider in map.GetComponentsInChildren<Collider>(true))
            if (OverlapsGround(collider.bounds, area)
                && groups.Any(name => collider.name == name + "_col" || collider.name == name + "_obi")) targets.Add(collider.transform);
        Plugin.Logger.LogInfo($"Shopping clearing: vegetation={plants}, rocks={rocks}, torches={torches}, outdoor furniture area XZ={area.min.x:F1},{area.min.z:F1}..{area.max.x:F1},{area.max.z:F1}.");
    }
}
