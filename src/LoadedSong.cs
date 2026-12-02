namespace ALMMD;

internal sealed class LoadedSong
{
    private static readonly string[] MusicFileNames = { "music.wav", "music.flac", "music.mp3", "music.ogg", "music.m4a", "music.aac" };

    internal sealed class Part
    {
        public string Name;
        public VmdMotion Motion, Face, Lips;
        public PreparedGaze Gaze;
    }
    public Part[] Parts;
    public VmdMotion Camera;
    public PcmAudio Audio;

    public static LoadedSong Read(string directory)
    {
        var files = VmdFiles(directory);
        string music = FindMusic(directory);
        string extension = Path.GetExtension(music);
        return new LoadedSong { Parts = ReadParts(directory, files),
            Camera = files.TryGetValue("camera", out var cameraPath) ? VmdMotion.Load(cameraPath) : null,
            Audio = extension switch
            {
                ".wav" => WavAudio.Load(music),
                ".ogg" => VorbisAudio.Load(music),
                _ when OperatingSystem.IsWindows() => MediaFoundationAudio.Load(music),
                _ => throw new PlatformNotSupportedException("This audio format requires Windows Media Foundation.")
            } };
    }

    private static string FindMusic(string directory)
    {
        foreach (string name in MusicFileNames)
        {
            string path = Path.Combine(directory, name);
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException($"Expected one of {string.Join(", ", MusicFileNames)} in: {directory}");
    }

    private static Dictionary<string, string> VmdFiles(string directory)
    {
        // Keep one file per role. An explicitly tagged version wins if both are present.
        return Directory.EnumerateFiles(directory, "*.vmd")
            .Select(path => (Name: VmdMotion.ParseFileName(path), Path: path))
            .OrderByDescending(f => f.Name.FovMod)
            .ThenByDescending(f => f.Name.RateTagged)
            .ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(f => f.Name.Stem, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(f => f.Name.Stem, f => f.Path, StringComparer.OrdinalIgnoreCase);
    }

    internal static Part[] ReadParts(string directory) => ReadParts(directory, VmdFiles(directory));

    private static Part[] ReadParts(string directory, Dictionary<string, string> files)
    {
        var parts = new List<Part>();
        // Explicit person folders avoid confusing alternate model adaptations
        // (such as TDA/YYB/full/light) with distinct dancers.
        string dancers = Path.Combine(directory, "dancers");
        if (Directory.Exists(dancers))
        {
            foreach (string part in Directory.EnumerateDirectories(dancers).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                AddPart(parts, part, "motion", VmdFiles(part));
        }
        else
        {
            // motion.vmd / motion_1.vmd / motion_2.vmd and model1/model2.
            // Keep the established motion.vmd at index zero.
            var names = files.Keys.Where(IsPartName)
                .OrderBy(name => name.Equals("motion", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(PartNumber)
                .ThenBy(name => name, StringComparer.OrdinalIgnoreCase);
            foreach (string name in names)
                AddPart(parts, directory, name, files);
        }
        if (parts.Count == 0) throw new InvalidDataException("The song folder contains no character-motion VMD files: " + directory);
        return parts.ToArray();
    }

    private static bool IsPartName(string name)
    {
        if (name.Equals("motion", StringComparison.OrdinalIgnoreCase)) return true;
        string suffix = name.StartsWith("motion", StringComparison.OrdinalIgnoreCase) ? name.Substring(6) :
            name.StartsWith("model", StringComparison.OrdinalIgnoreCase) ? name.Substring(5) : "";
        return int.TryParse(suffix.TrimStart('_', '-', ' '), out _);
    }
    private static int PartNumber(string name)
    {
        int first = name.Length;
        while (first > 0 && char.IsDigit(name[first - 1])) first--;
        return int.TryParse(name.Substring(first), out int n) ? n : -1;
    }
    private static void AddPart(List<Part> parts, string directory, string name, Dictionary<string, string> files)
    {
        var motion = VmdMotion.Load(files.GetValueOrDefault(name) ?? Path.Combine(directory, name + ".vmd"));
        string suffix = name.StartsWith("motion", StringComparison.OrdinalIgnoreCase) ? name.Substring(6) : name.Substring(5);
        VmdMotion Companion(string kind)
        {
            string path = files.GetValueOrDefault(kind + suffix) ?? files.GetValueOrDefault(kind);
            return path != null ? VmdMotion.Load(path) : motion;
        }
        var face = Companion("face");
        parts.Add(new Part { Name = Path.GetFileName(directory) + "/" + name,
            Motion = motion, Face = face, Lips = Companion("lips"), Gaze = new PreparedGaze(motion, face) });
    }
}
