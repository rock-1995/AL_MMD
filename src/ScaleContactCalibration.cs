using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace ALMMD;

internal sealed class ScaleContactFit
{
    public bool Identified;
    public int Rank, Samples;
    public double Scale, ResidualSensitivity, ContactFraction, Rms, FirstScale, SecondScale, HeldOutRms;
    public double ContactVariance, SwingVariance, ContactPrior, HeldOutContactFraction;
    public double[] Parameters;
    public bool Usable => Identified&&double.IsFinite(Scale)&&Scale>ResidualSensitivity&&Scale>0;
    public string Summary=>FormattableString.Invariant($"n={Samples}, rank={Rank}, identified={Identified}, s={Scale:G8}, residualSensitivity={ResidualSensitivity:G4}, rmsVelocity={Rms:G4}, contactWeight={ContactFraction:G4}, halves={FirstScale:G8}/{SecondScale:G8}, heldoutVelocity={HeldOutRms:G4}, heldoutContactWeight={HeldOutContactFraction:G4}");
}

internal static class ScaleContactCalibration
{
    // P = G(AL leg vectors) + s D(VMD translations) + sum R_j u_j + R_foot r.
    // u describes the unknown source pivots in AL units, r a fixed contact
    // point in the foot frame. r allows toe/heel rolling without declaring the
    // ankle stationary. Constant world position vanishes under differencing.
    private const int Columns=22; // s; 5 upstream offsets; contact point per foot
    private sealed class Equation { public double[,] A; public double[] B; public double Frame; }
    public static ScaleContactFit Fit(ScaleMotionSample[][] samples,ScaleTargetSkeleton target,double seed,CancellationToken cancel)
    {
        var rows=Equations(samples,target);
        double sampleRate=samples.SelectMany(side=>side.Zip(side.Skip(1),(a,b)=>30/(b.Frame-a.Frame))).DefaultIfEmpty(60).Max();
        double floor=Math.Pow(Math.Max(target.Height(0),target.Height(1))*sampleRate*8*1.1920929e-7,2);
        var full=FitPart(rows,seed,floor,cancel);
        if(rows.Count==0)return full;
        double middle=(rows.Min(r=>r.Frame)+rows.Max(r=>r.Frame))*.5;
        var first=FitPart(rows.Where(r=>r.Frame<middle).ToList(),full.Scale>0?full.Scale:seed,floor,cancel);
        var lastRows=rows.Where(r=>r.Frame>=middle).ToList();
        var last=FitPart(lastRows,full.Scale>0?full.Scale:seed,floor,cancel);
        full.FirstScale=first.Identified?first.Scale:double.NaN; full.SecondScale=last.Identified?last.Scale:double.NaN;
        // Evaluate the learned stationary component on an independent half;
        // no recalibration of its scale or pivot/contact coordinates here.
        var held=Errors(lastRows,first.Parameters);
        double variance=Math.Max(floor,first.ContactVariance), broad=Math.Max(variance,first.SwingVariance);
        var weights=Weights(held,variance,broad,first.ContactPrior);
        full.HeldOutRms=WeightedRms(held,weights);
        full.HeldOutContactFraction=weights.Length>0?weights.Average():0;
        if(first.Identified&&last.Identified)full.ResidualSensitivity=Math.Max(full.ResidualSensitivity,Math.Abs(first.Scale-last.Scale));
        return full;
    }

    private static List<Equation> Equations(ScaleMotionSample[][] samples,ScaleTargetSkeleton target)
    {
        var rows=new List<Equation>();
        for(int side=0;side<2;side++)
        {
            var leg=target.Legs[side];
            ScaleVector G(ScaleMotionSample t)=>t.Parents[5].Apply(leg[0])+t.Parents[6].Apply(leg[1])+t.Parents[7].Apply(leg[2]);
            for(int i=1;i<samples[side].Length;i++)
            {
                var a=samples[side][i-1];var b=samples[side][i];
                if(a.IkEnabled!=b.IkEnabled)continue; // a discrete IK change is not a contact velocity
                double dt=(b.Frame-a.Frame)/30;
                if(!(dt>0))continue;
                var dg=(G(b)-G(a))*(1/dt);var dd=(b.Translation-a.Translation)*(1/dt);
                var eq=new Equation {A=new double[3,Columns],B=new[]{-dg.X,-dg.Y,-dg.Z},Frame=(a.Frame+b.Frame)*.5};
                for(int axis=0;axis<3;axis++)
                {
                    eq.A[axis,0]=dd[axis];
                    for(int j=0;j<5;j++)for(int k=0;k<3;k++)eq.A[axis,1+j*3+k]=(b.Parents[j].Column(k)-a.Parents[j].Column(k))[axis]/dt;
                    for(int k=0;k<3;k++)eq.A[axis,16+side*3+k]=(b.Foot.Column(k)-a.Foot.Column(k))[axis]/dt;
                }
                rows.Add(eq);
            }
        }
        return rows;
    }

    private static ScaleContactFit FitPart(List<Equation> rows,double seed,double floor,CancellationToken cancel)
    {
        if(rows.Count==0)return new(){Parameters=new double[Columns]};
        var ones=Enumerable.Repeat(1.0,rows.Count).ToArray();
        var initial=Solve(rows,ones,cancel);
        var scaleQuantity=new double[Columns];scaleQuantity[0]=1;
        // Removing or reweighting rows cannot eliminate an existing nullspace.
        // Do not run a contact classification for intrinsically ambiguous data.
        if(!initial.Quantity(scaleQuantity).Identified)
            return new(){Parameters=initial.X,Samples=rows.Count,Rank=initial.Rank};
        // Two starting models avoid depending solely on the old head/18
        // estimate. Mixture weights and both velocity variances are fitted;
        // there is no prescribed percentage of frames declared to be contact.
        var seeds=new[]{initial.X,(double[])initial.X.Clone()}; seeds[1][0]=seed;
        ScaleContactFit best=null; double bestScore=double.PositiveInfinity;
        foreach(var start in seeds)
        {
            var x=start; var errors=Errors(rows,x);
            double broad=Math.Max(floor,errors.Average()/3), narrow=Math.Max(floor,broad*.01), fraction=.5;
            double[] weights=ones; ScaleLeastSquares.Solution solved=initial;
            for(int iteration=0;iteration<40;iteration++)
            {
                cancel.ThrowIfCancellationRequested();
                weights=Weights(errors,narrow,broad,fraction);
                // Both components inform the mean; the swing component is
                // allowed its own variance and consequently has less influence.
                var precision=weights.Select(w=>w+(1-w)*narrow/broad).ToArray();
                solved=Solve(rows,precision,cancel); x=solved.X; errors=Errors(rows,x);
                double sum=weights.Sum(), total=0,other=0;
                for(int i=0;i<rows.Count;i++){total+=weights[i]*errors[i];other+=(1-weights[i])*errors[i];}
                double nextNarrow=Math.Max(floor,total/Math.Max(3*sum,1e-30));
                double nextBroad=Math.Max(nextNarrow,other/Math.Max(3*(rows.Count-sum),1e-30));
                fraction=sum/rows.Count;
                bool done=Math.Abs(nextNarrow-narrow)<=1e-6*narrow&&Math.Abs(nextBroad-broad)<=1e-6*broad;
                narrow=nextNarrow;broad=nextBroad;
                if(done)break;
            }
            // Refit only the stationary equation with its posterior weights.
            // This prevents the broad swing component pulling the unit scale.
            weights=Weights(errors,narrow,broad,fraction); solved=Solve(rows,weights,cancel); x=solved.X; errors=Errors(rows,x);
            var functional=new double[Columns];functional[0]=1;var s=solved.Quantity(functional);
            double rms=WeightedRms(errors,weights), score=0;
            foreach(double e in errors)score-=LogDensity(e,narrow,broad,fraction);
            if(score<bestScore)
            {
                bestScore=score;best=new(){Identified=s.Identified,Rank=solved.Rank,Samples=rows.Count,Scale=s.Value,Parameters=x,
                    ContactFraction=weights.Average(),Rms=rms,ResidualSensitivity=rms*Math.Sqrt(weights.Sum())*s.Gain,
                    ContactVariance=narrow,SwingVariance=broad,ContactPrior=fraction};
            }
        }
        return best??new(){Parameters=new double[Columns]};
    }

    private static ScaleLeastSquares.Solution Solve(List<Equation> rows,double[] weights,CancellationToken cancel)
    {
        var ls=new ScaleLeastSquares(Columns);Span<double> row=stackalloc double[Columns];
        for(int i=0;i<rows.Count;i++)
        {
            if((i&127)==0)cancel.ThrowIfCancellationRequested();
            for(int axis=0;axis<3;axis++){for(int k=0;k<Columns;k++)row[k]=rows[i].A[axis,k];ls.Add(row,rows[i].B[axis],weights[i]);}
        }
        return ls.Solve();
    }
    private static double[] Errors(List<Equation> rows,double[] x)
    {
        var errors=new double[rows.Count];
        for(int i=0;i<rows.Count;i++)for(int axis=0;axis<3;axis++)
        { double e=-rows[i].B[axis];for(int k=0;k<Columns;k++)e+=rows[i].A[axis,k]*x[k];errors[i]+=e*e; }
        return errors;
    }
    private static double WeightedRms(double[] errors,double[] weights)
    { double sum=0,total=0;for(int i=0;i<errors.Length;i++){sum+=weights[i];total+=weights[i]*errors[i];}return sum>0?Math.Sqrt(total/sum):double.NaN; }
    private static double[] Weights(double[] errors,double narrow,double broad,double fraction)
    {
        var weights=new double[errors.Length];
        for(int i=0;i<errors.Length;i++)
        { double a=Math.Log(Math.Max(fraction,1e-30))-1.5*Math.Log(narrow)-errors[i]/(2*narrow);
          double b=Math.Log(Math.Max(1-fraction,1e-30))-1.5*Math.Log(broad)-errors[i]/(2*broad);
          weights[i]=1/(1+Math.Exp(Math.Clamp(b-a,-700,700))); }
        return weights;
    }
    private static double LogDensity(double e,double narrow,double broad,double fraction)
    {
        double a=Math.Log(Math.Max(fraction,1e-30))-1.5*Math.Log(narrow)-e/(2*narrow);
        double b=Math.Log(Math.Max(1-fraction,1e-30))-1.5*Math.Log(broad)-e/(2*broad);
        double max=Math.Max(a,b);return max+Math.Log(Math.Exp(a-max)+Math.Exp(b-max));
    }
}
