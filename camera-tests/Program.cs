using ALMMD;
using System.IO.Compression;
using System.Numerics;
using System.Reflection;
using System.Text;

string output = Path.GetFullPath(args[0]);
Directory.CreateDirectory(output);
var checks = new List<string>();
Assembly baseline = args.Length > 2 ? Assembly.LoadFile(Path.GetFullPath(args[2])) : null;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    checks.Add("PASS " + description);
    Console.WriteLine(checks[^1]);
}
void Near(float actual, double expected, string description, double tolerance = 0.0001)
{
    if (!float.IsFinite(actual) || Math.Abs(actual - expected) > tolerance)
        throw new Exception($"{description}: {actual:R} != {expected:R}");
}
byte[] Linear() => Enumerable.Repeat(new byte[] { 20, 107, 20, 107 }, 6).SelectMany(x => x).ToArray();
RawKey Key(uint frame, float distance, uint fov = 30, byte[] curve = null) =>
    new(frame, distance, new(3, 17, -35), new(.15f, -.3f, .07f), curve ?? Linear(), fov, 0);
string Write(string name, params RawKey[] keys)
{
    string path = Path.Combine(output, name + ".vmd");
    using var w = new BinaryWriter(File.Create(path));
    byte[] signature = new byte[30];
    Encoding.ASCII.GetBytes("Vocaloid Motion Data 0002").CopyTo(signature, 0);
    w.Write(signature); w.Write(new byte[20]); w.Write(0); w.Write(0); w.Write(keys.Length);
    foreach (var k in keys)
    {
        w.Write(k.Frame); w.Write(k.Distance);
        foreach (float f in new[] { k.Position.X, k.Position.Y, k.Position.Z, k.Rotation.X, k.Rotation.Y, k.Rotation.Z }) w.Write(f);
        w.Write(k.Curve); w.Write(k.Fov); w.Write(k.Perspective);
    }
    w.Write(0); w.Write(0); w.Write(0);
    return path;
}
var mixed = VmdMotion.Load(Write("mixed_FOVMOD_60FPS", Key(0, -20), Key(60, 20)));
Near(mixed.Camera.Sample(7.5f).FieldOfView, 10, "signed interpolation at quarter");
Near(mixed.Camera.Sample(15).FieldOfView, 0, "zero crossing is not replaced with a made-up FOV");
Near(mixed.Camera.Sample(22.5f).FieldOfView, 10, "signed interpolation at three quarters");
Near(mixed.Camera.Sample(-1).FieldOfView, 20, "before first key");
Near(mixed.Camera.Sample(31).FieldOfView, 20, "after last key");
Check(true, "signed channel is interpolated before magnitude, including zero and endpoints at 60 FPS");

byte[] curved = Linear();
new byte[] { 0, 127, 0, 0 }.CopyTo(curved, 16); // At x=.5, distance progress=.125; FOV curve stays linear.
var nonlinear = VmdMotion.Load(Write("curved_FOVMOD", Key(0, -10, 70), Key(60, 30, 110, curved)));
Near(nonlinear.Camera.Sample(30).FieldOfView, 5, "distance Bezier channel");
Check(true, "Float FOV uses distance Bezier rather than integer FOV Bezier");
var normal = VmdMotion.Load(Write("normal", Key(0, -10, 70), Key(60, 30, 110, curved)));
Near(normal.Camera.Sample(30).Distance, -5, "normal signed orbit");
Near(normal.Camera.Sample(30).FieldOfView, 90, "normal FOV curve");
Check(true, "standard VMD retains signed orbit distance and its separate FOV curve");
var cut = VmdMotion.Load(Write("cut_FOVMOD_60FPS", Key(0, -20), Key(1, 40)));
Near(cut.Camera.Sample(.25f).FieldOfView, 20, "cut holds previous key");
Near(cut.Camera.Sample(.5f).FieldOfView, 40, "cut changes on exact source frame");
Check(true, "adjacent-frame cuts keep their original timing");
var empty = VmdMotion.Load(Write("empty_FOVMOD"));
Near(empty.Camera.Sample(0).FieldOfView, 30, "empty camera fallback lens");
Near(empty.Camera.Sample(0).Distance, -45, "empty camera fallback orbit");
Check(true, "empty camera retains the established default");

double ReferenceCurve(byte[] bytes, int offset, double x)
{
    double x1 = bytes[offset] / 127.0, x2 = bytes[offset + 1] / 127.0;
    double y1 = bytes[offset + 2] / 127.0, y2 = bytes[offset + 3] / 127.0;
    if (x1 == y1 && x2 == y2) return x;
    double lo = 0, hi = 1;
    for (int i = 0; i < 60; i++)
    {
        double u = (lo + hi) / 2, v = 1 - u;
        if (3 * v * v * u * x1 + 3 * v * u * u * x2 + u * u * u < x) lo = u; else hi = u;
    }
    double t = (lo + hi) / 2, s = 1 - t;
    return 3 * s * s * t * y1 + 3 * s * t * t * y2 + t * t * t;
}
RawKey[] Read(byte[] data)
{
    using var r = new BinaryReader(new MemoryStream(data));
    r.BaseStream.Position = 50;
    uint bones = r.ReadUInt32(); r.BaseStream.Position += bones * 111L;
    uint morphs = r.ReadUInt32(); r.BaseStream.Position += morphs * 23L;
    uint count = r.ReadUInt32();
    var keys = new RawKey[count];
    Vector3 Vec() => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
    for (int i = 0; i < count; i++) keys[i] = new(r.ReadUInt32(), r.ReadSingle(), Vec(), Vec(), r.ReadBytes(24), r.ReadUInt32(), r.ReadByte());
    return keys.GroupBy(k => k.Frame).Select(g => g.Last()).OrderBy(k => k.Frame).ToArray();
}
void Verify(string name, byte[] data, bool fovMod)
{
    string path = Path.Combine(output, "real", name + ".vmd");
    Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, data);
    RawKey[] keys = Read(data);
    var motion = VmdMotion.Load(path, 60, fovMod);
    object oldTrack = baseline?.GetType("ALMMD.VmdMotion").GetMethod("Load", BindingFlags.Static | BindingFlags.NonPublic)
        .Invoke(null, new object[] { path, 60.0, fovMod });
    oldTrack = oldTrack?.GetType().GetProperty("Camera").GetValue(oldTrack);
    var oldSample = oldTrack?.GetType().GetMethod("Sample");
    var oldFields = oldSample?.ReturnType.GetFields();
    int samples = 0;
    for (int i = 0; i < keys.Length; i++)
    {
        var a = keys[i]; var b = keys[Math.Min(i + 1, keys.Length - 1)];
        foreach (float fraction in new[] { 0f, .5f })
        {
            float sourceFrame = a.Frame + (b.Frame - a.Frame) * fraction;
            bool blend = b.Frame - a.Frame > 1;
            double Mix(double v1, double v2, int channel) => v1 + (v2 - v1) * (blend ? ReferenceCurve(b.Curve, channel, fraction) : 0);
            double d = Mix(a.Distance, b.Distance, 16);
            // Independent oracle: Float FOV 2 applies IEEE-754 sign-bit clearing
            // to the interpolated distance, before using it as the lens angle.
            float lens = fovMod ? BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits((float)d) & 0x7fffffff)
                : (float)Mix(a.Fov, b.Fov, 20);
            var actual = motion.Camera.Sample(sourceFrame / 2);
            // Production's established Bezier solver stops at 1e-5 in X;
            // allow its small progress error in proportion to the segment span.
            double Tolerance(double v1, double v2) => .0001 + .00005 * Math.Abs(v2 - v1);
            Near(actual.FieldOfView, lens, name + " lens", fovMod ? Tolerance(a.Distance, b.Distance) : Tolerance(a.Fov, b.Fov));
            Near(actual.Distance, fovMod ? 0 : d, name + " distance", Tolerance(a.Distance, b.Distance));
            Near(actual.Position.X, Mix(a.Position.X, b.Position.X, 0), name + " X", Tolerance(a.Position.X, b.Position.X));
            Near(actual.Position.Y, Mix(a.Position.Y, b.Position.Y, 4), name + " Y", Tolerance(a.Position.Y, b.Position.Y));
            Near(actual.Position.Z, Mix(a.Position.Z, b.Position.Z, 8), name + " Z", Tolerance(a.Position.Z, b.Position.Z));
            Near(actual.RotationRadians.X, Mix(a.Rotation.X, b.Rotation.X, 12), name + " pitch", Tolerance(a.Rotation.X, b.Rotation.X));
            Near(actual.RotationRadians.Y, Mix(a.Rotation.Y, b.Rotation.Y, 12), name + " yaw", Tolerance(a.Rotation.Y, b.Rotation.Y));
            Near(actual.RotationRadians.Z, Mix(a.Rotation.Z, b.Rotation.Z, 12), name + " roll", Tolerance(a.Rotation.Z, b.Rotation.Z));
            if (actual.Perspective != (a.Perspective == 0)) throw new Exception(name + " perspective");
            if (oldTrack != null)
            {
                object previous = oldSample.Invoke(oldTrack, new object[] { sourceFrame / 2 });
                foreach (var field in oldFields)
                    if (!field.GetValue(previous).Equals(typeof(CameraPose).GetField(field.Name).GetValue(actual)))
                        throw new Exception($"{name} at {sourceFrame}: existing {field.Name} behavior changed");
            }
            samples++;
        }
    }
    // Check the production camera cache with a fixed, known stage transform.
    var neutral = VmdMotion.Load(Write("neutral"));
    var origin = new Vector3(4, 2, -3);
    var stage = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .4f);
    const float scale = .8392f;
    var cache = new PreparedDanceCamera(motion.Camera, new[] { neutral }, new[] { scale }, origin, stage);
    while (!cache.Advance()) { }
    foreach (int i in new[] { 0, keys.Length / 2, keys.Length - 1 })
    {
        var raw = keys[i];
        var cached = cache.Sample(raw.Frame / 2f);
        var euler = Quaternion.CreateFromYawPitchRoll(-raw.Rotation.Y, -raw.Rotation.X, -raw.Rotation.Z);
        var basis = stage * new Quaternion(0, 1, 0, 0);
        var expectedPosition = origin + Vector3.Transform((raw.Position + Vector3.Transform(Vector3.UnitZ, euler) * (fovMod ? 0 : raw.Distance)) * scale, basis);
        Near(Vector3.Distance(cached.Position, expectedPosition), 0, name + " cached position", .0002);
        Near(MathF.Abs(Quaternion.Dot(cached.Rotation, basis * euler)), 1, name + " cached orientation");
        Near(cached.FieldOfView, fovMod ? Math.Abs(raw.Distance) : raw.Fov, name + " cached FOV");
    }
    Check(true, $"{name}: {keys.Length} keys, {samples} raw/interpolated samples and prepared camera position/rotation/lens" +
        (baseline != null ? "; exact match to installed baseline" : ""));
}
if (args.Length > 1)
{
    foreach (string zipPath in Directory.GetFiles(args[1], "*.zip").OrderBy(p => p))
    {
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".vmd", StringComparison.OrdinalIgnoreCase) && e.Name.Contains("cam", StringComparison.OrdinalIgnoreCase)))
        {
            using var input = entry.Open(); using var data = new MemoryStream(); input.CopyTo(data);
            bool fovMod = entry.Name.Contains("FOVMOD", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(zipPath).StartsWith("Alive Factor");
            Verify(Path.GetFileNameWithoutExtension(zipPath) + "_" + Path.GetFileNameWithoutExtension(entry.Name), data.ToArray(), fovMod);
        }
    }
}
File.WriteAllLines(Path.Combine(output, "checks.txt"), checks);
Console.WriteLine($"PASS {checks.Count} camera checks");

record RawKey(uint Frame, float Distance, Vector3 Position, Vector3 Rotation, byte[] Curve, uint Fov, byte Perspective);
