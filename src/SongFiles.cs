using System.Globalization;

namespace ALMMD;

// Resolves paths and per-file tags before any motion/audio is decoded. A named
// TXT is a complete song; path.txt overlays the files of its containing folder.
internal sealed class SongFiles
{
    internal static readonly string[] MusicFileNames = { "music.wav", "music.flac", "music.mp3", "music.ogg", "music.m4a", "music.aac" };

    internal sealed class VmdFile
    {
        public readonly string Path;
        public readonly double? FramesPerSecond;
        public readonly bool? FovMod;
        public VmdFile(string path, double? fps = null, bool? fovMod = null)
        { Path = path; FramesPerSecond = fps; FovMod = fovMod; }
        public VmdMotion Load() => VmdMotion.Load(Path, FramesPerSecond, FovMod);
    }

    internal sealed record ModelSource(string Path, float? Height = null)
    {
        public MmdModelReference Read() => Height.HasValue ? MmdModelReference.FromHeight(Height.Value) :
            MmdModelReference.FromPath(Path);
    }

    public readonly string Source, Directory;
    public readonly bool IsTextFile;
    public readonly Dictionary<string, VmdFile> Vmd = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, ModelSource> Models = new(StringComparer.OrdinalIgnoreCase);
    public string Music { get; private set; }
    public bool HasExplicitMotions { get; private set; }

    private SongFiles(string source, bool textFile)
    {
        Source = Path.GetFullPath(source);
        IsTextFile = textFile;
        Directory = textFile ? Path.GetDirectoryName(Source) : Source;
    }

    public static SongFiles Read(string source)
    {
        var result = new SongFiles(source, File.Exists(source));
        if (!result.IsTextFile)
        {
            // Preserve the established filename-tag priority within each role.
            foreach (var file in System.IO.Directory.EnumerateFiles(result.Directory, "*.vmd")
                .Select(path => (Name: VmdMotion.ParseFileName(path), Path: path))
                .OrderByDescending(f => f.Name.FovMod)
                .ThenByDescending(f => f.Name.RateTagged)
                .ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
                .DistinctBy(f => f.Name.Stem, StringComparer.OrdinalIgnoreCase))
                result.Vmd.Add(file.Name.Stem, new VmdFile(file.Path));
            result.Music = MusicFileNames.Select(name => Path.Combine(result.Directory, name)).FirstOrDefault(File.Exists);
        }
        string manifest = result.IsTextFile ? result.Source : Path.Combine(result.Directory, "path.txt");
        if (result.IsTextFile || File.Exists(manifest)) result.ReadManifest(manifest);
        return result;
    }

    private void ReadManifest(string manifest)
    {
        int lineNumber = 0;
        foreach (string original in File.ReadLines(manifest))
        {
            lineNumber++;
            string line = original.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            InvalidDataException Error(string detail) => new($"{manifest}:{lineNumber}: {detail}");
            int equals = line.IndexOf('=');
            if (equals <= 0) throw Error("Expected role = path | optional tags.");
            string role = line[..equals].Trim().ToLowerInvariant();
            string[] fields = line[(equals + 1)..].Split('|');
            string value = fields[0].Trim();
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"') value = value[1..^1];
            if (string.IsNullOrWhiteSpace(value)) throw Error("File path or model height is empty.");
            double? fps = null;
            bool? fovMod = null;
            foreach (string tag in fields.Skip(1).SelectMany(f => f.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries)))
            {
                if (tag.Equals("FOVMOD", StringComparison.OrdinalIgnoreCase)) fovMod = true;
                else if (tag.EndsWith("FPS", StringComparison.OrdinalIgnoreCase) &&
                    double.TryParse(tag[..^3], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double rate) &&
                    double.IsFinite(rate) && rate > 0) fps = rate;
                else throw Error("Unknown tag: " + tag + ". Use e.g. 60FPS or FOVMOD.");
            }
            if (role == "music") Music = Path.GetFullPath(value, Directory);
            else if (IsNumberedRole(role, "model"))
            {
                if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float height))
                {
                    // This is the scale divisor, with the same requirement as a model's neck height.
                    if (!float.IsFinite(height) || height <= 0)
                        throw Error("Model reference height must be finite and greater than zero.");
                    Models[role] = new ModelSource(null, height);
                }
                else Models[role] = new ModelSource(Path.GetFullPath(value, Directory));
            }
            else if (role == "camera" || IsNumberedRole(role, "motion") ||
                IsNumberedRole(role, "face") || IsNumberedRole(role, "lips"))
            {
                Vmd[role] = new VmdFile(Path.GetFullPath(value, Directory), fps, fovMod);
                HasExplicitMotions |= IsPartName(role);
            }
            else throw Error("Unknown role: " + role + ". Use motion, face, lips, camera, music, model, or a numbered performer role.");
        }
    }

    private static bool IsNumberedRole(string name, string role) => name.Equals(role, StringComparison.OrdinalIgnoreCase) ||
        (name.StartsWith(role, StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(name.Substring(role.Length).TrimStart('_', '-', ' '), out _));

    internal static bool IsPartName(string name) => IsNumberedRole(name, "motion") ||
        (!name.Equals("model", StringComparison.OrdinalIgnoreCase) && IsNumberedRole(name, "model"));
}
