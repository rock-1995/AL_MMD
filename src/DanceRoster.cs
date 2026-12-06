using AL;
using AL.User;
using Character;
using ILLGAMES.Unity.Component;

namespace ALMMD;

internal sealed class DanceRoster
{
    internal sealed class Choice
    {
        public Human Human;
        public Actor Actor;
        public string Name;
        public int OriginalCoordinate;
        public bool OffMap;
        public ActorData SavedData;

        public void LoadTemporary()
        {
            // Use a private copy. Placement outfits and dance transforms belong
            // to this performance, while the saved NPC stays on its own map.
            var source = SavedData.HumanData;
            HumanData data;
            if (source != null) data = new HumanData(source);
            else
            {
                byte sex = SavedData is PlayerData player && !player.IsFutanari ? (byte)0 : (byte)1;
                data = new HumanData(sex);
                var bytes = SavedData._humanFileBinary;
                if (bytes == null || bytes.Length == 0 || !data.LoadFromBytes(bytes))
                {
                    string file = SavedData.CharaFileName;
                    if (string.IsNullOrEmpty(file) || !data.LoadCharaFile(
                        Path.IsPathRooted(file) ? file : HumanData.Define.ConvertCharaFilePath(file, sex)))
                        throw new InvalidDataException($"Could not load saved performer {Name} ({file}).");
                }
            }
            // Record ownership before accessing the newly created model.
            Human = Character.Human.Create(data);
            OriginalCoordinate = Human.FileStatus.coordinateType;
            Human.VisibleAll = false;
            Human.UpdateVisible();
        }
    }
    public readonly List<Choice> Choices = new();
    private readonly List<int> selection = new() { 0 };
    private int automaticCount;
    private Choice[] guests = Array.Empty<Choice>();
    public int LoadedGuests { get; private set; }
    public int GuestCount => guests.Length;
    private int count = 1;
    public int Count
    {
        get => count;
        set
        {
            int next = Math.Max(1, value);
            int poolSize = Math.Max(1, automaticCount);
            // Removed guest slots must not reappear as automatic picks.
            // Keep the old remembered selections for loaded map characters.
            for (int slot = next; slot < count; slot++)
                if (selection[slot] >= automaticCount) selection[slot] = slot % poolSize;
            while (selection.Count < next)
                selection.Add(selection.Count % poolSize);
            count = next;
        }
    }
    public Choice At(int slot) => Choices[Count == 1 ? 0 : selection[slot]];
    public void Select(int slot, int index) => selection[slot] = index;
    public IEnumerable<Choice> UniqueSources() => Enumerable.Range(0, Count).Select(At).Distinct();
    public bool Reloading => UniqueSources().Any(c => c.Human?.IsReloading == true);

    public void Open(Heroine lead)
    {
        Clear();
        var localNpcIds = new HashSet<int>();
        bool AddLocal(Actor actor, Human human, bool player = false)
        {
            if (human == null || human.Disposed || !human.GameObject) return false;
            if (!Choices.Any(c => c.Human.Pointer == human.Pointer))
                Choices.Add(new Choice { Human = human, Actor = actor,
                    Name = human.FileParam.fullname + (player ? "（主人公）" : ""),
                    OriginalCoordinate = human.FileStatus.coordinateType });
            if (!player && actor.BaseData != null) localNpcIds.Add(actor.BaseData.UniqueID);
            return true;
        }
        AddLocal(lead, lead.Human);
        var game = SingletonInitializer<Manager.Game>._instance;
        bool playerListed = false;
        if (game)
        {
            foreach (var actor in game._heroines)
                if (actor != null && actor.MapID == lead.MapID) AddLocal(actor, actor.Human);
            var player = game.Player;
            if (player != null) playerListed = AddLocal(player, player.Human, true);
        }
        automaticCount = Choices.Count;

        var save = game ? game.SaveData : null;
        if (save == null) return;
        // A saved resident can be on this map before its actor has spawned.
        // Keep it among the local names, but outside the automatic rotation.
        var offMap = new List<Choice>();
        if (save.NPCDataList != null)
            foreach (var npc in save.NPCDataList)
            {
                if (npc == null || localNpcIds.Contains(npc.UniqueID)) continue;
                bool away = npc.Action?.MapID != lead.MapID;
                (away ? offMap : Choices).Add(SavedChoice(npc, away));
            }
        if (!playerListed && save.PlayerData != null)
        {
            var player = SavedChoice(save.PlayerData, false);
            player.Name += "（主人公）";
            Choices.Add(player);
        }
        Choices.AddRange(offMap);
    }

    private static Choice SavedChoice(ActorData data, bool offMap)
    {
        string name = data.HumanData?.Parameter?.fullname;
        if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(data.CharaFileName);
        if (string.IsNullOrWhiteSpace(name)) name = $"#{data.UniqueID}";
        return new Choice { SavedData = data, Name = name, OffMap = offMap };
    }

    public void PlanGuestLoads()
    {
        guests = UniqueSources().Where(c => c.SavedData != null).ToArray();
        LoadedGuests = 0;
    }

    public bool AdvanceGuestLoads()
    {
        if (LoadedGuests < guests.Length)
        {
            guests[LoadedGuests].LoadTemporary();
            LoadedGuests++;
            return false; // Give input and rendering a frame between native model loads.
        }
        return guests.All(c => !c.Human.IsReloading);
    }

    public void ReleaseGuests()
    {
        foreach (var choice in guests)
        {
            var guest = choice.Human;
            choice.Human = null;
            try { if (guest != null && !guest.Disposed) guest.Dispose(); }
            catch (Exception ex) { Plugin.LogError("Unload saved performer " + choice.Name, ex); }
        }
        guests = Array.Empty<Choice>();
        LoadedGuests = 0;
    }

    public void Clear()
    {
        ReleaseGuests();
        Choices.Clear(); selection.Clear(); selection.Add(0);
        count = 1; automaticCount = 0;
    }
}
