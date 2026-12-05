using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace ALMMD;

internal readonly record struct ScaleVector(double X, double Y, double Z)
{
    public double this[int i] => i == 0 ? X : i == 1 ? Y : Z;
    public double Length => Math.Sqrt(X*X+Y*Y+Z*Z);
    public static ScaleVector From(Vector3 v) => new(v.X,v.Y,v.Z);
    public static ScaleVector operator +(ScaleVector a, ScaleVector b) => new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
    public static ScaleVector operator -(ScaleVector a, ScaleVector b) => new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
    public static ScaleVector operator *(ScaleVector a, double s) => new(a.X*s,a.Y*s,a.Z*s);
}

internal readonly struct ScaleRotation
{
    private readonly double x,y,z,w;
    public static ScaleRotation Identity => new(0,0,0,1);
    private ScaleRotation(double x,double y,double z,double w) { this.x=x;this.y=y;this.z=z;this.w=w; }
    public static ScaleRotation From(Quaternion q)
    { double l=Math.Sqrt((double)q.X*q.X+(double)q.Y*q.Y+(double)q.Z*q.Z+(double)q.W*q.W); return new(q.X/l,q.Y/l,q.Z/l,q.W/l); }
    public static ScaleRotation operator *(ScaleRotation a, ScaleRotation b) => new(
        a.w*b.x+a.x*b.w+a.y*b.z-a.z*b.y, a.w*b.y-a.x*b.z+a.y*b.w+a.z*b.x,
        a.w*b.z+a.x*b.y-a.y*b.x+a.z*b.w, a.w*b.w-a.x*b.x-a.y*b.y-a.z*b.z);
    public ScaleVector Column(int i) => i switch {
        0 => new(1-2*(y*y+z*z),2*(x*y+z*w),2*(x*z-y*w)),
        1 => new(2*(x*y-z*w),1-2*(x*x+z*z),2*(y*z+x*w)),
        _ => new(2*(x*z+y*w),2*(y*z-x*w),1-2*(x*x+y*y)) };
    public ScaleVector Apply(ScaleVector p) => Column(0)*p.X+Column(1)*p.Y+Column(2)*p.Z;
}

// Pure numeric snapshot, in MMD coordinates. Created on the Unity main thread
// before footwear lift; no Transform or other Unity object crosses to workers.
internal sealed class ScaleTargetSkeleton
{
    public readonly ScaleVector[][] Legs; // lower-body -> hip, hip -> knee, knee -> ankle, ankle -> toe
    public ScaleTargetSkeleton(ScaleVector[][] legs) { Legs=legs; }
    public double Height(int side) => -(Legs[side][1].Y+Legs[side][2].Y);
    public string Signature => string.Join(";", System.Linq.Enumerable.SelectMany(Legs,
        leg=>System.Linq.Enumerable.Select(leg,v=>FormattableString.Invariant($"{v.X:R},{v.Y:R},{v.Z:R}"))));
}

internal sealed class ScaleMotionSample
{
    // Offsets: center, groove, waist, body-center, lower-body, hip, knee, ankle.
    public ScaleRotation[] Parents;
    public ScaleRotation Foot, IkParent;
    public ScaleVector Translation, IkTranslation;
    public bool IkEnabled;
    public double Frame;
}

internal static class MotionScaleGeometry
{
    internal static readonly string[] Trunk = { "センター", "グルーブ", "腰", "体の重心", "下半身" };
    internal static BoneTrack Track(VmdMotion motion,string name) => motion.Bones.GetValueOrDefault(name)
        ?? motion.Bones.GetValueOrDefault(name.Replace("ＩＫ","IK"));
    internal static SwitchTrack Switch(VmdMotion motion,string name) => motion.Ik.GetValueOrDefault(name)
        ?? motion.Ik.GetValueOrDefault(name.Replace("ＩＫ","IK"));

    public static ScaleMotionSample[] Sample(VmdMotion motion,int side,CancellationToken cancel)
    {
        string prefix=side==0?"左":"右";
        var names=new List<string>(Trunk) { prefix+"足",prefix+"ひざ",prefix+"足首" };
        var tracks=names.ConvertAll(n=>Track(motion,n));
        var root=Track(motion,"全ての親"); var ik=Track(motion,prefix+"足ＩＫ"); var ip=Track(motion,prefix+"足IK親");
        var enabled=Switch(motion,prefix+"足ＩＫ");
        // Sample actual interpolated tracks on a temporal grid that includes all
        // original source frames (also at non-30 FPS). At least 60 Hz for FK.
        int subdivision=Math.Max(1,(int)Math.Ceiling(60/motion.SourceFramesPerSecond));
        double step=30/(motion.SourceFramesPerSecond*subdivision);
        int count=checked((int)motion.LastFrame*subdivision+1);
        var samples=new ScaleMotionSample[count];
        BonePose Pose(BoneTrack t,float f)=>t?.SampleSourceFrame(f)??new(Vector3.Zero,Quaternion.Identity);
        for(int i=0;i<count;i++)
        {
            if((i&127)==0) cancel.ThrowIfCancellationRequested();
            float frame=i/(float)subdivision;
            var rp=Pose(root,frame); var r=ScaleRotation.From(rp.Rotation); var p=ScaleVector.From(rp.Position);
            var parents=new ScaleRotation[tracks.Count];
            for(int j=0;j<tracks.Count;j++)
            {
                parents[j]=r; var pose=Pose(tracks[j],frame);
                p+=r.Apply(ScaleVector.From(pose.Position)); r*=ScaleRotation.From(pose.Rotation);
            }
            var parent=Pose(ip,frame); var target=Pose(ik,frame); var rootR=ScaleRotation.From(rp.Rotation);
            var parentR=rootR*ScaleRotation.From(parent.Rotation);
            var ikP=ScaleVector.From(rp.Position)+rootR.Apply(ScaleVector.From(parent.Position))+parentR.Apply(ScaleVector.From(target.Position));
            samples[i]=new() { Parents=parents,Translation=p,Foot=r,IkParent=parentR,IkTranslation=ikP,
                Frame=i*step,IkEnabled=ik!=null&&(enabled?.SampleSourceFrame(frame)??true) };
        }
        return samples;
    }
}
