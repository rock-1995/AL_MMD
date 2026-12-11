using System.Numerics;
using System.Text;

namespace ALMMD;

// Rest geometry and the shoulder ancestry only; model meshes are never loaded.
public sealed class MmdSkeletonReference
{
    internal readonly ArmReference Left, Right;
    internal MmdSkeletonReference(ModelBone[] bones)
    { Left = ArmReference.Create(bones, "左"); Right = ArmReference.Create(bones, "右"); }
    internal MmdSkeletonReference(ArmReference left, ArmReference right) { Left = left; Right = right; }
    internal bool Complete => Left != null && Right != null;
}

internal sealed class ModelBone
{
    public string Name;
    public Vector3 Position;
    public int Parent = -1, AppendParent = -1;
    public ushort Flags;
    public float AppendRatio;
}

internal sealed class ArmReference
{
    public Vector3 Shoulder, Arm, Elbow, Wrist;
    public Vector3? Middle, Index, Little;
    public float ArmSpan;
    internal ModelBone[] Bones;
    internal int ArmIndex, ShoulderIndex, TorsoIndex;

    internal static ArmReference Create(ModelBone[] bones, string side)
    {
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < bones.Length; ++i) names.TryAdd(bones[i].Name.Normalize(NormalizationForm.FormKC), i);
        int Find(string name) => names.GetValueOrDefault(name.Normalize(NormalizationForm.FormKC), -1);
        int shoulder = Find(side + "肩"), arm = Find(side + "腕"), elbow = Find(side + "ひじ"), wrist = Find(side + "手首");
        int other = Find((side == "左" ? "右" : "左") + "腕");
        if (shoulder < 0 || arm < 0 || elbow < 0 || wrist < 0 || other < 0) return null;
        Vector3? Optional(string name) { int i = Find(side + name); return i >= 0 ? bones[i].Position : null; }
        var visited = new HashSet<int>(); int torso = bones[shoulder].Parent;
        while (torso >= 0 && torso < bones.Length && !bones[torso].Name.StartsWith("上半身", StringComparison.Ordinal))
        {
            if (!visited.Add(torso)) throw new InvalidDataException("Cycle in the model's shoulder ancestry.");
            torso = bones[torso].Parent;
        }
        float span = Vector3.Distance(bones[arm].Position, bones[other].Position);
        if (span <= 1e-6f || Vector3.DistanceSquared(bones[elbow].Position, bones[arm].Position) <= 1e-12f ||
            Vector3.DistanceSquared(bones[wrist].Position, bones[elbow].Position) <= 1e-12f) return null;
        return new ArmReference { Bones = bones, ArmIndex = arm, ShoulderIndex = shoulder, TorsoIndex = torso,
            Shoulder = bones[shoulder].Position, Arm = bones[arm].Position, Elbow = bones[elbow].Position, Wrist = bones[wrist].Position,
            Middle = Optional("中指1"), Index = Optional("人指1"), Little = Optional("小指1"), ArmSpan = span };
    }
}

// Samples the actual chain above the upper arm, including shoulder P/C and its
// inverse append rotation. Body/root motion is supplied by DanceRig exactly once.
internal sealed class MmdShoulderMotion
{
    private sealed class Link
    {
        public ModelBone Bone;
        public BoneTrack Track;
        public int Parent = -1, Append = -1, Stamp;
        public Vector3 Translation;
        public Quaternion Local = Quaternion.Identity, World = Quaternion.Identity;
        public Vector3 Position;
    }
    private readonly List<Link> links = new();
    private readonly Dictionary<int, int> indices = new();
    private readonly ArmReference reference;
    private readonly VmdMotion motion;
    private readonly int arm, shoulder;
    private int stamp;
    public Vector3 ArmDisplacement { get; private set; }
    public Quaternion ArmParentRotation { get; private set; }
    public Quaternion ShoulderRotation { get; private set; }

    public MmdShoulderMotion(ArmReference reference, VmdMotion motion)
    {
        this.reference = reference; this.motion = motion;
        arm = Add(reference.ArmIndex, new HashSet<int>());
        shoulder = Add(reference.ShoulderIndex, new HashSet<int>());
    }

    private int Add(int index, HashSet<int> visiting)
    {
        if (index < 0 || index == reference.TorsoIndex) return -1;
        if (index >= reference.Bones.Length) throw new InvalidDataException("Invalid shoulder parent bone index.");
        if (!visiting.Add(index)) throw new InvalidDataException("Cycle in the model's shoulder dependencies.");
        if (indices.TryGetValue(index, out int existing)) { visiting.Remove(index); return existing; }
        var bone = reference.Bones[index];
        motion.Bones.TryGetValue(bone.Name, out var track);
        if (track == null) motion.Bones.TryGetValue(bone.Name.Normalize(NormalizationForm.FormKC), out track);
        int parent = Add(bone.Parent, visiting);
        int append = (bone.Flags & 0x300) != 0 ? Add(bone.AppendParent, visiting) : -1;
        int result = links.Count;
        links.Add(new Link { Bone = bone, Track = track, Parent = parent, Append = append });
        indices.Add(index, result); visiting.Remove(index); return result;
    }

    public void Sample(float frame)
    {
        ++stamp;
        SampleLink(arm, frame);
        Link end = links[arm], clavicle = links[shoulder];
        ArmParentRotation = end.Parent >= 0 ? links[end.Parent].World : Quaternion.Identity;
        // Include translations in the same geometric fit as rotations. The
        // target clavicle stays connected; no second arm translation is applied.
        ArmDisplacement = end.Position - reference.Arm;
        ShoulderRotation = clavicle.World;
    }

    private void SampleLink(int index, float frame)
    {
        Link link = links[index]; if (link.Stamp == stamp) return;
        if (link.Parent >= 0) SampleLink(link.Parent, frame);
        BonePose pose = link.Track?.Sample(frame) ?? new BonePose(Vector3.Zero, Quaternion.Identity);
        Quaternion rotation = pose.Rotation; Vector3 translation = pose.Position;
        if (link.Append >= 0)
        {
            SampleLink(link.Append, frame); Link donor = links[link.Append];
            var raw = donor.Track?.Sample(frame) ?? new BonePose(Vector3.Zero, Quaternion.Identity);
            bool local = (link.Bone.Flags & 0x80) != 0;
            if ((link.Bone.Flags & 0x100) != 0)
                rotation = Quaternion.Normalize(rotation * Power(local ? raw.Rotation : donor.Local, link.Bone.AppendRatio));
            if ((link.Bone.Flags & 0x200) != 0)
                translation += (local ? raw.Position : donor.Translation) * link.Bone.AppendRatio;
        }
        link.Local = rotation; link.Translation = translation;
        if (link.Parent >= 0)
        {
            Link parent = links[link.Parent];
            link.Position = parent.Position + Vector3.Transform(link.Bone.Position - parent.Bone.Position + translation, parent.World);
            link.World = Quaternion.Normalize(parent.World * rotation);
        }
        else { link.Position = link.Bone.Position + translation; link.World = rotation; }
        link.Stamp = stamp;
    }

    private static Quaternion Power(Quaternion q, float ratio)
    {
        q = Quaternion.Normalize(q); if (q.W < 0) q = -q;
        float sine = MathF.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z);
        if (sine < 1e-8f) return Quaternion.Identity;
        float angle = MathF.Atan2(sine, q.W) * ratio;
        return new Quaternion(new Vector3(q.X, q.Y, q.Z) * (MathF.Sin(angle) / sine), MathF.Cos(angle));
    }
}
