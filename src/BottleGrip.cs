using UnityEngine;

namespace ALMMD;

internal sealed class BottleGrip
{
    // The 15 finger rotations are constant throughout AL's al_f_act_00_20_M drink clip.
    // Left-hand values mirror the right-hand rotation deltas in wrist space,
    // expressed in each left finger's native bind frame.
    private static readonly (string Name, Quaternion Right, Quaternion Left)[] Pose =
    {
        ("thumb01", new(-0.00011124f, 0.3215639f, 0.83520478f, 0.44612741f), new(-0.4461274f, 0.83520476f, -0.32156389f, -0.00011124f)),
        ("thumb02", new(0.07408857f, -0.0246931f, -0.11692757f, 0.99006522f), new(0.07408857f, -0.0246931f, -0.11692757f, 0.99006519f)),
        ("thumb03", new(0f, 0f, 0.15655635f, 0.98766905f), new(0f, 0f, 0.15655635f, 0.98766903f)),
        ("index01", new(0.08972645f, 0.99072814f, -0.01789631f, -0.10043251f), new(-0.10043251f, 0.01789631f, 0.99072812f, -0.08972645f)),
        ("index02", new(0f, 0f, 0.24973272f, 0.96831483f), new(0f, 0f, 0.24973271f, 0.96831481f)),
        ("index03", new(0f, 0f, 0.29244655f, 0.9562819f), new(0f, 0f, 0.29244654f, 0.95628187f)),
        ("middle01", new(0.19094272f, 0.97810876f, -0.04510562f, -0.0693517f), new(-0.0693517f, 0.04510562f, 0.97810874f, -0.19094271f)),
        ("middle02", new(-0.00000021f, -0.00000071f, 0.27717665f, 0.96081901f), new(-0.00000041f, 0f, 0.27717664f, 0.96081898f)),
        ("middle03", new(0f, 0f, 0.20468546f, 0.97882777f), new(-0.0000003f, 0f, 0.20468547f, 0.9788278f)),
        ("ring01", new(0.18078777f, 0.97934949f, -0.07929475f, -0.04362005f), new(-0.04259288f, 0.07948855f, 0.97936783f, -0.18084818f)),
        ("ring02", new(0f, 0f, 0.26847401f, 0.96328694f), new(0.00055681f, -0.00000007f, 0.26847343f, 0.96328693f)),
        ("ring03", new(0f, 0f, 0.20451532f, 0.97886342f), new(0.00042416f, -0.00000006f, 0.20451487f, 0.97886336f)),
        ("little01", new(0.09928192f, 0.98166692f, -0.12293416f, -0.10658497f), new(-0.10658497f, 0.12293415f, 0.98166692f, -0.09928192f)),
        ("little02", new(0f, 0f, 0.25830707f, 0.9660629f), new(0f, 0f, 0.25830706f, 0.96606287f)),
        ("little03", new(0f, 0f, 0.24189232f, 0.97030312f), new(0f, 0f, 0.24189232f, 0.9703031f)),
    };

    private readonly List<(Transform Bone, Quaternion Original, Quaternion Held)> joints = new(Pose.Length);
    public Transform Wrist { get; }

    public BottleGrip(Transform wrist, bool left)
    {
        Wrist = wrist;
        var bones = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (var bone in wrist.GetComponentsInChildren<Transform>(true)) bones.TryAdd(bone.name, bone);
        string side = left ? "_L" : "_R";
        foreach (var joint in Pose)
            if (bones.TryGetValue("cf_j_" + joint.Name + side, out var bone))
                joints.Add((bone, bone.localRotation, left ? joint.Left : joint.Right));
    }

    public void Apply()
    {
        foreach (var joint in joints)
            if (joint.Bone) joint.Bone.localRotation = joint.Held;
    }

    public void Restore()
    {
        foreach (var joint in joints)
            if (joint.Bone) joint.Bone.localRotation = joint.Original;
    }
}
