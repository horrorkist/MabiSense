using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class BossNotice : Window
{
    private readonly nint handle;
    internal NoticeVisual Visual => (NoticeVisual)Frame.Child;
    internal TextBlock Hp => Visual.Hp;
    internal TextBlock Pattern => Visual.Pattern;
    internal TextBlock Caption => Visual.Caption;
    internal TextBlock ActionText => Visual.ActionText;

    internal BossNotice()
    {
        InitializeComponent();
        handle=new WindowInteropHelper(this).EnsureHandle();
        long flags=NativeMethods.GetWindowLongPtr(handle,NativeMethods.GWL_EXSTYLE).ToInt64();
        NativeMethods.SetWindowLongPtr(handle,NativeMethods.GWL_EXSTYLE,(nint)(flags|
            NativeMethods.WS_EX_TRANSPARENT|NativeMethods.WS_EX_TOOLWINDOW|NativeMethods.WS_EX_NOACTIVATE));
    }

    internal void Prepare(NoticeVisual visual)
    {
        Frame.Child=visual;
        visual.Measure(new(double.PositiveInfinity,double.PositiveInfinity));
    }

    internal void Place(RectData bounds,bool reduceMotion)
    {
        if(!IsVisible)
        {
            CoordinateService.Place(handle,bounds);
            Show();
            Visual.Play(reduceMotion);
        }
        CoordinateService.Place(handle,bounds);
    }

    internal void Dismiss()
    {
        if(IsVisible) Hide();
        if(Frame.Child is NoticeVisual visual) visual.Stop();
        Frame.Child=null;
    }
}
