using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;
using Windows.Globalization;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace GameOverlayCapture.Services;

internal sealed record BossReading(BitmapSource? Image, string Raw, decimal? Percent, string Note, long Elapsed,
    string? BossName=null,BitmapSource? NameImage=null,long? SampledAt=null, EffectSample[]? Effects=null,int? TuairimPercent=null,
    PartySample[]? Party=null,HudRegions? Regions=null,bool Foreground=true,SkillFrame? Skills=null,RaidTime? Clock=null,GlennText? Message=null,
    PetakPose? PetakPose=null);

internal sealed record BossCapture(Target Target, RectData Hp, int Width, int Height, RectData? NameArea=null)
{
    internal EffectScan? Scan {get;init;}
    internal Func<SkillSlot[]>? Slots {get;init;}
    private readonly SkillScan skills=new();
    internal GlennMessageScan? GlennScan {get;init;}
    internal PetakScan? Petak {get;init;}
    internal bool ReadHealth {get;init;}=true;
    internal Func<nint> ReadForeground {get;init;}=NativeMethods.GetForegroundWindow;

    public bool WindowReady()
    {
        if (NativeMethods.GetWindowThreadProcessId(Target.Handle,out uint pid)==0 || Target.Pid!=pid)
            throw new InvalidOperationException("게임 창이 닫혔습니다. 다시 연결되면 자동으로 감지합니다.");
        if (NativeMethods.IsIconic(Target.Handle) || !NativeMethods.IsWindowVisible(Target.Handle)) return false;
        if (!NativeMethods.GetClientRect(Target.Handle,out var bounds) || bounds.Width!=Width || bounds.Height!=Height)
            throw new InvalidOperationException("창 크기가 바뀌어 감지 영역을 다시 찾습니다.");
        return true;
    }

    public bool Valid(RectData r) => r is {Width:>=5 and <=1600, Height:>=5 and <=300, X:>=0,Y:>=0}
        && r.X<=Width-r.Width && r.Y<=Height-r.Height;

    // Read only the requested HWND. Reopen a stalled stream to sample the final
    // frame of a static scene without treating a stalled stream as missing HP.
    public async Task RunAsync(Func<BossReading,Task> report,bool once, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!GraphicsCaptureSession.IsSupported()) throw new NotSupportedException("이 PC는 창 캡처를 지원하지 않습니다.");
        if (!WindowReady()) throw new InvalidOperationException("게임 창을 복원하세요.");
        var engine=ReadHealth ? BossOcr.TryCreateEngine() : null;
        using var device=WindowSnapshot.CreateDevice();
        do
        {
            token.ThrowIfCancellationRequested();
            await ReadFramesAsync(device,engine,report,once,token);
        } while(!once);
    }

    private async Task ReadFramesAsync(Windows.Graphics.DirectX.Direct3D11.IDirect3DDevice device,
        OcrEngine? engine,Func<BossReading,Task> report,bool once,CancellationToken token)
    {
        var item=WindowSnapshot.Item(Target.Handle);
        var size=item.Size;
        if (size.Width<=0 || size.Height<=0 || (long)size.Width*size.Height>36000000)
            throw new InvalidOperationException("대상 창 크기를 확인하세요.");
        // One spare buffer keeps a final change (such as 100% on entry) from being
        // dropped while the previous frame is waiting for the next OCR sample.
        using var pool=Direct3D11CaptureFramePool.CreateFreeThreaded(device,DirectXPixelFormat.B8G8R8A8UIntNormalized,2,size);
        Direct3D11CaptureFrame? LatestFrame()
        {
            var frame=pool.TryGetNextFrame();
            if(frame==null) return null;
            var newer=pool.TryGetNextFrame();
            if(newer==null) return frame;
            frame.Dispose();
            return newer;
        }
        using var session=pool.CreateCaptureSession(item);
        await CaptureSession.StartAsync(session,token).ConfigureAwait(false);
        var pixels=new byte[checked(size.Width*size.Height*4)];
        var buffer=pixels.AsBuffer();
        long since=Environment.TickCount64;
        bool paused=false;
        while (!token.IsCancellationRequested)
        {
            if (!WindowReady())
            {
                if (once) throw new InvalidOperationException("게임 창을 복원하세요.");
                if (!paused) await report(new(null,"",null,"창 복원 대기",0));
                paused=true;
                await Task.Delay(300,token);
                continue;
            }
            if (paused)
            {
                LatestFrame()?.Dispose();
                paused=false;
                since=Environment.TickCount64;
            }
            var timer=Stopwatch.StartNew();
            Int32Rect client;
            bool foreground=ReadForeground()==Target.Handle;
            using (var frame=LatestFrame())
            {
                if (frame==null)
                {
                    if (Environment.TickCount64-since>3000)
                    {
                        if (once) throw new TimeoutException("화면 응답이 없습니다. 창 모드에서 다시 시도하세요.");
                        return;
                    }
                    await Task.Delay(once ? 24 : 60,token);
                    continue;
                }
                since=Environment.TickCount64;
                if (frame.ContentSize.Width!=size.Width || frame.ContentSize.Height!=size.Height)
                    throw new InvalidOperationException("캡처 크기가 바뀌었습니다. 자동으로 다시 연결합니다.");
                client=WindowSnapshot.ClientArea(Target.Handle,size.Width,size.Height);
                using var bitmap=await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface);
                token.ThrowIfCancellationRequested();
                if (bitmap.PixelWidth!=size.Width || bitmap.PixelHeight!=size.Height || client.Width!=Width || client.Height!=Height)
                    throw new InvalidOperationException("창 크기를 확인하세요.");
                bitmap.CopyToBuffer(buffer);
            }
            var message=GlennScan?.Poll(pixels,size.Width,client,since,foreground,token);
            var reading=await ReadHudAsync(engine,pixels,size.Width,client,since,token);
            if(message!=null) reading=reading with {Message=message};
            if(Petak?.Enabled==true)
            {
                var pose=Petak.Read(pixels,size.Width,client,reading with {SampledAt=since},foreground);
                reading=reading with {PetakPose=pose};
            }
            token.ThrowIfCancellationRequested();
            var frameSkills=Slots==null ? null : skills.Read(Slots(),pixels,size.Width,client,since,foreground);
            if (WindowReady()) await report(reading with {Elapsed=timer.ElapsedMilliseconds,SampledAt=since,Foreground=foreground,Skills=frameSkills});
            else if (once) throw new InvalidOperationException("게임 창을 복원하세요.");
            if (once) return;
            await Task.Delay(Math.Max(1,BossSampling.IntervalMs-(int)timer.ElapsedMilliseconds),token);
        }
    }

    private HealthRegion? tracked;
    private long nextSearch;
    private int misses;
    private long? lastRegret;

    internal async Task<BossReading> ReadHudAsync(OcrEngine? engine,byte[] pixels,int width,Int32Rect client,long now,CancellationToken token)
    {
        var reading=new BossReading(null,"",null,ReadHealth ? "Windows 한국어 OCR을 확인하세요." : "아이콘 감지 중",0);
        if(ReadHealth && engine!=null)
            reading=await ReadFrameAsync(engine,pixels,width,client,token,now);
        // Keep reading through short interruptions of the boss bar during a pattern.
        if(reading.BossName!=null) lastRegret=reading.BossName==BossPresets.MuirRegret ? now : null;
        if(lastRegret is long seen && now-seen<=15000)
            reading=reading with {Clock=RaidClock.Read(pixels,width,client)};
        var regions=Scan?.Locate(pixels,width,client,tracked,now,token)??new(tracked,null,null,null,null);
        if(Scan?.HasWork==true)
            reading=reading with {Effects=await Scan.ReadAsync(pixels,width,client,reading,token),
                TuairimPercent=Scan.ReadTuairim(pixels,width,client),Party=Scan.ReadParty(pixels,width,client)};
        return reading with {Regions=regions};
    }

    internal async Task<BossReading> ReadFrameAsync(OcrEngine engine,byte[] pixels,int width,Int32Rect client,CancellationToken token,long now=0)
    {
        if(Valid(Hp))
        {
            tracked??=new(Hp,Width,Height,NameArea);
            return await ReadAtAsync(engine,pixels,width,client,token,Hp,tracked.NameArea);
        }
        if(tracked!=null)
        {
            var reading=await ReadAtAsync(engine,pixels,width,client,token,tracked.Area,tracked.NameArea);
            if(reading.Percent!=null && reading.BossName!=null) { misses=0;return reading; }
            if(++misses<2) return reading;
            tracked=null;
            nextSearch=0;
        }
        if(now>=nextSearch)
        {
            nextSearch=now+1000;
            int attempts=0;
            foreach(var bar in BossBarDetector.Discover(pixels,width,client,token))
            {
                if(++attempts>6) break;
                static RectData Box(Int32Rect r)=>new(r.X,r.Y,r.Width,r.Height);
                var area=Box(bar.Hp);
                var name=Box(bar.Label);
                if(!Valid(area) || !Valid(name)) continue;
                var hit=await ReadAtAsync(engine,pixels,width,client,token,area,name);
                if(hit.Percent==null || hit.BossName==null) continue;
                // Only known bosses can acquire an automatic lock. Encounter
                // and debuff trackers still require consecutive live readings.
                tracked=new(area,Width,Height,name);
                misses=0;
                return hit;
            }
        }
        return new(null,"",null,"보스 체력바 자동 탐색 중",0);
    }

    private async Task<BossReading> ReadAtAsync(OcrEngine engine,byte[] pixels,int width,Int32Rect client,CancellationToken token,RectData Hp,RectData? NameArea)
    {
        BitmapSource Crop(RectData rect)
        {
            int stride=rect.Width*4;
            var region=new byte[stride*rect.Height];
            for(int i=0;i<rect.Height;i++)
                Buffer.BlockCopy(pixels,((client.Y+rect.Y+i)*width+client.X+rect.X)*4,region,i*stride,stride);
            var image=BitmapSource.Create(rect.Width,rect.Height,96,96,PixelFormats.Bgr32,null,region,stride);
            image.Freeze();
            return image;
        }
        var hpImage=Crop(Hp);
        var (raw,hp)=await BossOcr.ReadHpAsync(engine,hpImage,token);
        if(hp==null) return new(hpImage,raw,null,"체력 영역 확인",0);

        var label=NameArea!=null && Valid(NameArea) ? NameArea : null;
        if(label==null)
        {
            // Older profiles saved only the digits. Require a matching bar on
            // the same row before looking to the left of that crop.
            int left=Math.Max(0,Hp.X-1800),top=Math.Max(0,Hp.Y-48);
            int right=Math.Min(Width,Hp.X+Hp.Width+120),bottom=Math.Min(Height,Hp.Y+Hp.Height+48);
            var strip=Crop(new(left,top,right-left,bottom-top));
            foreach(var bar in BossBarDetector.Find(strip,new(0,0,strip.PixelWidth,strip.PixelHeight),token))
            {
                int x=Hp.X+Hp.Width/2-left-bar.Hp.X,y=Hp.Y+Hp.Height/2-top-bar.Hp.Y;
                if(x<0 || x>=bar.Hp.Width || y<0 || y>=bar.Hp.Height) continue;
                var r=bar.Label;
                label=new(left+r.X,top+r.Y,r.Width,r.Height);
                if(tracked!=null) tracked=tracked with {NameArea=label};
                break;
            }
        }
        var nameImage=label==null ? null : Crop(label);
        var name=nameImage==null ? null : await BossOcr.ReadNameAsync(engine,nameImage,token);
        return new(hpImage,raw,hp,"정상 판독",0,name,nameImage);
    }
}

internal static class BossOcr
{
    internal static OcrEngine? TryCreateEngine() =>
        OcrEngine.TryCreateFromLanguage(new Language("ko-KR")) ?? OcrEngine.TryCreateFromUserProfileLanguages();

    public static OcrEngine CreateEngine() => TryCreateEngine()
        ?? throw new InvalidOperationException("Windows 언어 설정에서 OCR을 설치하세요.");

    public static async Task<string?> ReadNameAsync(OcrEngine engine,BitmapSource image,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Keep the full label width. Trimming alters Korean word segmentation.
        var mask=WhiteText(image,out _);
        bool hasSuffix=false;
        string? Identify(string text)
        {
            var name=BossPresets.Identify(text);
            return hasSuffix && name==BossPresets.Muir ? null : name;
        }
        if(mask!=null)
        {
            if(BossHudMuir.Read(mask,out hasSuffix) is string native) return native;
            foreach(double zoom in new[]{3.5,4})
                if(Identify(await ReadAsync(engine,mask,token,zoom)) is string name)
                    return name;
        }
        foreach(double zoom in new[]{3.5,3.0})
            if(Identify(await ReadAsync(engine,image,token,zoom)) is string known)
                return known;
        return null;
    }

    public static async Task<(string Raw,decimal? Hp)> ReadHpAsync(OcrEngine engine,BitmapSource image,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(BossHudDigits.Read(image) is decimal exact)
            return (FormattableString.Invariant($"{exact:0.00} %"),exact);
        image=Trim(image, out bool shortText);
        string raw="";
        // Bright scenery can show through the unfilled end of the bar.
        // Separate the white digits before grayscale OCR in that case.
        var strokes=WhiteText(image,out bool bright);
        decimal? splitSign=null;
        decimal? ParseReading(ref string text,bool hudOnly=false)
        {
            decimal? direct=hudOnly ? HpText.ParseHud(text) : HpText.Parse(text);
            if(direct!=null) return direct;
            if(HpText.RepairHudSign(text) is not string fixedText ||
                HpText.ParseHud(fixedText) is not decimal value) return null;
            var previous=splitSign;
            splitSign=value;
            if(previous!=value) return null;
            text=fixedText;
            return value;
        }
        // The top stroke of a leading 7 can disappear against the bar.
        // Require agreement from two other renderings before correcting a 1.
        async Task<(string,decimal)> Verify(string text,decimal hp,BitmapSource? layer,double zoom)
        {
            if(hp is >=10 and <20 && layer!=null)
            {
                string alternate=await ReadAsync(engine,layer,token,zoom==4 ? 3.5 : 4);
                if(HpText.Parse(alternate) is decimal high && high is >=70 and <80)
                {
                    string check=await ReadAsync(engine,image,token,zoom==4 ? 3 : 4);
                    if(HpText.Parse(check)==high) return (alternate,high);
                }
            }
            return (text,hp);
        }
        if(bright)
        {
            foreach(bool soft in new[]{false,true})
            {
                var layer=soft ? WhiteText(image,out _,true) : strokes;
                if(layer==null) continue;
                foreach(double zoom in new[]{3.5,4,3})
                {
                    string clean=await ReadAsync(engine,layer,token,zoom);
                    // An extra digit from the % sign can shift a threshold.
                    if(ParseReading(ref clean,true) is decimal clear)
                        return await Verify(clean,clear,layer,zoom);
                }
            }
        }
        foreach(double zoom in shortText ? new[]{2.5,4,3.5} : new[]{3.5,3,4})
        {
            string result=await ReadAsync(engine,image,token,zoom);
            if(result.Length>0) raw=result;
            if(ParseReading(ref result) is decimal value)
                return await Verify(result,value,strokes,zoom);
        }
        // White HUD lettering has a black outline. Separate its bright strokes
        // from the changing fill only if the regular grayscale passes failed.
        if(!bright && strokes!=null)
        {
            string result=await ReadAsync(engine,strokes,token,3.5);
            if(ParseReading(ref result) is decimal hp) return await Verify(result,hp,strokes,3.5);
        }
        // A binary mask can erase the decimal point or close the loops
        // in the % sign. Keep the softer edges on one last HUD-only pass.
        if(!bright && strokes!=null && WhiteText(image,out _,true) is {} softer)
        {
            string result=await ReadAsync(engine,softer,token,5);
            if(ParseReading(ref result,true) is decimal hp) return await Verify(result,hp,softer,5);
        }
        return (raw,null);
    }

    private static BitmapSource? WhiteText(BitmapSource image,out bool bright,bool soft=false)
    {
        int w=image.PixelWidth,h=image.PixelHeight;
        var pixels=new byte[w*h*4];
        new FormatConvertedBitmap(image,PixelFormats.Bgr32,null,0).CopyPixels(pixels,w*4,0);
        var mask=new byte[w*h];
        Span<int> histogram=stackalloc int[256];
        histogram.Clear();
        for(int i=0;i<mask.Length;i++)
        {
            int j=i*4;
            mask[i]=Math.Min(pixels[j],Math.Min(pixels[j+1],pixels[j+2]));
            histogram[mask[i]]++;
        }
        // The background occupies most of the crop. The upper quartile
        // ignores both dark outlines and the smaller area of white lettering.
        int background=0, remaining=mask.Length*3/4;
        while(background<255 && (remaining-=histogram[background])>0) background++;
        bright=background>=150;
        int threshold=soft ? Math.Clamp(background+8,100,240) :
            bright ? Math.Min(240,(background+255)/2) : 160;
        int count=0;
        for(int i=0;i<mask.Length;i++)
        {
            if(mask[i]<threshold) { mask[i]=0; continue; }
            if(!soft) mask[i]=255;
            count++;
        }
        if(count<8 || count>mask.Length/3) return null;
        var result=BitmapSource.Create(w,h,96,96,PixelFormats.Gray8,null,mask,w);
        result.Freeze();
        return result;
    }

    // Large blank margins change Windows OCR's word segmentation. Keep a little space around the ink.
    private static BitmapSource Trim(BitmapSource image,out bool shortText)
    {
        int w=image.PixelWidth, h=image.PixelHeight;
        byte[] data=new byte[w*h];
        new FormatConvertedBitmap(image,PixelFormats.Gray8,null,0).CopyPixels(data,w,0);
        int background=(data[0]+data[w-1]+data[(h-1)*w]+data[^1])/4;
        int left=w, right=-1, top=h, bottom=-1;
        for(int y=0;y<h;y++) for(int x=0;x<w;x++)
        {
            if(Math.Abs(data[y*w+x]-background)<60) continue;
            left=Math.Min(left,x);right=Math.Max(right,x);
            top=Math.Min(top,y);bottom=Math.Max(bottom,y);
        }
        shortText=false;
        if(right<=left || bottom<=top) return image;
        shortText=(right-left+1)<2.25*(bottom-top+1);
        int margin=Math.Max(4,bottom-top+1);
        left=Math.Max(0,left-margin);top=Math.Max(0,top-margin);
        right=Math.Min(w-1,right+margin*2);bottom=Math.Min(h-1,bottom+margin);
        var crop=new CroppedBitmap(image,new Int32Rect(left,top,right-left+1,bottom-top+1));
        crop.Freeze();
        return crop;
    }

    internal static async Task<string> ReadAsync(OcrEngine engine,BitmapSource image,CancellationToken token,double zoom,string separator=" ")
    {
        token.ThrowIfCancellationRequested();
        const int pad=12;
        double scale=Math.Min(zoom,Math.Min(1800,OcrEngine.MaxImageDimension-2*pad)/(double)Math.Max(image.PixelWidth,image.PixelHeight));
        var enlarged=new TransformedBitmap(image,new ScaleTransform(scale,scale));
        var gray=new FormatConvertedBitmap(enlarged,PixelFormats.Gray8,null,0);
        int w=gray.PixelWidth+pad*2, h=gray.PixelHeight+pad*2;
        byte[] data=new byte[w*h];
        gray.CopyPixels(data,w,pad*w+pad);
        // Normalize bright backgrounds to light digits on dark, with a margin for tight selections.
        long sum=0;
        for(int i=pad;i<w-pad;i++) sum+=data[pad*w+i]+data[(h-pad-1)*w+i];
        if (sum>(w-2*pad)*2*128L)
            for(int y=pad;y<h-pad;y++) for(int x=pad;x<w-pad;x++) data[y*w+x]=(byte)(255-data[y*w+x]);
        using var bitmap=SoftwareBitmap.CreateCopyFromBuffer(data.AsBuffer(),BitmapPixelFormat.Gray8,w,h);
        var result=await engine.RecognizeAsync(bitmap).AsTask(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return string.Join(separator,result.Lines.Select(line=>line.Text)).Trim();
    }
}
