using System;
using System.Threading;
using System.Windows;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

internal sealed record HudRegions(HealthRegion? Health,EffectArea? Buffs,EffectArea? Debuffs,
    EffectArea? Gauge,EffectArea? Party);

// The search and all cached coordinates belong to a single client and capture session.
// Probe the previous location first. A missing panel is unknown, never a list of lost effects.
internal sealed class HudSearch(int retryMs,int shrinkDelayMs=0)
{
    private RectData? candidate;
    private long nextSearch;
    private int pendingHeight;
    private long shrinkSince;

    internal RectData? Track(long now,Func<RectData?,RectData?> find)
    {
        var match=candidate==null ? null : find(candidate);
        bool confirmed=match!=null && candidate!=null && candidate.X==match.X && candidate.Y==match.Y;
        if(match==null && (candidate!=null || now>=nextSearch))
        {
            nextSearch=now+retryMs;
            match=find(null);
        }
        // Only the buff list can temporarily lose its last icon while the
        // same panel is still present. Never retain a lost or moved panel.
        if(confirmed && shrinkDelayMs>0 && match!.Height<candidate!.Height)
        {
            if(pendingHeight!=match.Height)
            {
                pendingHeight=match.Height;
                shrinkSince=now;
            }
            if(now-shrinkSince<shrinkDelayMs) return candidate;
        }
        pendingHeight=0;
        candidate=match;
        return confirmed ? match : null;
    }
}

internal static class HudDiscovery
{
    // The small arrow button above Dorcha's percentage has a black rounded
    // frame, a silver top row and a dark central arrow. Never accept a bare %.
    internal static RectData? Gauge(byte[] p,int stride,Int32Rect client,RectData? prior,CancellationToken token)
    {
        const int width=46,height=18;
        int pitch=stride*4;
        int top=prior?.Y-13??0,left=prior?.X+17??17;
        int lastX=prior==null ? client.Width-width+17 : left;
        int lastY=prior==null ? client.Height-height-13 : top;
        for(int y=top;y<=lastY;y++)
        {
            token.ThrowIfCancellationRequested();
            int at=((client.Y+y)*stride+client.X+left)*4;
            for(int x=left;x<=lastX;x++,at+=4)
            {
                if(p[at+4]>26 || p[at+pitch+4]<190 || p[at+pitch]>26 ||
                    p[at+pitch+96]>26 || p[at+13*pitch+48]>26 || p[at+8*pitch+48]>45) continue;
                bool frame=true;
                for(int j=1;j<=23;j+=2)
                {
                    int i=at+j*4;
                    if(p[i]>30 || p[i+13*pitch]>30 || p[i+pitch]<185 || p[i+pitch+2]<185)
                    { frame=false;break; }
                }
                if(!frame) continue;
                var box=new RectData(x-17,y+13,width,height);
                if(TuairimGauge.Read(p,stride,client,box)!=null) return box;
            }
        }
        return null;
    }

    // 16px native frames are also drawn dimmed for inactive pinned skills.
    // A column of such frames has a 24px pitch and an optional 10px divider.
    internal static RectData? Buffs(byte[] p,int stride,Int32Rect client,RectData? prior,CancellationToken token)
    {
        const int width=300,pad=13;
        int pitch=stride*4;
        int At(int x,int y)=>((client.Y+y)*stride+client.X+x)*4;
        bool Icon(int i)
        {
            if(p[i+4]>30 || p[i+16]>30) return false;
            int scale=p[i+6]<125?2:1;
            return Math.Abs(p[i+6]*scale-173)<24 && Math.Abs(p[i+5]*scale-82)<23 &&
                Math.Abs(p[i+10]*scale-82)<23 && Math.Abs(p[i+18]*scale-181)<24 &&
                Math.Abs(p[i+54]*scale-74)<24 && Math.Abs(p[i+58]*scale-173)<24 &&
                Math.Abs(p[i+15*pitch+10]*scale-148)<40;
        }
        // The two-pixel rule spans both columns, one pixel below the
        // next regular slot. Compare both sides to tolerate a moving scene.
        bool Divider(int x,int line)
        {
            int Light(int i)=>(p[i]+2*p[i+1]+p[i+2])/4;
            int hits=0;
            for(int dx=6;dx<270;dx+=11)
            {
                int i=At(x+dx,line);
                int outside=Math.Min(Light(i-pitch),Light(i+2*pitch));
                int inside=Math.Max(Light(i),Light(i+pitch));
                if(outside-inside>=3 && inside*4<=outside*3) hits++;
            }
            return hits>=16;
        }
        int top=prior?.Y+pad??pad,left=prior?.X+pad??pad;
        int lastX=prior==null ? client.Width-width+pad : left;
        int lastY=prior==null ? client.Height-16 : top;
        for(int y=top;y<=lastY;y++)
        {
            token.ThrowIfCancellationRequested();
            int at=At(left,y);
            for(int x=left;x<=lastX;x++,at+=4)
            {
                if(p[at+4]>30 || !Icon(at)) continue;
                // The same gold border is used in the horizontal boss strip and
                // party rows. A neighbour at icon pitch cannot be a buff label.
                if(Icon(at+18*4) || (x>=18 && Icon(at-18*4))) continue;
                if(prior!=null && (y>=24 && Icon(at-24*pitch) || y>=34 && Icon(at-34*pitch))) return null;
                int bottom=y,rows=1,missing=0;
                int limit=Math.Min(client.Height-16,y+1390);
                bool divided=false;
                for(int next=y+24;next<=limit;next+=24)
                {
                    // A blinking favourite is a gap, not the end of the list.
                    // Cross the divider at most once, including when both
                    // neighbouring icons are missing in this frame.
                    bool present=Icon(At(x,next));
                    if(!present && !divided && next+10<=limit &&
                        (Icon(At(x,next+10)) || Divider(x,next+1)))
                    {
                        next+=10;
                        divided=true;
                        present=Icon(At(x,next));
                        missing=0;
                    }
                    if(!present)
                    {
                        if(++missing>3 && (prior==null || next+16>prior.Y+prior.Height)) break;
                        continue;
                    }
                    missing=0;
                    bottom=next;
                    rows++;
                }
                // Margin below the last icon is 9px; a divider adds 2px
                // more to the pitch than to the outer panel.
                var box=new RectData(x-pad,y-pad,width,Math.Min(client.Height-y+pad,bottom-y+38));
                if(rows>=3 || prior!=null && (rows>=2 || EffectScan.Visible(prior,p,stride,client))) return box;
                // For a short list require both the panel and an outlined text
                // label beside the icon. An isolated debuff has its time below.
                int strokes=0;
                for(int j=1;j<15;j++)
                for(int k=18;k<58;k++)
                {
                    int i=at+j*pitch+k*4;
                    if(p[i]>170 && p[i+1]>170 && p[i+2]>170 &&
                       (p[i-4]<55 || p[i+4]<55 || p[i-pitch]<55 || p[i+pitch]<55)) strokes++;
                }
                if(strokes>=12 && EffectScan.Visible(box,p,stride,client)) return box;
            }
        }
        return null;
    }
}
