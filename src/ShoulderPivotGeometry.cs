using System.Numerics;

namespace ALMMD;

internal static class ShoulderPivotGeometry
{
    // User-approved approximation from the specified IA reference (0.767160).
    // This relocates the pivot; it does not attenuate any animation rotation.
    internal const float Ratio = 0.77f;
    internal static Vector3 Pivot(Vector3 arm, Vector3 otherArm)
    {
        Vector3 middle = (arm + otherArm) * .5f;
        return middle + Ratio * (arm - middle);
    }
}
