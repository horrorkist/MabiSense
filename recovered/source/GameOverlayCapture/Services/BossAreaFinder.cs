using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameOverlayCapture.Models;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace GameOverlayCapture.Services;

internal sealed record AreaCandidate(Int32Rect Box,string Text,Int32Rect? NameBox=null,string? BossName=null)
{
    public bool FromBar=>NameBox.HasValue;
    public string Caption=>FromBar ? $"{BossName ?? "이름 미확인"}  ·  {Text}" : Text;
}

// Discovery runs only in the picker. A suggested box must also work with the live reader.
internal sealed record BossAreaFinder(RectData? Previous = null)
{
    private sealed record Hit(Int32Rect TextBox,decimal Hp);

    public async Task<AreaCandidate[]> FindAsync(BitmapSource image,CancellationToken token,Int32Rect? search=null)
    {
        int w=image.PixelWidth, h=image.PixelHeight;
        var area=search??new Int32Rect(0,0,w,h);
        var engine=BossOcr.CreateEngine();
        var found=new List<AreaCandidate>();
        var prior=Previous is { X:>=0, Y:>=0, Width:>0, Height:>0 } a && a.X<=w-a.Width && a.Y<=h-a.Height ? a : null;
        double Rank(Int32Rect r)
        {
            double x=r.X+r.Width*.5,y=r.Y+r.Height*.5;
            if(search!=null) return Math.Abs(x-area.X-area.Width*.5)+2*Math.Abs(y-area.Y-area.Height*.5);
            if(prior!=null) return Math.Abs(x-prior.X-prior.Width*.5)+2*Math.Abs(y-prior.Y-prior.Height*.5);
            return Math.Abs(x-w*.5)+Math.Abs(y-(h-Math.Min(175,h*.16)));
        }
        // A drag may include the name, the debuff strip and chat. Only accept
        // the right end of the bar after verifying it with the live reader.
        int bw=Math.Min(w,1800),bh=Math.Min(h,Math.Max(450,h/3));
        var lower=new Int32Rect((w-bw)/2,h-bh,bw,bh);
        var regions=new List<Int32Rect>();
        if(search!=null) regions.Add(area);
        else
        {
            if(prior!=null)
                regions.Add(Expand(new(prior.X,prior.Y,prior.Width,prior.Height),1100,130,w,h));
            regions.Add(lower);
        }
        foreach(var region in regions)
        {
            foreach(var bar in BossBarDetector.Find(image,region,token).OrderBy(b=>Rank(b.Hp)).Take(6))
            {
                token.ThrowIfCancellationRequested();
                var crop=new CroppedBitmap(image,bar.Hp);
                crop.Freeze();
                var (text,hp)=await BossOcr.ReadHpAsync(engine,crop,token);
                if(hp!=null && (text.EndsWith('%') || text.EndsWith('％')))
                {
                    var label=new CroppedBitmap(image,bar.Label);
                    label.Freeze();
                    var name=await BossOcr.ReadNameAsync(engine,label,token);
                    return [new(bar.Hp,text,bar.Label,name)];
                }
            }
        }
        // Cap work on large desktops. A user-drawn search area gets its own high-resolution pass.
        double cap=Math.Min(OcrEngine.MaxImageDimension/(double)Math.Max(area.Width,area.Height),
            Math.Sqrt(8_000_000d/area.Width/area.Height));
        var passes=new List<(Int32Rect Region,double Zoom)>();
        if(search==null && cap<2.5)
        {
            // At 1080p and above, small HUD text can disappear when scaling the entire frame.
            // Prefer the previous HP position, otherwise the bottom-centre HUD.
            int cw=Math.Min(w,1080),ch=Math.Min(h,450);
            int cx=prior!=null ? prior.X+prior.Width/2 : w/2;
            int cy=prior!=null ? prior.Y+prior.Height/2 : h-ch/2;
            var focus=new Int32Rect(Math.Clamp(cx-cw/2,0,w-cw),Math.Clamp(cy-ch/2,0,h-ch),cw,ch);
            passes.Add((focus,Math.Min(3.5,OcrEngine.MaxImageDimension/(double)Math.Max(cw,ch))));
            if(prior==null && h>ch) passes.Add((new((w-cw)/2,0,cw,ch),passes[0].Zoom));
        }
        if(search!=null && area.Width>=180 && area.Width>=4*area.Height)
        {
            int right=area.Width/3;
            passes.Add((new(area.X+area.Width-right,area.Y,right,area.Height),Math.Min(cap,3.5)));
        }
        passes.Add((area,Math.Min(cap,3.5)));
        if(cap>2.5) passes.Add((area,2.5));
        passes.Add((area,Math.Min(cap*.75,1.25)));
        foreach(var (region,zoom) in passes)
        {
            token.ThrowIfCancellationRequested();
            var hits=await LocateAsync(engine,image,region,zoom,token);
            foreach(var hit in hits.OrderBy(hit=>Rank(hit.TextBox)).Take(10))
            {
                var r=hit.TextBox;
                if(found.Any(c=>Contains(c.Box,r.X+r.Width/2,r.Y+r.Height/2))) continue;
                // Allow the displayed value to gain digits, but never include an adjacent label.
                foreach(double padding in new[]{1.25,.9,.65,.5,.35,.25})
                {
                    token.ThrowIfCancellationRequested();
                    int dx=(int)Math.Ceiling(r.Height*padding),dy=(int)Math.Ceiling(r.Height*Math.Min(.75,padding));
                    var box=Expand(r,dx,dy,w,h);
                    if(box is not { Width: >=5 and <=1600, Height: >=5 and <=300 }) continue;
                    var crop=new CroppedBitmap(image,box);
                    crop.Freeze();
                    var reading=await BossOcr.ReadHpAsync(engine,crop,token);
                    if(reading.Hp!=hit.Hp) continue;
                    found.Add(new(box,reading.Raw));
                    break;
                }
            }
            if(found.Count>0 && (search!=null || found.Count>=8 || zoom<2.6)) break;
        }
        return found.OrderBy(c=>Rank(c.Box)).Take(10).ToArray();
    }

    private async Task<List<Hit>> LocateAsync(OcrEngine engine,BitmapSource image,Int32Rect area,double scale,CancellationToken token)
    {
        var resized=new TransformedBitmap(new CroppedBitmap(image,area),new ScaleTransform(scale,scale));
        var gray=new FormatConvertedBitmap(resized,PixelFormats.Gray8,null,0);
        int width=gray.PixelWidth,height=gray.PixelHeight;
        var bytes=new byte[width*height];
        gray.CopyPixels(bytes,width,0);
        using var bitmap=SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(),BitmapPixelFormat.Gray8,width,height);
        var result=await engine.RecognizeAsync(bitmap);
        var hits=new List<Hit>();
        foreach(var line in result.Lines)
        {
            token.ThrowIfCancellationRequested();
            var words=line.Words;
            for(int i=0;i<words.Count;i++)
            {
                var first=words[i].BoundingRect;
                double left=first.Left, top=first.Top, right=first.Right,bottom=first.Bottom;
                string text="";
                for(int j=i;j<Math.Min(words.Count,i+12);j++)
                {
                    var word=words[j];
                    var b=word.BoundingRect;
                    if(b.Left-right>Math.Max(b.Height,bottom-top)*1.5) break;
                    text+=word.Text;
                    if(text.Length>64) break;
                    left=Math.Min(left,b.Left); top=Math.Min(top,b.Top);
                    right=Math.Max(right,b.Right); bottom=Math.Max(bottom,b.Bottom);
                    if(HpText.Parse(text) is not decimal hp) continue;
                    int x=(int)Math.Floor(left*area.Width/width), y=(int)Math.Floor(top*area.Height/height);
                    int endX=(int)Math.Ceiling(right*area.Width/width),endY=(int)Math.Ceiling(bottom*area.Height/height);
                    hits.Add(new(new(area.X+x,area.Y+y,endX-x,endY-y),hp));
                    break;
                }
            }
        }
        return hits;
    }

    internal static Int32Rect Expand(Int32Rect box,int dx,int dy,int width,int height)
    {
        int x=Math.Max(0,box.X-dx), y=Math.Max(0,box.Y-dy);
        return new(x,y,Math.Min(width,box.X+box.Width+dx)-x,Math.Min(height,box.Y+box.Height+dy)-y);
    }

    private static bool Contains(Int32Rect box,int x,int y) =>
        x>=box.X && x<box.X+box.Width && y>=box.Y && y<box.Y+box.Height;

    internal static AreaCandidate? Near(AreaCandidate[] entries,int x,int y,Int32Rect? manual=null)
    {
        var nearby=entries.Where(c=>manual is {} m
            ? Contains(m,c.Box.X+c.Box.Width/2,c.Box.Y+c.Box.Height/2) || Contains(c.Box,x,y)
            : Contains(c.Box,x,y) || c.NameBox is {} name && Contains(name,x,y));
        return nearby.MinBy(c=>Math.Abs(x-c.Box.X-c.Box.Width*.5)+Math.Abs(y-c.Box.Y-c.Box.Height*.5));
    }
}
