using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

// Shared screen-pixel placement for the editor and live notices. The first notification
// owns the anchor. Subsequent notifications keep the same perpendicular alignment.
internal static class NoticeLayout
{
    internal static readonly Placement Fallback=new("client",Pin.BottomRight,Pin.BottomRight,-24,-32);

    internal static RectData[] Stack(LayoutItem item,RectData client,RectData target,
        IReadOnlyList<Size> sizes,double dpi,IReadOnlyList<RectData>? obstacles=null) =>
        Fit(item,client,target,sizes,dpi,obstacles,100);

    private static RectData[] Fit(LayoutItem item,RectData client,RectData target,
        IReadOnlyList<Size> sizes,double dpi,IReadOnlyList<RectData>? obstacles,int percent)
    {
        if(sizes.Count==0) return [];
        bool vertical=item.Flow is Flow.Up or Flow.Down;
        int sign=item.Flow is Flow.Down or Flow.Right?1:-1;
        int gap=CoordinateService.Pixels(item.Gap,dpi);
        var tiles=new RectData[sizes.Count];
        int widthLimit=Math.Max(1,client.Width),heightLimit=Math.Max(1,client.Height);
        double width=vertical?sizes.Max(s=>s.Width):sizes.Sum(s=>s.Width);
        double height=vertical?sizes.Sum(s=>s.Height):sizes.Max(s=>s.Height);
        double scale=percent/100d*Math.Min(1,Math.Min(widthLimit/Math.Max(1,width*dpi+(vertical?0:gap*(sizes.Count-1))),
            heightLimit/Math.Max(1,height*dpi+(vertical?gap*(sizes.Count-1):0))));
        // A narrow client or a large style can exhaust the longest axis.
        // Scale the visual and its gap together, leaving saved sizes untouched.
        gap=(int)(gap*scale);
        for(int i=0;i<tiles.Length;i++)
        {
            int w=Math.Max(1,(int)Math.Floor(sizes[i].Width*dpi*scale));
            int h=Math.Max(1,(int)Math.Floor(sizes[i].Height*dpi*scale));
            tiles[i]=DisplayGeometry.Place(item.Place,target,w,h,dpi);
        }

        void Arrange(int direction)
        {
            for(int i=1;i<tiles.Length;i++)
            {
                var prev=tiles[i-1];
                var tile=tiles[i];
                tiles[i]=vertical
                    ? tile with { Y=direction>0 ? prev.Y+prev.Height+gap : prev.Y-tile.Height-gap }
                    : tile with { X=direction>0 ? prev.X+prev.Width+gap : prev.X-tile.Width-gap };
            }
        }
        static bool Intersects(RectData a,RectData b)=>
            a.X<b.X+b.Width && a.X+a.Width>b.X && a.Y<b.Y+b.Height && a.Y+a.Height>b.Y;
        bool Fits() => tiles.All(t=>t.X>=client.X && t.Y>=client.Y && t.X+t.Width<=client.X+widthLimit &&
            t.Y+t.Height<=client.Y+heightLimit && (obstacles==null || !obstacles.Any(o=>Intersects(t,o))));
        Arrange(sign);
        if(Fits()) return tiles;
        if(tiles.Length>1)
        {
            Arrange(-sign);
            if(Fits()) return tiles;
            Arrange(sign);
        }

        int left=tiles.Min(t=>t.X),top=tiles.Min(t=>t.Y);
        var box=new RectData(left,top,tiles.Max(t=>t.X+t.Width)-left,tiles.Max(t=>t.Y+t.Height)-top);
        var clamped=DisplayGeometry.Clamp(box,client);
        int dx=clamped.X-left,dy=clamped.Y-top;
        if(obstacles is {Count:>0} && obstacles.Any(o=>Intersects(clamped,o)))
        {
            var xs=new HashSet<int>{clamped.X,client.X,client.X+widthLimit-box.Width};
            var ys=new HashSet<int>{clamped.Y,client.Y,client.Y+heightLimit-box.Height};
            foreach(var o in obstacles)
            {
                xs.Add(o.X-box.Width-gap);xs.Add(o.X+o.Width+gap);
                ys.Add(o.Y-box.Height-gap);ys.Add(o.Y+o.Height+gap);
            }
            long best=long.MaxValue;
            foreach(int x in xs)
            foreach(int y in ys)
            {
                if(x<client.X || x+box.Width>client.X+widthLimit || y<client.Y || y+box.Height>client.Y+heightLimit) continue;
                long d=(long)(x-left)*(x-left)+(long)(y-top)*(y-top);
                if(d>=best) continue;
                var candidate=box with {X=x,Y=y};
                if(obstacles.Any(o=>Intersects(candidate,o))) continue;
                best=d;
                dx=x-left;dy=y-top;
            }
            // Higher-priority lanes have already been placed. Only shrink this one
            // if neither reversing nor moving it can clear the protected rectangles.
            if(best==long.MaxValue && percent>60) return Fit(item,client,target,sizes,dpi,obstacles,percent-10);
        }
        for(int i=0;i<tiles.Length;i++) tiles[i]=tiles[i] with {X=tiles[i].X+dx,Y=tiles[i].Y+dy};
        return tiles;
    }
}
