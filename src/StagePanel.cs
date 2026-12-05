using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ALMMD;

internal sealed class StagePanel : IDisposable
{
    private GameObject root;
    private readonly List<Action> refresh = new();
    public void Create(Transform parent, TMP_FontAsset font, MapStageOptions options, Action changed, PlacementClothes clothes = null)
    {
        float baseHeight = options.HideObstacles == null ? 120 : 178;
        root = Rect("Stage options", parent, new(700, baseHeight + 210 + (clothes != null ? 56 : 0)), new(30, 30));
        var rect = root.GetComponent<RectTransform>(); rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
        root.AddComponent<Image>().color = new(.04f, .05f, .07f, .92f);
        void Choice(string label, Vector2 position, Func<bool> selected, Action set, bool stageChange = true, float width = 210)
        {
            var obj = Rect(label, root.transform, new(width, 46), position);
            var image = obj.AddComponent<Image>(); image.color = new(.18f,.24f,.32f,1);
            var button = obj.AddComponent<Button>(); button.targetGraphic = image;
            var text = Rect("Label", obj.transform, new(width,46), Vector2.zero).AddComponent<TextMeshProUGUI>();
            if (font) text.font = font;
            text.fontSize = 23; text.alignment = TextAlignmentOptions.Center; text.raycastTarget = false;
            refresh.Add(() => { text.text = (selected() ? "[x] " : "[ ] ") + label; image.color = selected() ? new(.18f,.42f,.52f,1) : new(.18f,.24f,.32f,1); });
            button.onClick.AddListener((UnityEngine.Events.UnityAction)(Action)(() => { set(); foreach (var update in refresh) update(); if (stageChange) changed(); }));
        }
        Choice("No stage", new(15,-12), () => options.Material.Value == StageMaterial.None, () => options.Material.Value = StageMaterial.None);
        Choice("Wood", new(245,-12), () => options.Material.Value == StageMaterial.Wood, () => options.Material.Value = StageMaterial.Wood);
        Choice("Stone", new(475,-12), () => options.Material.Value == StageMaterial.Stone, () => options.Material.Value = StageMaterial.Stone);
        Choice("Square", new(15,-68), () => options.Shape.Value == StageShape.Square, () => options.Shape.Value = StageShape.Square);
        Choice("Round", new(245,-68), () => options.Shape.Value == StageShape.Round, () => options.Shape.Value = StageShape.Round);
        if (options.HideObstacles != null)
            Choice("Hide obstacles", new(15,-124), () => options.HideObstacles.Value, () => options.HideObstacles.Value = !options.HideObstacles.Value);
        void Label(string value, Vector2 size, Vector2 position)
        {
            var text = Rect(value, root.transform, size, position).AddComponent<TextMeshProUGUI>();
            if (font) text.font = font;
            text.text = value; text.fontSize = 23; text.alignment = TextAlignmentOptions.Center; text.raycastTarget = false;
        }
        Label("Floor lanterns (shown during preparation)", new(670,32), new(15,-baseHeight));
        var grid = new[] { 7, 0, 1, 6, -1, 2, 5, 4, 3 };
        var labels = new[] { "Front", "Front right", "Right", "Back right", "Back", "Back left", "Left", "Front left" };
        for (int cell = 0; cell < grid.Length; cell++)
        {
            int index = grid[cell]; var position = new Vector2(15 + cell % 3 * 230, -baseHeight - 42 - cell / 3 * 56);
            if (index < 0) { Label("Dance center", new(210,46), position); continue; }
            Choice(labels[index], position, () => options.Lanterns[index].Value, () => options.Lanterns[index].Value = !options.Lanterns[index].Value, false);
        }
        if (clothes != null)
            Choice("Change outfits for all", new(15, -baseHeight - 210), () => clothes.ApplyToAll,
                () => clothes.ApplyToAll = !clothes.ApplyToAll, false, 670);
        foreach (var update in refresh) update();
    }
    private static GameObject Rect(string name, Transform parent, Vector2 size, Vector2 position)
    {
        var obj = new GameObject(name, new Il2CppSystem.Type[] { Il2CppType.Of<RectTransform>() });
        var rect = obj.GetComponent<RectTransform>(); rect.SetParent(parent,false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new(0,1); rect.sizeDelta = size; rect.anchoredPosition = position;
        return obj;
    }
    public void Dispose()
    {
        refresh.Clear(); if (root) { root.SetActive(false); UnityEngine.Object.Destroy(root); } root = null;
    }
}
