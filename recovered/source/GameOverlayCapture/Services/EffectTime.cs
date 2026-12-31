using System;
using System.Numerics;
using System.Windows;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

// The status UI has fixed-width, six-pixel digit cells. Each column below is
// a vertical bit mask. Matching the unit as well as the number keeps e.g.
// "1분 30초" and the countdown of a neighboring boss icon out of the alarm.
internal readonly record struct EffectTime(int? Seconds,bool MinutesOnly=false)
{
    private static readonly int[][] Digits =
    [
        [0x3f8,0x404,0x404,0x404,0x3f8],
        [0,0x008,0x7fc,0,0],
        [0x608,0x704,0x484,0x47c,0x400],
        [0x404,0x444,0x444,0x3fc,0x190],
        [0x1c0,0x120,0x118,0x7fc,0x100],
        [0x47c,0x444,0x444,0x444,0x388],
        [0x3f0,0x448,0x444,0x444,0x380],
        [0x004,0x704,0x1c4,0x03c,0x004],
        [0x3b8,0x444,0x444,0x444,0x3b8],
        [0x478,0x484,0x484,0x284,0x1f8]
    ];
    private static readonly int[] SecondsUnit=[0x240,0x248,0x22a,0x3aa,0x3aa,0x23a,0x248,0x240,0x200];
    private static readonly int[] MinutesUnit=[0x80,0xebe,0x8a8,0x8a8,0xba8,0x8a8,0x8be,0x89e,0x80];
    private static readonly int[] M=[0x7fc,0x1c,0x60,0x180,0x600,0x1c0,0x60,0x3c,0x7fc];
    private static readonly int[] CompactFive=[0x43c,0x424,0x424,0x244,0x180];
    private static readonly int[] CompactSix=[0x3f0,0x408,0x424,0x424,0x3c4];

    private static int Error(ReadOnlySpan<int> line,int x,int[] glyph)
    {
        if(x<0 || x+glyph.Length>line.Length) return 100;
        int errors=0;
        for(int i=0;i<glyph.Length;i++) errors+=BitOperations.PopCount((uint)(line[x+i]^glyph[i]));
        return errors;
    }

    private static int Digit(ReadOnlySpan<int> line,int x,out int cost,bool compact=false)
    {
        cost=8;
        int digit=-1;
        for(int d=0;d<10;d++)
        {
            int error=Error(line,x,Digits[d]);
            if(compact && d==5) error=Math.Min(error,Error(line,x,CompactFive));
            if(compact && d==6) error=Math.Min(error,Error(line,x,CompactSix));
            if(error<cost) {cost=error;digit=d;}
            else if(error==cost) digit=-1;
        }
        return digit;
    }

    internal static EffectTime Read(byte[] p,int stride,Int32Rect client,RectData area,Int32Rect icon,bool boss)
    {
        int right=area.X+area.Width;
        int left=boss ? Math.Max(area.X,icon.X-1) : Math.Max(icon.X+icon.Width,right-90);
        if(boss) right=Math.Min(right,icon.X+icon.Width+1);
        if(right-left<14) return default;
        int cy=boss ? icon.Y+icon.Height+9 : icon.Y+icon.Height/2;
        int top=Math.Max(area.Y,boss ? icon.Y+icon.Height : cy-9);
        int bottom=Math.Min(area.Y+area.Height,cy+9);
        if(bottom-top<8) return default;
        Span<int> mask=stackalloc int[right-left];
        for(int shift=0;shift<5;shift++)
        {
            int origin=cy-7+(shift%2==0?shift/2:-(shift+1)/2);
            for(int color=0;color<2;color++)
            {
                bool red=color==0;
                mask.Clear();
                for(int y=Math.Max(top,origin);y<Math.Min(bottom,origin+13);y++)
                {
                    int offset=((client.Y+y)*stride+left+client.X)*4;
                    for(int x=0;x<mask.Length;x++,offset+=4)
                    {
                        int b=p[offset],g=p[offset+1],r=p[offset+2];
                        if(red ? r>=165 && b<110 && g<110 : Math.Min(r,Math.Min(g,b))>=185)
                            mask[x]|=1<<(y-origin);
                    }
                }
                var time=boss ? BossTime(mask,red) : BuffTime(mask,red);
                if(time.Seconds!=null) return time;
            }
        }
        return default;
    }

    private static EffectTime BossTime(ReadOnlySpan<int> line,bool red)
    {
        int start=line.IndexOfAnyExcept(0);
        if(start<0) return default;
        int end=line.LastIndexOfAnyExcept(0)+1;
        if(!red)
        {
            if(Error(line,end-9,M)<=7)
            {
                // The compact 6 leaves an extra column before the M.
                int minutes=Digit(line,end-15,out int cost,true);
                if(Error(line,end-16,CompactSix)<cost) minutes=6;
                return minutes>0 ? new(minutes*60,true) : default;
            }
        }
        // Seconds are centered below each icon, usually white with no
        // suffix. Require empty margins to exclude clipped M labels.
        if(end-start<=11)
        {
            int x=line.Length/2-5;
            if(start>=x && end<=x+11 && line[x+5]==0)
            {
                int tens=Digit(line,x,out int a,true),ones=Digit(line,x+6,out int b,true);
                if(tens is >=0 and <=5 && ones>=0 && a+b<=10) return new(tens*10+ones);
            }
            x+=3;
            if(start>=x && end<=x+5)
            {
                int single=Digit(line,x,out int cost,true);
                if(single>=0 && cost<=5) return new(single);
            }
        }
        if(!red) return default;
        // Also accept the legacy red "00s" format.
        int best=12,seconds=-1;
        for(int x=Math.Max(0,start-1);x<=start && x+14<=end;x++)
        {
            int tens=Digit(line,x,out int a),ones=Digit(line,x+6,out int b);
            if(tens is <0 or >5 || ones<0 || a+b>=best || line[x+5]!=0 || end-x>18) continue;
            int suffix=0;
            for(int i=x+12;i<end;i++) suffix|=line[i];
            if(BitOperations.PopCount((uint)suffix)<4) continue;
            best=a+b;
            seconds=tens*10+ones;
        }
        return seconds>=0 ? new(seconds) : default;
    }

    private static EffectTime BuffTime(ReadOnlySpan<int> line,bool red)
    {
        int end=line.LastIndexOfAnyExcept(0)+1;
        if(end<15 || Error(line,end-9,SecondsUnit)>10) return default;
        int x=end-15;
        int seconds=Digit(line,x,out _);
        if(seconds<0) return default;
        if(x>=6 && (red || Error(line,x-13,MinutesUnit)>10) && line.Slice(x-6,5).IndexOfAnyExcept(0)>=0)
        {
            int tens=Digit(line,x-6,out _);
            if(tens is <0 or >5) return default;
            seconds+=10*tens;
            x-=6;
        }
        if(red) return new(seconds);
        // White time is only precise when the minutes prefix is readable.
        int unit=x-13;
        if(Error(line,unit,MinutesUnit)>10) return default;
        int minutes=Digit(line,unit-6,out _);
        if(minutes<0) return default;
        if(unit>=12 && line.Slice(unit-12,5).IndexOfAnyExcept(0)>=0)
        {
            int tens=Digit(line,unit-12,out _);
            if(tens<0) return default;
            minutes+=tens*10;
        }
        return minutes>0 ? new(minutes*60+seconds) : default;
    }
}
