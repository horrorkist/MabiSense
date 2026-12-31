using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;
using Screen=System.Windows.Forms.Screen;
using Rectangle=System.Drawing.Rectangle;

namespace GameOverlayCapture.Services;

// Store window geometry independently so resizing never commits pending profile edits.
internal sealed class MainWindowPlacement
{
    private sealed record Bounds(int X,int Y,int Width,int Height,double Scale,bool Maximized);
    private readonly Window window;
    private readonly string file;
    private readonly DispatcherTimer timer=new() {Interval=TimeSpan.FromMilliseconds(500)};
    private Bounds? saved, current;
    private nint handle;
    internal bool Maximized=>current?.Maximized==true;

    internal MainWindowPlacement(Window window,string directory)
    {
        this.window=window;
        file=Path.Combine(directory,"main-window.json");
        try
        {
            if(File.Exists(file) && JsonSerializer.Deserialize<Bounds>(File.ReadAllText(file)) is
                {Width:>0 and <=65536,Height:>0 and <=65536,Scale:>=.5 and <=8,
                 X:>=-1000000 and <=1000000,Y:>=-1000000 and <=1000000} bounds)
            {
                saved=current=bounds;
                window.WindowStartupLocation=WindowStartupLocation.Manual;
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException) { }
        timer.Tick+=(_,_)=>Flush();
        window.SourceInitialized+=(_,_)=>
        {
            handle=new WindowInteropHelper(window).Handle;
            if(saved!=null) Restore(saved);
        };
        window.Loaded+=(_,_)=>Remember();
        window.LocationChanged+=(_,_)=>Remember();
        window.SizeChanged+=(_,_)=>Remember();
        window.StateChanged+=(_,_)=>Remember();
        window.Closing+=(_,_)=>Flush();
    }

    private void Restore(Bounds b)
    {
        var rect=new Rectangle(b.X,b.Y,b.Width,b.Height);
        var work=Screen.FromRectangle(rect).WorkingArea;
        // Move to the original monitor before asking WPF's HWND for its current DPI.
        RectData Fit(double scale)
        {
            int w=Math.Min(work.Width,CoordinateService.Pixels(Math.Max(window.MinWidth,b.Width/b.Scale),scale));
            int h=Math.Min(work.Height,CoordinateService.Pixels(Math.Max(window.MinHeight,b.Height/b.Scale),scale));
            return new(Math.Clamp(b.X,work.Left,work.Right-w),Math.Clamp(b.Y,work.Top,work.Bottom-h),w,h);
        }
        CoordinateService.Place(handle,Fit(b.Scale));
        double dpi=CoordinateService.Scale(handle);
        if(dpi!=b.Scale) CoordinateService.Place(handle,Fit(dpi));
        if(b.Maximized) window.WindowState=WindowState.Maximized;
    }

    private void Remember()
    {
        if(!window.IsLoaded || handle==0 || window.WindowState==WindowState.Minimized ||
            NativeMethods.IsIconic(handle)) return;
        if(window.WindowState==WindowState.Maximized || NativeMethods.IsZoomed(handle))
        {
            if(current==null) return;
            current=current with {Maximized=true};
        }
        else if(NativeMethods.GetWindowRect(handle,out var r) && r.Width>0 && r.Height>0)
            current=new(r.Left,r.Top,r.Width,r.Height,CoordinateService.Scale(handle),false);
        timer.Stop();
        if(current!=saved) timer.Start();
    }

    internal void Flush()
    {
        timer.Stop();
        if(current==null || current==saved) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllText(temp,JsonSerializer.Serialize(current));
                File.Move(temp,file,true);
                saved=current;
            }
            finally {File.Delete(temp);}
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("창 위치를 저장할 수 없습니다. "+ex.Message);
        }
    }
}
