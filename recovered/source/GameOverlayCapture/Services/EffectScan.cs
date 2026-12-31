using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

internal readonly record struct EffectSample(EffectRule Rule,bool Boss,string? Identity,bool? Present,int Score,string State);

// An unknown sample invalidates the baseline. Returning from a hidden panel or a
// different target must not look like the old target just lost an effect.
internal sealed class EffectTracker
{
    private string? identity;
    private bool? confirmed;
    private int streak;
    private long? last;
    internal bool? Present=>confirmed;

    internal bool Observe(EffectSample sample,long now)
    {
        if(last is long t && now<=t) return false;
        if(sample.Present==null || identity!=sample.Identity || last is long prior && now-prior>BossSampling.MaxGapMs)
        {
            streak=0;
            confirmed=null;
        }
        identity=sample.Identity;
        last=now;
        if(sample.Present is not bool found) return false;
        streak=found ? Math.Max(0,streak)+1 : Math.Min(0,streak)-1;
        if(streak is not (2 or -3)) return false;
        var before=confirmed;
        confirmed=found;
        return before.HasValue && before!=found && sample.Rule.OnGain==found;
    }
}

internal sealed class EffectScan
{
    private sealed record Band(bool Boss,EffectArea Area,EffectRule[] Rules);
    private readonly List<Band> bands=[];
    internal bool HasWork=>bands.Count>0;
    internal bool NeedsBoss=>bands.Any(b=>b.Boss);
    internal EffectScan(AlertSettings settings,int width,int height)
    {
        void Add(EffectGroup group,EffectArea? area,bool boss)
        {
            if(group.Active && area is {Valid:true} && area.Width==width && area.Height==height)
                bands.Add(new(boss,area,group.Rules.Where(r=>r.Alert.Enabled).ToArray()));
        }
        Add(settings.Buffs,settings.Buffs.Area,false);
        if(settings.Health is {} hp && hp.ClientWidth==width && hp.ClientHeight==height)
            Add(settings.Debuffs,settings.DebuffArea,true);
    }

    internal EffectSample[] Read(byte[] pixels,int stride,Int32Rect client,BossReading hp,CancellationToken token)
    {
        var results=new List<EffectSample>();
        foreach(var band in bands)
        {
            var area=band.Area.Box;
            string? identity=band.Boss ? hp.BossName : "self";
            string? reason=band.Boss && (hp.Percent is null or <=0 || identity==null) ? "보스 확인 대기" :
                !Visible(area,pixels,stride,client) ? "영역 확인 대기" : null;
            foreach(var rule in band.Rules)
            {
                if(reason!=null || rule.Width>area.Width || rule.Height>area.Height)
                {
                    results.Add(new(rule,band.Boss,identity,null,0,reason??"영역이 작음"));
                    continue;
                }
                int score=Match(area,rule,pixels,stride,client,token);
                bool? found=score>=86 ? true : score<=74 ? false : null;
                results.Add(new(rule,band.Boss,identity,found,score,found==null?"유사 아이콘":"확인 중"));
            }
        }
        return results.ToArray();
    }

    // Both game panels darken the scene behind them. Look for long edges in
    // the expected positions, tolerating a few pixels of drag imprecision.
    private static bool Visible(RectData box,byte[] p,int stride,Int32Rect client)
    {
        int Light(int x,int y)
        {
            int i=((client.Y+y)*stride+client.X+x)*4;
            return (p[i]+2*p[i+1]+p[i+2])/4;
        }
        bool Edge(bool horizontal,int edge,int direction)
        {
            int limit=horizontal?client.Height:client.Width;
            for(int d=-5;d<=5;d++)
            {
                int a=edge+d-3*direction,b=edge+d+3*direction;
                if(a<0 || b<0 || a>=limit || b>=limit) continue;
                int count=0;
                for(int i=1;i<=24;i++)
                {
                    int u=(horizontal?box.X:box.Y)+(horizontal?box.Width:box.Height)*i/25;
                    int delta=horizontal ? Light(u,a)-Light(u,b) : Light(a,u)-Light(b,u);
                    if(delta>=9) count++;
                }
                if(count>=14) return true;
            }
            return false;
        }
        bool left=Edge(false,box.X,1),right=Edge(false,box.X+box.Width,-1);
        return (left || right) && ((left && right) || Edge(true,box.Y,1) || Edge(true,box.Y+box.Height,-1));
    }

    // Pixel-aligned search over the entire band. Ignore the animated outside
    // border and lower-right counters. Reject unrelated positions cheaply.
    private static int Match(RectData box,EffectRule rule,byte[] pixels,int stride,Int32Rect client,CancellationToken token)
    {
        int w=rule.Width,h=rule.Height;
        var icon=rule.Pixels;
        Span<int> offsets=stackalloc int[64];
        Span<int> template=stackalloc int[64];
        int count=0;
        for(int i=0;i<64;i++)
        {
            int k=(i*27+19)%64;
            int x=1+(w-2)*(k%8)/8, y=1+(h-2)*(k/8)/8;
            if(x>=w*2/3 && y>=h*2/3) continue;
            offsets[count]=(y*stride+x)*4;
            template[count++]=(y*w+x)*4;
        }
        // A few colored pixels can be the only difference between two pet
        // effects. Verify close candidates at full resolution before accepting.
        int Verify(int at,int error)
        {
            int different=0,total=0;
            for(int y=1;y<h-1;y++) for(int x=1;x<w-1;x++)
            {
                if(x>=w*2/3 && y>=h*2/3) continue;
                int a=at+(y*stride+x)*4,b=(y*w+x)*4;
                int peak=Math.Max(Math.Abs(pixels[a]-icon[b]),
                    Math.Max(Math.Abs(pixels[a+1]-icon[b+1]),Math.Abs(pixels[a+2]-icon[b+2])));
                if(peak>76) different++;
                total++;
            }
            // Distinguish isolated noise from a recurring colored detail.
            int penalty=Math.Min(36,Math.Max(0,different-1)*720/total);
            return Math.Max(error,penalty*count*3);
        }
        int verifications=0;
        int limit=32*count*3;
        int best=limit;
        for(int y=0;y<=box.Height-h;y++)
        {
            token.ThrowIfCancellationRequested();
            int first=((box.Y+client.Y+y)*stride+box.X+client.X)*4;
            for(int at=first;at<=first+4*(box.Width-w);at+=4)
            {
                int error=0;
                for(int j=0;j<count;j++)
                {
                    int a=at+offsets[j],b=template[j];
                    error+=Math.Abs(pixels[a]-icon[b])+Math.Abs(pixels[a+1]-icon[b+1])+Math.Abs(pixels[a+2]-icon[b+2]);
                    if(error>=best || (j==7 && error>8*3*62)) {error=best;break;}
                }
                if(error<best)
                {
                    if(error<26*count*3)
                    {
                        // Repetitive, low-information crops are ambiguous. Bound full comparisons.
                        if(++verifications>512) return 80;
                        error=Verify(at,error);
                    }
                    if(error<best) best=error;
                }
                if(best==0) return 100;
            }
        }
        return best==limit?0:100-best/(count*3);
    }
}
