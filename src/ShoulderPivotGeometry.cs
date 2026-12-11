using System.Numerics;

namespace ALMMD;

internal static class ShoulderPivotGeometry
{
    // Fit the source arm-root displacement to the target's rigid clavicle.
    // This is the closest reachable point on its sphere, retaining source twist.
    // The target length stays exact. There is no angle cap or fixed angular gain.
    internal static Quaternion Rotation(Vector3 nativeLever, Vector3 sourceLever, Vector3 displacement, Quaternion authored)
    {
        Vector3 desired = nativeLever + displacement;
        Vector3 axis = Vector3.Normalize(nativeLever), sourceAxis = Vector3.Normalize(sourceLever);
        float twistSine = Vector3.Dot(new Vector3(authored.X, authored.Y, authored.Z), sourceAxis);
        float norm = MathF.Sqrt(twistSine * twistSine + authored.W * authored.W);
        Quaternion twist = norm > 1e-8f ? new Quaternion(axis * (twistSine / norm), authored.W / norm) : Quaternion.Identity;
        // Zero reach has no preferred direction; keep the existing axis there.
        Vector3 direction = desired.LengthSquared() > 1e-12f ? Vector3.Normalize(desired) : axis;
        Vector3 cross = Vector3.Cross(axis, direction); float dot = Vector3.Dot(axis, direction);
        Quaternion swing; float sine = cross.Length();
        if (sine > 1e-8f) swing = Quaternion.CreateFromAxisAngle(cross / sine, MathF.Atan2(sine, dot));
        else if (dot < 0)
        {
            Vector3 perpendicular = new Vector3(authored.X, authored.Y, authored.Z);
            perpendicular -= axis * Vector3.Dot(perpendicular, axis);
            if (perpendicular.LengthSquared() <= 1e-12f)
                perpendicular = Vector3.Cross(axis, MathF.Abs(axis.Y) < .9f ? Vector3.UnitY : Vector3.UnitZ);
            swing = new Quaternion(Vector3.Normalize(perpendicular), 0);
        }
        else swing = Quaternion.Identity;
        return Quaternion.Normalize(swing * twist);
    }
}
