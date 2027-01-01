using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class BossPanel
{
    private HaloClock? halo;
    private HaloWindow? haloWindow;

    private void ShowHaloOptions()
    {
        HaloOptions.Visibility=Stage.Id=="b4" ? Visibility.Visible : Visibility.Collapsed;
        HaloPanelEnabled.IsChecked=settings.HaloPanelEnabled;
        HaloSoundEnabled.IsChecked=settings.HaloSoundEnabled;
    }

    private void ChangeHalo(object sender,RoutedEventArgs e)
    {
        settings.HaloPanelEnabled=HaloPanelEnabled.IsChecked==true;
        settings.HaloSoundEnabled=HaloSoundEnabled.IsChecked==true;
        if(!settings.HaloPanelEnabled) haloWindow?.Dismiss();
        if(!settings.HaloSoundEnabled) audio.Halo.Stop();
        changed();
    }

    private void ResetHalo()
    {
        if(halo==null && haloWindow==null) return;
        halo=null;
        audio.Halo.Stop();
        haloWindow?.Dismiss();
        haloWindow?.Close();
        haloWindow=null;
    }

    private void ReceiveHalo(BossReading reading,Target target)
    {
        if(!settings.Bri.Enabled || !settings.HaloPanelEnabled && !settings.HaloSoundEnabled ||
            DetectedStage?.Id!="b4" || reading.BossName is not (null or BossPresets.MuirRegret))
        {
            ResetHalo();
            return;
        }
        if(!reading.Foreground || !Notices.IsForeground(target.Handle))
        {
            haloWindow?.Dismiss();
            return;
        }
        if(reading.Clock is not RaidTime clock || reading.SampledAt is not long time ||
            Environment.TickCount64-time>1200) return;
        halo??=new();
        if(halo.Observe(clock.Seconds,time) is not HaloPrediction next)
        {
            if(clock.Seconds<11) haloWindow?.Dismiss();
            return;
        }
        if(settings.HaloPanelEnabled)
        {
            haloWindow??=new(Notices);
            haloWindow.Present(target.Handle,clock.Bottom,next,time);
        }
        if(!settings.HaloSoundEnabled || !next.Warn || settings.Volume==0) return;
        try
        {
            if(SoundCatalog.FindCombat(settings.Bri.Sound,sounds) is {} sound)
                audio.Play(audio.Halo,sound,settings.Volume,false);
        }
        catch(Exception ex) { Last.Text="헤일로 알림음 재생 실패 · "+ex.Message; }
    }
}

// A persistent panel below the game clock, independent of transient HP notices.
// Never count down on wall time when the clock becomes unreadable.
internal sealed class HaloWindow : Window
{
    private readonly nint handle;
    private readonly DispatcherTimer watch=new(){Interval=TimeSpan.FromMilliseconds(100)};
    private readonly TextBlock title=new(){Foreground=Brushes.White,FontSize=13,VerticalAlignment=VerticalAlignment.Center};
    private readonly TextBlock counter=new(){FontWeight=FontWeights.Bold,FontSize=18,VerticalAlignment=VerticalAlignment.Center};
    private readonly Border panel=new(){Background=new SolidColorBrush(Color.FromArgb(220,20,22,37)),
        CornerRadius=new(7),BorderThickness=new(1),Padding=new(11,0,11,0)};
    private nint target;
    private long sampled;
    private int bottom;

    internal HaloWindow(NoticePresenter presenter)
    {
        WindowStyle=WindowStyle.None;
        ResizeMode=ResizeMode.NoResize;
        AllowsTransparency=Topmost=true;
        ShowInTaskbar=ShowActivated=IsHitTestVisible=false;
        Background=Brushes.Transparent;
        DockPanel.SetDock(counter,Dock.Right);
        panel.Child=new DockPanel {Children={counter,title}};
        Content=panel;
        handle=new WindowInteropHelper(this).EnsureHandle();
        long flags=NativeMethods.GetWindowLongPtr(handle,NativeMethods.GWL_EXSTYLE).ToInt64();
        NativeMethods.SetWindowLongPtr(handle,NativeMethods.GWL_EXSTYLE,(nint)(flags|
            NativeMethods.WS_EX_TRANSPARENT|NativeMethods.WS_EX_TOOLWINDOW|NativeMethods.WS_EX_NOACTIVATE));
        watch.Tick+=(_,_)=>{
            if(!presenter.IsForeground(target) || Environment.TickCount64-sampled>1500) Dismiss();
            else Place();
        };
        Closed+=(_,_)=>watch.Stop();
    }

    private void Place()
    {
        if(!DisplayGeometry.TryClient(target,out var client)) { Dismiss();return; }
        var dpi=CoordinateService.Scale(target);
        int w=CoordinateService.Pixels(202,dpi),h=CoordinateService.Pixels(36,dpi);
        var box=DisplayGeometry.Clamp(new(client.X+(client.Width-w)/2,client.Y+bottom+8,w,h),client);
        if(!IsVisible) {CoordinateService.Place(handle,box);Show();}
        CoordinateService.Place(handle,box);
    }

    internal void Present(nint game,int y,HaloPrediction next,long now)
    {
        target=game;
        sampled=now;
        bottom=y;
        title.Text=$"헤일로 예상  {next.Target/60:00}:{next.Target%60:00}";
        counter.Text=next.Remaining==0 ? "지금" : $"{next.Remaining}초";
        panel.BorderBrush=counter.Foreground=next.Remaining<=5 ? Brushes.Gold : Brushes.PaleTurquoise;
        watch.Start();
        Place();
    }

    internal void Dismiss()
    {
        watch.Stop();
        if(IsVisible) Hide();
    }
}
