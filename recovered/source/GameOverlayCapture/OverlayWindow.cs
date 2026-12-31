using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class OverlayWindow : Window
{
    public Layer Layer { get; }
    private readonly nint hwnd;
    private readonly ThumbnailService thumbnails;
    private nint target;
    private bool rendered, moving, disposing;
    public event Action? Changed;
    public event Action<Layer>? RemoveRequested;

    public OverlayWindow(Layer layer)
    {
        InitializeComponent();
        Layer = layer;
        Topmost = layer.TopMost;
        Width = Height = 20;
        hwnd = new WindowInteropHelper(this).EnsureHandle();
        thumbnails = new(hwnd);
        Remove.Header = layer.IsGroup ? "그룹 해제" : "오버레이 제거";
        Exact.Visibility = layer.IsGroup ? Visibility.Collapsed : Visibility.Visible;
        MouseLeftButtonDown += (_,e) =>
        {
            if (Layer.Locked || moving) return;
            moving = true;
            try { DragMove(); }
            finally { moving = false; }
            if (!disposing && NativeMethods.GetWindowRect(hwnd,out var rect))
            {
                Layer.WindowRect = Layer.WindowRect with { X = rect.Left, Y = rect.Top };
                Changed?.Invoke();
            }
        };
        Closing += (_,e) =>
        {
            if (!disposing) { e.Cancel = true; Dispatcher.InvokeAsync(() => RemoveRequested?.Invoke(Layer)); }
        };
        Closed += (_,_) => thumbnails.Dispose();
        DpiChanged += (_,_) => Dispatcher.InvokeAsync(() => { if (!moving && !disposing) Apply(); });
        SizeChanged += (_,_) => { if (target != 0 && !disposing) rendered = thumbnails.Render(Layer,target); };
    }

    public void Apply()
    {
        if (disposing || moving) return;
        Layer.WindowRect = CoordinateService.OnScreen(CoordinateService.Bounds(Layer));
        CoordinateService.Place(hwnd,Layer.WindowRect);
        EditBorder.Visibility = Layer.Locked ? Visibility.Collapsed : Visibility.Visible;
        Grip.Visibility = Layer.Locked || Layer.IsGroup ? Visibility.Collapsed : Visibility.Visible;
        Empty.Visibility = Layer.Source == null ? Visibility.Visible : Visibility.Collapsed;
        long style = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64() |
            NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW;
        bool pass = Layer.Locked && Layer.ClickThrough;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE,
            (nint)(pass ? style | NativeMethods.WS_EX_TRANSPARENT : style & ~NativeMethods.WS_EX_TRANSPARENT));
        rendered = false;
    }

    public string Present(Connection state)
    {
        if (target != state.Handle)
        {
            thumbnails.Dispose();
            target = state.Handle;
            rendered = false;
        }
        if (!state.Show || Layer.Hidden)
        {
            if (IsVisible) Hide();
            return Layer.Hidden ? "숨김" : state.Status;
        }
        if (!IsVisible) { Show(); Apply(); }
        if (!rendered) rendered = thumbnails.Render(Layer,target);
        if (!rendered && IsVisible) Hide();
        return rendered ? state.Status : "캡처 재시도";
    }

    public void Destroy()
    {
        disposing = true;
        Close();
    }

    private void Resize(object sender, DragDeltaEventArgs e)
    {
        var rect = Layer.WindowRect;
        double ratio = (double)Layer.SourceRect.Width / Layer.SourceRect.Height;
        int width = Math.Clamp(rect.Width + CoordinateService.Pixels(e.HorizontalChange,CoordinateService.Scale(hwnd)),20,16384);
        double height = width / ratio;
        if (height > 16384) return;
        Layer.WindowRect = rect with { Width=width, Height=Math.Max(1,(int)Math.Round(height)) };
        Changed?.Invoke();
    }

    private void ToggleEditMode_Click(object sender, RoutedEventArgs e)
    {
        Layer.Locked = !Layer.Locked;
        Changed?.Invoke();
    }

    private void SetExactSize_Click(object sender, RoutedEventArgs e)
    {
        var rect = Layer.WindowRect;
        var dialog = new ExactSizeWindow(rect.Width,rect.Height) { Owner=this };
        if (dialog.ShowDialog() == true)
        {
            Layer.WindowRect = rect with { Width=dialog.ResultWidthPx, Height=dialog.ResultHeightPx };
            Changed?.Invoke();
        }
    }

    private void Adjust(double delta)
    {
        Layer.Opacity = Math.Clamp(Layer.Opacity + delta,0,1);
        Changed?.Invoke();
    }
    private void IncreaseOpacity_Click(object sender, RoutedEventArgs e) => Adjust(.1);
    private void DecreaseOpacity_Click(object sender, RoutedEventArgs e) => Adjust(-.1);
    private void RemoveOverlay_Click(object sender, RoutedEventArgs e) => RemoveRequested?.Invoke(Layer);
}
