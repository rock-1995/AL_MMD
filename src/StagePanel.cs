using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ALMMD;

internal sealed class StagePanel : IDisposable
{
    private GameObject root;
    private readonly List<Action> refresh = new();
    public event Action HandPropChanged;
    public void Create(Transform parent, TMP_FontAsset font, MapStageOptions options, Action changed, PlacementClothes clothes = null)
    {
        float baseHeight = options.HideObstacles == null ? 120 : 178;
        float lanternTop = baseHeight + 112;
        root = Rect("Stage options", parent, new(700, lanternTop + 210 + (clothes != null ? 56 : 0)), new(30, 30));
        var rect = root.GetComponent<RectTransform>(); rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
        root.AddComponent<Image>().color = new(.04f, .05f, .07f, .92f);
        GameObject Choice(string label, Vector2 position, Func<bool> selected, Action set, Action notify = null, float width = 210)
        {
            var obj = Rect(label, root.transform, new(width, 46), position);
            var image = obj.AddComponent<Image>(); image.color = new(.18f,.24f,.32f,1);
            var button = obj.AddComponent<Button>(); button.targetGraphic = image;
            var text = Rect("Label", obj.transform, new(width,46), Vector2.zero).AddComponent<TextMeshProUGUI>();
            if (font) text.font = font;
            text.fontSize = 23; text.alignment = TextAlignmentOptions.Center; text.raycastTarget = false;
            refresh.Add(() => { text.text = (selected() ? "[x] " : "[ ] ") + label; image.color = selected() ? new(.18f,.42f,.52f,1) : new(.18f,.24f,.32f,1); });
            button.onClick.AddListener((UnityEngine.Events.UnityAction)(Action)(() => { set(); foreach (var update in refresh) update(); notify?.Invoke(); }));
            return obj;
        }
        Choice("No stage", new(15,-12), () => options.Material.Value == StageMaterial.None, () => options.Material.Value = StageMaterial.None, changed);
        Choice("Wood", new(245,-12), () => options.Material.Value == StageMaterial.Wood, () => options.Material.Value = StageMaterial.Wood, changed);
        Choice("Stone", new(475,-12), () => options.Material.Value == StageMaterial.Stone, () => options.Material.Value = StageMaterial.Stone, changed);
        Choice("Square", new(15,-68), () => options.Shape.Value == StageShape.Square, () => options.Shape.Value = StageShape.Square, changed);
        Choice("Round", new(245,-68), () => options.Shape.Value == StageShape.Round, () => options.Shape.Value = StageShape.Round, changed);
        if (options.HideObstacles != null)
            Choice("Hide obstacles", new(15,-124), () => options.HideObstacles.Value, () => options.HideObstacles.Value = !options.HideObstacles.Value, changed);
        void UpdateHandProp() => HandPropChanged?.Invoke();
        Choice("Empty hands", new(15,-baseHeight), () => options.HandProp.Value == HandPropKind.None, () => options.HandProp.Value = HandPropKind.None, UpdateHandProp);
        Choice("Drink bottle", new(245,-baseHeight), () => options.HandProp.Value == HandPropKind.DrinkBottle, () => options.HandProp.Value = HandPropKind.DrinkBottle, UpdateHandProp);
        Choice("Vibrator", new(475,-baseHeight), () => options.HandProp.Value == HandPropKind.Vibrator, () => options.HandProp.Value = HandPropKind.Vibrator, UpdateHandProp);
        Choice("Left hand", new(15,-baseHeight-56), () => options.HoldingHand.Value == PropHand.Left, () => options.HoldingHand.Value = PropHand.Left, UpdateHandProp);
        Choice("Right hand", new(245,-baseHeight-56), () => options.HoldingHand.Value == PropHand.Right, () => options.HoldingHand.Value = PropHand.Right, UpdateHandProp);
        var bottleGrip = Choice("Lock bottle grip", new(475,-baseHeight-56), () => options.LockBottleGrip.Value,
            () => options.LockBottleGrip.Value = !options.LockBottleGrip.Value, UpdateHandProp);
        refresh.Add(() => bottleGrip.SetActive(options.HandProp.Value == HandPropKind.DrinkBottle));
        void Label(string value, Vector2 size, Vector2 position)
        {
            var text = Rect(value, root.transform, size, position).AddComponent<TextMeshProUGUI>();
            if (font) text.font = font;
            text.text = value; text.fontSize = 23; text.alignment = TextAlignmentOptions.Center; text.raycastTarget = false;
        }
        Label("Floor lanterns (shown during preparation)", new(670,32), new(15,-lanternTop));
        var grid = new[] { 7, 0, 1, 6, -1, 2, 5, 4, 3 };
        var labels = new[] { "Front", "Front right", "Right", "Back right", "Back", "Back left", "Left", "Front left" };
        for (int cell = 0; cell < grid.Length; cell++)
        {
            int index = grid[cell]; var position = new Vector2(15 + cell % 3 * 230, -lanternTop - 42 - cell / 3 * 56);
            if (index < 0) { Label("Dance center", new(210,46), position); continue; }
            Choice(labels[index], position, () => options.Lanterns[index].Value, () => options.Lanterns[index].Value = !options.Lanterns[index].Value);
        }
        if (clothes != null)
            Choice("Change outfits for all", new(15, -lanternTop - 210), () => clothes.ApplyToAll,
                () => clothes.ApplyToAll = !clothes.ApplyToAll, width: 670);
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
        HandPropChanged = null;
        refresh.Clear(); if (root) { root.SetActive(false); UnityEngine.Object.Destroy(root); } root = null;
    }
}
