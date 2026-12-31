using System;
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

    // Always validate against the fully expanded size, even when hidden slots collapse.
    public static RectData Bounds(Layer layer) => CaptureLayout.Bounds(layer,full:true);
    public static RectData Tile(Layer layer, int index) => CaptureLayout.Tile(layer,index);
}
