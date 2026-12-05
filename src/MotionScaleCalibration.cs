using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace ALMMD;

internal sealed class ScaleSourceFit
{
    public int Samples, Rank;
    public bool Identified;
    public double Height, Rms, ResidualSensitivity, FirstHeight, SecondHeight, HeldOutRms;
    public double[] Parameters;
    public bool Usable => Identified && double.IsFinite(Height) && Height > ResidualSensitivity && Height > 0;
    public string Summary => FormattableString.Invariant($"n={Samples}, rank={Rank}, identified={Identified}, H={Height:G8}, residualSensitivity={ResidualSensitivity:G4}, rms={Rms:G4}, halves={FirstHeight:G8}/{SecondHeight:G8}, heldout={HeldOutRms:G4}");
}

internal sealed class MotionScaleResult
{
    public const string AlgorithmVersion = "leg-scale-1";
    public bool Calibrated;
    public double Scale;
    public string Method, Detail;
    public ScaleSourceFit[] Source;
    public ScaleContactFit Contact;
    public string Summary => FormattableString.Invariant($"{AlgorithmVersion}: {Method}, calibrated={Calibrated}, scale={Scale:G8}; {Detail}");
}

internal static class MotionScaleCalibration
{
    // Lifetime follows the immutable loaded VMD, not a filename/model-name
    // global cache. Content identity includes source FPS; target entries also
    // include algorithm version and every measured target offset.
    private sealed class Cache
    {
        public readonly object Gate=new();
        public ScaleMotionSample[][] Samples;
        public ScaleSourceFit[] Source;
        public readonly Dictionary<string,MotionScaleResult> Targets=new();
    }
    private static readonly ConditionalWeakTable<VmdMotion,Cache> Caches=new();
    public static MotionScaleResult Solve(VmdMotion motion,ScaleTargetSkeleton target,double fallback,CancellationToken cancel)
    {
        var cache=Caches.GetOrCreateValue(motion);
        lock(cache.Gate)
        {
            cancel.ThrowIfCancellationRequested();
            string key=FormattableString.Invariant($"{MotionScaleResult.AlgorithmVersion}/{motion.ContentHash}/{motion.SourceFramesPerSecond:R}/{target.Signature}/{fallback:R}");
            if(cache.Targets.TryGetValue(key,out var result))return result;
            if(cache.Samples==null)
            {
                var samples=new[] {MotionScaleGeometry.Sample(motion,0,cancel),MotionScaleGeometry.Sample(motion,1,cancel)};
                var fits=new[]{FitSource(samples[0],cancel),FitSource(samples[1],cancel)};
                cache.Samples=samples; cache.Source=fits;
            }
            var source=cache.Source;
            double numerator=0,denominator=0;
            for(int side=0;side<2;side++) if(source[side].Usable && target.Height(side)>0)
            { numerator+=source[side].Height*target.Height(side); denominator+=source[side].Height*source[side].Height; }
            string detail=$"content={motion.ContentHash}; left[{source[0].Summary}]; right[{source[1].Summary}]";
            if(denominator>0)
                result=new() {Calibrated=true,Scale=numerator/denominator,Method="FK/IK",Source=source,Detail=detail};
            else
            {
                var contact=ScaleContactCalibration.Fit(cache.Samples,target,fallback,cancel);
                result=new() {Calibrated=contact.Usable,Scale=contact.Usable?contact.Scale:fallback,Method=contact.Usable?"FK contact":"compatibility (scale unobserved)",Source=source,Contact=contact,Detail=detail+"; contact["+contact.Summary+"]"};
            }
            cache.Targets.Add(key,result); return result;
        }
    }

    internal static ScaleSourceFit FitSource(ScaleMotionSample[] all,CancellationToken cancel)
    {
        var samples=all.Where(s=>s.IkEnabled).ToArray();
        var full=FitSourcePart(samples,cancel);
        double middle=all.Length==0?0:(all[0].Frame+all[^1].Frame)*.5;
        var firstSamples=samples.Where(s=>s.Frame<middle).ToArray();
        var lastSamples=samples.Where(s=>s.Frame>=middle).ToArray();
        var first=FitSourcePart(firstSamples,cancel); var last=FitSourcePart(lastSamples,cancel);
        full.FirstHeight=first.Identified?first.Height:double.NaN;
        full.SecondHeight=last.Identified?last.Height:double.NaN;
        full.HeldOutRms=Residual(lastSamples,first.Parameters);
        // Sensitivity to a perturbation with the observed residual norm does
        // not bound the unknown source-model error. It does not divide by sqrt(frame
        // count): neighboring motion frames are strongly correlated. Independent
        // halves contribute observed systematic variation when identifiable.
        if(first.Identified&&last.Identified) full.ResidualSensitivity=Math.Max(full.ResidualSensitivity,Math.Abs(first.Height-last.Height));
        return full;
    }

    private static ScaleSourceFit FitSourcePart(ScaleMotionSample[] samples,CancellationToken cancel)
    {
        const int columns=24; var ls=new ScaleLeastSquares(columns);
        Span<double> row=stackalloc double[columns];
        foreach(var sample in samples)
        {
            cancel.ThrowIfCancellationRequested();
            var b=sample.IkTranslation-sample.Translation;
            for(int axis=0;axis<3;axis++) { SourceRow(sample,axis,row); ls.Add(row,b[axis]); }
        }
        var solved=ls.Solve(); var quantity=new double[columns]; quantity[19]=quantity[22]=-1;
        var h=solved.Quantity(quantity); double rms=Residual(samples,solved.X);
        return new() { Samples=samples.Length,Rank=solved.Rank,Identified=h.Identified,Height=h.Value,Rms=rms,
            ResidualSensitivity=rms*Math.Sqrt(samples.Length)*h.Gain,Parameters=solved.X };
    }

    internal static void SourceRow(ScaleMotionSample sample,int axis,Span<double> row)
    {
        for(int j=0;j<8;j++) for(int k=0;k<3;k++) row[j*3+k]=(sample.Parents[j].Column(k)-sample.IkParent.Column(k))[axis];
    }

    private static double Residual(ScaleMotionSample[] samples,double[] x)
    {
        if(samples.Length==0)return double.NaN;
        Span<double> row=stackalloc double[24]; double sum=0;
        foreach(var sample in samples)
        {
            var b=sample.IkTranslation-sample.Translation;
            for(int axis=0;axis<3;axis++) { SourceRow(sample,axis,row); double e=-b[axis]; for(int j=0;j<24;j++)e+=row[j]*x[j]; sum+=e*e; }
        }
        return Math.Sqrt(sum/samples.Length);
    }
}
