using UnityEngine;

namespace ALMMD;

internal sealed partial class SongMenu
{
    private DanceRoster roster;
    private int choosingSlot = -1;
    private Vector2 actorScroll;
    private Vector2 rosterScroll;
    private string countText = "1";
    public void SetRoster(DanceRoster value)
    {
        roster = value; choosingSlot = -1; rosterScroll = Vector2.zero;
        countText = (roster?.Count ?? 1).ToString();
    }
    private float RosterHeight => ((roster.Count - 1) / 3 + 1) * 36f;
    private float RosterViewportHeight => Mathf.Min(RosterHeight, Mathf.Max(36, Mathf.Min(216, Screen.height * .25f)));
    private float OptionsHeight => roster == null ? 0 : 126 + RosterViewportHeight;

    private void SetCount(int value)
    {
        roster.Count = value;
        countText = roster.Count.ToString();
        choosingSlot = -1;
        rosterScroll.y = Mathf.Clamp(rosterScroll.y, 0, Mathf.Max(0, RosterHeight - RosterViewportHeight));
    }

    private void DrawOptions(float x, float y, float width)
    {
        if (roster == null) return;
        GUI.Label(new Rect(x, y, 70, 30), "視線", hint);
        string[] modes = { "自動", "MMD", "カメラを見る" };
        float bw = (width - 80) / 3;
        for (int i = 0; i < 3; i++)
            if (GUI.Button(new Rect(x + 80 + bw * i, y, bw - 6, 30),
                (DanceSettings.Gaze.Value == (GazeMode)i ? "● " : "○ ") + modes[i], option))
                DanceSettings.Gaze.Value = (GazeMode)i;
        if (GUI.Button(new Rect(x, y + 36, 180, 30),
            "フリーカメラ：" + (DanceSettings.FreeCamera.Value ? "オン" : "オフ"), option))
            DanceSettings.FreeCamera.Value = !DanceSettings.FreeCamera.Value;
        GUI.Label(new Rect(x + 192, y + 36, width - 192, 30),
            "右ドラッグで回転・中ドラッグで移動・ホイールでズーム", hint);
        GUI.Label(new Rect(x, y + 72, 70, 30), "人数", hint);
        if (GUI.Button(new Rect(x + 80, y + 72, 36, 30), "−", option)) SetCount(roster.Count - 1);
        string editedCount = GUI.TextField(new Rect(x + 122, y + 72, 110, 30), countText, numberInput);
        if (editedCount != countText)
        {
            countText = editedCount;
            if (int.TryParse(countText, out int count) && count >= 1) SetCount(count);
        }
        if (GUI.Button(new Rect(x + 238, y + 72, 36, 30), "+", option) && roster.Count < int.MaxValue)
            SetCount(roster.Count + 1);
        GUI.Label(new Rect(x + 284, y + 72, 90, 30), $"{roster.Count} 人", hint);
        GUI.Label(new Rect(x + 378, y + 72, width - 378, 30),
            $"{DanceSettings.Label(DanceSettings.GazeKey)}：視線を切替", hint);
        float viewportHeight = RosterViewportHeight;
        rosterScroll = GUI.BeginScrollView(new Rect(x, y + 108, width, viewportHeight), rosterScroll,
            new Rect(0, 0, width - 20, RosterHeight));
        float cell = (width - 20) / 3;
        int firstSlot = (int)(rosterScroll.y / 36) * 3;
        int lastSlot = Math.Min(roster.Count, firstSlot + ((int)(viewportHeight / 36) + 2) * 3);
        for (int slot = firstSlot; slot < lastSlot; slot++)
        {
            var rect = new Rect((slot % 3) * cell, (slot / 3) * 36f, cell - 8, 30);
            var choice = roster.At(slot);
            string label = $"{slot}  {choice.Name}";
            if (roster.Count == 1) GUI.Label(rect, label + "（会話相手）", hint);
            else if (GUI.Button(rect, label + (slot == 0 ? "（センター）  ▾" : "  ▾"), choice.OffMap ? offMapOption : option))
            {
                choosingSlot = slot;
                actorScroll = Vector2.zero;
            }
        }
        GUI.EndScrollView();
    }

    private void DrawActorChoice()
    {
        if (choosingSlot < 0 || roster == null) return;
        float width = Mathf.Min(520, Screen.width - 32), height = Mathf.Min(Screen.height - 48, 82 + roster.Choices.Count * 38);
        float x = (Screen.width - width) / 2, y = 24;
        GUI.Box(new Rect(x, y, width, height), "");
        GUI.Label(new Rect(x + 16, y + 8, width - 100, 30), $"{(choosingSlot == 0 ? "センター" : $"出演者 {choosingSlot}")} を選択（重複可）", hint);
        if (GUI.Button(new Rect(x + width - 76, y + 8, 60, 30), "閉じる", option)) choosingSlot = -1;
        float viewportHeight = height - 54;
        actorScroll = GUI.BeginScrollView(new Rect(x + 12, y + 44, width - 24, viewportHeight), actorScroll,
            new Rect(0, 0, width - 48, roster.Choices.Count * 38));
        int first = Math.Max(0, (int)(actorScroll.y / 38));
        int last = Math.Min(roster.Choices.Count, first + (int)(viewportHeight / 38) + 2);
        for (int i = first; i < last; i++)
        {
            var choice = roster.Choices[i];
            if (GUI.Button(new Rect(0, i * 38, width - 52, 32), choice.Name, choice.OffMap ? offMapOption : option))
            { roster.Select(choosingSlot, i); choosingSlot = -1; }
        }
        GUI.EndScrollView();
    }
}
