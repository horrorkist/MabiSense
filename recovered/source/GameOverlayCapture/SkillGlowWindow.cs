using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

// DWM thumbnails are above the WPF content of their host. Use one nonactivating,
// click-through surface per visible root, owned and closed by that host.
internal sealed class SkillGlowWindow : Window
{
    private readonly nint handle;
    private readonly Canvas canvas=new() { ClipToBounds=true };

    internal SkillGlowWindow(OverlayWindow owner)
    {
        Owner=owner;
        WindowStyle=WindowStyle.None;
        ResizeMode=ResizeMode.NoResize;
        AllowsTransparency=true;
        Background=Brushes.Transparent;
        IsHitTestVisible=false;
        ShowActivated=false;
        ShowInTaskbar=false;
        Topmost=owner.Topmost;
        // Match physical DWM coordinates even when the owner changes monitor DPI.
        Content=new Viewbox { Stretch=Stretch.Fill, Child=canvas };
        handle=new WindowInteropHelper(this).EnsureHandle();
        long flags=NativeMethods.GetWindowLongPtr(handle,NativeMethods.GWL_EXSTYLE).ToInt64();
        NativeMethods.SetWindowLongPtr(handle,NativeMethods.GWL_EXSTYLE,(nint)(flags|
            NativeMethods.WS_EX_TRANSPARENT|NativeMethods.WS_EX_TOOLWINDOW|NativeMethods.WS_EX_NOACTIVATE));
    }

    internal void Render(Layer root,RectData bounds,bool reduce)
    {
        canvas.Children.Clear();
        canvas.Width=bounds.Width;
        canvas.Height=bounds.Height;
        foreach(var (tile,cell) in root.Tiles.Zip(CaptureLayout.Tiles(root)))
        {
            if(!tile.Highlighted || !tile.ReadyBorder || tile.Hidden) continue;
            SkillGlow.Add(canvas,tile.HighlightStyle,cell,reduce,
                tile.Opacity*(root.IsGroup ? root.Opacity : 1));
        }
        if(!IsVisible)
        {
            Place(bounds);
            Show();
        }
        Place(bounds);
    }

    internal void Place(RectData bounds)=>CoordinateService.Place(handle,bounds);

    internal void Dismiss()
    {
        if(IsVisible) Hide();
        canvas.Children.Clear();
    }
}
