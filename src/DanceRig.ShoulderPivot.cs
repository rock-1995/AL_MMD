namespace ALMMD;

public sealed partial class DanceRig
{
    private void CalibrateShoulderPivots()
    {
        var a = nodes[nodeNames["左腕"]].RestPosition;
        var b = nodes[nodeNames["右腕"]].RestPosition;
        // Both measurements use the same unanimated character-root frame.
        // The midpoint/ratio construction commutes with the torso rest basis.
        foreach (string side in new[] { "左", "右" })
        {
            var arm = nodes[nodeNames[side + "腕"]];
            var shoulder = nodes[arm.Parent];
            var other = side == "左" ? b : a;
            var point = ShoulderPivotGeometry.Pivot(
                new(arm.RestPosition.x, arm.RestPosition.y, arm.RestPosition.z),
                new(other.x, other.y, other.z));
            shoulder.RestPosition = new(point.X, point.Y, point.Z);
            shoulder.Offset = shoulder.RestPosition - nodes[shoulder.Parent].RestPosition;
            arm.Offset = arm.RestPosition - shoulder.RestPosition;
            // The real clavicle keeps its native rest origin and full rotation.
            // Write the upper-arm root from the same FK used by preparation.
            // Native cf_length_arm00 shape data stays intact; Save() already
            // captured the arm's local position for every restoration path.
            arm.WritePosition = true;
        }
    }
}
