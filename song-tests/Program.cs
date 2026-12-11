using ALMMD;
using BepInEx.Configuration;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
Console.OutputEncoding = Encoding.UTF8;
object Inspect(string source)
{
    var paths = SongFiles.Read(source);
    var song = LoadedSong.Read(source);
    return new {
        Source = source,
        Paths = paths.Vmd.ToDictionary(p => p.Key, p => p.Value.Path),
        Music = paths.Music, Models = paths.Models,
        Parts = song.Parts.Select(p => new { p.Name, Fps = p.Motion.SourceFramesPerSecond,
            Duration = p.Motion.DurationSeconds, p.SourceTorsoHeight, Hash = p.Motion.ContentHash,
            FaceFps = p.Face.SourceFramesPerSecond, LipsFps = p.Lips.SourceFramesPerSecond }).ToArray(),
        Camera = song.Camera == null ? null : new { Fps = song.Camera.SourceFramesPerSecond,
            Duration = song.Camera.DurationSeconds, Hash = song.Camera.ContentHash,
            FirstFov = song.Camera.Camera.Sample(0).FieldOfView, FirstDistance = song.Camera.Camera.Sample(0).Distance },
        Audio = new { song.Audio.Channels, song.Audio.SampleRate, Duration = song.Audio.DurationSeconds }
    };
}
if (args[0] == "--inspect")
{
    foreach (string source in args.Skip(1)) Console.WriteLine(JsonSerializer.Serialize(Inspect(source)));
    return;
}

string output = Path.GetFullPath(args[0]);
Directory.CreateDirectory(output);
string fixtures = Path.Combine(output, "fixtures-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(fixtures);
var checks = new List<string>();
void Check(bool ok, string description)
{
    checks.Add((ok ? "PASS " : "FAIL ") + description);
    Console.WriteLine(checks[^1]);
    if (!ok) throw new Exception(description);
}
void Near(double actual, double expected, string description) => Check(Math.Abs(actual - expected) < .00001, description);
string Folder(string name) { string path = Path.Combine(fixtures, name); Directory.CreateDirectory(path); return path; }
void Vmd(string path, uint last = 60, float distance = -40)
{
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    using var w = new BinaryWriter(File.Create(path));
    var signature = Encoding.ASCII.GetBytes("Vocaloid Motion Data 0002");
    w.Write(signature); w.Write(new byte[30 - signature.Length]); w.Write(new byte[20]);
    w.Write(0); w.Write(0); w.Write(1); // bones, morphs, cameras
    w.Write(last); w.Write(distance); w.Write(new byte[24]); w.Write(new byte[24]); w.Write((uint)30); w.Write((byte)0);
    w.Write(0); w.Write(0); w.Write(0);
}
void Wav(string path)
{
    using var w = new BinaryWriter(File.Create(path));
    w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(38); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
    w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(8000); w.Write(16000); w.Write((short)2); w.Write((short)16);
    w.Write(Encoding.ASCII.GetBytes("data")); w.Write(2); w.Write((short)1024);
}
void Pmd(string path, float height)
{
    using var w = new BinaryWriter(File.Create(path));
    w.Write(Encoding.ASCII.GetBytes("Pmd")); w.Write(1f); w.Write(new byte[20 + 256]);
    w.Write(0); w.Write(0); w.Write(0); w.Write((ushort)1);
    var neck = Encoding.GetEncoding(932).GetBytes("首"); w.Write(neck); w.Write(new byte[20 - neck.Length]);
    w.Write(new byte[7]); w.Write(0f); w.Write(height); w.Write(0f);
}
string assets = Folder("外部 素材");
Vmd(Path.Combine(assets, "动作.vmd"));
Vmd(Path.Combine(assets, "外部_60FPS.vmd"));
Vmd(Path.Combine(assets, "镜头.vmd"), distance: 45.25f);
Wav(Path.Combine(assets, "声音.WAV"));
Pmd(Path.Combine(assets, "模型.pmd"), 17.5f);

string plugin = Folder("plugin"), library = Path.Combine(plugin, "Songs");
Directory.CreateDirectory(library);
Directory.CreateDirectory(Path.Combine(library, "01_Old folder"));
Directory.CreateDirectory(Path.Combine(library, "03-Empty folder"));
File.WriteAllText(Path.Combine(library, "02-外部歌曲.TXT"), "not parsed until selection");
File.WriteAllText(Path.Combine(library, "path.txt"), "");
File.WriteAllText(Path.Combine(library, "readme.txt"), "");
var catalog = new SongCatalog(new ConfigFile(), plugin);
catalog.Refresh();
Check(catalog.Count == 3 && catalog.All.Select(s => s.Number).SequenceEqual(new[] { "01", "02", "03" }), "folder and TXT entries share sorted catalog; root path.txt is not a song");
Check(catalog.All[1].Name == "外部歌曲" && catalog.All[1].SourcePath.EndsWith(".TXT"), "TXT extension is omitted from song label, source remains the file");
Check(catalog.All[2].Name == "Empty folder", "legacy empty folders remain selectable");
File.WriteAllText(Path.Combine(library, "04_New.txt"), ""); catalog.Refresh();
Check(catalog.Count == 4, "menu refresh discovers new TXT files");
catalog.FitPage(2); catalog.ChangePage(1);
Check(catalog.Pages == 2 && catalog.At(0).Number == "03", "mixed entries keep pagination and selection");

string named = Path.Combine(fixtures, "05_路径 歌曲.txt");
File.WriteAllText(named, "# UTF-8, relative and quoted paths\n\nmotion = 外部 素材/动作.vmd | 60FPS\n" +
    "camera = \"外部 素材/镜头.vmd\" | FOVMOD, 60FPS\nmusic = 外部 素材/声音.WAV\nmodel = 外部 素材/模型.pmd\n");
var loaded = LoadedSong.Read(named);
Check(loaded.Parts.Length == 1 && loaded.Audio.Samples.Length == 1, "standalone TXT decodes arbitrary motion and audio filenames");
Near(loaded.Parts[0].Motion.DurationSeconds, 1, "explicit FPS changes playback duration");
Near(loaded.Camera.Camera.Sample(0).FieldOfView, 45.25, "FOVMOD tag changes camera decoding for an untagged filename");
Near(loaded.Camera.Camera.Sample(0).Distance, 0, "FOVMOD uses authored XYZ without orbit distance");
string signedFovPath = Path.Combine(assets, "镜头_FOVMOD_60FPS.vmd");
Vmd(signedFovPath, distance: -16.5f);
var signedFovPose = VmdMotion.Load(signedFovPath).Camera.Sample(0);
Near(signedFovPose.FieldOfView, 16.5, "FOVMOD decodes angles written with a negative sign");
Near(signedFovPose.Distance, 0, "negative FOVMOD angle is not an orbit distance");
Near(loaded.Parts[0].SourceTorsoHeight.Value, 17.5, "external PMD binds to the matching motion role");
Check(ReferenceEquals(loaded.Parts[0].Motion, loaded.Parts[0].Face) && ReferenceEquals(loaded.Parts[0].Motion, loaded.Parts[0].Lips), "missing face/lips preserve motion fallback");
Check(!File.Exists(Path.Combine(fixtures, "motion.vmd")), "standalone TXT does not materialize or rename assets");

File.AppendAllText(named, "motion_2 = 外部 素材/外部_60FPS.vmd | 24FPS\nface_2 = 外部 素材/动作.vmd | 30FPS\nlips_2 = 外部 素材/动作.vmd | 120FPS\nmodel_2 = 外部 素材/模型.pmd\n");
loaded = LoadedSong.Read(named);
Check(loaded.Parts.Length == 2 && loaded.Parts[1].Name.EndsWith("/motion_2"), "numbered manifest roles produce ordered performers");
Check(loaded.Parts[1].Motion.SourceFramesPerSecond == 24 && loaded.Parts[1].Face.SourceFramesPerSecond == 30 && loaded.Parts[1].Lips.SourceFramesPerSecond == 120, "motion, face and lips retain independent explicit rates; explicit rate wins over filename");
Near(loaded.Parts[1].SourceTorsoHeight.Value, 17.5, "numbered model binds to numbered performer");

float fileReference = loaded.Parts[0].SourceTorsoHeight.Value;
File.AppendAllText(named, "model = 17.5\n");
loaded = LoadedSong.Read(named);
Check(loaded.Parts[0].SourceTorsoHeight == fileReference && loaded.Parts[1].SourceTorsoHeight == 17.5f,
    "standalone TXT accepts a height and a model path on different performers");
Check(MmdModelReference.Scale(14.5f, loaded.Parts[0].SourceTorsoHeight, .25f) == MmdModelReference.Scale(14.5f, fileReference, .25f),
    "numeric height and model file produce identical scale, including footwear lift");
File.AppendAllText(named, "model = 16.25\nmodel_2 = 19.5\n");
int warningsBefore = Plugin.Logger.Warnings.Count;
using (var locked = new FileStream(Path.Combine(assets, "模型.pmd"), FileMode.Open, FileAccess.Read, FileShare.None))
{
    loaded = LoadedSong.Read(named);
    Check(loaded.Parts[0].SourceTorsoHeight == 16.25f && loaded.Parts[1].SourceTorsoHeight == 19.5f && Plugin.Logger.Warnings.Count == warningsBefore,
        "numeric references bind independently without opening the now-locked model file");
}
File.AppendAllText(named, "model = 外部 素材/模型.pmd\n");
loaded = LoadedSong.Read(named);
Check(loaded.Parts[0].SourceTorsoHeight == 17.5f && loaded.Parts[1].SourceTorsoHeight == 19.5f,
    "last model entry can switch back from a number to a file without affecting another performer");

string legacy = Folder("06_Old Song");
Vmd(Path.Combine(legacy, "motion.vmd"), 120); Vmd(Path.Combine(legacy, "motion_60FPS.vmd"), 180);
Vmd(Path.Combine(legacy, "camera.vmd")); Vmd(Path.Combine(legacy, "camera_FOVMOD_60FPS.vmd"), distance: 50);
var standardPose = VmdMotion.Load(Path.Combine(legacy, "camera.vmd")).Camera.Sample(0);
Check(standardPose.Distance == -40 && standardPose.FieldOfView == 30, "standard camera keeps its signed orbit distance and integer field of view");
Wav(Path.Combine(legacy, "music.wav")); Pmd(Path.Combine(legacy, "motion.pmd"), 16);
loaded = LoadedSong.Read(legacy);
Near(loaded.Parts[0].Motion.DurationSeconds, 3, "old folder still prefers the FPS-tagged motion");
Check(loaded.Camera.SourceFramesPerSecond == 60 && loaded.Camera.Camera.Sample(0).FieldOfView == 50, "old folder still prefers tagged camera and applies filename tags");
Near(loaded.Parts[0].SourceTorsoHeight.Value, 16, "old folder retains matching-model discovery");
string overlay = Path.Combine(legacy, "path.txt");
File.WriteAllText(overlay, "camera = ../外部 素材/镜头.vmd | FOVMOD\nmodel = ../外部 素材/模型.pmd\n");
loaded = LoadedSong.Read(legacy);
Check(loaded.Parts[0].Motion.DurationSeconds == 3 && loaded.Audio.Samples.Length == 1, "folder path.txt retains unlisted local motion and audio");
Near(loaded.Camera.Camera.Sample(0).FieldOfView, 45.25, "folder path.txt overrides the local camera");
Near(loaded.Parts[0].SourceTorsoHeight.Value, 17.5, "folder path.txt overrides the local reference model");
File.AppendAllText(overlay, "motion = ../外部 素材/动作.vmd | 29.97FPS\n");
Near(LoadedSong.Read(legacy).Parts[0].Motion.SourceFramesPerSecond, 29.97, "reselecting song rereads changed TXT and decimal FPS");
File.AppendAllText(overlay, "model = 18.75\n");
using (var locked = new FileStream(Path.Combine(legacy, "motion.pmd"), FileMode.Open, FileAccess.Read, FileShare.None))
{
    Near(LoadedSong.Read(legacy).Parts[0].SourceTorsoHeight.Value, 18.75,
        "folder path.txt numeric height overrides both an earlier model path and the local model");
}

string dancers = Folder("07_Dancers");
foreach (string part in new[] { "a", "b" }) { string d = Path.Combine(dancers, "dancers", part); Vmd(Path.Combine(d, "motion.vmd")); Pmd(Path.Combine(d, "motion.pmd"), part == "a" ? 14 : 15); }
var parts = LoadedSong.ReadParts(dancers);
Check(parts.Length == 2 && parts[0].SourceTorsoHeight == 14 && parts[1].SourceTorsoHeight == 15, "legacy dancers subfolders preserve ordering and model matching");
File.WriteAllText(Path.Combine(dancers, "dancers", "b", "path.txt"), "motion = " + Path.Combine(assets, "外部_60FPS.vmd"));
parts = LoadedSong.ReadParts(dancers);
Check(parts[1].Motion.SourceFramesPerSecond == 60, "per-dancer path.txt supports external motion and inherits filename tags");
File.AppendAllText(Path.Combine(dancers, "dancers", "b", "path.txt"), "\nmodel = 15.75\n");
parts = LoadedSong.ReadParts(dancers);
Check(parts[0].SourceTorsoHeight == 14 && parts[1].SourceTorsoHeight == 15.75f,
    "per-dancer numeric height leaves other dancers' model references unchanged");
File.WriteAllText(Path.Combine(dancers, "path.txt"), "motion = " + Path.Combine(assets, "动作.vmd"));
Check(LoadedSong.ReadParts(dancers).Length == 1, "explicit song-level motion selects manifest roles over dancers subfolders");

string bad = Path.Combine(fixtures, "08_Bad.txt");
File.WriteAllText(bad, "# comment\nmotion = any.vmd | invalid-tag\n");
bool diagnostic = false;
try { SongFiles.Read(bad); } catch (InvalidDataException ex) { diagnostic = ex.Message.Contains(":2:") && ex.Message.Contains("invalid-tag"); }
Check(diagnostic, "malformed tag identifies TXT file and line");

foreach (string value in new[] { "0", "-1", "NaN", "Infinity" })
{
    File.WriteAllText(bad, "# scale divisor\nmodel = " + value);
    bool invalid = false;
    try { SongFiles.Read(bad); }
    catch (InvalidDataException ex) { invalid = ex.Message.Contains(":2:") && ex.Message.Contains("greater than zero"); }
    Check(invalid, "undefined scale divisor is reported at its TXT line: " + value);
}
var originalCulture = CultureInfo.CurrentCulture;
try
{
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
    File.WriteAllText(bad, "model = 0.0125\nmodel_2 = 1.75e1\n");
    var values = SongFiles.Read(bad).Models;
    Check(values["model"].Height == .0125f && values["model_2"].Height == 17.5f,
        "decimal/scientific heights use invariant syntax without an arbitrary body-size range");
}
finally { CultureInfo.CurrentCulture = originalCulture; }
Pmd(Path.Combine(assets, "16.5.pmd"), 16.5f);
File.WriteAllText(bad, "model = 外部 素材/16.5.pmd\n");
Near(SongFiles.Read(bad).Models["model"].Read().TorsoHeight.Value, 16.5,
    "a numeric-looking model filename is still loaded as a path");

string before = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(assets, "动作.vmd"))));
File.AppendAllText(named, "model = missing-model.pmx\n");
loaded = LoadedSong.Read(named);
Check(loaded.Parts[0].SourceTorsoHeight == MmdModelReference.Read(MmdModelReference.FallbackModelPath).TorsoHeight && Plugin.Logger.Warnings.Count > 0, "unreadable manifest model uses configured fallback with a warning");
Check(before == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(assets, "动作.vmd")))), "TXT loading leaves source assets unchanged");

var real = new List<object>();
if (args.Length >= 3)
{
    var blow = LoadedSong.Read(args[1]);
    Check(blow.Parts.Length == 1 && blow.Parts[0].Motion.SourceFramesPerSecond == 60 && blow.Camera.SourceFramesPerSecond == 60, "Blow Up standalone TXT loads real motion and camera at 60 FPS");
    Check(blow.Camera.Camera.Sample(0).Distance == 0 && float.IsFinite(blow.Camera.Camera.Sample(0).FieldOfView), "Blow Up real FOVMOD camera decodes correctly");
    Check(blow.Audio.Samples.Length > 0 && blow.Parts[0].Motion.Bones.Count > 0, "Blow Up real audio and character motion decode");
    var conqueror = LoadedSong.Read(args[2]);
    Check(conqueror.Parts.Length == 1 && conqueror.Camera != null && conqueror.Audio.Samples.Length > 0, "Conqueror folder path.txt loads real motion, face, camera and audio");
    Near(conqueror.Parts[0].SourceTorsoHeight.Value, 16.364059448242188, "Conqueror external PMX is read by the song loader");
    Check(conqueror.Camera.ContentHash == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(@"E:\conqueror\备选镜头.vmd"))), "Conqueror uses the camera listed in path.txt");
    real.Add(Inspect(args[1])); real.Add(Inspect(args[2]));
    string numericConqueror = Folder("09_Numeric Conqueror");
    File.WriteAllText(Path.Combine(numericConqueror, "path.txt"), File.ReadAllText(Path.Combine(args[2], "path.txt")) +
        "\nmodel = " + conqueror.Parts[0].SourceTorsoHeight.Value.ToString("R", CultureInfo.InvariantCulture) + "\n");
    var numeric = LoadedSong.Read(numericConqueror);
    Check(numeric.Parts[0].SourceTorsoHeight == conqueror.Parts[0].SourceTorsoHeight &&
        MmdModelReference.Scale(14.5f, numeric.Parts[0].SourceTorsoHeight, .25f) ==
        MmdModelReference.Scale(14.5f, conqueror.Parts[0].SourceTorsoHeight, .25f),
        "real Conqueror numeric height exactly matches the PMX height and resulting scale");
    Check(numeric.Parts[0].Motion.ContentHash == conqueror.Parts[0].Motion.ContentHash &&
        numeric.Parts[0].Face.ContentHash == conqueror.Parts[0].Face.ContentHash &&
        numeric.Camera.ContentHash == conqueror.Camera.ContentHash && numeric.Audio.FrameCount == conqueror.Audio.FrameCount,
        "Conqueror numeric reference preserves the motion, face, camera and audio assets");
    real.Add(Inspect(numericConqueror));
}
File.WriteAllLines(Path.Combine(output, "checks.txt"), checks);
File.WriteAllText(Path.Combine(output, "results.json"), JsonSerializer.Serialize(new { Checks = checks.Count, RealSongs = real }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"PASS {checks.Count} song-path checks");
