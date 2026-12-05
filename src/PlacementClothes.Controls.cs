using AL.H;
using Character;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ALMMD;

internal sealed partial class PlacementClothes
{
    private static readonly HumanDataCoordinate.LoadLimited.Flags[] PartFlags = {
        HumanDataCoordinate.LoadLimited.Flags.FaceMakeup,
        HumanDataCoordinate.LoadLimited.Flags.BodyMakeup,
        HumanDataCoordinate.LoadLimited.Flags.Hair,
        HumanDataCoordinate.LoadLimited.Flags.Clothes,
        HumanDataCoordinate.LoadLimited.Flags.Accessory
    };
    private readonly List<Image> characterButtons = new();

    private void CreatePartToggles()
    {
        var old = cards._togglesParts;
        var filter = old[0].transform.parent.Cast<RectTransform>();
        var parts = new[] {
            UnityEngine.Object.Instantiate(old[0], filter, false),
            UnityEngine.Object.Instantiate(old[0], filter, false),
            old[0], old[1], old[2]
        };
        var labels = new[] { "Face makeup", "Body makeup", "Hair", "Outfit", "Accessories" };
        for (int i = 0; i < parts.Length; i++)
        {
            var toggle = parts[i];
            toggle.name = labels[i];
            toggle.transform.SetSiblingIndex(i);
            toggle.GetComponent<RectTransform>().anchoredPosition = new(0, -5 - i * 32);
            foreach (var text in toggle.GetComponentsInChildren<TMP_Text>(true)) text.text = labels[i];
            toggle.SetIsOnWithoutNotify(true);
        }
        cards._togglesParts = new Il2CppReferenceArray<Toggle>(parts);
        // Keep Apply/Restore and the card preview in place. The card list gives
        // the two added rows space and retains its native scrolling behaviour.
        const float extra = 64;
        filter.anchoredPosition += new Vector2(0, extra);
        filter.sizeDelta += new Vector2(0, extra);
        var scroll = cards._scrollRect.GetComponent<RectTransform>();
        scroll.sizeDelta -= new Vector2(0, extra);
    }

    private void CreateCharacterButtons(TMP_FontAsset font)
    {
        var list = Map(source._toggleCharas[0]._objectRoot).transform.parent.Cast<RectTransform>();
        int rows = (participants.Length + 1) / 2;
        float height = rows * 32;
        list.sizeDelta = new(list.sizeDelta.x, height);
        float extra = height - 24;
        // These native panels all share the same header. Move them together so
        // wrapped names cannot cover the active character or any outfit control.
        foreach (var panel in new[] {
            Map(source._txtCharaSelect).transform.parent.Cast<RectTransform>(),
            clothes._canvasGroup.GetComponent<RectTransform>(),
            accessories._canvasGroup.GetComponent<RectTransform>(),
            cards._canvasGroup.GetComponent<RectTransform>()
        }) panel.anchoredPosition -= new Vector2(0, extra);
        container.GetComponent<RectTransform>().sizeDelta += new Vector2(0, extra);
        list.parent.Cast<RectTransform>().sizeDelta += new Vector2(0, extra);

        for (int i = 0; i < participants.Length; i++)
        {
            int index = i;
            var obj = new GameObject("Outfit character: " + participants[i].Name,
                new Il2CppSystem.Type[] { Il2CppType.Of<RectTransform>() });
            var rect = obj.GetComponent<RectTransform>(); rect.SetParent(list, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new(1, 1);
            rect.sizeDelta = new(138, 28); rect.anchoredPosition = new(-149 + i % 2 * 142, -i / 2 * 32);
            var image = obj.AddComponent<Image>();
            var button = obj.AddComponent<Button>(); button.targetGraphic = image;
            var label = new GameObject("Name", new Il2CppSystem.Type[] { Il2CppType.Of<RectTransform>() });
            var labelRect = label.GetComponent<RectTransform>(); labelRect.SetParent(rect, false);
            labelRect.anchorMin = Vector2.zero; labelRect.anchorMax = Vector2.one;
            labelRect.sizeDelta = new(-8, -2);
            var text = label.AddComponent<TextMeshProUGUI>();
            text.font = font ? font : TMP_Settings.defaultFontAsset;
            text.text = participants[i].Name; text.fontSize = 18;
            text.enableAutoSizing = true; text.fontSizeMin = 10; text.fontSizeMax = 18;
            text.alignment = TextAlignmentOptions.Center; text.raycastTarget = false;
            characterButtons.Add(image);
            BindClick(button, () => SelectCharacter(index));
        }
        RefreshCharacterButtons();
    }

    private static HActor CreateActor(DanceRoster.Choice choice)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(HActor).TypeHandle);
        return new HActor(IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<HActor>.NativeClassPtr)) {
            Human = choice.Human, Data = choice.Human.Data, Sex = choice.Human.Sex, Index = 0, Actor = choice.Actor
        };
    }

    private void SelectCharacter(int index)
    {
        if (Reloading || current == participants[index]) return;
        // Flush the old character's last native accessory click before rebinding.
        if (open == 1) SyncAccessories();
        current = participants[index]; human = current.Human; singleTarget[0] = current;
        actor = CreateActor(current);
        updatingActor = true;
        try
        {
            Map(source._txtCharaSelect).text = current.Name;
            Map(source._imageCharaSelect).sprite = source._spritesCharaSelect[human.Sex];
            if (statesInitialized) clothes.SetActor(actor);
            if (accessoriesInitialized) accessories.SetActor(actor);
            if (cardsInitialized) { cards.SetActor(actor); UpdateCardPreview(); }
            accessoryStates = human.FileStatus.showAccessory.ToArray();
            RefreshCharacterButtons();
        }
        finally { updatingActor = false; }
    }

    private void RefreshCharacterButtons()
    {
        for (int i = 0; i < characterButtons.Count; i++)
            characterButtons[i].color = participants[i] == current
                ? new(.18f, .52f, .56f, 1) : new(.15f, .20f, .26f, 1);
    }
}
