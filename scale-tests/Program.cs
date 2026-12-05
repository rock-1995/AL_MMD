using ALMMD;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
var output=Path.GetFullPath(args.Length>0?args[0]:"results");Directory.CreateDirectory(output);
var log=new List<string>();
void Check(bool ok,string text) { log.Add((ok?"PASS ":"FAIL ")+text);Console.WriteLine(log[^1]);if(!ok)throw new Exception(text); }
void Near(double value,double expected,double tolerance,string text)=>Check(double.IsFinite(value)&&Math.Abs(value-expected)<=tolerance,$"{text}: actual={value:G9}, expected={expected:G9}");
var none=CancellationToken.None;
foreach(float body in new[]{.7f,1f,1.3f})
foreach(float sign in new[]{-1f,1f})
{
    var arm=new Vector3(sign*.952f,13.528362f,-.380479f)*body;
    var other=new Vector3(-sign*.952f,13.528362f,-.380479f)*body;
    var pivot=ShoulderPivotGeometry.Pivot(arm,other);
    Near(Vector3.Distance(pivot+Vector3.Transform(arm-pivot,Quaternion.Identity),arm),0,1e-6,"shoulder reference width preserved");
    foreach(float angle in new[]{10f,15f,20f})
    {
        var rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,-sign*angle*MathF.PI/180);
        var targetPoint=pivot+Vector3.Transform(arm-pivot,rotation);
        Near(targetPoint.Y-arm.Y,-.952*body*(1-.77)*Math.Sin(angle*Math.PI/180),2e-6,"shoulder pivot vertical displacement "+angle);
        var trunk=Quaternion.CreateFromYawPitchRoll(.7f,-.3f,.2f);var translation=new Vector3(3,5,7);
        var inWorld=translation+Vector3.Transform(targetPoint,trunk);
        var worldPivot=translation+Vector3.Transform(pivot,trunk);
        Near(Vector3.Distance(inWorld,worldPivot+Vector3.Transform(arm-pivot,trunk*rotation)),0,inWorld.Length()*4*1.1920929e-7,"torso/stage rotation composed once");
    }
}
var ls=new ScaleLeastSquares(3);
ls.Add(new double[]{1,1,0},4);ls.Add(new double[]{0,0,1},3);ls.Add(new double[]{2,2,1},11);
var solution=ls.Solve();
Near(solution.Quantity(new double[]{1,1,0}).Value,4,1e-10,"rank-deficient sum recovered");
Check(solution.Rank==2&&!solution.Quantity(new double[]{1,0,0}).Identified&&solution.Quantity(new double[]{1,1,0}).Identified,"nullspace tested per quantity");

// Nonvertical, asymmetric known rest geometry; optional pivots and IK parents
// rotate and translate. These fixtures deliberately violate the Python
// prototype's neutral-parent assumptions.
var offsets=new[]{new ScaleVector(0,10,0),new ScaleVector(0,.2,.1),new ScaleVector(.1,.3,0),new ScaleVector(0,-.2,.1),new ScaleVector(0,-.7,.1),new ScaleVector(.8,-.4,0),new ScaleVector(.1,-4.7,.3),new ScaleVector(-.1,-4.3,-.25)};
ScaleMotionSample[] Source(bool animate,bool ik=true)
{
    var samples=new ScaleMotionSample[360];
    for(int i=0;i<samples.Length;i++)
    {
        double t=i/30.0;var r=ScaleRotation.Identity;var parents=new ScaleRotation[8];var d=new ScaleVector(.1*Math.Sin(t),.1*Math.Cos(t),.02*t);var g=new ScaleVector();
        for(int j=0;j<8;j++)
        {
            parents[j]=r;g+=r.Apply(offsets[j]);
            d+=r.Apply(new(.01*Math.Sin(t*(j+1)),.02*Math.Cos(t*(j+2)),.01*Math.Sin(t*.37)));
            var q=animate?Quaternion.CreateFromYawPitchRoll((float)(.3*Math.Sin(t*(j+.8))),(float)(.5*Math.Sin(t*(j+.2))),(float)(.2*Math.Cos(t*(j+.4)))):Quaternion.Identity;
            r*=ScaleRotation.From(q);
        }
        var ip=animate?ScaleRotation.From(Quaternion.CreateFromYawPitchRoll((float)(t*.1),(float)(.3*Math.Sin(t)),0)):ScaleRotation.Identity;
        var rest=offsets.Aggregate(new ScaleVector(),(a,b)=>a+b);
        // The unknown center column means C-J. Here J=0, so no additional term.
        samples[i]=new(){Parents=parents,Foot=r,Translation=d,IkParent=ip,IkTranslation=g+d-ip.Apply(rest),IkEnabled=ik,Frame=i};
    }
    return samples;
}
var src=Source(true);var known=MotionScaleCalibration.FitSource(src,none);
Near(known.Height,9,1e-8,"general hierarchy FK/IK height");Check(known.Usable,"general hierarchy height observable");
Check(!MotionScaleCalibration.FitSource(Source(false),none).Identified,"upright constant pose cannot identify height");
var syntheticOffsets=offsets;
using(var document=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"fixtures/ia-leg-joints.json"))))
{
    var joints=document.RootElement.EnumerateArray().ToDictionary(j=>j.GetProperty("name").GetString(),j=>new ScaleVector(j.GetProperty("pos")[0].GetDouble(),j.GetProperty("pos")[1].GetDouble(),j.GetProperty("pos")[2].GetDouble()));
    foreach(string side in new[]{"左","右"})
    {
        offsets=new[]{joints["センター"],new ScaleVector(),new ScaleVector(),new ScaleVector(),joints["下半身"]-joints["センター"],joints[side+"足"]-joints["下半身"],joints[side+"ひざ"]-joints[side+"足"],joints[side+"足首"]-joints[side+"ひざ"]};
        Near(MotionScaleCalibration.FitSource(Source(true),none).Height,joints[side+"足"].Y-joints[side+"足首"].Y,1e-8,"known IA rest geometry "+side);
    }
    offsets=syntheticOffsets;
}
var switched=src.Select((s,i)=>new ScaleMotionSample {Parents=s.Parents,Foot=s.Foot,Translation=s.Translation,IkParent=s.IkParent,IkTranslation=i<180?s.IkTranslation:new(500,500,500),IkEnabled=i<180,Frame=s.Frame}).ToArray();
Near(MotionScaleCalibration.FitSource(switched,none).Height,9,1e-8,"disabled IK samples excluded");

// Pure FK fixture with a genuinely stationary point in a rotating foot frame.
// Root translation is calculated from that constraint; scale and pivot are
// independent unknowns. Swing and jump intervals deliberately break contact.
ScaleMotionSample[][] Contact(double scale,bool swings,bool jump,bool rolling)
{
    var pair=new[]{new ScaleMotionSample[src.Length],new ScaleMotionSample[src.Length]};
    for(int side=0;side<2;side++)for(int i=0;i<src.Length;i++)
    {
        var s=src[i];var r=rolling?s.Foot:ScaleRotation.Identity;
        var g=s.Parents[5].Apply(offsets[5]*scale)+s.Parents[6].Apply(offsets[6]*scale)+s.Parents[7].Apply(offsets[7]*scale);
        for(int j=0;j<5;j++)g+=s.Parents[j].Apply(offsets[j]*scale);
        g+=r.Apply(new(.01,-.08,-.12));
        var p=g*(-1/scale);
        bool airborne=jump&&i>=100&&i<130;
        bool swing=swings&&((i/45+side)%2==1);
        if(swing)p+=new ScaleVector(1.7*Math.Sin(i*.21),1.2*Math.Cos(i*.19),Math.Sin(i*.31));
        if(airborne)p+=new ScaleVector(0,2*Math.Sin((i-100)*Math.PI/30),0);
        pair[side][i]=new(){Parents=s.Parents,Foot=r,Translation=p,IkEnabled=false,Frame=i};
    }
    return pair;
}
var target=new ScaleTargetSkeleton(new[]{new[]{offsets[5]*.08,offsets[6]*.08,offsets[7]*.08,new ScaleVector(0,-.06,-.12)},new[]{offsets[5]*.08,offsets[6]*.08,offsets[7]*.08,new ScaleVector(0,-.06,-.12)}});
foreach(var mode in new[]{(false,false,false),(true,false,false),(true,true,true)})
{
    var fit=ScaleContactCalibration.Fit(Contact(.08,mode.Item1,mode.Item2,mode.Item3),target,.075,none);
    Console.WriteLine(fit.Summary);
    Near(fit.Scale,.08,mode.Item1?.001:1e-7,$"FK contact swing={mode.Item1}, jump={mode.Item2}, roll={mode.Item3}");
    Check(fit.Usable,"contact scale observable with independent halves");
}

// Exercise the real VMD parser/sampler: source FPS, nonlinear Bezier curves,
// sparse keys, halfwidth IK alias, and discrete switches.
var testPath=Path.Combine(output,"sampling_60FPS.vmd");
using(var w=new BinaryWriter(File.Create(testPath)))
{
    void Name(string name,int size){var bytes=Encoding.GetEncoding(932).GetBytes(name);w.Write(bytes);w.Write(new byte[size-bytes.Length]);}
    Name("Vocaloid Motion Data 0002",30);Name("scale-test",20);w.Write(2u);
    foreach(uint frame in new uint[]{0,60})
    {
        Name("センター",15);w.Write(frame);w.Write(frame/60f);w.Write(0f);w.Write(0f);w.Write(0f);w.Write(0f);w.Write(0f);w.Write(1f);
        var curve=new byte[64];for(int c=0;c<4;c++){curve[c]=20;curve[c+4]=100;curve[c+8]=100;curve[c+12]=120;}w.Write(curve);
    }
    w.Write(0u);w.Write(0u);w.Write(0u);w.Write(0u);w.Write(2u);
    foreach(uint f in new uint[]{0,30}){w.Write(f);w.Write((byte)1);w.Write(1u);Name("左足IK",20);w.Write((byte)(f==0?1:0));}
}
var parsed=VmdMotion.Load(testPath);
Near(parsed.DurationSeconds,1,1e-12,"source 60 FPS duration");Near(parsed.Bones["センター"].Sample(30).Position.X,1,1e-8,"source FPS sampling");
Check(parsed.Bones["センター"].Sample(15).Position.X>.7,"sparse key Bezier evaluated");
Check(MotionScaleGeometry.Switch(parsed,"左足ＩＫ").Sample(14.99f)&&!MotionScaleGeometry.Switch(parsed,"左足ＩＫ").Sample(15),"IK switch is a step at source frame 30");
Check(MotionScaleGeometry.Sample(parsed,0,none).Length==61,"source frames included in calibration grid");
var fractionalPath=Path.Combine(output,"sampling_59.94FPS.vmd");File.Copy(testPath,fractionalPath,true);
var fractional=VmdMotion.Load(fractionalPath);var fractionalSamples=MotionScaleGeometry.Sample(fractional,0,none);
Near(fractionalSamples[^1].Frame,60*30/59.94,1e-10,"fractional source FPS timeline");
Check(fractionalSamples.Length==121,"fractional FPS grid contains each authored source frame");
Check(parsed.ContentHash.Length==64,"VMD content hash recorded");
var fallback=MotionScaleCalibration.Solve(parsed,target,.075,none);
Check(!fallback.Calibrated&&fallback.Scale==.075,"unobservable motion preserves playback conversion");
var cached=MotionScaleCalibration.Solve(parsed,target,.075,none);
Check(ReferenceEquals(fallback,cached),"immutable motion/target result reused");
var reloaded=VmdMotion.Load(testPath);Check(reloaded.ContentHash==parsed.ContentHash,"same content identity across reloads");
var weight=new CameraSubjectWeights(new[]{parsed,parsed},new[]{.7f,.9f},new[]{.2f,.4f});
var blend=weight.At(0,new CameraPose(new(0,10,0),Vector3.Zero,-30,45,true),new(0,10,-30),Vector3.UnitZ);
Near(blend.Scale,.8,1e-6,"multiperformer scale weights preserved");Near(blend.Height,.3,1e-6,"shoe lift blended separately");
var noLift=new CameraSubjectWeights(new[]{parsed,parsed},new[]{.7f,.9f});
Near(noLift.ScaleAt(0,new CameraPose(new(0,10,0),Vector3.Zero,-30,45,true),new(0,10,-30),Vector3.UnitZ),blend.Scale,1e-7,"shoe lift does not rescale camera distances");

var reports=new List<object>();
var targets=new List<(string Name,ScaleTargetSkeleton Skeleton,double Fallback)>();
if(args.Length>2)
{
    foreach(string line in File.ReadLines(args[2]))
    {
        using var entry=JsonDocument.Parse(line);var data=entry.RootElement;var joints=data.GetProperty("bones");
        ScaleVector Point(string name){var p=joints.GetProperty(name);return new(-p[0].GetDouble(),p[1].GetDouble(),-p[2].GetDouble());}
        var legs=new ScaleVector[2][];
        for(int side=0;side<2;side++)
        {string suffix=side==0?"L":"R";var hip=Point("cf_j_thigh00_"+suffix);var knee=Point("cf_j_leg01_"+suffix);var ankle=Point("cf_j_leg03_"+suffix);legs[side]=new[]{hip-Point("cf_j_waist01"),knee-hip,ankle-knee,Point("cf_j_toes_"+suffix)-ankle};}
        targets.Add(($"AL sex={data.GetProperty("sex")} height={data.GetProperty("height")}",new ScaleTargetSkeleton(legs),data.GetProperty("UnitScale").GetDouble()));
    }
}
else targets.Add(("synthetic target",target,.075));
if(args.Length>1)
{
    foreach(string folder in Directory.EnumerateDirectories(args[1]).Where(p=>p.Contains("Bubblin")||p.Contains("Kiss Kitsune")||p.Contains("LADY CRAZY")))
    foreach(string path in Directory.EnumerateFiles(folder,"motion*.vmd"))
    {
        var motion=VmdMotion.Load(path);var start=System.Diagnostics.Stopwatch.StartNew();
        foreach(var body in targets)
        {
            start.Restart();var result=MotionScaleCalibration.Solve(motion,body.Skeleton,body.Fallback,none);
            Console.WriteLine(body.Name+" "+Path.GetFileName(folder)+"/"+Path.GetFileName(path)+" "+result.Summary+" time="+start.Elapsed.TotalSeconds);
            if(folder.Contains("Bubblin"))
            {double expected=Path.GetFileName(path)=="motion.vmd"?9.494683:9.589065;Near(result.Source[0].Height,expected,.005,"Bubblin source size agrees with independent prototype");Check(result.Source[0].Rank==9,"rank-nine real motion retains observable leg height");}
            reports.Add(new{Path=path,motion.ModelName,motion.SourceFramesPerSecond,Target=body.Name,body.Fallback,TargetGeometry=body.Skeleton,result,Seconds=start.Elapsed.TotalSeconds});
        }
    }
}
File.WriteAllLines(Path.Combine(output,"checks.txt"),log);
File.WriteAllText(Path.Combine(output,"real-motions.json"),JsonSerializer.Serialize(reports,new JsonSerializerOptions{WriteIndented=true,IncludeFields=true,NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals}));
