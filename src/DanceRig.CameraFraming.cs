namespace ALMMD;

public sealed partial class DanceRig
{
    private void PrepareCameraScale()
    {
        // All animation translations and camera lengths share this conversion.
        // The reference height already includes footwear lift.
        CameraScale = UnitScale;
        CameraHeightOffset = 0f;
    }

    private float ScaleReferenceHeight()
        => RootPoint(Require(sourceTorsoHeight.HasValue ? "cf_j_neck" : "cf_j_head")).y;
}
