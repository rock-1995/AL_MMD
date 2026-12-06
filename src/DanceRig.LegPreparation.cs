using UnityEngine;

namespace ALMMD;

public sealed partial class DanceRig
{
    private struct LegPose
    {
        public Quaternion Hip, Knee, Ankle, Toe;
        public Vector3 KneePosition, AnklePosition, ToePosition;
        public byte IkState;
    }

    private void BeginLegPreprocessing(Leg leg)
    {
        if (!leg.HasIk) return;
        leg.Prepared = new LegPose[sampleCount];
        Vector3 restToe = nodes[leg.Toe].RestPosition - nodes[leg.Ankle].RestPosition;
        leg.ToeBasisInverse = restToe.sqrMagnitude > .000001f
            ? Quaternion.Inverse(Quaternion.LookRotation(restToe, Vector3.up)) : Quaternion.identity;
        leg.UpperBasisInverse = Quaternion.Inverse(Quaternion.LookRotation(
            nodes[leg.Knee].RestPosition - nodes[leg.Hip].RestPosition, Vector3.right));
        leg.LowerBasisInverse = Quaternion.Inverse(Quaternion.LookRotation(
            nodes[leg.Ankle].RestPosition - nodes[leg.Knee].RestPosition, Vector3.right));
    }

    private static byte LegIkState(Leg leg, float frame) => (byte)(
        (leg.Enabled == null || leg.Enabled.Sample(frame) ? 1 : 0) |
        (leg.HasToeIk && (leg.ToeEnabled == null || leg.ToeEnabled.Sample(frame)) ? 2 : 0));

    private void CaptureLeg(Leg leg, float frame)
    {
        if (leg.Prepared == null) return;
        leg.Prepared[sampleIndex] = new LegPose {
            Hip = nodes[leg.Hip].Rotation,
            Knee = Quaternion.Inverse(nodes[leg.Hip].Rotation) * nodes[leg.Knee].Rotation,
            Ankle = nodes[leg.Ankle].Rotation, Toe = nodes[leg.Toe].Rotation,
            KneePosition = nodes[leg.Knee].Position, AnklePosition = nodes[leg.Ankle].Position,
            ToePosition = nodes[leg.Toe].Position, IkState = LegIkState(leg, frame)
        };
    }

    private void ApplyPreparedLeg(Leg leg, float frame)
    {
        if (leg.Prepared == null) return;
        float at = Mathf.Clamp(frame / PreparedTwists.FrameStep, 0f, leg.Prepared.Length - 1);
        int i = (int)at, j = Math.Min(i + 1, leg.Prepared.Length - 1);
        ref readonly LegPose a = ref leg.Prepared[i];
        ref readonly LegPose b = ref leg.Prepared[j];
        // IK switches are steps on integer VMD frames, all present on this grid.
        // Do not blend a future switch into the preceding interval.
        float t = a.IkState == b.IkState ? at - i : 0f;
        nodes[leg.Hip].Rotation = Quaternion.SlerpUnclamped(a.Hip, b.Hip, t);
        // Interpolate the knee relative to its thigh. Independent world-space
        // blends can change the bend when the whole knee plane turns quickly.
        nodes[leg.Knee].Rotation = nodes[leg.Hip].Rotation * Quaternion.SlerpUnclamped(a.Knee, b.Knee, t);
        nodes[leg.Ankle].Rotation = Quaternion.SlerpUnclamped(a.Ankle, b.Ankle, t);
        nodes[leg.Toe].Rotation = Quaternion.SlerpUnclamped(a.Toe, b.Toe, t);
        nodes[leg.Knee].Position = Vector3.LerpUnclamped(a.KneePosition, b.KneePosition, t);
        nodes[leg.Ankle].Position = Vector3.LerpUnclamped(a.AnklePosition, b.AnklePosition, t);
        nodes[leg.Toe].Position = Vector3.LerpUnclamped(a.ToePosition, b.ToePosition, t);
    }

    // This solver runs in the existing preprocessing pass, before helper curves
    // are derived, so the main joints and skin/cloth support share the same pose.
    private void SolveLeg(Leg leg, float frame)
    {
        if (!leg.HasIk || (leg.Enabled != null && !leg.Enabled.Sample(frame))) return;
        Node hip = nodes[leg.Hip], knee = nodes[leg.Knee], ankle = nodes[leg.Ankle];
        Node ik = nodes[leg.Ik], toe = nodes[leg.Toe];
        Quaternion ankleLocal = Quaternion.Inverse(knee.Rotation) * ankle.Rotation;
        Vector3 delta = ik.Position - hip.Position;
        float distance = delta.magnitude;
        if (distance < 0.00001f) return;
        Vector3 direction = delta / distance;
        float a = leg.UpperLength, b = leg.LowerLength;
        float length = a + b;
        // VMD has no source bind skeleton. Map only the final 3% of reach to
        // this body's measured leg length, with continuous distance/derivative.
        // Deep bends stay unchanged; no temporal filtering or song calibration.
        float soft = length * .03f;
        float reach = distance <= length - soft ? distance :
            length - soft * Mathf.Exp((length - soft - distance) / soft);
        reach = Mathf.Clamp(reach, Mathf.Abs(a - b) + length * 1e-6f, length * (1f - 1e-6f));
        float along = (a * a - b * b + reach * reach) / (2f * reach);
        float bend = Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
        bool toeEnabled = leg.HasToeIk && (leg.ToeEnabled == null || leg.ToeEnabled.Sample(frame));
        Vector3 upperFk = knee.Position - hip.Position;
        Vector3 lowerFk = ankle.Position - knee.Position;
        Vector3 fkReach = ankle.Position - hip.Position;
        // A collapsed FK segment supplies no orientation frame for retargeting.
        bool baked = toeEnabled && leg.SourceToeDirection.HasValue && upperFk.sqrMagnitude > 1e-10f &&
            lowerFk.sqrMagnitude > 1e-10f && fkReach.sqrMagnitude > 1e-10f;
        Quaternion carry = Quaternion.identity;
        Vector3 normal = ControllerKneePole(hip.Rotation, upperFk.normalized, direction).normalized;
        if (baked)
        {
            carry = AlignToReach(fkReach.normalized, direction, hip.Rotation);
            Vector3 offset = Vector3.ProjectOnPlane(carry * upperFk, direction);
            // The FK knee supplies its sideways offset. If the ankle target
            // requires more bend, add the missing distance towards the front
            // of the thigh. This keeps small off-axis motion at its authored
            // size even while an almost straight knee crosses the reach line.
            float forward = Vector3.Dot(offset, normal);
            float missingSquared = Mathf.Max(0f, bend * bend - offset.sqrMagnitude);
            Vector3 pole = offset + normal * (Mathf.Sqrt(forward * forward + missingSquared) - forward);
            if (pole.sqrMagnitude > 1e-10f) normal = pole.normalized;
        }
        Vector3 kneeTarget = hip.Position + direction * along + normal * bend;
        Vector3 end = hip.Position + direction * reach;
        Vector3 hinge = Vector3.Cross(normal, direction);
        Quaternion upperBasis = leg.UpperBasisInverse, lowerBasis = leg.LowerBasisInverse;
        if (baked)
        {
            // Carry thigh and shin together, then bend both about the same
            // hinge. The original FK frames retain the roll around each bone.
            upperBasis = Quaternion.Inverse(Quaternion.LookRotation(carry * upperFk, hinge)) * carry * hip.Rotation;
            lowerBasis = Quaternion.Inverse(Quaternion.LookRotation(carry * lowerFk, hinge)) * carry * knee.Rotation;
        }
        hip.Rotation = Quaternion.LookRotation(kneeTarget - hip.Position, hinge) * upperBasis;
        knee.Rotation = Quaternion.LookRotation(end - kneeTarget, hinge) * lowerBasis;
        knee.Position = kneeTarget;
        ankle.Position = end;
        Vector3 restToe = toe.RestPosition - ankle.RestPosition;
        if (baked)
        {
            // Both rotations act on the source lever. Apply only the toe aim
            // correction to the original world FK foot; its bank is already authored.
            Vector3 sourceToe = leg.SourceToeDirection.Value;
            ankle.Rotation = Quaternion.FromToRotation(ankle.Rotation * sourceToe, ik.Rotation * sourceToe) * ankle.Rotation;
        }
        else
        {
            ankle.Rotation = knee.Rotation * ankleLocal;
            if (toeEnabled) AimControllerFoot(leg, ankle, ik, restToe);
        }
        toe.Position = ankle.Position + ankle.Rotation * restToe;
        BoneTrack toeTrack = toe.RotationOverride ?? toe.Track;
        Quaternion toeLocal = toeTrack != null ? ConvertRotation(toeTrack.Sample(frame).Rotation) : Quaternion.identity;
        toe.Rotation = ankle.Rotation * toeLocal;
    }

    private static Quaternion AlignToReach(Vector3 from, Vector3 direction, Quaternion thigh) =>
        Vector3.Dot(from, direction) < -.999999f
            ? Quaternion.AngleAxis(180f, Vector3.ProjectOnPlane(thigh * Vector3.right, from))
            : Quaternion.FromToRotation(from, direction);

    private static Vector3 ControllerKneePole(Quaternion thigh, Vector3 from, Vector3 direction)
    {
        Quaternion align = AlignToReach(from, direction, thigh);
        Vector3 pole = align * (thigh * Vector3.forward);
        Vector3 normal = pole - direction * Vector3.Dot(pole, direction);
        if (normal.sqrMagnitude < .000001f)
        {
            pole = thigh * Vector3.up;
            normal = pole - direction * Vector3.Dot(pole, direction);
        }
        return normal;
    }

    private void AimControllerFoot(Leg leg, Node ankle, Node ik, Vector3 restToe)
    {
        Quaternion footReference = ankle.Rotation;
        // Keep the control-pair lever independent of an unreachable ankle.
        Vector3 target = nodes[leg.ToeIk].Position - ik.Position;
        if (!(target.sqrMagnitude > .000001f && restToe.sqrMagnitude > .000001f)) return;
        // Resolve the toe direction and sole normal together.
        Vector3 up = Vector3.ProjectOnPlane(footReference * Vector3.up, target);
        float strength = up.sqrMagnitude;
        if (strength < 1f)
        {
            // Near parallelism, carry the FK sole through the toe swing and
            // weight the projected up axis by its conditioning.
            Quaternion swing = Quaternion.FromToRotation(footReference * restToe, target);
            Vector3 carried = Vector3.ProjectOnPlane(swing * (footReference * Vector3.up), target).normalized;
            Vector3 forward = target.normalized;
            float angle = Mathf.Atan2(Vector3.Dot(forward, Vector3.Cross(carried, up)),
                Vector3.Dot(carried, up)) * Mathf.Rad2Deg;
            up = Quaternion.AngleAxis(angle * strength, forward) * carried;
        }
        ankle.Rotation = Quaternion.LookRotation(target, up) * leg.ToeBasisInverse;
        // These controller-driven clips supply their bank relative to the root.
        Quaternion control = Quaternion.Inverse(nodes[0].Rotation) * ik.Rotation;
        float bank = Mathf.Asin(Mathf.Clamp((control * Vector3.right).y, -1f, 1f)) * Mathf.Rad2Deg;
        ankle.Rotation = Quaternion.AngleAxis(bank, target) * ankle.Rotation;
    }

}
