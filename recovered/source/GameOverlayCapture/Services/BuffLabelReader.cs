using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameOverlayCapture.Models;
using Windows.Globalization;
using Windows.Media.Ocr;

namespace GameOverlayCapture.Services;

// Only ambiguous self-buff icons have an adjacent name to verify. Never infer
// the name from which rules happen to be enabled in the current profile.
internal sealed class BuffLabelReader
{
    private sealed record Candidates(string[] Labels,string[] Keys);
    private readonly Dictionary<EffectRule,Candidates> alternatives=[];
    private readonly Dictionary<string,(string Text,long Until)> cache=[];
    private readonly Lazy<OcrEngine?> engine=new(()=>OcrEngine.TryCreateFromLanguage(new Language("ko-KR")));
    private readonly Func<BitmapSource,double,CancellationToken,Task<string>>? recognize;

    internal BuffLabelReader(EffectGroup group,
        Func<BitmapSource,double,CancellationToken,Task<string>>? recognize=null)
    {
        this.recognize=recognize;
        var known=EffectCatalog.All.Where(e=>!e.Boss).Select(e=>e.Rule).Concat(group.Rules).ToArray();
        foreach(var rule in group.SelectedRules.Where(r=>r.Alert.Enabled))
        {
            var labels=known.Where(other=>EffectScan.SameIcon(rule,other))
                .Select(EffectCatalog.GameName).DistinctBy(Compact).ToArray();
            if(labels.Length>1) alternatives[rule]=new(labels,labels.Select(Compact).ToArray());
        }
    }

    internal bool Required(EffectRule rule)=>alternatives.ContainsKey(rule);
    private static string Key(EffectRule rule)=>Compact(EffectCatalog.GameName(rule));
    private static string Compact(string label)=>CatalogEffect.Normalize(label.Normalize()).ToUpperInvariant();

    internal static string? Identify(string text,string[] names)
    {
        string key=Compact(text);
        if(key.Length==0) return null;
        string? result=null;
        int best=1+Math.Min(2,key.Length/4);
        foreach(string name in names)
        {
            if(name.Length!=key.Length) continue;
            int distance=BossPresets.JamoDistance(key,name);
            if(distance==0) return name;
            if(distance<best) { result=name; best=distance; }
            else if(distance==best) result=null;
        }
        return result;
    }

    // The name is white with a dark outline. The first wide gap separates
    // it from the timer. Store only glyph columns, independent of background,
    // remaining time, and row order. A clipped label cannot prove absence.
    private static string? Columns(byte[] p,int stride,Int32Rect client,RectData area,Int32Rect icon)
    {
        int left=icon.X+icon.Width, top=icon.Y+icon.Height/2-8;
        int width=Math.Min(232,area.X+area.Width-left);
        if(width<10 || top<area.Y || top+16>area.Y+area.Height) return null;
        // Each bit in one column comes from the same X on a different BGRA row.
        int rowBytes=stride*4;
        Span<char> mask=stackalloc char[width];
        int first=-1,last=-1;
        for(int x=0;x<width;x++)
        {
            int bits=0,at=((client.Y+top)*stride+client.X+left+x)*4;
            // Split vertical stems in 마 and 나 are only 163–181 even
            // when the rest of the name is white. Disabled rows stay below 128.
            for(int y=0;y<16;y++,at+=rowBytes)
                if(p[at]>=150 && p[at+1]>=150 && p[at+2]>=150) bits|=1<<y;
            mask[x]=(char)bits;
            if(bits!=0)
            {
                if(first<0) first=x;
                last=x;
            }
            if(first<0 && x>=9) return null;
            if(last>=0 && x-last>=10) break;
        }
        return first<0 || last-first<7 || last>=width-1 ? null : new string(mask[first..(last+1)]);
    }

    private async Task<string?> ReadAsync(string columns,Candidates names,CancellationToken token)
    {
        long now=Environment.TickCount64;
        if(BuffGlyphs.Identify(columns,names.Labels) is {} native)
            return Compact(native);
        if(cache.TryGetValue(columns,out var entry) && entry.Until>now)
            return Identify(entry.Text,names.Keys);
        if(recognize==null && engine.Value==null) return null;
        int width=columns.Length+4;
        var mask=new byte[width*16];
        for(int x=0;x<columns.Length;x++)
            for(int y=0;y<16;y++)
                if((columns[x]&(1<<y))!=0) mask[y*width+x+2]=255;
        var image=BitmapSource.Create(width,16,96,96,PixelFormats.Gray8,null,mask,width);
        image.Freeze();
        string text="";
        string? name=null;
        foreach(double scale in new[]{4.0,3.5})
        {
            token.ThrowIfCancellationRequested();
            text=await (recognize!=null ? recognize(image,scale,token) :
                BossOcr.ReadAsync(engine.Value!,image,token,scale)).ConfigureAwait(false);
            name=Identify(text,names.Keys);
            if(name!=null) break;
        }
        if(cache.Count>=64) cache.Clear();
        cache[columns]=(text,now+(name!=null ? 30000 : 600));
        return name;
    }

    internal async Task<(bool? Found,Int32Rect Position,string? Reason)> SelectAsync(
        EffectRule rule,List<Int32Rect> icons,byte[] p,int stride,Int32Rect client,RectData area,CancellationToken token)
    {
        string expected=Key(rule);
        bool unknown=false;
        try
        {
            foreach(var icon in icons)
            {
                token.ThrowIfCancellationRequested();
                var columns=Columns(p,stride,client,area,icon);
                var name=columns==null ? null : await ReadAsync(columns,alternatives[rule],token).ConfigureAwait(false);
                if(name==expected) return (true,icon,null);
                if(name==null) unknown=true;
            }
        }
        catch(Exception ex) when(ex is System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException)
        {
            token.ThrowIfCancellationRequested();
            return (null,default,"이름 판독 대기");
        }
        if(!unknown) return (false,default,null);
        return (null,default,recognize==null && engine.IsValueCreated && engine.Value==null ? "한국어 OCR 필요" : "이름 판독 대기");
    }
}
