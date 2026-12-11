namespace ALMMD;

internal sealed class LoadedSong
{
    internal sealed class Part
    {
        public string Name;
        public VmdMotion Motion, Face, Lips;
        public PreparedGaze Gaze;
        public float? SourceTorsoHeight;
        public MmdSkeletonReference SourceSkeleton;
    }
    public Part[] Parts;
    public VmdMotion Camera;
    public PcmAudio Audio;

    public static LoadedSong Read(string source)
    {
        var files = SongFiles.Read(source);
        string music = files.Music ?? throw new FileNotFoundException(
            $"Expected a music entry in the TXT or one of {string.Join(", ", SongFiles.MusicFileNames)} in: {source}");
        string extension = Path.GetExtension(music).ToLowerInvariant();
        return new LoadedSong { Parts = ReadParts(files),
            Camera = files.Vmd.TryGetValue("camera", out var cameraPath) ? cameraPath.Load() : null,
            Audio = extension switch
            {
                ".wav" => WavAudio.Load(music),
                ".ogg" => VorbisAudio.Load(music),
                _ when OperatingSystem.IsWindows() => MediaFoundationAudio.Load(music),
                _ => throw new PlatformNotSupportedException("This audio format requires Windows Media Foundation.")
            } };
    }

    internal static Part[] ReadParts(string source) => ReadParts(SongFiles.Read(source));

    private static Part[] ReadParts(SongFiles files)
    {
        var parts = new List<Part>();
        var fallback = new Lazy<MmdModelReference>(() => MmdModelReference.FromPath(MmdModelReference.FallbackModelPath));
        // Explicit person folders avoid confusing alternate model adaptations
        // (such as TDA/YYB/full/light) with distinct dancers.
        string dancers = Path.Combine(files.Directory, "dancers");
        if (!files.IsTextFile && !files.HasExplicitMotions && Directory.Exists(dancers))
        {
            foreach (string part in Directory.EnumerateDirectories(dancers).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                AddPart(parts, "motion", SongFiles.Read(part), fallback);
        }
        else
        {
            // motion.vmd / motion_1.vmd / motion_2.vmd and model1/model2.
            // Keep the established motion.vmd at index zero.
            var names = files.Vmd.Keys.Where(SongFiles.IsPartName)
                .OrderBy(name => name.Equals("motion", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(PartNumber)
                .ThenBy(name => name, StringComparer.OrdinalIgnoreCase);
            foreach (string name in names)
                AddPart(parts, name, files, fallback);
        }
        if (parts.Count == 0) throw new InvalidDataException("The song contains no character-motion VMD files: " + files.Source);
        return parts.ToArray();
    }

    private static int PartNumber(string name)
    {
        int first = name.Length;
        while (first > 0 && char.IsDigit(name[first - 1])) first--;
        return int.TryParse(name.Substring(first), out int n) ? n : -1;
    }
    private static void AddPart(List<Part> parts, string name, SongFiles files, Lazy<MmdModelReference> fallback)
    {
        var motion = (files.Vmd.GetValueOrDefault(name) ?? new SongFiles.VmdFile(Path.Combine(files.Directory, name + ".vmd"))).Load();
        string suffix = name.StartsWith("motion", StringComparison.OrdinalIgnoreCase) ? name.Substring(6) : name.Substring(5);
        VmdMotion Companion(string kind)
        {
            var file = files.Vmd.GetValueOrDefault(kind + suffix) ?? files.Vmd.GetValueOrDefault(kind);
            return file != null ? file.Load() : motion;
        }
        var face = Companion("face");
        var modelSource = files.Models.GetValueOrDefault("model" + suffix);
        var model = modelSource?.Read() ?? (files.IsTextFile ? MmdModelReference.FromPath(null) :
            MmdModelReference.ForMotion(files.Directory, name));
        if (model.Error != null)
            Plugin.Logger.LogWarning($"MMD model reference {model.Path}: {model.Error} Trying the configured fallback model.");
        else if (model.TorsoHeight.HasValue)
            Plugin.Logger.LogInfo(FormattableString.Invariant($"MMD model reference: motion={name}; model={model.Path ?? "explicit height"}; name={model.ModelName}; format={model.Format}; neckRestY={model.TorsoHeight.Value:R}"));
        // A selected model owns the whole reference. Never mix its limbs with
        // the fallback model; only entries without a usable model file use it.
        bool selectedModel = model.Path != null && model.Error == null;
        var alternative = selectedModel ? null : fallback.Value;
        var skeleton = selectedModel ? model.Skeleton : alternative?.Skeleton;
        if (selectedModel && model.Skeleton?.Complete != true)
            Plugin.Logger.LogWarning($"MMD selected model {model.Path} lacks a standard shoulder/arm chain; missing parts retain the native generic reference.");
        if (alternative != null)
        {
            if (alternative.Error != null)
                Plugin.Logger.LogWarning($"MMD fallback model {alternative.Path}: {alternative.Error} Unavailable skeleton parts retain the generic reference.");
            else Plugin.Logger.LogInfo($"MMD fallback skeleton: motion={name}; model={alternative.Path}; name={alternative.ModelName}");
        }
        parts.Add(new Part { Name = (files.IsTextFile ? Path.GetFileNameWithoutExtension(files.Source) : Path.GetFileName(files.Directory)) + "/" + name,
            Motion = motion, Face = face, Lips = Companion("lips"), Gaze = new PreparedGaze(motion, face),
            SourceTorsoHeight = model.TorsoHeight ?? alternative?.TorsoHeight, SourceSkeleton = skeleton });
    }
}
