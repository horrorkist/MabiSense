using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

internal partial class LayoutEditorWindow
{
    private readonly DispatcherTimer watch=new(){Interval=TimeSpan.FromMilliseconds(120)};
    private readonly Func<nint> readForeground;
    private readonly uint clientPid;
    private Window? live;
    private Rect normalBounds;
    private WindowState formerState;
    private bool previousHide,previousRaise,checkedTargetGuide;
    private HudRegions? renderedRegions;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd,uint command);

    private void SetLive(bool enabled)
    {
        if(enabled)
        {
            ReadClient();
            if(!visibleGame || !NativeMethods.IsWindowVisible(clientHandle))
            {
                Render();
                Status.Text="게임 창이 보이면 화면 위에서 편집할 수 있습니다.";
                return;
            }
            normalBounds=RestoreBounds;
            formerState=WindowState;
            WindowState=WindowState.Normal;
            MinWidth=382;
            Width=405;
            // Keep the tool panel clear of the central play area.
            var work=System.Windows.Forms.Screen.FromHandle(clientHandle).WorkingArea;
            if(WindowStartupLocation!=WindowStartupLocation.Manual &&
                work.IntersectsWith(new(client.X,client.Y,client.Width,client.Height)))
            {
                int x=Math.Max(work.Left,work.Right-CoordinateService.Pixels(Width+12,dpi));
                int y=work.Top+Math.Max(0,(work.Height-CoordinateService.Pixels(Height,dpi))/2);
                SetWindowPos(new WindowInteropHelper(this).Handle,0,x,y,0,0,0x15);
            }
            Topmost=true;
            PreviewWidth.Width=new GridLength(0);
            PanelWidth.Width=new GridLength(1,GridUnitType.Star);
            PreviewPane.Visibility=PresetBar.Visibility=Tip.Visibility=Visibility.Collapsed;
            PreviewControls.Children.Remove(PlaybackControls);
            LiveControls.Children.Add(PlaybackControls);
            LiveGuides.Visibility=Visibility.Visible;
            LiveButton.Content="편집 창으로";
            previousHide=HideMiddle.IsChecked==true;
            previousRaise=RaiseBar.IsChecked==true;
            HideMiddle.IsChecked=RaiseBar.IsChecked=false;
            SimulateHide();
            PreviewBox.Child=null;
            // No root background. WPF layered windows let the game receive input
            // through zero-alpha pixels, reserving only visible preview objects.
            live=new Window
            {
                Title="MabiSense · 배치 미리보기",WindowStyle=WindowStyle.None,
                ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Background=Brushes.Transparent,
                ShowActivated=false,ShowInTaskbar=false,Topmost=true,
                Width=client.Width/dpi,Height=client.Height/dpi,
                Content=new Viewbox{Stretch=Stretch.Fill,Child=Stage}
            };
            live.PreviewKeyDown+=EditorKey;
            live.Closed+=LiveClosed;
            watch.Tick+=TrackClient;
            watch.Start();
            TrackClient(null,EventArgs.Empty);
        }
        else if(live!=null)
        {
            EndDrag(true);
            StopLive();
            Topmost=false;
            PreviewWidth.Width=new GridLength(1,GridUnitType.Star);
            PanelWidth.Width=new GridLength(354);
            PreviewPane.Visibility=PresetBar.Visibility=Tip.Visibility=Visibility.Visible;
            LiveControls.Children.Remove(PlaybackControls);
            PreviewControls.Children.Add(PlaybackControls);
            LiveGuides.Visibility=Visibility.Collapsed;
            TargetCoach.Update(profile,0,null);
            LiveButton.Content="게임 위에서 편집";
            HideMiddle.IsChecked=previousHide;
            RaiseBar.IsChecked=previousRaise;
            SimulateHide();
            MinWidth=880;
            if(!normalBounds.IsEmpty)
            {
                Width=normalBounds.Width;
                Height=normalBounds.Height;
                Left=normalBounds.X;
                Top=normalBounds.Y;
            }
            WindowState=formerState;
            PreviewBox.Child=Stage;
            ReadClient();
            SetPanelVisible(true);
        }
        if(UseLegacy){LegacyEntries();ShowValues();}
        Render();
    }

    internal void Reactivate()
    {
        if(WindowState==WindowState.Minimized) WindowState=WindowState.Normal;
        if(live!=null) SetPanelVisible(true);
        Activate();
    }

    private void PositionSurface()
    {
        if(live==null)return;
        var hwnd=new WindowInteropHelper(live).Handle;
        SetWindowPos(hwnd,new WindowInteropHelper(this).Handle,client.X,client.Y,client.Width,client.Height,0x10);
    }

    private void SetPanelVisible(bool visible)
    {
        var hwnd=new WindowInteropHelper(this).Handle;
        if(NativeMethods.IsWindowVisible(hwnd)==visible) return;
        // Window.Hide() would end the modal ShowDialog session and discard the draft.
        // Toggle only the HWND, without activating the panel or changing its z-order.
        const uint keepBoundsAndFocus=0x0001|0x0002|0x0004|0x0010;
        const uint show=0x0040,hide=0x0080;
        SetWindowPos(hwnd,0,0,0,0,0,keepBoundsAndFocus|(visible?show:hide));
    }

    private bool EditingForeground()
    {
        var foreground=readForeground();
        if(foreground==clientHandle) return true;
        if(foreground==0 || live==null) return false;
        // Keep the session interactive while using its controls or a confirmation.
        const uint owner=4; // GW_OWNER
        var panel=new WindowInteropHelper(this).Handle;
        return foreground==panel || foreground==new WindowInteropHelper(live).Handle ||
            GetWindow(foreground,owner)==panel;
    }

    private void LiveClosed(object? sender,EventArgs e)
    {
        Dispatcher.InvokeAsync(()=>{if(live==sender)SetLive(false);});
    }

    private void StopLive()
    {
        watch.Stop();
        watch.Tick-=TrackClient;
        if(live==null)return;
        live.Closed-=LiveClosed;
        ((Viewbox)live.Content).Child=null;
        live.Close();
        live=null;
    }

    private void TrackClient(object? sender,EventArgs e)
    {
        if(live==null)return;
        if(WindowState==WindowState.Minimized || NativeMethods.GetWindowThreadProcessId(clientHandle,out var pid)==0 ||
            pid!=clientPid)
        {
            SetLive(false);
            Status.Text="편집 중인 배치를 가상 화면으로 옮겼습니다.";
            return;
        }
        if(!EditingForeground() || !NativeMethods.IsWindowVisible(clientHandle) ||
            !DisplayGeometry.TryClient(clientHandle,out var game))
        {
            EndDrag(false);
            if(live.IsVisible) live.Hide();
            SetPanelVisible(false);
            return;
        }
        double scale=CoordinateService.Scale(clientHandle);
        bool changed=client!=game || dpi!=scale;
        if(changed)
        {
            EndDrag(true);
            client=game;
            dpi=scale;
            if(UseLegacy){LegacyEntries();ShowValues();}
            Render();
        }
        if(!changed && drag==null && !replay.IsEnabled && playing.Count==0 && renderedRegions!=profile.Alerts.Live)
            Render();
        SetPanelVisible(true);
        if(!checkedTargetGuide)
        {
            checkedTargetGuide=true;
            if((Owner as MainWindow)?.TakeTargetGuide()!=false)
                TargetCoach.Update(profile,0,"여기서 편집할 알림이나\n오버레이 그룹을 선택하세요.");
        }
        if(!live.IsVisible)
        {
            live.Show();
            PositionSurface();
        }
        else if(changed) PositionSurface();
    }
}
