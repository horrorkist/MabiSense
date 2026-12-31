using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class BossNotice : Window
{
    private readonly DispatcherTimer timer = new(){ Interval=TimeSpan.FromMilliseconds(120) };
    private readonly nint handle;
    private nint anchor;
    private long until;

    internal BossNotice()
    {
        InitializeComponent();
        handle=new WindowInteropHelper(this).EnsureHandle();
        long flags=NativeMethods.GetWindowLongPtr(handle,NativeMethods.GWL_EXSTYLE).ToInt64();
        NativeMethods.SetWindowLongPtr(handle,NativeMethods.GWL_EXSTYLE,(nint)(flags|
            NativeMethods.WS_EX_TRANSPARENT|NativeMethods.WS_EX_TOOLWINDOW|NativeMethods.WS_EX_NOACTIVATE));
        timer.Tick+=(_,_)=>Place();
        Closed+=(_,_)=>timer.Stop();
    }

    internal void Present(nint hwnd,BossStage stage,BossPattern pattern,bool demo)
    {
        anchor=hwnd;
        until=Environment.TickCount64+3800;
        Caption.Text=(demo ? "시험  ·  " : "")+stage.Dungeon+"  /  "+stage.Stage;
        Hp.Text=pattern.Hp+"%";
        Pattern.Text=pattern.Pattern;
        ActionText.Text=pattern.Action;
        if (!IsVisible) Show();
        timer.Start();
        Place();
    }

    private void Place()
    {
        POINT origin=new();
        if (Environment.TickCount64>=until || !NativeMethods.IsWindowVisible(anchor) || NativeMethods.IsIconic(anchor)
            || !NativeMethods.GetClientRect(anchor,out var bounds) || !NativeMethods.ClientToScreen(anchor,ref origin))
        {
            Dismiss();
            return;
        }
        double dpi=CoordinateService.Scale(anchor);
        int width=CoordinateService.Pixels(Width,dpi), height=CoordinateService.Pixels(Height,dpi);
        CoordinateService.Place(handle,new(origin.X+(bounds.Width-width)/2,origin.Y+bounds.Height/7,width,height));
    }

    internal void Dismiss()
    {
        timer.Stop();
        if(IsVisible) Hide();
    }
}
