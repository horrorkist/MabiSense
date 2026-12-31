using System;
using System.Windows;
using System.Collections.Generic;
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
    // Each numeral has a seven-pixel advance. Score only its bright strokes
    // and their immediate dark outline, never the changing scene behind it.
    private sealed record Glyph(int[] Ink,int[] Edge)
    {
        internal static Glyph Make(params int[] rows)
        {
            var ink=new List<int>();
            var edge=new HashSet<int>();
            for(int row=0;row<9;row++)
                for(int col=0;col<5;col++)
                    if((rows[row] & (16>>col))!=0)
                    {
                        int p=(row+1)*7+col+1;
                        ink.Add(p);
                        edge.Add(p-1);edge.Add(p+1);edge.Add(p-7);edge.Add(p+7);
                    }
            edge.ExceptWith(ink);
            return new(ink.ToArray(),[..edge]);
        }
        internal int Contrast(ReadOnlySpan<int> light)
        {
            int white=0,black=0;
            foreach(int p in Ink) white+=light[p];
            foreach(int p in Edge) black+=light[p];
            return white/Ink.Length-black/Edge.Length;
        }
    }

    // One 5-bit row per scanline, from the top of the cap height to the baseline.
    private static readonly Glyph[] digits=[
        Glyph.Make(14,17,17,17,17,17,17,17,14),
        Glyph.Make(4,12,4,4,4,4,4,4,4),
        Glyph.Make(14,17,1,1,2,4,8,16,31),
        Glyph.Make(14,17,1,2,14,1,1,17,14),
        Glyph.Make(2,6,6,10,10,18,31,2,2),
        Glyph.Make(31,16,16,30,1,1,1,17,14),
        Glyph.Make(6,8,16,30,17,17,17,17,14),
        Glyph.Make(31,1,2,2,4,4,8,8,8),
        Glyph.Make(14,17,17,17,14,17,17,17,14),
        Glyph.Make(14,17,17,17,17,15,1,3,28)
    ];

    private static int? Digit(ReadOnlySpan<int> cell)
    {
        int best=0,runnerUp=0,digit=0;
        for(int d=0;d<digits.Length;d++)
        {
            int score=digits[d].Contrast(cell);
            // The right half of an 8 also matches a 3. Check for left
            // strokes that close both loops before accepting that match.
            if(d==3 && cell[3*7+1]-cell[3*7]>40 && Math.Max(cell[7*7+1]-cell[7*7],cell[8*7+1]-cell[8*7])>30) score-=24;
            if(score>best) {runnerUp=best;best=score;digit=d;}
            else runnerUp=Math.Max(runnerUp,score);
        }
        return best>=48 && best-runnerUp>=9 ? digit : null;
    }

    internal static int? Read(byte[] pixels,int stride,Int32Rect client,RectData area)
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
        Span<int> cell=stackalloc int[77];
        for(int y=area.Y;y<=area.Y+area.Height-11;y++)
        for(int x=area.X+7;x<=area.X+area.Width-13;x++)
        {
            if(Light(x+3,y)>158 || Light(x+3,y+1)<203 || Light(x+3,y+6)>158 ||
                Light(x+9,y+5)<203 || !Match(x,y,percentInk,percentEdge)) continue;
            int value=0;
            for(int place=1;place<=100;place*=10)
            {
                // Only 100 can have a hundreds column. Ignore scenery to
                // the left of any other two-digit value.
                if(place==100 && value!=0) return value;
                int left=x-(place==1?7:place==10?14:21);
                if(left<area.X) return null;
                for(int j=0;j<11;j++)
                    for(int i=0;i<7;i++) cell[j*7+i]=Light(left+i,y+j);
                // A missing leading digit is different from a damaged digit.
                // Do not silently turn an uncertain 98 into an 8.
                if(place>1)
                {
                    int strokes=0;
                    for(int k=8;k<69;k++)
                    {
                        if(k%7 is 0 or 6 || cell[k]<177) continue;
                        if(cell[k]-Math.Min(Math.Min(cell[k-1],cell[k+1]),Math.Min(cell[k-7],cell[k+7]))>59)
                            strokes++;
                    }
                    if(strokes<5) return value;
                }
                if(Digit(cell) is not int d) return null;
                value+=place*d;
            }
            return value==100 ? value : null;
        }
        return null;
    }
}

internal sealed class TuairimTracker
{
    private int streak;
    private bool alerted;
    private long? last;
    internal void Interrupt()=>streak=0;
    internal bool Observe(int? percent,int threshold,long now)
    {
        if(last is long t && now<=t) return false;
        if(last is long prior && now-prior>BossSampling.MaxGapMs) Interrupt();
        last=now;
        if(percent is not (>=0 and <=100)) { Interrupt();return false; }
        // A full gauge is too late for an advance notice. Suppress the
        // descending side of the boost until a new low baseline is confirmed.
        if(percent==100) { alerted=true;Interrupt();return false; }
        streak=percent>=threshold ? Math.Max(0,streak)+1 : Math.Min(0,streak)-1;
        if(streak<=-3) alerted=false;
        if(alerted || streak<2) return false;
        alerted=true;
        return true;
    }
}
