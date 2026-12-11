using UnityEngine;

namespace ALMMD;

public sealed partial class DanceRig
{
    private sealed class ShoulderBinding
    {
        public Vector3 NativeLever, SourceLever;
        public float SourceScale;
        public MmdShoulderMotion Source;
        public BoneTrack ArmTrack;
    }

    private void CalibrateShoulderPivots()
    {
        float targetSpan = Vector3.Distance(nodes[nodeNames["左腕"]].RestPosition, nodes[nodeNames["右腕"]].RestPosition);
        foreach (string side in new[] { "左", "右" })
        {
            var arm = nodes[nodeNames[side + "腕"]];
            var shoulder = nodes[arm.Parent];
            var reference = side == "左" ? sourceSkeleton?.Left : sourceSkeleton?.Right;
            var lever = arm.RestPosition - shoulder.RestPosition;
            shoulder.Shoulder = new ShoulderBinding {
                NativeLever = lever, SourceLever = reference == null ? lever : ConvertPosition(reference.Arm - reference.Shoulder),
                SourceScale = reference == null ? 1f : targetSpan / reference.ArmSpan,
                Source = reference == null ? null : new MmdShoulderMotion(reference, motion), ArmTrack = arm.Track
            };
            // Keep the native clavicle and arm origins connected. No separate
            // arm-root translation fights the skin's clavicle rotation.
        }
    }

    private void SampleShoulder(Node node, float frame, Quaternion authored)
    {
        ShoulderBinding binding = node.Shoulder;
        Quaternion parent = node.Parent >= 0 ? nodes[node.Parent].Rotation : Quaternion.identity;
        Vector3 displacement; Quaternion orientation;
        if (binding.Source != null)
        {
            binding.Source.Sample(frame);
            displacement = ConvertPosition(binding.Source.ArmDisplacement) * binding.SourceScale;
            authored = ConvertRotation(binding.Source.ShoulderRotation);
            orientation = ConvertRotation(binding.Source.ArmParentRotation);
        }
        else
        {
            displacement = authored * binding.NativeLever - binding.NativeLever;
            if (node.Track != null) displacement += ConvertPosition(node.Track.Sample(frame).Position) * UnitScale;
            if (binding.ArmTrack != null) displacement += authored * ConvertPosition(binding.ArmTrack.Sample(frame).Position) * UnitScale;
            orientation = authored;
        }
        var solved = ShoulderPivotGeometry.Rotation(Numeric(binding.NativeLever), Numeric(binding.SourceLever),
            Numeric(displacement), Numeric(authored));
        node.PositionRotation = parent * new Quaternion(solved.X, solved.Y, solved.Z, solved.W);
        // Arm orientation retains the source FK, including shoulder cancellation.
        node.Rotation = parent * orientation;
    }

    private static System.Numerics.Vector3 Numeric(Vector3 v) => new(v.x, v.y, v.z);
}
