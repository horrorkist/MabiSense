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

// Two 26px lines, 45px apart. Each sample compares one stable white
// stroke with its own dark outline, even against a white combat effect.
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

    internal static bool Read(byte[] pixels,int stride,Int32Rect box)
    {
        if(box.Width<610 || box.Height<76 || box.X<0 || box.Y<0 || stride<box.X+box.Width ||
            pixels.Length/4/stride<box.Y+box.Height) return false;
        int cx=box.X+box.Width/2;
        int cy=box.Y+(box.Height-72)/2;
        int span=Math.Min(56,(box.Height-76)/2);
        for(int offset=0;offset<=span*2;offset++)
        {
            int y=cy+((offset&1)==0 ? offset/2 : -(offset+1)/2);
            for(int x=cx-4;x<=cx+4;x++)
            {
                int count=0,first=0;
                for(int i=0;i<samples.Length;i++)
                {
                    var s=samples[i];
                    int a=((y+s.Y)*stride+x+s.X)*4;
                    int b=a+(s.Dy*stride+s.Dx)*4;
                    int white=Math.Min(pixels[a],Math.Min(pixels[a+1],pixels[a+2]));
                    if(white>=168 && white-Math.Max(pixels[b],Math.Max(pixels[b+1],pixels[b+2]))>=52)
                        count++;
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
        // The message is in the upper third, above the character and hit text.
        int width=Math.Min(1024,client.Width*9/10);
        int height=Math.Min(240,client.Height/5);
        return new(client.X+(client.Width-width)/2,client.Y+client.Height/3-height/2,width,height);
    }

    internal GlennText? Poll(byte[] pixels,int stride,Int32Rect client,long now,bool foreground,CancellationToken token)
    {
        if(!Enabled || !foreground)
        {
            nextScan=0;
            return null;
        }
        var box=Area(client);
        if(UseNative && GlennLettering.Read(pixels,stride,box))
        {
            nextScan=now+650;
            return new(now,"",true);
        }
        if(pending is {IsCompleted:false}) return null;
        var result=nextScan!=0 && pending is {IsCompletedSuccessfully:true} ? pending.Result : null;
        pending=null;
        if(now<nextScan) return result;
        if(box.Width<100 || box.Height<40) return null;
        nextScan=now+300;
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
