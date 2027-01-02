using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Ocr;

namespace GameOverlayCapture.Services;

internal sealed record GlennText(long SampledAt,string Lines,bool NativeMatch=false);

// Reference glyph coordinates only. The frame position and UI scale are
// searched independently of the client resolution.
internal static class GlennLettering
{
    private readonly record struct Stroke(int X,int Y,int Dx,int Dy);
    private static readonly Stroke[] samples=[
        new(-283,6,2,1),new(-279,16,-2,1),new(-232,5,-2,1),new(-219,8,2,0),new(-184,17,-2,1),new(-167,17,-2,0),
        new(-132,16,-2,1),new(-122,12,0,2),new(-97,10,-2,1),new(-80,3,-2,1),new(-39,13,1,-2),new(-14,11,-2,0),
        new(18,5,0,-2),new(25,10,2,1),new(66,3,1,-2),new(77,11,2,1),new(113,17,-2,0),new(125,3,-2,1),
        new(153,10,1,-2),new(188,16,0,2),new(200,8,1,-2),new(241,2,-2,1),new(249,21,1,2),new(277,9,2,0),
        new(-289,64,1,-2),new(-268,48,1,-2),new(-232,56,2,1),new(-210,55,1,-2),new(-188,49,-2,0),new(-180,53,2,1),
        new(-146,60,1,2),new(-122,61,0,2),new(-99,58,1,2),new(-67,48,-2,1),new(-45,48,1,-2),new(-9,48,-2,1),
        new(-1,69,0,2),new(22,54,1,2),new(50,62,-2,1),new(76,66,1,-2),new(113,57,0,2),new(144,49,-2,0),
        new(169,61,0,2),new(175,61,1,-2),new(203,50,0,-2),new(221,53,-2,0),new(258,66,1,-2),new(280,54,2,1),
    ];

    private sealed record Layout(Stroke[] Points,int Radius,int Bottom);
    private static readonly Layout[] layouts=new[]{1.0,0.75,1.25,1.5,1.75,2.0,2.5}
        .Select(scale=>samples.Select(s=>new Stroke(
            (int)Math.Round(s.X*scale),(int)Math.Round(s.Y*scale),
            (int)Math.Round(s.Dx*scale),(int)Math.Round(s.Dy*scale))).ToArray())
        .Select(points=>new Layout(points,
            points.Max(s=>Math.Max(Math.Abs(s.X),Math.Abs(s.X+s.Dx))),
            points.Max(s=>Math.Max(s.Y,s.Y+s.Dy)))).ToArray();

    internal static bool Read(byte[] pixels,int stride,Int32Rect box)
    {
        if(box.Width<440 || box.Height<54 || box.X<0 || box.Y<0 || stride<box.X+box.Width ||
            pixels.Length/4/stride<box.Y+box.Height) return false;
        int cx=box.X+box.Width/2;
        foreach(var layout in layouts)
        {
            int shift=Math.Min(8,(box.Width-1)/2-layout.Radius);
            int bottom=box.Y+box.Height-1-layout.Bottom;
            if(shift<0) continue;
            for(int y=box.Y;y<=bottom;y++)
            for(int x=cx-shift;x<=cx+shift;x++)
            {
                int count=0,first=0;
                for(int i=0;i<layout.Points.Length;i++)
                {
                    var s=layout.Points[i];
                    int a=((y+s.Y)*stride+x+s.X)*4;
                    int b=a+(s.Dy*stride+s.Dx)*4;
                    int white=Math.Min(pixels[a],Math.Min(pixels[a+1],pixels[a+2]));
                    if(white>=168 && white-Math.Max(pixels[b],Math.Max(pixels[b+1],pixels[b+2]))>=52)
                        count++;
                    if(i==11 && count==0) break;
                    if(i==23)
                    {
                        first=count;
                        if(first<13) break;
                    }
                }
                if(count>=33 && count-first>=13) return true;
            }
        }
        return false;
    }
}

// Run at most one extra OCR job. The shared capture buffer is reused on the
// next frame, so only copy the central message band while in the encounter.
internal sealed class GlennMessageScan
{
    internal volatile bool Enabled;
    internal volatile bool UseNative=true;
    private Task<GlennText?>? pending;
    private long nextScan;
    private bool isolate;
    private OcrEngine? engine;

    internal static Int32Rect Area(Int32Rect client)
    {
        // The game centres announcements independently of the window aspect ratio.
        // Include fixed-size text on small windows as well as scaled HUDs on 4K.
        int width=Math.Min(client.Width,Math.Clamp(client.Height*5/4,960,1800));
        int top=client.Height/5;
        return new(client.X+(client.Width-width)/2,client.Y+top,width,client.Height/2-top);
    }

    // Locate the two rows by their outlined white strokes. Their separation
    // estimates the rendered font size, including nonstandard UI scales.
    internal static Int32Rect Focus(byte[] pixels,int stride,Int32Rect area)
    {
        int h=area.Height,w=area.Width;
        int[] rows=new int[h+1];
        for(int y=0;y<h;y++)
        {
            int left=0,right=0;
            int start=((area.Y+y)*stride+area.X)*4;
            for(int x=3;x<w-3;x+=3)
            {
                int i=start+x*4;
                int white=Math.Min(pixels[i],Math.Min(pixels[i+1],pixels[i+2]));
                if(white<155 || white-Math.Min(pixels[i-8],pixels[i+8])<55) continue;
                if(x<w/2) left++; else right++;
            }
            rows[y+1]=rows[y]+Math.Min(left,right);
        }
        int best=0,mid=0,gap=0;
        for(int step=24;step<=120;step+=3)
        {
            int r=step/4;
            for(int y=r;y+step+r<=h;y++)
            {
                int a=rows[y+r]-rows[y-r],b=rows[y+step+r]-rows[y+step-r];
                int between=rows[y+step/2+r]-rows[y+step/2-r];
                int score=(Math.Min(a,b)-between)*100/(2*r);
                if(score<350 || score<=best) continue;
                best=score;
                mid=y+step/2;
                gap=step;
            }
        }
        if(gap==0) return area;
        int width=Math.Min(w,Math.Max(640,gap*17));
        int height=Math.Min(h,3*gap);
        return new(area.X+(w-width)/2,area.Y+Math.Clamp(mid-height/2,0,h-height),width,height);
    }

    internal GlennText? Poll(byte[] pixels,int stride,Int32Rect client,long now,bool foreground,CancellationToken token)
    {
        if(!Enabled || !foreground)
        {
            nextScan=0;
            return null;
        }
        var box=Area(client);
        if(box.Width<100 || box.Height<40 || box.X<0 || box.Y<0 ||
            stride<box.X+box.Width || pixels.Length/4/stride<box.Y+box.Height) return null;
        if(UseNative && GlennLettering.Read(pixels,stride,box))
        {
            nextScan=now+650;
            return new(now,"",true);
        }
        if(pending is {IsCompleted:false}) return null;
        var result=nextScan!=0 && pending is {IsCompletedSuccessfully:true} ? pending.Result : null;
        pending=null;
        if(now<nextScan) return result;
        nextScan=now+300;
        // Alternate a focused pass and the entire band for line wraps and
        // scenes where combat effects obscure one of the rows.
        if(!isolate) box=Focus(pixels,stride,box);
        var buffer=new byte[box.Width*box.Height*4];
        for(int row=0;row<box.Height;row++)
            Buffer.BlockCopy(pixels,4*((box.Y+row)*stride+box.X),buffer,row*box.Width*4,box.Width*4);
        bool mask=isolate;
        isolate=!isolate;
        pending=Task.Run(()=>Read(buffer,box.Width,box.Height,mask,now,token),token);
        return result;
    }

    private async Task<GlennText?> Read(byte[] data,int width,int height,bool mask,long now,CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            engine??=BossOcr.TryCreateEngine();
            if(engine==null) return null;
            // Alternate unmodified luminance with a high-contrast pass for
            // white, yellow and red text over detailed scenery.
            if(mask)
                for(int i=0;i<data.Length;i+=4)
                {
                    int b=data[i],g=data[i+1],r=data[i+2];
                    bool ink=r>=180 && (g>=155 || r-Math.Max(g,b)>55);
                    data[i]=data[i+1]=data[i+2]=ink?(byte)255:(byte)0;
                }
            var image=BitmapSource.Create(width,height,96,96,PixelFormats.Bgr32,null,data,width*4);
            image.Freeze();
            var text=await BossOcr.ReadAsync(engine,image,token,2,"\n");
            return new(now,text);
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { return null; }
        catch(Exception ex)
        {
            // An optional preview reader must never interrupt health recognition.
            System.Diagnostics.Trace.TraceWarning("Glenn OCR: "+ex.GetType().Name);
            return null;
        }
    }
}

internal sealed class GlennMessage
{
    private long? lastSeen,lastAlert;
    private long lastRead=-1;

    internal static string Compact(string text)=>new(text.Where(char.IsLetterOrDigit).ToArray());

    internal static bool Matches(string lines,string keyword)
    {
        string key=Compact(keyword);
        foreach(string line in lines.Split('\n'))
        {
            string s=Compact(line);
            if(!string.IsNullOrWhiteSpace(keyword))
            {
                if(key.Length>=2 && s.Contains(key,StringComparison.OrdinalIgnoreCase)) return true;
                continue;
            }
            // Either line can be obscured by effects. Require two parts of the same line.
            int first=(s.Contains("투명한검")?1:0)+(s.Contains("떨어진곳")?1:0)+
                (s.Contains("한기가")?1:0)+(s.Contains("여전히남아")?1:0);
            int second=(s.Contains("칼리아흐")?1:0)+(s.Contains("창을던")?1:0)+
                (s.Contains("던지기전")?1:0)+(s.Contains("피할방법")?1:0);
            if(first>=2 || second>=2) return true;
        }
        return false;
    }

    internal bool Observe(GlennText text,string keyword,long now)
    {
        long at=text.SampledAt;
        if(at<=lastRead || at>now || now-at>1200) return false;
        lastRead=at;
        if(text.NativeMatch ? !string.IsNullOrWhiteSpace(keyword) : !Matches(text.Lines,keyword)) return false;
        bool same=lastSeen!=null && at-lastSeen<1800;
        lastSeen=at;
        // A single message remains visible for about ten seconds.
        if(same || lastAlert!=null && at-lastAlert<12000) return false;
        lastAlert=at;
        return true;
    }
}
