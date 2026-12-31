using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameOverlayCapture.Services;

// The bar has a bright horizontal bevel below a dark line, and a second
// edge at the bottom. The fill colour and the panel above it can change.
internal static class BossBarDetector
{
    internal readonly record struct Bar(Int32Rect Hp,Int32Rect Label);

    public static IEnumerable<Bar> Find(BitmapSource image,Int32Rect area,CancellationToken token)
    {
        int w=area.Width,h=area.Height;
        if(w<180 || h<16) yield break;
        var gray=new FormatConvertedBitmap(new CroppedBitmap(image,area),PixelFormats.Gray8,null,0);
        var pixels=new byte[w*h];
        gray.CopyPixels(pixels,w,0);
        for(int y=1;y<h-14;y++)
        {
            token.ThrowIfCancellationRequested();
            int start=0;
            for(int x=0;x<=w;x++)
            {
                int i=y*w+x;
                if(x<w)
                {
                    // Only the filled portion has a bright bevel. The empty
                    // track starts with a dark cap and gets lighter below it.
                    bool filled=pixels[i]-pixels[i-w]>=45 && pixels[i]-pixels[i+2*w]>=28;
                    bool empty=pixels[i-w]<=18 && pixels[i] is >=22 and <=42 &&
                        pixels[i+w]-pixels[i]>=12 && pixels[i+2*w]-pixels[i]>=25;
                    if(filled || empty) continue;
                }
                int width=x-start, left=start;
                start=x+1;
                if(width<180 || width>1800) continue;

                // A phase colour change or damage trail can split the top
                // edge. Recover the native track only when both side walls
                // and the complete numeric label agree with that geometry.
                const int native=521;
                if(width<native && left>0 && left+native<w && y+39<h &&
                    pixels[(y+12)*w+left-1]<20 && pixels[(y+12)*w+left+native]<20 &&
                    pixels[(y+28)*w+left-1]<20 && pixels[(y+28)*w+left+native]<20)
                {
                    var numbers=new Int32Rect(area.X+left+417,area.Y+y+4,102,31);
                    if(BossHudDigits.Read(new CroppedBitmap(image,numbers))!=null)
                    {
                        yield return new(numbers,new(area.X+left+2,numbers.Y,260,31));
                        continue;
                    }
                }

                // Look for a shared lower edge near the expected 13:1 aspect ratio.
                int bottom=0, best=0;
                for(int row=y+width/16;row<=Math.Min(h-1,y+width/10);row++)
                {
                    int score=0;
                    for(int k=1;k<=10;k++)
                    {
                        int j=row*w+left+width*k/11;
                        if(pixels[j-w]-pixels[j]>=18) score++;
                    }
                    if(score>best) { bottom=row; best=score; }
                }
                if(best<7) continue;
                // Reserve enough space for 100.00 % even if only 1.00 % is visible.
                int pad=Math.Max(2,(bottom-y)/8);
                int digits=width/5;
                int top=area.Y+y+pad,height=bottom-y-2*pad;
                yield return new(new(area.X+x-digits,top,digits-2,height),
                    new(area.X+left+2,top,width/2,height));
            }
        }
    }
}
