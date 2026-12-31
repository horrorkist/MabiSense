using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;

namespace GameOverlayCapture.Services;

public static class CoordinateService
{
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    public static void Place(nint hwnd, RectData r) =>
        SetWindowPos(hwnd, 0, r.X, r.Y, r.Width, r.Height, 0x14); // preserve z-order and focus

    public static double Scale(nint hwnd) => NativeMethods.GetDpiForWindow(hwnd) is > 0 and var dpi ? dpi / 96d : 1;

    public static RectData FromDip(RectData r, double scale) =>
        new(Pixels(r.X,scale), Pixels(r.Y,scale), Pixels(r.Width,scale), Pixels(r.Height,scale));

    public static int Pixels(double value, double scale) => checked((int)Math.Round(value * scale));

    public static RectData FromSelection(System.Windows.Rect dip,double scale,RectData bounds,bool square)
    {
        int x = Math.Clamp(Pixels(dip.X,scale),0,bounds.Width);
        int y = Math.Clamp(Pixels(dip.Y,scale),0,bounds.Height);
        int w = Math.Min(Pixels(dip.Width,scale),bounds.Width-x);
        int h = Math.Min(Pixels(dip.Height,scale),bounds.Height-y);
        if (square) w = h = Math.Min(w,h);
        return new(x,y,w,h);
    }

    public static RectData OnScreen(RectData r)
    {
        if (Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(new(r.X,r.Y,r.Width,r.Height)))) return r;
        var work = Screen.FromPoint(new(r.X,r.Y)).WorkingArea;
        return r with { X = work.Left + 32, Y = work.Top + 32 };
    }

    // Use physical screen pixels for the preview. The captured region stays client-relative.
    internal static RectData NewOverlay(RectData crop,RectData client,IEnumerable<RectData> occupied)
    {
        var source=new Rectangle(client.X+crop.X,client.Y+crop.Y,crop.Width,crop.Height);
        var screen=Screen.FromRectangle(source).WorkingArea;
        var area=Rectangle.Intersect(screen,new(client.X,client.Y,client.Width,client.Height));
        if(area.Width<crop.Width || area.Height<crop.Height) area=screen;
        // A full-window copy at 1:1 would still be indistinguishable from its source.
        double scale=crop.Width>=area.Width && crop.Height>=area.Height ? .5 : 1;
        scale=Math.Min(scale,Math.Min((double)area.Width/crop.Width,(double)area.Height/crop.Height));
        int w=Math.Max(1,(int)(crop.Width*scale)), h=Math.Max(1,(int)(crop.Height*scale));
        var obstacles=occupied.Select(r=>new Rectangle(r.X,r.Y,r.Width,r.Height))
            .Where(area.IntersectsWith).Prepend(source).ToArray();
        IEnumerable<Point> Candidates()
        {
            const int gap=12;
            foreach(var r in obstacles)
            {
                yield return new(r.Right+gap,r.Top);
                yield return new(r.Left,r.Bottom+gap);
                yield return new(r.Left-w-gap,r.Top);
                yield return new(r.Left,r.Top-h-gap);
            }
            yield return new(area.Left,area.Top);
            yield return new(area.Right-w,area.Top);
            yield return new(area.Left,area.Bottom-h);
            yield return new(area.Right-w,area.Bottom-h);
        }
        static long Overlap(Rectangle a,Rectangle b)
        {
            var intersection=Rectangle.Intersect(a,b);
            return (long)intersection.Width*intersection.Height;
        }
        var best=Candidates().Select(p=>new Rectangle(Math.Clamp(p.X,area.Left,area.Right-w),
                Math.Clamp(p.Y,area.Top,area.Bottom-h),w,h))
            .MinBy(r=>(Overlap(r,source),obstacles.Sum(o=>Overlap(r,o))));
        return new(best.X,best.Y,w,h);
    }

    // Always validate against the fully expanded size, even when hidden slots collapse.
    public static RectData Bounds(Layer layer) => CaptureLayout.Bounds(layer,full:true);
    public static RectData Tile(Layer layer, int index) => CaptureLayout.Tile(layer,index);
}
