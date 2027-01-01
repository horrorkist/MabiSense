using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

internal readonly record struct EffectSample(EffectRule Rule,bool Boss,string? Identity,bool? Present,int Score,string State,
    int? Seconds=null,bool MinutesOnly=false)
{
    internal bool UncertainRow { get; init; }
    internal string TimeLabel=>Seconds is not int n ? "시간 대기" :
        MinutesOnly ? $"{n/60}분" : n>=60 ? $"{n/60}분 {n%60}초" : $"{n}초";
}

// An unknown sample invalidates the baseline. Returning from a hidden panel or a
// different target must not look like the old target just lost an effect.
internal sealed class EffectTracker
{
    private string? identity;
    private bool? confirmed;
    private int streak;
    private bool warned;
    private bool returningBoss;
    private int? previousSeconds;
    private bool ObserveTime(EffectSample sample)
    {
        int? seconds=sample.Present==true ? sample.Seconds : null;
        var previous=previousSeconds;
        previousSeconds=seconds;
        if(streak==-3 || (seconds>30 && previous>30))
        {
            warned=false;
            returningBoss=false;
        }
        // A hidden boss may have crossed the deadline. Still require two
        // fresh, consistent seconds readings from the same visible effect.
        int minimum=returningBoss ? 0 : 28;
        if(warned || sample.MinutesOnly || seconds is not int current || previous is not int prior ||
           current<minimum || prior>30 || current>prior || prior-current>1) return false;
        warned=true;
        returningBoss=false;
        return true;
    }
    private long? last;
    private long? lastIcon;
    private const int BlinkWindowMs=1400;
    internal bool? Present=>confirmed;

    internal bool Observe(EffectSample sample,long now)
    {
        if(last is long t && now<=t) return false;
        bool gap=last is long prior && now-prior>BossSampling.MaxGapMs;
        bool changed=sample.Identity!=null && sample.Identity!=identity;
        bool blinking=!sample.Boss && sample.Rule.BlinksOnGain;
        // Bridge a brief hole in an otherwise visible list. Losing the panel,
        // changing targets or skipping captures still invalidates the baseline.
        bool recent=blinking && !gap && sample.Identity==identity &&
            lastIcon is long seen && now-seen<=BlinkWindowMs;
        if(recent && sample.UncertainRow)
        {
            last=now;
            streak=0;
            return false;
        }
        if(sample.Present==null || identity!=sample.Identity || gap)
        {
            streak=0;
            confirmed=null;
            lastIcon=null;
            previousSeconds=null;
            if(changed)
            {
                warned=false;
                returningBoss=false;
            }
            else if(sample.Boss && identity!=null && !warned &&
                (gap || (sample.Present==null && sample.Score==0)))
                returningBoss=true;
        }
        identity=sample.Identity??identity;
        last=now;
        if(sample.Present is not bool found) return false;
        streak=found ? Math.Max(0,streak)+1 : Math.Min(0,streak)-1;
        var before=confirmed;
        bool transition=streak is 2 or -3;
        if(blinking)
        {
            // Two sightings can straddle a dark phase. Require sustained
            // absence before rearming, and ignore a final flash at 0–1 s.
            if(found)
            {
                transition=recent;
                lastIcon=now;
            }
            else transition=streak<=-3 && !recent;
        }
        if(transition) confirmed=found;
        if(sample.Rule.When==EffectTiming.Expiry) return ObserveTime(sample);
        if(blinking && found)
        {
            // A flashing digit can disappear on the second sighting.
            int? remaining=sample.Seconds ?? (recent ? previousSeconds : null);
            previousSeconds=remaining;
            if(remaining<=1) return false;
        }
        return transition && before.HasValue && before!=found &&
            (sample.Rule.When==EffectTiming.Both || (sample.Rule.When==EffectTiming.Gain)==found);
    }
}

internal sealed class EffectScan
{
    private sealed class Band(bool boss,EffectArea? manual,EffectRule[] rules)
    {
        internal readonly bool Boss=boss;
        internal readonly EffectRule[] Rules=rules;
        internal readonly EffectArea? Manual=manual;
        internal EffectArea? Area=manual;
    }
    private readonly List<Band> bands=[];
    private readonly BuffLabelReader? labels;
    private readonly HashSet<EffectRule> framedBuffs=[];
    private readonly Dictionary<EffectRule,EffectRule[]> enlarged=[];
    private readonly Dictionary<EffectRule,EffectRule> dimmed=[];
    private readonly Dictionary<EffectRule,(Int32Rect Icon,bool LeftEdge)> buffRows=[];
    private readonly HudSearch buffSearch=new(1400,shrinkDelayMs:800),gaugeSearch=new(1600),partySearch=new(2000);
    private readonly bool scanGauge,scanParty,automaticStrip;
    private readonly RectData? fixedGauge,fixedParty;
    private RectData? gauge,partyArea;
    internal bool HasWork=>bands.Count>0 || scanGauge || scanParty;
    internal PartySample[]? ReadParty(byte[] pixels,int stride,Int32Rect client)=>
        !scanParty ? null : partyArea==null ? [] : PartyScan.Read(pixels,stride,client,partyArea,fixedParty==null);
    internal int? ReadTuairim(byte[] pixels,int stride,Int32Rect client)=>
        gauge==null ? null : TuairimGauge.Read(pixels,stride,client,gauge);
    internal bool NeedsBoss=>bands.Any(b=>b.Boss);
    internal EffectScan(AlertSettings settings,int width,int height,
        Func<BitmapSource,double,CancellationToken,Task<string>>? recognize=null)
    {
        if(settings.Buffs.Active) labels=new(settings.Buffs,recognize);
        EffectArea? Fits(EffectArea? a)=>a is {Valid:true} && a.Width==width && a.Height==height ? a : null;
        void Add(EffectGroup group,bool boss)
        {
            if(!group.Active) return;
            var rules=group.SelectedRules.Where(r=>r.Alert.Enabled).ToArray();
            var band=new Band(boss,Fits(group.Area),rules);
            if(boss) band.Area??=Fits(EffectArea.Above(settings.Health));
            bands.Add(band);
            foreach(var rule in rules.Where(r=>r.Width==16 && r.Height==16))
            {
                if(!boss && rule.BlinksOnGain && !labels!.Required(rule))
                    dimmed[rule]=rule with { Pixels=rule.Pixels.Select(b=>(byte)(b/2)).ToArray() };
                if(!boss && (rule.When==EffectTiming.Expiry || labels!.Required(rule)) && HasFrame(rule.Pixels,0)) framedBuffs.Add(rule);
                if(boss && (band.Area==null || band.Area.Box.Height<=80))
                    enlarged[rule]=[Scale(rule,24,false),Scale(rule,24,true),Scale(rule,32,false),Scale(rule,32,true)];
            }
        }
        automaticStrip=Fits(settings.Debuffs.Area)==null;
        scanGauge=settings.ScanTuairim;
        if(scanGauge) fixedGauge=gauge=TuairimGauge.Region(settings.TuairimArea,width,height);
        scanParty=settings.Party.Enabled;
        if(scanParty && settings.Party.Fits(width,height)) fixedParty=partyArea=settings.Party.Area?.Box;
        Add(settings.Buffs,false);
        Add(settings.Debuffs,true);
    }

    internal HudRegions Locate(byte[] pixels,int stride,Int32Rect client,HealthRegion? health,long now,CancellationToken token)
    {
        EffectArea? Area(RectData? box)=>box==null ? null : new(box,client.Width,client.Height);
        EffectArea? buffs=null,debuffs=null;
        foreach(var band in bands)
        {
            if(band.Boss)
                debuffs=band.Area=band.Manual??EffectArea.Above(health);
            else
            {
                buffs=band.Manual??Area(buffSearch.Track(now,prior=>HudDiscovery.Buffs(pixels,stride,client,prior,token)));
                if(band.Area?.Box.X!=buffs?.Box.X || band.Area?.Box.Y!=buffs?.Box.Y) buffRows.Clear();
                band.Area=buffs;
            }
        }
        if(scanGauge && fixedGauge==null)
            gauge=gaugeSearch.Track(now,prior=>HudDiscovery.Gauge(pixels,stride,client,prior,token));
        if(scanParty && fixedParty==null)
            partyArea=partySearch.Track(now,prior=>PartyScan.Locate(pixels,stride,client,prior,token));
        return new(health,buffs,debuffs,Area(gauge),Area(partyArea));
    }

    internal EffectSample[] Read(byte[] pixels,int stride,Int32Rect client,BossReading hp,CancellationToken token) =>
        ReadAsync(pixels,stride,client,hp,token).GetAwaiter().GetResult();

    internal async Task<EffectSample[]> ReadAsync(byte[] pixels,int stride,Int32Rect client,BossReading hp,CancellationToken token)
    {
        var results=new List<EffectSample>();
        foreach(var band in bands)
        {
            if(band.Area==null)
            {
                foreach(var rule in band.Rules)
                    results.Add(new(rule,band.Boss,band.Boss ? null : "self",null,0,"자동 탐색 중"));
                continue;
            }
            var area=band.Area.Box;
            string? identity=band.Boss ? hp.BossName : "self";
            bool waiting=band.Boss && (hp.Percent is null or <=0 || string.IsNullOrWhiteSpace(identity));
            bool visible=!waiting && Visible(area,pixels,stride,client);
            var frames=!waiting && (!visible || !band.Boss && framedBuffs.Count>0)
                ? IconFrames(area,pixels,stride,client,token) : null;
            bool checkMatch=false;
            if(!waiting && !visible)
            {
                // A native frame can belong to an untracked effect. Its presence
                // still proves the list is there when the tracked icon expires.
                visible=frames!.Any(f=>NativeFrame(pixels,((client.Y+f.Y)*stride+client.X+f.X)*4,stride));
                if(!visible)
                {
                    var (dark,detail)=Inspect(area,pixels,stride,client);
                    // The automatic strip shares the currently recognized nameplate.
                    // It can legitimately be empty. A manually picked area cannot
                    // rely on that anchor, so require actual icon evidence there.
                    visible=band.Boss && automaticStrip && dark;
                    checkMatch=!visible && dark && detail;
                }
            }
            string? reason=waiting ? "보스 확인 대기" : !visible && !checkMatch ? "영역 확인 대기" : null;
            int start=results.Count;
            foreach(var rule in band.Rules)
            {
                if(reason!=null || rule.Width>area.Width || rule.Height>area.Height)
                {
                    results.Add(new(rule,band.Boss,identity,null,0,reason??"영역이 작음"));
                    continue;
                }
                int score;
                Int32Rect position;
                List<Int32Rect>? candidates=!band.Boss && labels!.Required(rule) ? [] : null;
                if(!band.Boss && frames!=null && framedBuffs.Contains(rule))
                {
                    score=0;
                    position=default;
                    foreach(var frame in frames)
                    {
                        int candidate=Match(frame,rule,pixels,stride,client,token,out var location,candidates);
                        if(candidate>score) {score=candidate;position=location;}
                        if(score==100 && candidates==null) break;
                    }
                }
                else score=Match(area,rule,pixels,stride,client,token,out position,candidates);
                if(score<PresentScore && enlarged.TryGetValue(rule,out var variants))
                {
                    foreach(var variant in variants)
                    {
                        if(variant.Width>area.Width || variant.Height>area.Height) continue;
                        int other=Match(area,variant,pixels,stride,client,token,out var location);
                        if(other>score) {score=other;position=location;}
                        if(score>=PresentScore) break;
                    }
                }
                bool? found=score>=PresentScore ? true : score<=74 ? false : null;
                EffectTime time=default;
                if(found!=true && dimmed.TryGetValue(rule,out var dim))
                {
                    // Inactive favourites also use half brightness. Only a
                    // countdown on this exact row can corroborate a dim icon.
                    int faint=Match(area,dim,pixels,stride,client,token,out var slot);
                    if(faint>=94)
                    {
                        var clock=EffectTime.Read(pixels,stride,client,area,slot,false);
                        if(clock.Seconds is >=0 and <=30)
                        {
                            found=true;
                            score=faint;
                            position=slot;
                            time=clock;
                        }
                    }
                }
                if(found==true && candidates!=null)
                {
                    var match=await labels!.SelectAsync(rule,candidates,pixels,stride,client,area,token).ConfigureAwait(false);
                    if(match.Found==null)
                    {
                        results.Add(new(rule,false,identity,null,score,match.Reason!));
                        continue;
                    }
                    found=match.Found;
                    if(found==true) position=match.Position;
                }
                // A different part of the panel can still be visible under an
                // inventory window. Verify the row before inferring a transition.
                if(!band.Boss && rule.When!=EffectTiming.Expiry && rule.Width==16 && rule.Height==16)
                {
                    if(found==true && HasFrame(pixels,((position.Y+client.Y)*stride+position.X+client.X)*4))
                        buffRows[rule]=(position,RowEdge(position,pixels,stride,client));
                    else if(found==false && buffRows.TryGetValue(rule,out var row))
                    {
                        if(CoveredRow(row.Icon,row.LeftEdge,area,pixels,stride,client))
                        {
                            results.Add(new(rule,false,identity,null,score,"목록 가림"){UncertainRow=true});
                            continue;
                        }
                        buffRows.Remove(rule);
                    }
                }
                if(checkMatch && score>=92 && Inspect(new(position.X,position.Y,position.Width,position.Height),
                    pixels,stride,client).Detail) visible=true;
                if(found==true && time.Seconds==null && (rule.When==EffectTiming.Expiry || !band.Boss && rule.BlinksOnGain))
                    time=EffectTime.Read(pixels,stride,client,area,position,band.Boss);
                results.Add(new(rule,band.Boss,identity,found,score,found==null?"유사 아이콘":"확인 중",time.Seconds,time.MinutesOnly)
                    {UncertainRow=found==null});
            }
            if(checkMatch && !visible)
                for(int i=start;i<results.Count;i++)
                    results[i]=new(results[i].Rule,band.Boss,identity,null,0,"영역 확인 대기");
        }
        return results.ToArray();
    }

    // The native 16px buff icons have a common alternating gold/dark top edge.
    // Locate it once per frame instead of rescanning the whole panel for each
    // timed or shared effect. Unframed rules retain full-area matching.
    private static bool HasFrame(byte[] p,int at)
    {
        int red=at+2;
        return Math.Abs(p[red+4]-173)<=28 && Math.Abs(p[red+8]-82)<=28 &&
               Math.Abs(p[red+16]-181)<=28 && Math.Abs(p[red+40]-181)<=28 &&
               Math.Abs(p[red+52]-74)<=28 && Math.Abs(p[red+56]-173)<=28;
    }

    // Verify additional green/blue samples and the opposite edge before trusting
    // the fast red-channel prefilter as evidence of a visible panel.
    private static bool NativeFrame(byte[] p,int at,int stride)
    {
        int bottom=at+15*stride*4;
        return p[at+4]<36 && Math.Abs(p[at+5]-82)<32 && Math.Abs(p[at+17]-115)<32 &&
            Math.Abs(p[bottom+10]-148)<42 && Math.Abs(p[bottom+14]-49)<32 && Math.Abs(p[bottom+22]-148)<42;
    }

    // The list darkens the scene starting 13px before each native icon.
    // Compare adjacent pixels so a window covering just this row also
    // removes this edge, regardless of the selected inventory theme.
    private static bool RowEdge(Int32Rect icon,byte[] p,int stride,Int32Rect client)
    {
        if(icon.X<14) return false;
        int count=0;
        for(int y=0;y<16;y++)
        {
            int i=((icon.Y+client.Y+y)*stride+icon.X+client.X-13)*4;
            int outside=(p[i-4]+2*p[i-3]+p[i-2])/4;
            int delta=outside-(p[i]+2*p[i+1]+p[i+2])/4;
            if(delta>=9 || EffectRegion.DimEdge(outside,delta)) count++;
        }
        return count>=10;
    }

    private static bool CoveredRow(Int32Rect icon,bool hadEdge,RectData area,byte[] p,int stride,Int32Rect client)
    {
        int at=((icon.Y+client.Y)*stride+icon.X+client.X)*4;
        // A replacement icon or a greyed-out native frame means this
        // slot is unobstructed. Disabled icons use half brightness.
        if(HasFrame(p,at) && NativeFrame(p,at,stride)) return false;
        bool Dim(int x,int red)=>Math.Abs(p[at+x*4+2]*2-red)<24;
        if(Dim(1,173) && Dim(2,82) && Dim(4,181) && Dim(10,181) && Dim(13,74) && Dim(14,173)) return false;

        bool edge=RowEdge(icon,p,stride,client);
        if(hadEdge && !edge) return true;
        // A large light patch is inconsistent with a shaded empty slot.
        // Also inspect the first 36px of the label next to the icon.
        int bright=0,letters=0,width=Math.Min(54,area.X+area.Width-icon.X);
        for(int y=0;y<16;y++)
        {
            int offset=at+y*stride*4;
            for(int x=0;x<width;x++)
            {
                int i=offset+x*4;
                if(Math.Min(p[i],Math.Min(p[i+1],p[i+2]))<175) continue;
                if(x<16) bright++;
                else if(x>=18) letters++;
            }
        }
        if(bright>=128) return true;
        // In a compact list a later row cannot remain below an empty
        // hole. This also works on black backgrounds without visible edges.
        if(!edge || letters<12)
            for(int y=icon.Y+16;y<=area.Y+area.Height-16;y++)
            {
                int i=at+(y-icon.Y)*stride*4;
                if(HasFrame(p,i) && NativeFrame(p,i,stride)) return true;
            }
        return false;
    }

    private static (bool Dark,bool Detail) Inspect(RectData box,byte[] p,int stride,Int32Rect client)
    {
        int total=0,dark=0,min=255,max=0;
        int step=Math.Max(1,Math.Min(box.Width,box.Height)/24);
        for(int y=0;y<box.Height;y+=step)
        for(int x=0;x<box.Width;x+=step)
        {
            int i=((client.Y+box.Y+y)*stride+client.X+box.X+x)*4;
            int value=(p[i]+2*p[i+1]+p[i+2])/4;
            if(value<48) dark++;
            min=Math.Min(min,value);
            max=Math.Max(max,value);
            total++;
        }
        return (dark*2>=total,max-min>=35);
    }

    private static List<RectData> IconFrames(RectData box,byte[] p,int stride,Int32Rect client,CancellationToken token)
    {
        var candidates=new List<RectData>();
        for(int y=box.Y;y<=box.Y+box.Height-16;y++)
        {
            token.ThrowIfCancellationRequested();
            int at=((y+client.Y)*stride+box.X+client.X)*4;
            for(int x=box.X;x<=box.X+box.Width-16;x++,at+=4)
                if(HasFrame(p,at)) candidates.Add(new(x,y,16,16));
        }
        return candidates;
    }

    // Build comparison templates once per capture session for point and linear filtering.
    // The tracker and saved profile always use the original rule.
    private static EffectRule Scale(EffectRule rule,int size,bool linear)
    {
        var data=new byte[size*size*4];
        for(int y=0;y<size;y++)
        for(int x=0;x<size;x++)
        {
            double u=Math.Clamp((x+0.5)*16/size-0.5,0,15);
            double v=Math.Clamp((y+0.5)*16/size-0.5,0,15);
            int dst=(y*size+x)*4;
            if(!linear)
            {
                int src=((int)(v+0.5)*16+(int)(u+0.5))*4;
                Array.Copy(rule.Pixels,src,data,dst,4);
                continue;
            }
            int x0=(int)u,y0=(int)v,x1=Math.Min(15,x0+1),y1=Math.Min(15,y0+1);
            double dx=u-x0,dy=v-y0;
            for(int c=0;c<3;c++)
            {
                double Row(int row)=>rule.Pixels[(row*16+x0)*4+c]*(1-dx)+rule.Pixels[(row*16+x1)*4+c]*dx;
                data[dst+c]=(byte)Math.Round(Row(y0)*(1-dy)+Row(y1)*dy);
            }
        }
        return rule with { Width=size,Height=size,Pixels=data };
    }

    // Both game panels darken the scene behind them. Look for long edges in
    // the expected positions, tolerating a few pixels of drag imprecision.
    internal static bool Visible(RectData box,byte[] p,int stride,Int32Rect client)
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
                int count=0,dim=0;
                for(int i=1;i<=24;i++)
                {
                    int u=(horizontal?box.X:box.Y)+(horizontal?box.Width:box.Height)*i/25;
                    int outside=horizontal ? Light(u,a) : Light(a,u);
                    int delta=outside-(horizontal ? Light(u,b) : Light(b,u));
                    if(delta>=9) count++;
                    else if(EffectRegion.DimEdge(outside,delta)) dim++;
                }
                if(count>=14 || count+dim>=18) return true;
            }
            return false;
        }
        bool left=Edge(false,box.X,1),right=Edge(false,box.X+box.Width,-1);
        return (left || right) && ((left && right) || Edge(true,box.Y,1) || Edge(true,box.Y+box.Height,-1));
    }

    // Match the detector's decision even when two names share an image or differ only in the border.
    private const int PresentScore=86;
    internal static bool SameIcon(EffectRule left,EffectRule right) =>
        left.Width==right.Width && left.Height==right.Height &&
        Match(new(0,0,right.Width,right.Height),left,right.Pixels,right.Width,new(0,0,right.Width,right.Height),default,out _)>=PresentScore;

    // Pixel-aligned search over the entire band. Ignore the animated outside
    // border and lower-right counters. Reject unrelated positions cheaply.
    private static int Match(RectData box,EffectRule rule,byte[] pixels,int stride,Int32Rect client,CancellationToken token,out Int32Rect position,List<Int32Rect>? candidates=null)
    {
        position=default;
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
        int accepted=(101-PresentScore)*count*3;
        for(int y=0;y<=box.Height-h;y++)
        {
            token.ThrowIfCancellationRequested();
            int first=((box.Y+client.Y+y)*stride+box.X+client.X)*4;
            for(int at=first;at<=first+4*(box.Width-w);at+=4)
            {
                // A perfect match may belong to another buff. Collect all
                // candidate rows for shared icons, even after a 100% match.
                int cutoff=candidates==null ? best : Math.Max(best,accepted);
                int error=0;
                for(int j=0;j<count;j++)
                {
                    int a=at+offsets[j],b=template[j];
                    error+=Math.Abs(pixels[a]-icon[b])+Math.Abs(pixels[a+1]-icon[b+1])+Math.Abs(pixels[a+2]-icon[b+2]);
                    if(error>=cutoff || (j==7 && error>8*3*62)) {error=cutoff;break;}
                }
                if(error<cutoff)
                {
                    if(error<26*count*3)
                    {
                        // Repetitive, low-information crops are ambiguous. Bound full comparisons.
                        if(++verifications>512) return 80;
                        error=Verify(at,error);
                    }
                    if(candidates!=null && error<accepted)
                        candidates.Add(new(box.X+(at-first)/4,box.Y+y,w,h));
                    if(error<best)
                    {
                        best=error;
                        position=new(box.X+(at-first)/4,box.Y+y,w,h);
                    }
                }
                if(best==0 && candidates==null) return 100;
            }
        }
        return best==limit?0:100-best/(count*3);
    }
}
