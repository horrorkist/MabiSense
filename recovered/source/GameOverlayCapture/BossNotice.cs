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
    private int slot=-1;

    internal void PresentEffect(nint hwnd,Models.EffectRule rule,bool boss,bool demo,int index)
    {
        slot=index;
        anchor=hwnd;
        until=Environment.TickCount64+3200;
        Caption.Text=(demo?"시험  ·  ":"")+(boss?"보스 디버프":"내 버프")+"  /  "+(rule.OnGain?"적용":"해제");
        EffectImage.Source=rule.Icon;
        Pattern.Text=rule.Name;
        ActionText.Text=rule.Message;
        if(!IsVisible) Show();
        timer.Start();
        Place();
    }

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
        int y=bounds.Height/7;
        if(slot>=0) y=Math.Min(Math.Max(0,bounds.Height-height),y+(slot+1)*(height+8));
        CoordinateService.Place(handle,new(origin.X+(bounds.Width-width)/2,origin.Y+y,width,height));
    }

    internal void Dismiss()
    {
        timer.Stop();
        if(IsVisible) Hide();
    }
}
