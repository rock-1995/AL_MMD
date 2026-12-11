using System.Numerics;
using System.Text;
using System.Text.Json;
using ALMMD;

Console.OutputEncoding=Encoding.UTF8;Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
string output=Path.GetFullPath(args[0]);Directory.CreateDirectory(output);
var checks=new List<string>();
void Check(bool ok,string s){checks.Add((ok?"PASS ":"FAIL ")+s);Console.WriteLine(checks[^1]);if(!ok)throw new Exception(s);}
float Error(Quaternion a,Quaternion b){var q=Quaternion.Normalize(Quaternion.Inverse(a)*b);return 2*MathF.Atan2(new Vector3(q.X,q.Y,q.Z).Length(),MathF.Abs(q.W))*180/MathF.PI;}
var axes=new[]{Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ,Vector3.Normalize(new Vector3(1,2,3))};
float maximum=0;
foreach(float sign in new[]{-1f,1f})foreach(var axis in axes)foreach(float degree in new[]{-350f,-225f,-180f,-179.9f,-120f,-45f,0f,45f,120f,179.9f,180f,225f,350f})
{
 var v=new Vector3(sign*.8f,.2f,.1f);var q=Quaternion.CreateFromAxisAngle(axis,degree*MathF.PI/180);
 var result=ShoulderPivotGeometry.Rotation(v,v,Vector3.Transform(v,q)-v,q);maximum=Math.Max(maximum,Error(q,result));
}
Check(maximum<.002f,$"identical source/target geometry retains full rotation, including 180 and beyond: {maximum} deg");
maximum=0;float maxLengthError=0;
foreach(float ratio in new[]{.2f,.5f,1f,1.8f})foreach(float degree in new[]{-170f,-120f,-70f,-20f,0f,20f,70f,120f,170f})
{
 Vector3 n=new(-.9f,.1f,-.2f),s=Vector3.Normalize(new Vector3(-1,-.2f,.1f))*n.Length()*ratio;
 var q=Quaternion.CreateFromYawPitchRoll(.13f,0,degree*MathF.PI/180);var delta=Vector3.Transform(s,q)-s;
 var r=ShoulderPivotGeometry.Rotation(n,s,delta,q);var actual=Vector3.Transform(n,r);var nearest=Vector3.Normalize(n+delta)*n.Length();
 maximum=Math.Max(maximum,Vector3.Distance(actual,nearest));maxLengthError=Math.Max(maxLengthError,Math.Abs(actual.Length()-n.Length()));
}
Check(maximum<2e-6f && maxLengthError<2e-6f,$"unequal rigs preserve clavicle length and closest source endpoint: errors {maximum}/{maxLengthError}");
var lifted=ShoulderPivotGeometry.Rotation(Vector3.UnitX,Vector3.UnitX*2,new(-2,2,0),Quaternion.CreateFromAxisAngle(Vector3.UnitZ,MathF.PI/2));
Check(MathF.Atan2(Vector3.Transform(Vector3.UnitX,lifted).Y,Vector3.Transform(Vector3.UnitX,lifted).X)*180/MathF.PI>110,"geometry may exceed authored angle; there is no shrink factor or cap");

string girls=@"E:\mmd\CHARA MODEL\Tda 初音ミク Append\Tda式初音ミク・アペンド_m3456ver_1.06(未変換).pmx";
var model=MmdModelReference.Read(girls);var fallback=MmdModelReference.Read(MmdModelReference.DefaultModelPath);
Check(model.Skeleton.Complete && fallback.Skeleton.Complete,"Girls Tda and fallback Project SEKAI have separate complete skeletons");
Check(Math.Abs(model.Skeleton.Left.Shoulder.X-.23488f)<1e-6f && Math.Abs(fallback.Skeleton.Left.Shoulder.X-.41895893f)<1e-6f,"independent shoulder coordinates decoded from each selected model");
void Motion(string path,string bone,Quaternion q,Vector3 position=default)
{
 using var w=new BinaryWriter(File.Create(path));void Text(string s,int length){var b=Encoding.GetEncoding(932).GetBytes(s);w.Write(b);w.Write(new byte[length-b.Length]);}
 Text("Vocaloid Motion Data 0002",30);Text("fixture",20);w.Write(1);Text(bone,15);w.Write(0u);w.Write(position.X);w.Write(position.Y);w.Write(position.Z);w.Write(q.X);w.Write(q.Y);w.Write(q.Z);w.Write(q.W);w.Write(new byte[64]);for(int i=0;i<5;i++)w.Write(0);
}
string fixture=Path.Combine(output,"parent.vmd");var parentQ=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,.6f);Motion(fixture,"左肩P",parentQ);
var parentMotion=VmdMotion.Load(fixture);var sampler=new MmdShoulderMotion(model.Skeleton.Left,parentMotion);sampler.Sample(0);
Check(Error(sampler.ArmParentRotation,Quaternion.Identity)<.001f && sampler.ArmDisplacement.Length()>.1f,"actual Tda shoulder P moves its root while shoulder C cancels the arm rotation");
Check(Error(sampler.ShoulderRotation,parentQ)<.001f,"shoulder P still contributes to the clavicle rotation");
var direct=Path.Combine(output,"direct.vmd");Motion(direct,"左肩",parentQ);var directSampler=new MmdShoulderMotion(model.Skeleton.Left,VmdMotion.Load(direct));directSampler.Sample(0);
var expected=Vector3.Transform(model.Skeleton.Left.Arm-model.Skeleton.Left.Shoulder,parentQ)-(model.Skeleton.Left.Arm-model.Skeleton.Left.Shoulder);
Check(Vector3.Distance(directSampler.ArmDisplacement,expected)<1e-5f && Error(directSampler.ArmParentRotation,parentQ)<.001f,"standard shoulder FK agrees with direct geometric transform");
foreach(string translatedBone in new[]{"左肩","左腕"})
{
 var position=new Vector3(.1f,.2f,.3f);string path=Path.Combine(output,"translation-"+translatedBone+".vmd");
 Motion(path,translatedBone,Quaternion.Identity,position);var translated=new MmdShoulderMotion(model.Skeleton.Left,VmdMotion.Load(path));translated.Sample(0);
 Check(Vector3.Distance(translated.ArmDisplacement,position)<1e-5f,"source translation enters the connected clavicle fit once: "+translatedBone);
}
string Manifest(string name,string line){string p=Path.Combine(output,name+".txt");File.WriteAllText(p,$"motion = {fixture}\n{line}\n");return p;}
var selected=LoadedSong.ReadParts(Manifest("selected","model = "+girls))[0];
var missing=LoadedSong.ReadParts(Manifest("missing",""))[0];
var scalar=LoadedSong.ReadParts(Manifest("scalar","model = 16.573190689086914"))[0];
Check(selected.SourceSkeleton.Left.Shoulder==model.Skeleton.Left.Shoulder && selected.SourceTorsoHeight==model.TorsoHeight,"specified PMX uses that model's skeleton and height");
Check(missing.SourceSkeleton.Left.Shoulder==fallback.Skeleton.Left.Shoulder && missing.SourceTorsoHeight==fallback.TorsoHeight,"absent model uses exactly configured Project SEKAI skeleton and height");
Check(scalar.SourceSkeleton.Left.Shoulder==fallback.Skeleton.Left.Shoulder && scalar.SourceTorsoHeight==16.573190689f,"height-only entry uses fallback skeleton while preserving explicit scale");
var paths=Directory.EnumerateFiles(@"E:\as\BepInEx\plugins\AL_MMD\Songs","*.txt",SearchOption.AllDirectories)
 .SelectMany(p=>SongFiles.Read(p).Models.Values).Where(m=>m.Path!=null).Select(m=>m.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
var results=new List<object>();int count=0;
foreach(string path in paths)
{
 var item=MmdModelReference.FromPath(path);
 Check(item.Error==null && item.Skeleton?.Complete==true,"configured model skeleton: "+Path.GetFileName(path));
 results.Add(new{Path=path,item.ModelName,item.TorsoHeight,LeftShoulder=item.Skeleton.Left.Shoulder,LeftArm=item.Skeleton.Left.Arm});count++;
}
File.WriteAllLines(Path.Combine(output,"checks.txt"),checks);
File.WriteAllText(Path.Combine(output,"models.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));
Console.WriteLine($"ALL PASS: {checks.Count} checks, {count} distinct configured model files");
