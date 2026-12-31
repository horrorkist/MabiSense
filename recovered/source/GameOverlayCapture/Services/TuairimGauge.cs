using System;
using System.Windows;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

// The Dorcha widget uses small, outlined, right-aligned digits. Look for the
// percent sign first so blank/obscured frames never count as charge resets.
internal static class TuairimGauge
{
    internal static bool Valid(EffectArea area)=>area.Valid && area.Box is {Width:>=40 and <=320,Height:>=13 and <=160};

    internal static RectData? Region(EffectArea? custom,int width,int height)
    {
        if(custom!=null && !Valid(custom)) return null;
        if(custom==null)
        {
            if(width<40 || height<13) return null;
            return DisplayGeometry.Clamp(new(width/2+145,height/2-16,Math.Min(width,108),Math.Min(height,148)),
                new(0,0,width,height));
        }
        var r=custom.Box;
        var box=r with {X=r.X+width/2-custom.Width/2,Y=r.Y+height/2-custom.Height/2};
        return box.X>=0 && box.Y>=0 && box.X+box.Width<=width && box.Y+box.Height<=height ? box : null;
    }

    // Signed foreground/outline probes measured on the supplied 11px HUD.
    // Ignore background pixels, including the holes in the two zeroes.
    private static readonly (int X,int Y)[] percentInk=[(3,1),(4,2),(8,2),(4,4),(3,5),(6,5),(9,5),(8,6),(5,7),(4,8),(9,9)];
    private static readonly (int X,int Y)[] percentEdge=[(3,0),(8,0),(5,1),(5,2),(3,3),(6,3),(8,4),(9,4),(7,5),(3,6),(4,6),(9,7),(3,8),(7,8),(11,9),(9,10)];
    private static readonly (int X,int Y)[] zeroInk=[(3,1),(5,2),(1,3),(5,3),(1,4),(1,5),(1,6),(1,7),(5,7),(5,8),(3,9)];
    private static readonly (int X,int Y)[] zeroEdge=[(3,0),(4,0),(1,1),(0,2),(3,2),(6,2),(0,3),(2,4),(2,5),(2,6),(0,7),(3,8),(6,8),(1,9),(3,10)];

    internal static bool? Read(byte[] pixels,int stride,Int32Rect client,RectData area)
    {
        if(area.X<0 || area.Y<0 || area.X+area.Width>client.Width || area.Y+area.Height>client.Height) return null;
        int Light(int x,int y)
        {
            int i=((client.Y+y)*stride+client.X+x)*4;
            return (pixels[i]+2*pixels[i+1]+pixels[i+2])/4;
        }
        bool Match(int x,int y,(int X,int Y)[] ink,(int X,int Y)[] edge)
        {
            int bright=0,dark=0;
            foreach(var p in ink) if(Light(x+p.X,y+p.Y)>=203) bright++;
            foreach(var p in edge) if(Light(x+p.X,y+p.Y)<=158) dark++;
            return bright>=ink.Length-2 && dark>=edge.Length-3;
        }
        bool seen=false;
        for(int y=area.Y;y<=area.Y+area.Height-11;y++)
        for(int x=area.X+7;x<=area.X+area.Width-13;x++)
        {
            if(Light(x+3,y)>158 || Light(x+3,y+1)<203 || Light(x+3,y+6)>158 ||
                Light(x+9,y+5)<203 || !Match(x,y,percentInk,percentEdge)) continue;
            seen=true;
            if(x<area.X+21 || !Match(x-7,y,zeroInk,zeroEdge) || !Match(x-14,y,zeroInk,zeroEdge)) continue;
            int stem=0;
            for(int i=2;i<=9;i++)
                if(Light(x-18,y+i)-Light(x-19,y+i)>26) stem++;
            if(stem>=6 && Light(x-18,y)<=150 && Light(x-18,y+10)<=150) return true;
            // A lone 0% can occur immediately after a boost.
        }
        return seen ? false : null;
    }
}

internal sealed class TuairimTracker
{
    private int streak;
    private bool alerted;
    private long? last;
    internal void Interrupt()=>streak=0;
    internal bool Observe(bool? full,long now)
    {
        if(last is long t && now<=t) return false;
        if(last is long prior && now-prior>BossSampling.MaxGapMs) streak=0;
        last=now;
        streak=full switch {true=>Math.Max(0,streak)+1,false=>Math.Min(0,streak)-1,_=>0};
        if(streak<=-3) alerted=false;
        if(alerted || streak<2) return false;
        alerted=true;
        return true;
    }
}
