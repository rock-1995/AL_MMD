using ALMMD;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);Console.OutputEncoding=Encoding.UTF8;
string output=Path.GetFullPath(args[0]);Directory.CreateDirectory(output);
string fixtures=Path.Combine(output,"fixtures");Directory.CreateDirectory(fixtures);
var checks=new List<string>();
void Check(bool ok,string message){checks.Add((ok?"PASS ":"FAIL ")+message);Console.WriteLine(checks[^1]);if(!ok)throw new Exception(message);}
void Near(double value,double expected,double tolerance,string message)=>Check(double.IsFinite(value)&&Math.Abs(value-expected)<=tolerance,$"{message}: {value:G10}, expected {expected:G10}");
void Bad(string path,string message){try{MmdModelReference.Read(path);Check(false,message);}catch(Exception ex) when(ex is IOException or InvalidDataException){Check(true,message);}}

void WritePmx(string path,float neck,float head=100,bool utf8=true,byte index=2,byte uv=4,float version=2.1f,bool includeNeck=true)
{
    using var w=new BinaryWriter(File.Create(path));Encoding encoding=utf8?new UTF8Encoding(false):Encoding.Unicode;
    void Text(string s){var b=encoding.GetBytes(s);w.Write(b.Length);w.Write(b);}
    void Id(int n){if(index==1)w.Write((sbyte)n);else if(index==2)w.Write((short)n);else w.Write(n);}
    void Vector(float x=0,float y=0,float z=0){w.Write(x);w.Write(y);w.Write(z);}
    w.Write(new byte[]{80,77,88,32});w.Write(version);w.Write((byte)8);w.Write(new byte[]{(byte)(utf8?1:0),uv,index,index,index,index,index,index});
    Text("骨架参考");Text("Reference model");Text("");Text("");
    int vertices=version==2.1f?5:4;w.Write(vertices);
    for(byte type=0;type<vertices;type++)
    {
        w.Write(new byte[32+16*uv]);w.Write(type);
        int length=type switch{0=>index,1=>2*index+4,2=>4*index+16,3=>2*index+40,_=>4*index+16};
        w.Write(new byte[length]);w.Write(1f);
    }
    w.Write(3);Id(0);Id(1);Id(2);
    w.Write(1);Text("texture-is-not-loaded.png");
    w.Write(1);Text("material");Text("");w.Write(new byte[65]);Id(0);Id(-1);w.Write((byte)0);
    w.Write((byte)(utf8?0:1));if(utf8)Id(0);else w.Write((byte)0);Text("");w.Write(3);
    void Bone(string name,float y,ushort flags)
    {
        Text(name);Text("");Vector(0,y,0);Id(-1);w.Write(0);w.Write(flags);
        if((flags&1)!=0)Id(0);else Vector();
        if((flags&0x300)!=0){Id(0);w.Write(1f);}
        if((flags&0x400)!=0)Vector(0,1,0);
        if((flags&0x800)!=0){Vector(1,0,0);Vector(0,0,1);}
        if((flags&0x2000)!=0)w.Write(0);
        if((flags&0x20)!=0)
        {
            Id(0);w.Write(1);w.Write(.5f);w.Write(2);
            Id(0);w.Write((byte)0);Id(0);w.Write((byte)1);Vector(-.1f,-.2f,-.3f);Vector(.1f,.2f,.3f);
        }
    }
    w.Write(4);Bone("全ての親",5,0);Bone("補助",7,1|0x300|0x400|0x800|0x2000|0x20);Bone("頭",head,0);Bone(includeNeck?"首":"上半身2",neck,0);
}
void WritePmd(string path,float neck)
{
    using var w=new BinaryWriter(File.Create(path));var encoding=Encoding.GetEncoding(932);
    void Text(string s,int size){var b=encoding.GetBytes(s);w.Write(b);w.Write(new byte[size-b.Length]);}
    w.Write(Encoding.ASCII.GetBytes("Pmd"));w.Write(1f);Text("reference",20);Text("",256);
    w.Write(1);w.Write(new byte[38]);w.Write(3);w.Write(new byte[6]);w.Write(1);w.Write(new byte[70]);
    w.Write((ushort)2);
    foreach(var bone in new[]{("頭",999f),("首",neck)})
    {Text(bone.Item1,20);w.Write(new byte[7]);w.Write(0f);w.Write(bone.Item2);w.Write(0f);}
}
void WriteVmd(string path)
{
    using var w=new BinaryWriter(File.Create(path));var b=Encoding.ASCII.GetBytes("Vocaloid Motion Data 0002");w.Write(b);w.Write(new byte[30-b.Length]);w.Write(new byte[20]);for(int i=0;i<6;i++)w.Write(0);
}

foreach(byte index in new byte[]{1,2,4})foreach(bool utf8 in new[]{false,true})
{
    string path=Path.Combine(fixtures,$"layout-{index}-{utf8}.pmx");WritePmx(path,16.25f,utf8:utf8,index:index);
    Near(MmdModelReference.Read(path).TorsoHeight.Value,16.25,0,$"PMX 2.1 encoding/index layout {utf8}/{index}, all deforms and optional bone sections");
}
string pmx20=Path.Combine(fixtures,"v2.pmx");WritePmx(pmx20,14.75f,version:2,uv:0);Near(MmdModelReference.Read(pmx20).TorsoHeight.Value,14.75,0,"PMX 2.0 without additional UVs");
string changedHead=Path.Combine(fixtures,"large-head.pmx");WritePmx(changedHead,14.75f,head:999);
Near(MmdModelReference.Read(changedHead).TorsoHeight.Value,MmdModelReference.Read(pmx20).TorsoHeight.Value,0,"head height does not affect the model reference");
Check(MmdModelReference.Read(pmx20).TorsoHeight.Value!=14.75f-5,"reference is model-origin height, not root-bone-relative height");
string pmd=Path.Combine(fixtures,"fixture.pmd");WritePmd(pmd,15.5f);Near(MmdModelReference.Read(pmd).TorsoHeight.Value,15.5,0,"PMD Shift-JIS bones after vertex/index/material sections");
string noNeck=Path.Combine(fixtures,"no-neck.pmx");WritePmx(noNeck,15,includeNeck:false);Bad(noNeck,"a model with only head/chest bones does not silently substitute either for 首");
string corrupt=Path.Combine(fixtures,"truncated.pmx");File.WriteAllBytes(corrupt,File.ReadAllBytes(pmx20)[..80]);Bad(corrupt,"truncated model is reported");
string invalid=Path.Combine(fixtures,"zero-neck.pmx");WritePmx(invalid,0);Bad(invalid,"zero-height reference cannot define a scale");

string song=Path.Combine(fixtures,"song");Directory.CreateDirectory(song);WriteVmd(Path.Combine(song,"motion_60FPS.vmd"));WriteVmd(Path.Combine(song,"motion_2.vmd"));
var fallbackModel=MmdModelReference.Read(MmdModelReference.FallbackModelPath);
var parts=LoadedSong.ReadParts(song);Check(parts.Length==2&&parts.All(p=>p.SourceTorsoHeight==fallbackModel.TorsoHeight),"no-model song uses configured fallback per performer");
WritePmx(Path.Combine(song,"motion.pmx"),16);WritePmd(Path.Combine(song,"motion.pmd"),13);WritePmx(Path.Combine(song,"motion_2.pmx"),17);
parts=LoadedSong.ReadParts(song);Check(parts[0].SourceTorsoHeight==16&&parts[1].SourceTorsoHeight==17,"FPS suffix ignored for model matching; PMX precedence; numbered performers bind separately");
File.Delete(Path.Combine(song,"motion_2.pmx"));parts=LoadedSong.ReadParts(song);Check(parts[1].SourceTorsoHeight==fallbackModel.TorsoHeight,"an unmatched performer uses fallback, not another performer's model");
File.WriteAllText(Path.Combine(song,"motion.pmx"),"bad model");parts=LoadedSong.ReadParts(song);Check(parts[0].SourceTorsoHeight==fallbackModel.TorsoHeight&&Plugin.Logger.Warnings.Count>0,"invalid matching model warns and uses configured fallback");
File.Delete(Path.Combine(song,"motion.pmx"));parts=LoadedSong.ReadParts(song);Check(parts[0].SourceTorsoHeight==13,"PMD is used when matching PMX is absent");
WritePmd(Path.Combine(song,"motion.pmd"),12);parts=LoadedSong.ReadParts(song);Check(parts[0].SourceTorsoHeight==12,"reloading a song sees a replaced model; no stale size cache");
string multi=Path.Combine(fixtures,"multiple");
foreach(var item in new[]{("a",14f),("b",15f)})
{string dir=Path.Combine(multi,"dancers",item.Item1);Directory.CreateDirectory(dir);WriteVmd(Path.Combine(dir,"motion.vmd"));WritePmx(Path.Combine(dir,"motion.pmx"),item.Item2);}
parts=LoadedSong.ReadParts(multi);Check(parts.Length==2&&parts[0].SourceTorsoHeight==14&&parts[1].SourceTorsoHeight==15,"per-dancer model stays within its own motion folder");
Near(MmdModelReference.Scale(14.570362f,null),14.570362f/18,1e-8,"no-model scale restores the established head / 18 value");
Near(MmdModelReference.Scale(12f,16f,1f),.8125,0,"model reference includes footwear lift before division");
Near(MmdModelReference.Scale(12f,null,1.5f),.75,0,"legacy reference also includes footwear lift before division");
Near(MmdModelReference.Scale(12f,32f,1f)*32f,13,0,"source neck maps to the lifted AL neck under different model units");

var watch=System.Diagnostics.Stopwatch.StartNew();var ia=MmdModelReference.Read(args[1]);watch.Stop();
Near(ia.TorsoHeight.Value,16.364059448242188,1e-7,"real IA 首 height agrees with independent PMX measurement");
var realModels=new List<object>();
foreach(var item in new[]{("初音ミク.pmd",16.532468795776367),("鏡音リン.pmd",15.756481170654297)})
{var model=MmdModelReference.Read(Path.Combine(args[2],item.Item1));Near(model.TorsoHeight.Value,item.Item2,1e-7,"real PMD "+item.Item1);realModels.Add(model);}
var targets=new List<object>();
foreach(string line in File.ReadLines(args[3]))
{
    using var doc=JsonDocument.Parse(line);var body=doc.RootElement;if(!body.GetProperty("song").GetString().StartsWith("95"))continue;
    float neck=body.GetProperty("rest").GetProperty("cf_j_neck")[1].GetSingle();
    float head=body.GetProperty("rest").GetProperty("cf_j_head")[1].GetSingle();
    targets.Add(new{HeightSlider=body.GetProperty("height").GetSingle(),ALNeckHeight=neck,SourceNeckHeight=ia.TorsoHeight,ModelScale=MmdModelReference.Scale(neck,ia.TorsoHeight),LegacyScale=MmdModelReference.Scale(head,null)});
}
File.WriteAllLines(Path.Combine(output,"checks.txt"),checks);
File.WriteAllText(Path.Combine(output,"model-results.json"),JsonSerializer.Serialize(new{Checks=checks.Count,IA=ia,IAFileSha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(args[1]))),ParseMilliseconds=watch.Elapsed.TotalMilliseconds,PMD=realModels,ALTargets=targets},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine($"PASS {checks.Count} model-reference checks; IA parsed in {watch.Elapsed.TotalMilliseconds:F2} ms.");
