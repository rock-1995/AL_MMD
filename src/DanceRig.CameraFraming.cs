namespace ALMMD;

public sealed partial class DanceRig
{
    private void PrepareCameraScale()
    {
        // Use the same head-joint reference as motion retargeting. This is
        // measured after footwear preparation so the actual shoe lift remains
        // included in camera framing.
        CameraScale = RootPoint(Require("cf_j_head")).y / 18f;
    }
}
