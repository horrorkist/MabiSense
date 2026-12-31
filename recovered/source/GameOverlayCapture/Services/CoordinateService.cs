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

    public static RectData Bounds(Layer layer)
    {
        if (!layer.IsGroup) return layer.WindowRect;
        int count = Math.Max(1, layer.Members.Count);
        int cols = Math.Min(layer.Columns, count);
        int rows = (count + cols - 1) / cols;
        int span = layer.CellSize + layer.Gap;
        return layer.WindowRect with { Width = cols * span - layer.Gap, Height = rows * span - layer.Gap };
    }

    public static RectData Tile(Layer layer, int index)
    {
        if (!layer.IsGroup) return layer.WindowRect with { X=0, Y=0 };
        int span = layer.CellSize + layer.Gap;
        return new(index % layer.Columns * span, index / layer.Columns * span, layer.CellSize, layer.CellSize);
    }
}
