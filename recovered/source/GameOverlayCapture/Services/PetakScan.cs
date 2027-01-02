using System;
using System.Windows;

namespace GameOverlayCapture.Services;

// Sampling is enabled by the UI only after the encounter has confirmed 85%.
// The world-space health strip is independent of camera zoom. Reacquire it
// on each sample rather than treating movement on screen as a pose change.
internal sealed class PetakScan
{
    private bool enabled;
    internal bool Enabled
    {
        get=>enabled;
        set { enabled=value; if(!value) lastConfirmed=null; }
    }
    private long? lastConfirmed;
    internal bool FoundName {get;private set;}
    internal bool HasBar {get;private set;}
    private readonly byte[] cells=new byte[120*110];
    internal const string Boss="고목의 페타크";
    internal static bool InRange(decimal? hp)=>hp is >=84m and <=85.1m;

    // Bright/dark stroke pairs from the Korean label, relative to strip centre.
    internal static readonly (int X,int Y,int Dx,int Dy)[] Strokes=[
        (-31,-14,2,0),(-29,-17,0,-1),(-27,-17,0,-1),(-25,-19,0,-1),(-23,-11,0,1),
        (-21,-10,-2,0),(-19,-10,0,-1),(-17,-10,0,-1),(-15,-14,0,-1),(-13,-14,1,0),
        (-11,-16,-1,0),(-9,-11,0,1),(-7,-11,0,1),(-1,-14,-2,0),(1,-10,0,-1),
        (3,-10,0,-1),(5,-10,0,-1),(7,-15,-1,0),(9,-16,2,0),(13,-12,-2,0),
        (15,-14,0,-1),(19,-15,2,0),(21,-18,2,0),(23,-13,0,1),(25,-13,0,1),
        (27,-11,0,1),(29,-11,2,0),
    ];

    private static bool Pink(byte[] pixels,int p) =>
        pixels[p+2]>=100 && pixels[p+2]-pixels[p+1]>55 &&
        pixels[p]-pixels[p+1]>26 && pixels[p+1]<115;

    internal static (int X,int Y)? Locate(byte[] pixels,int stride,Int32Rect area)
    {
        int left=area.X,top=area.Y,right=left+area.Width,bottom=top+area.Height;
        if(left<0 || top<0 || area.Width<120 || area.Height<120 ||
            stride<right || pixels.Length/4/stride<bottom) return null;
        for(int y=top+24;y<bottom-76;y+=3)
        for(int x=left+6;x<right-72;x+=12)
        {
            int p=(y*stride+x)*4;
            if(!Pink(pixels,p) || !Pink(pixels,p+45*4)) continue;
            int start=x;
            while(start>left && start>x-35 && Pink(pixels,(y*stride+start-1)*4)) start--;
            int row=y;
            while(row>y-10 && Pink(pixels,((row-1)*stride+start+27)*4)) row--;
            if(start==x-35 || row==y-10) continue;
            int cy=row+3,cx=start+39;
            if(cy<top+22 || cx+38>=right) continue;
            // The game strip has a 78px interior. Raw captures and compressed
            // videos disagree on how much of the darker end counts as pink.
            // Check coverage rather than requiring a contiguous 56..76px run.
            int pink=0;
            for(int offset=0;offset<78;offset+=2)
                if(Pink(pixels,(cy*stride+start+offset)*4)) pink++;
            if(pink<24) continue;
            for(int dx=-5;dx<=5;dx++)
            for(int dy=-2;dy<=2;dy++)
            {
                int score=0;
                foreach(var s in Strokes)
                {
                    int a=4*((cy+dy+s.Y)*stride+cx+dx+s.X)+1;
                    if(pixels[a]-pixels[a+4*(s.Dy*stride+s.Dx)]>=34) score++;
                }
                if(score>=18) return (cx,cy);
            }
        }
        return null;
    }

    internal PetakPose? Read(byte[] pixels,int stride,Int32Rect area,BossReading reading,bool foreground)
    {
        FoundName=HasBar=false;
        if(!Enabled || !foreground || reading.BossName is not (null or Boss) ||
            reading.Percent!=null && !InRange(reading.Percent))
        {
            lastConfirmed=null;
            return null;
        }
        long at=reading.SampledAt??Environment.TickCount64;
        if(reading.BossName==Boss && InRange(reading.Percent)) lastConfirmed=at;
        // A lost bottom HUD sample may be bridged only by a fresh, independent
        // match of Petak's overhead label. Never carry the pose itself forward.
        if(lastConfirmed is not long seen || at<seen || at-seen>800) return null;
        HasBar=true;
        if(Locate(pixels,stride,area) is not {} label) return null;
        FoundName=true;
        var pose=Measure(pixels,stride,area,label.X,label.Y,4);
        if(pose is { Height:>=136 and <352 }) return pose;
        // Adapt the sampling pitch for distant or very close cameras.
        var other=Measure(pixels,stride,area,label.X,label.Y,pose is { Height:>=352 } ? 7 : 2);
        return other!=null && (pose==null || other.Value.Score>pose.Value.Score) ? other : pose;
    }

    private PetakPose? Measure(byte[] pixels,int stride,Int32Rect area,int x,int y,int step)
    {
        Span<byte> features=stackalloc byte[PetakModel.Count];
        Sample(pixels,stride,area,x,y,step);
        int height=Describe(cells,features);
        return height==0 ? null : PetakPose.From(PetakModel.Score(features),x,y,height*step,features);
    }

    private void Sample(byte[] pixels,int stride,Int32Rect area,int cx,int cy,int step)
    {
        for(int row=0;row<110;row++)
        for(int col=0;col<120;col++)
        {
            int x=cx+(col-60)*step,y=cy+(row-20)*step,index=row*120+col;
            if(x<area.X || x>=area.X+area.Width || y<area.Y || y>=area.Y+area.Height)
            {
                cells[index]=0;
                continue;
            }
            int p=(y*stride+x)*4,r=pixels[p+2],g=pixels[p+1],b=pixels[p];
            int code=0;
            if(b>r+10 && b>g+3 && r<104 && g<130) code|=1; // navy clothing
            if(r<104 && g<108 && b<142) code|=2;
            if(r>128 && r-g>36 && g-b>5) code|=4; // warm axe edge
            if(g>r+17 && b>r+14 && g>=90) code|=8; // teal highlights
            cells[index]=(byte)code;
        }
    }

    // The first 30 features describe colour density and spread in six
    // horizontal bands. The last seven describe axe height and limb spread.
    // Horizontal distances are unsigned to allow either side of the boss.
    internal static int Describe(ReadOnlySpan<byte> map,Span<byte> features)
    {
        int h=0,mass=0,gap=0;
        for(int y=1;y<=89;y++)
        {
            int n=0,radius=Math.Min(32,12+y/4);
            for(int x=-radius;x<=radius;x++) n+=map[(20+y)*120+60+x]&1;
            if(n>=2) { gap=0; h=y; mass+=n; }
            else if(++gap>=5 && y>9) break;
        }
        if(h<18 || mass<45) return 0;
        Span<int> bins=stackalloc int[24],counts=stackalloc int[6];
        Span<double> widths=stackalloc double[6];
        bins.Clear(); counts.Clear(); widths.Clear();
        int upper=0,lower=0,legs=0,torso=0;
        double axeY=0,axeX=0,sumX=0,sumXX=0,arms=0;
        int wide=Math.Min(59,4*h/5),inner=Math.Min(58,3*h/4);
        for(int y=-h/5;y<=h;y++)
        for(int x=-wide;x<=wide;x++)
        {
            int k=map[(20+y)*120+60+x];
            if(k==0) continue;
            int band=Math.Min(5,(int)Math.Floor(y*5.0/h)+1);
            double u=Math.Abs(x)/(double)h,v=y/(double)h;
            if((k&1)!=0 && u<.55) { widths[band]+=u*u; counts[band]++; bins[4*band]++; }
            if((k&2)!=0 && u>.16 && u<.55) bins[4*band+1]++;
            if((k&4)!=0 && (u>.13 || y>3)) bins[4*band+2]++;
            if((k&8)!=0 && u<.55) bins[4*band+3]++;
            if(Math.Abs(x)>inner) continue;
            if((k&4)!=0 && u>.1)
            {
                axeY+=v; axeX+=u;
                if(v<.52) upper++; else lower++;
            }
            if((k&1)!=0 && v>=.70) { legs++; sumX+=(double)x/h; sumXX+=u*u; }
            if((k&1)!=0 && v>=.16 && v<.53) { torso++; arms+=u; }
        }
        ReadOnlySpan<int> scale=[3,4,7,6];
        for(int i=0;i<24;i++) features[i]=Pack(Math.Min(1,Math.Sqrt((double)bins[i]/h/h)*scale[i%4]));
        for(int i=0;i<6;i++) features[i+24]=Pack(Math.Sqrt(widths[i]/Math.Max(counts[i],6))*3);
        features[30]=Pack(Math.Sqrt(upper)/h*4);
        features[31]=Pack(Math.Sqrt(lower)/h*4);
        features[32]=Pack((double)upper/(upper+lower+10));
        features[33]=Pack(axeY/(upper+lower+1));
        features[34]=Pack(axeX/(upper+lower+1));
        features[35]=Pack(Math.Sqrt(Math.Max(0,sumXX/(legs+1)-Math.Pow(sumX/(legs+1),2)))*4);
        features[36]=Pack(arms/(torso+1)*4);
        return h;
    }

    private static byte Pack(double value)=>(byte)Math.Clamp(Math.Floor(80*value+.5),0,255);
}
