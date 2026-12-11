using System.Text;
using System.Numerics;

namespace ALMMD;

// Model-space rest coordinates only. No meshes, textures, Unity objects, or
// motion-dependent estimates are loaded into the player by this reader.
internal sealed class MmdModelReference
{
    public const float LegacyHeadHeight = 18f;
    public const string DefaultModelPath = @"E:\mmd\CHARA MODEL\Project SEKAI 初音ミク\21_0001.pmx";
    public static string FallbackModelPath { get; set; } = DefaultModelPath;
    public string Path { get; private init; }
    public string ModelName { get; private init; }
    public string Format { get; private init; }
    public float? TorsoHeight { get; private init; }
    public MmdSkeletonReference Skeleton { get; private init; }
    public string Error { get; private init; }

    public static MmdModelReference ForMotion(string directory, string motionName)
    {
        string path = new[] { ".pmx", ".pmd" }.Select(extension =>
            System.IO.Path.Combine(directory, motionName + extension)).FirstOrDefault(File.Exists);
        return FromPath(path);
    }

    public static MmdModelReference FromPath(string path)
    {
        if (path == null) return new();
        try { return Read(path); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or
            UnauthorizedAccessException or DecoderFallbackException or OverflowException)
        { return new() { Path = path, Error = ex.Message }; }
    }

    public static MmdModelReference FromHeight(float height) => new() { TorsoHeight = height, Format = "Height" };

    public static float Scale(float alReferenceHeight, float? sourceTorsoHeight, float shoeLift = 0f)
        => (alReferenceHeight + shoeLift) / (sourceTorsoHeight ?? LegacyHeadHeight);

    public static MmdModelReference Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        var parser = new Reader(reader);
        byte[] signature = parser.Bytes(4);
        stream.Position = 0;
        (string Name, string Format, float? Neck) model;
        if (signature.SequenceEqual(new byte[] { 0x50, 0x4d, 0x58, 0x20 })) model = parser.Pmx();
        else if (signature[0] == 0x50 && signature[1] == 0x6d && signature[2] == 0x64) model = parser.Pmd();
        else throw new InvalidDataException("Expected a PMX or PMD model.");
        if (!model.Neck.HasValue) throw new InvalidDataException("The model has no neck-root bone named 首.");
        float height = model.Neck.Value;
        if (!float.IsFinite(height) || height <= 0)
            throw new InvalidDataException("The model's 首 rest height must be finite and above its origin.");
        // PMX/PMD bone positions are absolute model-space rest coordinates.
        // Do not subtract the center or the all-parent bone: camera coordinates
        // share the model origin, not those animation pivots.
        return new() { Path = path, ModelName = model.Name, Format = model.Format, TorsoHeight = height,
            Skeleton = new MmdSkeletonReference(parser.Bones.ToArray()) };
    }

    private sealed class Reader
    {
        private readonly BinaryReader reader;
        private Stream Stream => reader.BaseStream;
        private long Remaining => Stream.Length - Stream.Position;
        private Encoding encoding;
        public readonly List<ModelBone> Bones = new();
        public Reader(BinaryReader reader) { this.reader = reader; }
        public byte[] Bytes(int count)
        {
            if (count < 0 || count > Remaining) throw new EndOfStreamException("Truncated model section.");
            byte[] data = reader.ReadBytes(count);
            if (data.Length != count) throw new EndOfStreamException("Truncated model section.");
            return data;
        }
        private void Skip(long count)
        {
            if (count < 0 || count > Remaining) throw new EndOfStreamException("Truncated model section.");
            Stream.Seek(count, SeekOrigin.Current);
        }
        private int Count(int minimumRecordBytes)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > Remaining / minimumRecordBytes)
                throw new InvalidDataException("Model section count exceeds the remaining file data.");
            return count;
        }
        private string Text() => encoding.GetString(Bytes(reader.ReadInt32()));
        private static bool IsNeck(string name) => name == "首" || name.Equals("neck", StringComparison.OrdinalIgnoreCase);
        private static int IndexSize(byte size) => size is 1 or 2 or 4 ? size :
            throw new InvalidDataException("Unsupported PMX index width.");
        private Vector3 ReadPosition() => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        private int ReadIndex(int size) => size switch { 1 => reader.ReadSByte(), 2 => reader.ReadInt16(), _ => reader.ReadInt32() };

        public (string, string, float?) Pmx()
        {
            Skip(4);
            float version = reader.ReadSingle();
            if (version != 2.0f && version != 2.1f) throw new InvalidDataException("Expected PMX 2.0 or 2.1.");
            byte[] header = Bytes(reader.ReadByte());
            if (header.Length < 8) throw new InvalidDataException("Incomplete PMX globals.");
            encoding = header[0] switch {
                0 => new UnicodeEncoding(false, false, true),
                1 => new UTF8Encoding(false, true),
                _ => throw new InvalidDataException("Unsupported PMX text encoding.")
            };
            int uv = header[1];
            if (uv > 4) throw new InvalidDataException("Invalid PMX additional-UV count.");
            int vertexIndex = IndexSize(header[2]), textureIndex = IndexSize(header[3]);
            IndexSize(header[4]); int boneIndex = IndexSize(header[5]);
            IndexSize(header[6]); IndexSize(header[7]);
            string name = Text(); Text(); Text(); Text();
            int vertices = Count(37 + 16 * uv + boneIndex);
            for (int i = 0; i < vertices; i++)
            {
                Skip(32 + 16 * uv);
                byte kind = reader.ReadByte();
                int weightBytes = kind switch {
                    0 => boneIndex,
                    1 => 2 * boneIndex + 4,
                    2 => 4 * boneIndex + 16,
                    3 => 2 * boneIndex + 40,
                    4 when version == 2.1f => 4 * boneIndex + 16,
                    _ => throw new InvalidDataException("Unsupported PMX vertex deformation type.")
                };
                Skip(weightBytes + 4); // deformation and edge scale
            }
            int surfaces = Count(vertexIndex); Skip((long)surfaces * vertexIndex);
            int textures = Count(4); for (int i = 0; i < textures; i++) Text();
            int materials = Count(84 + 2 * textureIndex);
            for (int i = 0; i < materials; i++)
            {
                Text(); Text(); Skip(65 + 2 * textureIndex + 1);
                byte sharedToon = reader.ReadByte();
                if (sharedToon > 1) throw new InvalidDataException("Invalid PMX toon-sharing flag.");
                Skip(sharedToon == 1 ? 1 : textureIndex); Text(); Skip(4);
            }
            int bones = Count(26 + 2 * boneIndex);
            float? japanese = null, english = null;
            for (int i = 0; i < bones; i++)
            {
                string boneName = Text(), englishName = Text(); Vector3 position = ReadPosition(); float y = position.Y;
                if (boneName == "首") japanese = y;
                else if (IsNeck(boneName) || IsNeck(englishName)) english = y;
                int parent = ReadIndex(boneIndex); Skip(4); ushort flags = reader.ReadUInt16();
                var bone = new ModelBone { Name = boneName, Position = position, Parent = parent, Flags = flags };
                Skip((flags & 1) != 0 ? boneIndex : 12);
                if ((flags & 0x300) != 0) { bone.AppendParent = ReadIndex(boneIndex); bone.AppendRatio = reader.ReadSingle(); }
                Bones.Add(bone);
                if ((flags & 0x400) != 0) Skip(12); // fixed axis
                if ((flags & 0x800) != 0) Skip(24); // local coordinate axes
                if ((flags & 0x2000) != 0) Skip(4); // external parent key
                if ((flags & 0x20) != 0)
                {
                    Skip(boneIndex + 8); int links = Count(boneIndex + 1);
                    for (int link = 0; link < links; link++)
                    {
                        Skip(boneIndex); byte limited = reader.ReadByte();
                        if (limited > 1) throw new InvalidDataException("Invalid PMX IK-limit flag.");
                        if (limited != 0) Skip(24);
                    }
                }
            }
            return (name, version == 2.1f ? "PMX 2.1" : "PMX 2.0", japanese ?? english);
        }

        public (string, string, float?) Pmd()
        {
            Skip(3);
            if (reader.ReadSingle() != 1f) throw new InvalidDataException("Expected PMD 1.0.");
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            encoding = Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            string FixedText(int length)
            { byte[] data = Bytes(length); int end = Array.IndexOf(data, (byte)0); return encoding.GetString(data, 0, end < 0 ? data.Length : end); }
            string name = FixedText(20); Skip(256);
            int vertices = Count(38); Skip((long)vertices * 38);
            int indices = Count(2); Skip((long)indices * 2);
            int materials = Count(70); Skip((long)materials * 70);
            int bones = reader.ReadUInt16(); float? japanese = null, english = null;
            for (int i = 0; i < bones; i++)
            {
                string boneName = FixedText(20); int parent = reader.ReadUInt16(); Skip(5);
                Vector3 position = ReadPosition(); float y = position.Y;
                Bones.Add(new ModelBone { Name = boneName, Position = position, Parent = parent == 65535 ? -1 : parent });
                if (boneName == "首") japanese = y;
                else if (IsNeck(boneName)) english = y;
            }
            return (name, "PMD 1.0", japanese ?? english);
        }
    }
}
