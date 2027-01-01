using System;
using System.Numerics;
using System.Windows;

namespace GameOverlayCapture.Services;

internal readonly record struct RaidTime(int Seconds,int Bottom);

// Top-centre MM:SS. The colon supplies the baseline and scale. Match only the
// four surrounding digits, avoiding notifications, chat and the in-game day clock.
internal static class RaidClock
{
    // Two-by-two coverage of the white strokes in a 20 x 26 digit cell.
    private static readonly ushort[][] Glyphs=[
        [112,248,396,390,774,774,774,774,774,390,396,252,112],
        [96,112,120,96,96,96,96,96,96,96,96,96,96],
        [120,252,384,384,384,192,64,96,48,24,8,508,510],
        [124,252,384,384,384,120,120,192,384,384,384,236,124],
        [192,224,224,240,208,200,204,196,1022,1023,192,192,192],
        [508,252,12,12,12,124,252,384,384,384,384,252,124],
        [480,504,12,12,6,254,398,774,774,774,396,252,112],
        [510,510,384,192,192,96,96,48,48,24,24,12,12],
        [120,508,390,390,396,248,120,396,774,774,774,508,120],
        [120,252,390,390,774,902,900,1016,384,384,128,124,60]
    ];

    private static int Digit(ReadOnlySpan<uint> rows,out int error)
    {
        error=int.MaxValue;
        int best=-1,second=int.MaxValue;
        for(int d=0;d<10;d++)
        {
            int diff=0;
            for(int r=0;r<13;r++) diff+=BitOperations.PopCount(rows[r]^Glyphs[d][r]);
            if(diff<error) { second=error; error=diff; best=d; }
            else second=Math.Min(second,diff);
        }
        if(error<=17 && second-error>=4) return best;
        // The diagonal of 7 can be one pixel wider or shifted with UI scale.
        if(BitOperations.PopCount(rows[0]|rows[1])>=7 && BitOperations.PopCount(rows[12]|rows[11])<=4 &&
           (rows[3]&448)!=0 && (rows[10]&62)!=0 && (rows[6]&903)==0 &&
           BitOperations.PopCount(rows[8]) is 1 or 2 or 3) { error=14; return 7; }
        return -1;
    }

    internal static RaidTime? Read(byte[] pixels,int stride,Int32Rect client)
    {
        if(stride<=0 || client.Width<100 || client.Height<65 || client.X<0 || client.Y<0 ||
           client.X>stride-client.Width || client.Y>pixels.Length/4/stride-client.Height) return null;
        bool White(int x,int y)
        {
            int i=4*(y*stride+x);
            return pixels[i]>=248 && pixels[i+1]>=248 && pixels[i+2]>=248;
        }
        static int Scale(int n,int step)=>(int)Math.Round(n*step/16d);
        int cx=client.X+client.Width/2;
        int start=client.Y+Math.Max(10,client.Height/20);
        int end=Math.Min(client.Y+client.Height-16,start+190);
        ReadOnlySpan<int> offsets=[-47,-26,6,27];
        ReadOnlySpan<int> steps=[16,20,24,32,12,18,22,28];
        Span<uint> rows=stackalloc uint[13];
        int best=48;
        RaidTime? result=null;
        foreach(int step in steps)
        {
            int radius=3*step/16;
            int expected=cx+Scale(7,step);
            for(int y=start;y<end && y+Scale(23,step)<client.Y+client.Height;y++)
            for(int x=expected-12;x<=expected+12;x++)
            {
                if(!White(x,y) || !White(x,y+step) || White(x,y+step/2) ||
                    White(x-radius,y) || White(x+radius,y) ||
                    x-Scale(48,step)<client.X || x+Scale(48,step)>=client.X+client.Width) continue;
                int top=y-Scale(4,step);
                int seconds=0,score=0;
                for(int i=0;i<4;i++)
                {
                    rows.Clear();
                    for(int row=0;row<13;row++)
                    for(int col=0;col<10;col++)
                    {
                        int px=x+Scale(offsets[i]+2*col,step),py=top+Scale(2*row,step);
                        int px2=x+Scale(offsets[i]+2*col+1,step),py2=top+Scale(2*row+1,step);
                        int hits=(White(px,py)?1:0)+(White(px2,py)?1:0)+(White(px,py2)?1:0)+(White(px2,py2)?1:0);
                        if(hits>=2) rows[row]|=1u<<col;
                    }
                    int digit=Digit(rows,out int error);
                    score+=error;
                    if(digit<0 || i==0 && digit>1 || i==2 && digit>5 || score>=best) {score=int.MaxValue;break;}
                    seconds+=digit*(i switch {0=>600,1=>60,2=>10,_=>1});
                }
                if(score>=best || seconds>900) continue;
                best=score;
                result=new(seconds,top-client.Y+Scale(26,step));
                if(score<=4) return result;
            }
        }
        return result;
    }
}

internal readonly record struct HaloPrediction(int Target,int Remaining,bool Warn);

internal sealed class HaloClock
{
    // Community timing for 믿음의 균열, measured on the remaining battle clock.
    // https://mabi-life.com/guide/dungeon/ and https://begchi.com/23305
    private const int First=14*60+53, Period=63, Last=First-14*Period;
    private int? confirmed,candidate,warned;
    private long confirmedAt,candidateAt;

    internal HaloPrediction? Observe(int seconds,long now)
    {
        if(seconds is <0 or >900) return null;
        bool Consistent(int? prior,long time)=>prior!=null && now>time && now-time<=2400 &&
            prior>=seconds && Math.Abs((prior.Value-seconds)*1000L-(now-time))<=1100;
        if(!Consistent(confirmed,confirmedAt) && !Consistent(candidate,candidateAt))
        {
            candidate=seconds;
            candidateAt=now;
            return null;
        }
        if(confirmed!=null && seconds>confirmed+4) warned=null;
        candidate=null;
        confirmed=seconds;
        confirmedAt=now;
        if(seconds<Last) return null;
        int target=Last+(seconds-Last)/Period*Period;
        int left=seconds-target;
        bool warn=left is >=1 and <=5 && warned!=target;
        if(warn) warned=target;
        return new(target,left,warn);
    }
}
