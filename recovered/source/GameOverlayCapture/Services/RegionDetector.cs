using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameOverlayCapture.Services;

// Rectangles use original image pixels. A border coordinate is the boundary between adjacent pixels.
public sealed class RegionDetector
{
    private readonly List<(Int32Rect Rect,double Quality)> boxes = new();
    private readonly int width,height;
    public int Count => boxes.Count;

    public RegionDetector(BitmapSource source,CancellationToken cancel=default)
    {
        width=source.PixelWidth;
        height=source.PixelHeight;
        var pixels = new byte[checked(width*height*4)];
        new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0).CopyPixels(pixels,width*4,0);
        var vertical = new bool[width*height];
        var horizontal = new bool[width*height];
        bool Contrast(int i,int j) => Math.Abs(pixels[i]-pixels[j])+Math.Abs(pixels[i+1]-pixels[j+1])+Math.Abs(pixels[i+2]-pixels[j+2]) >= 96;
        for (int i=0; i<vertical.Length; i++)
        {
            if((i&65535)==0) cancel.ThrowIfCancellationRequested();
            int offset=4*i;
            if (i%width>0) vertical[i]=Contrast(offset,offset-4);
            if (i>=width) horizontal[i]=Contrast(offset,offset-4*width);
        }
        // Find long parallel edges with corresponding endpoints; verify both other sides.
        Scan(horizontal,vertical,false,cancel);
        Scan(vertical,horizontal,true,cancel);
    }

    private record struct Edge(int Axis,int Start,int End);
    private void Scan(bool[] along,bool[] across,bool transpose,CancellationToken cancel)
    {
        int length=transpose?height:width, rows=transpose?width:height;
        int pitch=transpose?1:width, step=transpose?width:1;
        var buckets = new Dictionary<int,List<Edge>>();
        int examined=0;
        for(int y=1;y<rows;y++)
        {
            cancel.ThrowIfCancellationRequested();
            int begin=-1,last=-1;
            for(int x=0;x<=length;x++)
            {
                if(x<length && along[y*pitch+x*step])
                {
                    if(begin<0) begin=x;
                    last=x;
                }
                if(begin<0 || (x<length && x-last<=2)) continue;
                int start=begin, end=last+1;
                begin=-1;
                if(end-start<13 || end-start>1800) continue;
                int key=start/8;
                for(int k=key-1;k<=key+1;k++)
                {
                    if(!buckets.TryGetValue(k,out var candidates)) continue;
                    int tried=0;
                    for(int i=candidates.Count-1;i>=0 && tried<96;i--,tried++)
                    {
                        var e=candidates[i];
                        int h=y-e.Axis;
                        if(h>1100) break;
                        if(h<12 || Math.Abs(e.Start-start)>5 || Math.Abs(e.End-end)>5) continue;
                        if(++examined>80000 || boxes.Count>5000) return;
                        (int X,double Quality) Side(int center)
                        {
                            int best=center;
                            double q=0;
                            for(int n=Math.Max(1,center-6);n<=Math.Min(length-1,center+6);n++)
                            {
                                int hits=0;
                                for(int p=e.Axis;p<y;p++) if(across[p*pitch+n*step]) hits++;
                                double s=(double)hits/h-.018*Math.Abs(n-center);
                                if(s>q) { q=s; best=n; }
                            }
                            return (best,q);
                        }
                        var a=Side((start+e.Start)/2);
                        if(a.Quality<.56) continue;
                        var b=Side((end+e.End)/2);
                        if(b.Quality<.56 || b.X-a.X<12) continue;
                        int w=b.X-a.X;
                        if(w>h*25 || h>w*25) continue;
                        var r=transpose?new Int32Rect(e.Axis,a.X,h,w):new Int32Rect(a.X,e.Axis,w,h);
                        boxes.Add((r,(a.Quality+b.Quality)/2));
                    }
                }
                if(!buckets.TryGetValue(key,out var list)) buckets[key]=list=new();
                list.Add(new(y,start,end));
            }
        }
    }

    public Int32Rect? Suggest(int x,int y,Int32Rect? manual=null,bool square=false)
    {
        double best=double.NegativeInfinity;
        Int32Rect? result=null;
        foreach(var (raw,q) in boxes)
        {
            var r=raw;
            if (square)
            {
                if(Math.Abs(r.Width-r.Height)>Math.Max(2,r.Width*.08)) continue;
                r.Width=r.Height=Math.Min(r.Width,r.Height);
            }
            if(x<r.X || y<r.Y || x>=r.X+r.Width || y>=r.Y+r.Height) continue;
            double score=q;
            if(manual is Int32Rect m)
            {
                int w=Math.Min(r.X+r.Width,m.X+m.Width)-Math.Max(r.X,m.X);
                int h=Math.Min(r.Y+r.Height,m.Y+m.Height)-Math.Max(r.Y,m.Y);
                double overlap=(double)w*h/(r.Width*r.Height+m.Width*m.Height-w*h);
                if(overlap<.42) continue;
                score+=overlap;
            }
            else
            {
                score-=.12*(Math.Abs((x-r.X)/(double)r.Width-.5)+Math.Abs((y-r.Y)/(double)r.Height-.5));
                score-=.025*Math.Log(r.Width*r.Height);
                if(r.Width*r.Height>.65*width*height) continue;
            }
            if(score>best) { result=r; best=score; }
        }
        // Thin ornamental frames create several nearly identical boxes. Prefer
        // the outer edge only if it encloses the winner tightly on every side.
        if(result is Int32Rect inner)
        {
            int margin=Math.Clamp(Math.Min(inner.Width,inner.Height)/10,2,6);
            foreach(var (outer,q) in boxes)
            {
                if(q<.8 || square && outer.Width!=outer.Height) continue;
                int left=inner.X-outer.X,top=inner.Y-outer.Y;
                int right=outer.Width-inner.Width-left,bottom=outer.Height-inner.Height-top;
                if(left<0 || top<0 || right<0 || bottom<0 || left>margin || top>margin || right>margin || bottom>margin) continue;
                // A frame expands evenly. Do not absorb facing borders of adjacent tiles.
                if(Math.Max(Math.Max(left,right),Math.Max(top,bottom))-Math.Min(Math.Min(left,right),Math.Min(top,bottom))>1) continue;
                if(outer.Width*outer.Height>result.Value.Width*result.Value.Height) result=outer;
            }
        }
        return result;
    }
}
