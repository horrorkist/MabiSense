using System;
using System.Numerics;
using System.Windows;

namespace GameOverlayCapture.Services;

// Only look for the white, outlined countdown. Do not infer a duration from it.
internal static class SkillCooldown
{
    // Native 42px shortcut, 11 rows per digit, low bit on the left.
    // The centre of one of the digits is always close to the slot centre.
    private static readonly byte[][] Digits =
    [
        [0x1c,0x32,0x63,0x61,0x61,0x61,0x61,0x61,0x23,0x33,0x0c],
        [0x00,0x08,0x0e,0x08,0x08,0x08,0x08,0x08,0x08,0x08,0x08],
        [0x0f,0x31,0x30,0x30,0x10,0x18,0x0c,0x0c,0x06,0x03,0x7f],
        [0x0e,0x31,0x30,0x30,0x10,0x1c,0x30,0x20,0x20,0x31,0x1e],
        [0x40,0x60,0x60,0x68,0x64,0x64,0x62,0xff,0x60,0x60,0x60],
        [0x3f,0x03,0x03,0x1f,0x31,0x20,0x20,0x20,0x20,0x31,0x1e],
        [0x18,0x0c,0x06,0x03,0x1f,0x33,0x61,0x61,0x61,0x32,0x0c],
        [0x7f,0x60,0x30,0x30,0x18,0x18,0x0c,0x0c,0x04,0x06,0x06],
        [0x1e,0x33,0x23,0x23,0x16,0x12,0x23,0x61,0x61,0x23,0x1e],
        [0x1e,0x33,0x21,0x61,0x61,0x73,0x3e,0x30,0x10,0x08,0x04]
    ];

    internal static bool Supported(int w,int h)=>w is >=24 and <=192 && h is >=24 and <=192 &&
        Math.Abs(w-h)<=Math.Min(w,h)/4;

    internal static bool HasCountdown(byte[] pixels,int stride,Int32Rect area)
    {
        int size=Math.Min(area.Width,area.Height);
        // A manually cropped border changes the box but not the font size.
        return Match(pixels,stride,area,42) ||
            size!=42 && Match(pixels,stride,area,size);
    }

    private static bool Match(byte[] pixels,int stride,Int32Rect area,int size)
    {
        int left=area.X+(area.Width-size)/2,top=area.Y+(area.Height-size)/2;
        Span<uint> ink=stackalloc uint[17],dark=stackalloc uint[17];
        for(int y=0;y<ink.Length;y++)
        {
            uint white=0,black=0;
            int row=(top+(27+2*y)*size/84)*stride;
            for(int x=0;x<26;x++)
            {
                int sx=Math.Clamp(left+(17+2*x)*size/84,area.X,area.X+area.Width-1);
                int i=4*(row+sx);
                int b=pixels[i],g=pixels[i+1],r=pixels[i+2];
                int high=Math.Max(r,Math.Max(g,b)),low=Math.Min(r,Math.Min(g,b));
                if(low>=128 && high-low<=36) white|=1u<<x;
                if(high<128) black|=1u<<x;
            }
            ink[y]=white;
            dark[y]=black;
        }

        // Search a few pixels around centre to tolerate a loose selection.
        // Number keys at the top and item counts in the corners are excluded.
        for(int y=1;y<=5;y++)
        for(int x=1;x<=17;x++)
        {
            uint cell=255u<<x;
            int rows=0,count=0;
            for(int j=0;j<11;j++)
            {
                uint bits=ink[y+j]&cell;
                if(bits!=0) rows++;
                count+=BitOperations.PopCount(bits);
            }
            if(rows<9 || count<10 || count>46) continue;
            foreach(var digit in Digits)
            {
                int error=0;
                for(int j=0;j<11 && error<=count/3;j++)
                    error+=BitOperations.PopCount((ink[y+j]&cell) ^ ((uint)digit[j]<<x));
                if(error>count/3) continue;

                // A thin streak through the artwork lacks the serif of a 1.
                if(digit[0]==0 && BitOperations.PopCount(ink[y+2]&cell)<2) continue;
                int outline=0,black=0;
                for(int j=0;j<11;j++)
                {
                    uint bits=(uint)digit[j]<<x;
                    uint sides=((bits<<1)|(bits>>1))&~bits;
                    outline+=BitOperations.PopCount(sides);
                    black+=BitOperations.PopCount(dark[y+j]&sides);
                }
                if(black*5>=outline*3) return true;
            }
        }
        return false;
    }
}

// One instance per source slot. Timestamps only debounce observations and
// detect capture gaps. No elapsed time can complete a cooldown on its own.
internal sealed class SkillCooldownTracker
{
    private enum Reading { Clear, Shaded, Number }
    // The dark fill retreats towards the top. Stay to the right of the
    // shortcut label and above the countdown, even if the number disappears.
    private static readonly int[] Rows=[1,2,4,7,10];
    private const int Columns=16;
    private readonly byte[] readyPeaks=new byte[Rows.Length*Columns];
    private bool calibrated;
    private readonly byte[] previous=new byte[48*3];
    private Int32Rect source;
    private long? last;
    private long since;
    private Reading reading;
    private bool armed;
    internal bool IsReady {get;private set;}

    internal void Reset()
    {
        last=null;
        calibrated=armed=IsReady=false;
    }

    // area is absolute within the BGRA capture, stride is in pixels.
    internal bool Observe(byte[] pixels,int stride,Int32Rect area,long now)
    {
        if(last is long prior && now<=prior) return false;
        int w=area.Width,h=area.Height;
        if(stride<=0 || !SkillCooldown.Supported(w,h) ||
            area.X<0 || area.Y<0 || area.X>stride-w || area.Y>pixels.Length/4/stride-h)
        {
            Reset();
            return false;
        }
        if(last is long time && (now-time>BossSampling.MaxGapMs || source!=area)) Reset();
        if(!Visible(pixels,stride,area,out bool changed))
        {
            Reset();
            return false;
        }
        if(changed) Reset();
        Span<byte> peaks=stackalloc byte[readyPeaks.Length];
        var next=SkillCooldown.HasCountdown(pixels,stride,area) ? Reading.Number :
            Shaded(pixels,stride,area,peaks) ? Reading.Shaded : Reading.Clear;
        if(last==null || next!=reading)
        {
            since=now;
            reading=next;
        }
        last=now;
        source=area;
        if(now-since<BossSampling.IntervalMs*3/4) return false;
        if(reading!=Reading.Clear)
        {
            IsReady=false;
            // Riding a pet can hide the digits. Preserve an existing cooldown
            // through the gap, but never arm an alert from darkness alone.
            if(reading==Reading.Number) armed=true;
            return false;
        }
        peaks.CopyTo(readyPeaks);
        calibrated=true;
        IsReady=true;
        bool completed=armed;
        armed=false;
        return completed;
    }

    private bool Shaded(byte[] pixels,int stride,Int32Rect area,Span<byte> peaks)
    {
        static int Peak(byte[] frame,int i)=>Math.Max(frame[i],Math.Max(frame[i+1],frame[i+2]));
        int n=0;
        foreach(int row in Rows)
        {
            int y=(2*row+1)*area.Height/84;
            int top=(area.Y+y)*stride+area.X;
            int bottom=(area.Y+area.Height-1-y)*stride+area.X;
            int usable=0,dimmed=0,dark=0,capped=0,contrast=0;
            for(int column=0;column<Columns;column++)
            {
                int x=(45+column*2)*area.Width/84;
                int high=Peak(pixels,4*(top+x));
                peaks[n]=(byte)high;
                int normal=readyPeaks[n++];
                if(calibrated)
                {
                    if(normal<32) continue;
                    usable++;
                    if(high*3<normal*2) dimmed++;
                }
                else if(high<=100)
                {
                    // A scan can begin during cooldown. In the native UI a
                    // fully lit 255 channel becomes 94 under the top fill.
                    dark++;
                    if(high is >=92 and <=96) capped++;
                    int low=Peak(pixels,4*(bottom+x));
                    if(low>=110 && low>=2*high) contrast++;
                }
            }
            if(calibrated ? usable>=5 && dimmed*3>=usable*2 :
                dark>=14 && (capped>=3 || armed && contrast>=10)) return true;
        }
        return false;
    }

    // Compare the artwork above and below the text. A different hotbar page,
    // a covered shortcut or a black capture must not produce a ready sound.
    // Compare colour ratios so the moving dark sector can brighten normally.
    private bool Visible(byte[] pixels,int stride,Int32Rect area,out bool changed)
    {
        int n=0,different=0,min=255,max=0;
        for(int y=0;y<8;y++)
        {
            if(y is 3 or 4) continue;
            int row=(area.Y+(2*y+1)*area.Height/16)*stride+area.X;
            for(int x=0;x<8;x++)
            {
                int i=4*(row+(2*x+1)*area.Width/16);
                int b=pixels[i],g=pixels[i+1],r=pixels[i+2];
                int peak=Math.Max(24,Math.Max(r,Math.Max(g,b)));
                int light=(r+g*2+b)/4;
                min=Math.Min(min,light);
                max=Math.Max(max,light);
                int delta=0;
                for(int c=0;c<3;c++)
                {
                    byte value=(byte)(pixels[i+c]*255/peak);
                    delta+=Math.Abs(value-previous[n]);
                    previous[n++]=value;
                }
                if(delta>112) different++;
            }
        }
        changed=last!=null && different>20;
        return max-min>=20;
    }
}
