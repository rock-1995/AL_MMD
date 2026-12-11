using UnityEngine;

namespace ALMMD;

public sealed partial class DanceRig
{
    // VMD stores animated deltas, not the source model's bind pose. The generic
    // MMD reference has lowered arms; AL's measured native bind is a T pose.
    // The generic basis remains the established finger-motion convention and
    // a last resort when both the selected model and configured fallback fail.
    private const float MmdArmRestDown = 35f;

    private void CalibrateArmReferencePose()
    {
        foreach (string jp in new[] { "左", "右" })
        {
            int arm = nodeNames[jp + "腕"], elbow = nodeNames[jp + "ひじ"];
            int hand = nodeNames[jp + "手首"], middle = nodeNames[jp + "中指１"];
            float side = jp == "左" ? -1f : 1f;
            Vector3 sourceAxis = new(side * Mathf.Cos(MmdArmRestDown * Mathf.Deg2Rad),
                -Mathf.Sin(MmdArmRestDown * Mathf.Deg2Rad), 0f);
            var reference = jp == "左" ? sourceSkeleton?.Left : sourceSkeleton?.Right;
            Quaternion upperBasis = Quaternion.FromToRotation(
                nodes[elbow].RestPosition - nodes[arm].RestPosition,
                reference != null ? ConvertPosition(reference.Elbow - reference.Arm) : sourceAxis);
            Quaternion lowerBasis = Quaternion.FromToRotation(
                nodes[hand].RestPosition - nodes[elbow].RestPosition,
                reference != null ? ConvertPosition(reference.Wrist - reference.Elbow) : sourceAxis);
            Quaternion handBasis = Quaternion.FromToRotation(
                nodes[middle].RestPosition - nodes[hand].RestPosition, sourceAxis);
            // Fix the palm's second axis too. In the common MMD reference the
            // little-finger side is +Z; ConvertPosition turns that into AL -Z.
            Vector3 across = nodes[nodeNames[jp + "小指１"]].RestPosition -
                nodes[nodeNames[jp + "人指１"]].RestPosition;
            Vector3 width = Vector3.ProjectOnPlane(handBasis * across, sourceAxis);
            handBasis = Quaternion.FromToRotation(width, Vector3.forward * -1f) * handBasis;
            Quaternion genericHandBasis = handBasis;
            if (reference?.Middle.HasValue == true && reference.Index.HasValue && reference.Little.HasValue)
            {
                Vector3 forward = ConvertPosition(reference.Middle.Value - reference.Wrist);
                Vector3 sourceWidth = Vector3.ProjectOnPlane(ConvertPosition(reference.Little.Value - reference.Index.Value), forward);
                if (forward.sqrMagnitude > 1e-12f && sourceWidth.sqrMagnitude > 1e-12f)
                {
                    handBasis = Quaternion.FromToRotation(nodes[middle].RestPosition - nodes[hand].RestPosition, forward);
                    width = Vector3.ProjectOnPlane(handBasis * across, forward);
                    handBasis = Quaternion.FromToRotation(width, sourceWidth) * handBasis;
                }
            }

            var bases = new Dictionary<int, Quaternion> {
                [arm] = upperBasis, [nodeNames[jp + "腕捩"]] = upperBasis,
                [elbow] = lowerBasis, [nodeNames[jp + "手捩"]] = lowerBasis,
                [hand] = handBasis
            };
            // The open-hand bind receives the same palm basis once. The four
            // fingers' motion axes are calibrated separately below; AL's bind
            // has finger-specific splay/roll, unlike the common MMD hand.
            for (int i = hand + 1; i < nodes.Count; ++i)
                if (bases.ContainsKey(nodes[i].Parent)) bases[i] = handBasis;
            foreach (var entry in bases)
                nodes[entry.Key].RestRotation = entry.Value * nodes[entry.Key].RestRotation;
            foreach (var n in nodes)
                if (bases.TryGetValue(n.Parent, out var parentBasis)) n.Offset = parentBasis * n.Offset;

            // MMD's four fingers curl about model Z (mirrored on the right).
            // In AL, flexion is each joint's local +Z, including its bind splay.
            // Map the whole source frame into that joint, not only the palm:
            // otherwise a large curl acquires a twist around the finger shaft.
            Vector3 curlAxis = Vector3.forward * -side;
            Vector3 fingerAxis = sourceAxis * -side; // native +X points inward on R
            Quaternion sourceFingerFrame = Quaternion.LookRotation(curlAxis, Vector3.Cross(curlAxis, fingerAxis));
            foreach (string finger in new[] { "人指", "中指", "薬指", "小指" })
                foreach (char joint in "１２３")
                {
                    Node n = nodes[nodeNames[jp + finger + joint]];
                    n.MotionBasis = n.RestRotation * Quaternion.Inverse(sourceFingerFrame);
                }
            // Preserve the confirmed thumb opposition mapping when the model
            // changes the palm's rest orientation. Four-finger local motion
            // above likewise retains the 0.4.25.3 convention exactly.
            foreach (char joint in "０１２")
                nodes[nodeNames[jp + "親指" + joint]].MotionBasis = handBasis * Quaternion.Inverse(genericHandBasis);
        }
        // Arm rest correction leaves the clavicle fit, torso, pelvis and leg/IK
        // hierarchy intact.
    }
}
