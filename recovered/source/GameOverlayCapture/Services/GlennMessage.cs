using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Ocr;

namespace GameOverlayCapture.Services;

internal sealed record GlennText(long SampledAt,string Lines);

// Run at most one extra OCR job. The shared capture buffer is reused on the
// next frame, so only copy the central message band while in the encounter.
internal sealed class GlennMessageScan
{
    internal volatile bool Enabled;
    private Task<GlennText?>? pending;
    private long nextScan;
    private bool isolate;
    private OcrEngine? engine;

    internal static Int32Rect Area(Int32Rect client)
    {
        int width=Math.Min(1100,client.Width*4/5);
        int height=Math.Min(420,client.Height/4);
        return new(client.X+(client.Width-width)/2,client.Y+(client.Height-height)/2,width,height);
    }

    internal GlennText? Poll(byte[] pixels,int stride,Int32Rect client,long now,bool foreground,CancellationToken token)
    {
        if(!Enabled || !foreground)
        {
            nextScan=0;
            return null;
        }
        if(pending is {IsCompleted:false}) return null;
        var result=nextScan!=0 && pending is {IsCompletedSuccessfully:true} ? pending.Result : null;
        pending=null;
        if(now<nextScan) return result;
        var box=Area(client);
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
            bool falls=s.Contains("떨어") || s.Contains("낙하") || s.Contains("쏟아") || s.Contains("내리꽂");
            bool aimed=s.Contains("노리") || s.Contains("겨냥") || s.Contains("조준") ||
                s.Contains("머리위") || s.Contains("향해") || s.Contains("대상");
            bool ice=s.Contains("빙각") || s.Contains("얼음칼") || s.Contains("얼음창") ||
                s.Contains("얼음검") || s.Contains("칼과창") || s.Contains("검과창");
            if(s.Contains("떨어지는빙각") || ice && (falls || aimed || s.Contains("소환")) ||
                falls && (s.Contains("칼이") || s.Contains("검이") || s.Contains("창이"))) return true;
        }
        return false;
    }

    internal bool Observe(GlennText text,string keyword,long now)
    {
        long at=text.SampledAt;
        if(at<=lastRead || at>now || now-at>1200) return false;
        lastRead=at;
        if(!Matches(text.Lines,keyword)) return false;
        bool same=lastSeen!=null && at-lastSeen<1800;
        lastSeen=at;
        if(same || lastAlert!=null && at-lastAlert<4500) return false;
        lastAlert=at;
        return true;
    }
}
