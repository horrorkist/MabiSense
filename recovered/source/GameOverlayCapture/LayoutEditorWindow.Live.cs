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
    private readonly DispatcherTimer watch=new(){Interval=TimeSpan.FromMilliseconds(220)};
    private Window? live;
    private Rect normalBounds;
    private WindowState formerState;
    private bool previousHide,previousRaise;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,uint flags);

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
            live.Show();
            PositionSurface();
            watch.Tick+=TrackClient;
            watch.Start();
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
        }
        if(UseLegacy){LegacyEntries();ShowValues();}
        Render();
    }

    private void PositionSurface()
    {
        if(live==null)return;
        var hwnd=new WindowInteropHelper(live).Handle;
        SetWindowPos(hwnd,new WindowInteropHelper(this).Handle,client.X,client.Y,client.Width,client.Height,0x10);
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
        if(live.IsVisible)live.Close();
        live=null;
    }

    private void TrackClient(object? sender,EventArgs e)
    {
        if(live==null)return;
        if(WindowState==WindowState.Minimized || !DisplayGeometry.TryClient(clientHandle,out RectData game) ||
            !NativeMethods.IsWindowVisible(clientHandle))
        {
            SetLive(false);
            Status.Text="편집 중인 배치를 가상 화면으로 옮겼습니다.";
            return;
        }
        double scale=CoordinateService.Scale(clientHandle);
        if(client==game && dpi==scale)return;
        EndDrag(true);
        client=game;
        dpi=scale;
        PositionSurface();
        if(UseLegacy){LegacyEntries();ShowValues();}
        Render();
    }
}
