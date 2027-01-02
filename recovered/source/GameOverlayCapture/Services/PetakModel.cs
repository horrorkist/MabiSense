using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace GameOverlayCapture.Services;

// Small RBF SVM. Only a preview build includes the weights, which are read
// on first use. No image buffers, training data or inference runtime are loaded.
internal static class PetakModel
{
    internal const int Count=37;
    private static readonly Lazy<(double Weight,byte[] Features)[]> vectors=new(()=>
    {
        using var stream=typeof(PetakModel).Assembly.GetManifestResourceStream("MabiSense.Petak.svm");
        if(stream==null) return [];
        using var reader=new StreamReader(stream);
        return reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries)
            .Select(line=>line.Split('\t'))
            .Select(row=>(double.Parse(row[0],CultureInfo.InvariantCulture),Convert.FromBase64String(row[1])))
            .ToArray();
    });

    internal static double Kernel(ReadOnlySpan<byte> a,ReadOnlySpan<byte> b)
    {
        int squared=0;
        for(int j=0;j<Count;j++)
        {
            int d=a[j]-b[j];
            squared+=d*d;
        }
        return Math.Exp(-.55*squared/(80*80))+.2;
    }

    internal static double Score(ReadOnlySpan<byte> features)
    {
        double score=0;
        foreach(var (weight,vector) in vectors.Value) score+=weight*Kernel(features,vector);
        return score;
    }
}

internal readonly record struct PetakPose(double Score,int X,int Y,int Height,
    double Upper,double Lower,double Fraction,double Centre,double LegSpread=1,
    double AxeReach=0,double ArmSpread=0)
{
    internal static PetakPose From(double score,int x,int y,int height,ReadOnlySpan<byte> f) =>
        new(score,x,y,height,f[30]/80d,f[31]/80d,f[32]/80d,f[33]/80d,f[35]/80d,
            f[34]/80d,f[36]/80d);
}

internal sealed class PetakWindow
{
    private long? start,first;
    private bool done;
    internal bool Fired {get;private set;}
    internal int Frames {get;private set;}
    internal int Bars {get;private set;}
    internal int Names {get;private set;}
    internal int Bodies {get;private set;}
    internal int Votes {get;private set;}
    internal int Stale {get;private set;}

    internal void RecordScan(PetakScan scan)
    {
        Frames++;
        if(scan.HasBar) Bars++;
        if(scan.FoundName) Names++;
    }

    internal string Summary=>Fired ? "무적기 알림 발생" :
        Frames==0 ? "85% 확인" :
        Bars==0 ? "체력 판독 대기" :
        Names==0 ? "머리 위 이름 미검출" :
        Bodies==0 ? "몸체 미검출" :
        Votes==0 ? "준비 동작 미검출" : "준비 동작 재확인 대기";

    internal string Details=>$"감지 {Frames}회 · 체력 확인 {Bars}회 · 이름 {Names}회 · 몸체 {Bodies}회 · 준비 자세 {Votes}회 · 지연 {Stale}회";
    private readonly System.Collections.Generic.Queue<(long Time,PetakPose Pose)> history=new();

    internal void Confirm(decimal hp,long at)
    {
        if(hp<84m) done=true;
        if(PetakScan.InRange(hp)) start??=at;
    }

    internal void Interrupt()
    {
        first=null;
        history.Clear();
    }

    // In an overhead view the blade can project below the waist even while
    // raised. Measure the outward movement in body coordinates. A pan on its
    // own cannot extend the arms or change the normalized blade position.
    private bool Extending(PetakPose pose,long time)
    {
        if(pose.AxeReach<.34 || pose.ArmSpread<.31) return false;
        bool raised=pose.Fraction>.60 && pose.Upper>.35 && pose.Centre<.40;
        bool acrossBody=pose.Lower>.34 && pose.ArmSpread>.55 && pose.AxeReach>.45;
        if(!raised && !acrossBody) return false;
        (long At,PetakPose Pose)? baseline=null;
        foreach(var (at,prior) in history)
        {
            if(time-at>1000 || time-at<100) continue;
            double ratio=(double)pose.Height/prior.Height;
            if(ratio is <.78 or >.965 || prior.AxeReach is <.08 or >.34 ||
                prior.ArmSpread>.4 || pose.AxeReach-prior.AxeReach<.14 ||
                pose.ArmSpread-prior.ArmSpread<.15) continue;
            if(baseline is {} start && at-start.At>=100 &&
                Math.Abs(prior.Height-start.Pose.Height)<.07*prior.Height &&
                Math.Abs(prior.AxeReach-start.Pose.AxeReach)<.10 &&
                Math.Abs(prior.ArmSpread-start.Pose.ArmSpread)<.14) return true;
            baseline=(at,prior);
        }
        return false;
    }

    private bool Windup(PetakPose pose,long time)
    {
        // Clothing can blend into the background for several samples.
        // Keep a longer baseline only for the stationary, low-axe comparison.
        while(history.TryPeek(out var oldest) && time-oldest.Time>1400) history.Dequeue();
        bool moving=false,idle=false,crouch=false,lift=false;
        int sideRest=0,wideRest=0;
        bool lowered=false;
        bool sideOn=pose.LegSpread<.48;
        foreach(var (at,prior) in history)
        {
            double dx=Math.Abs(pose.X-prior.X)/(double)pose.Height;
            double dy=(pose.Y-prior.Y)/(double)prior.Height;
            double ratio=(double)pose.Height/prior.Height;
            // From the side the blade can disappear behind the torso. Look for
            // a settled, low axe changing to a shorter, wider stance with the
            // feet still planted, even when the orange edge is occluded.
            if(sideOn && prior.LegSpread<.34 && pose.LegSpread>prior.LegSpread+.025 &&
                prior.Lower>.4 && prior.Fraction<.3 && prior.Centre>.56 &&
                dx<.105 && dy is >.085 and <.215 && ratio is >.80 and <.97 &&
                Math.Abs(dy+ratio-1)<.105 && pose.Lower<prior.Lower-.16 &&
                pose.Centre<prior.Centre-.10) sideRest++;
            if(time-at>900) continue;
            lowered|=prior.Fraction<.45 && prior.Lower>.25;
            // In a frontal view a spread stance can keep nearly the same
            // measured height. Check the change in leg span and axe position.
            if(dx<.14 && dy is >.08 and <.22 && ratio is >.75 and <1.03 &&
                pose.LegSpread>.92 && pose.LegSpread>prior.LegSpread+.35 &&
                prior.Fraction<.48 && pose.Fraction>.6 && pose.Centre<.44 &&
                pose.Upper>prior.Upper+.14) wideRest++;
            // A panning camera invalidates absolute screen-space displacement.
            moving|=dx>.65 || Math.Abs(pose.Y-prior.Y)>.55*pose.Height;
            idle|=dx<.045 && Math.Abs(dy)<.03 && time-at>=200 && pose.Fraction<.56 && pose.Lower>.24;
            // In a fixed view the upper label drops but the feet stay planted.
            crouch|=dx<.22 && dy is >.07 and <.25 && ratio is >.65 and <.94 &&
                Math.Abs(dy+ratio-1)<.105 && pose.Lower<prior.Lower-.07 && pose.Fraction>.6;
            // Under rotation compare only within-body axe height and density.
            lift|=time-at<=600 && prior.Fraction<.45 && prior.Lower>.27 &&
                pose.Fraction>.6 && pose.Lower<.27 && pose.Upper>.24 && pose.Centre<.43;
        }
        bool extending=Extending(pose,time);
        history.Enqueue((time,pose));
        if(extending) return true;
        // Finishing the previous swing can look just like a side-on windup.
        // A static side view needs a transition, not just a high model score.
        if(!moving && wideRest>=2) return true;
        if(sideOn && !moving) return sideRest>=2 || crouch && pose.Score>=-1.4;
        if(sideOn && !lowered) return false;
        return pose.Score>=.25 && !idle || (moving ? lift && pose.Score>=-.65 : crouch && pose.Score>=-1.4);
    }

    internal bool Searching(long now)=>!done && start is long tick && now>=tick && now-tick<16000;

    internal bool Observe(PetakPose? pose,long sampled,long now,bool visible)
    {
        if(!visible || !Searching(now) || sampled<start || sampled>now || now-sampled>450)
        {
            if(visible && now-sampled>450) Stale++;
            Interrupt();
            return false;
        }
        if(pose==null) return false; // Allow one occluded sample.
        Bodies++;
        if(!Windup(pose.Value,sampled)) { first=null; return false; }
        Votes++;
        if(first is not long prior || sampled-prior>BossSampling.MaxGapMs)
        {
            first=sampled;
            return false;
        }
        if(sampled-prior<100) return false;
        Fired=done=true;
        return true;
    }
}
