using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameOverlayCapture.Native;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using WinRT;

namespace GameOverlayCapture.Services;

// Capture exactly one frame from the selected HWND. Never read the desktop behind the picker.
internal static class WindowSnapshot
{
    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        IntPtr CreateForWindow(IntPtr hwnd, ref Guid iid);
    }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(nint adapter, int driverType, nint software, uint flags,
        nint levels, uint levelCount, uint sdk, out nint device, nint featureLevel, nint context);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out RECT rect, int size);

    internal static IDirect3DDevice CreateDevice()
    {
        // BGRA-capable hardware device, with WARP for systems without hardware acceleration.
        int hr = D3D11CreateDevice(0,1,0,32,0,0,7,out var d3d,0,0);
        if (hr<0) Marshal.ThrowExceptionForHR(D3D11CreateDevice(0,5,0,32,0,0,7,out d3d,0,0));
        nint dxgi=0, device=0;
        try
        {
            var iid = new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d,ref iid,out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi,out device));
            return MarshalInterface<IDirect3DDevice>.FromAbi(device);
        }
        finally
        {
            if(device!=0) Marshal.Release(device);
            if(dxgi!=0) Marshal.Release(dxgi);
            Marshal.Release(d3d);
        }
    }

    internal static GraphicsCaptureItem Item(nint hwnd)
    {
        var factory=GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        var iid=new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        nint ptr=factory.CreateForWindow(hwnd,ref iid);
        try { return GraphicsCaptureItem.FromAbi(ptr); }
        finally { if(ptr!=0) Marshal.Release(ptr); }
    }

    internal static Int32Rect ClientArea(nint hwnd,int width,int height)
    {
        POINT origin=new();
        if(!NativeMethods.GetClientRect(hwnd,out var client) || !NativeMethods.ClientToScreen(hwnd,ref origin)
           || !NativeMethods.GetWindowRect(hwnd,out var window))
            throw new InvalidOperationException("대상 창을 찾을 수 없습니다.");
        // WGC normally omits the invisible resize margin. DWM overlays use client-relative pixels.
        if(DwmGetWindowAttribute(hwnd,9,out var extended,Marshal.SizeOf<RECT>())==0 &&
           Math.Abs(extended.Width-width)<=1 && Math.Abs(extended.Height-height)<=1) window=extended;
        int x=origin.X-window.Left, y=origin.Y-window.Top;
        if(width==client.Width && height==client.Height) x=y=0;
        if(x<0 || y<0 || x+client.Width>width || y+client.Height>height || client.Width<=0 || client.Height<=0)
            throw new InvalidOperationException("창의 크기가 변경되었습니다. 화면을 갱신하세요.");
        return new(x,y,client.Width,client.Height);
    }

    internal static async Task<BitmapSource> CaptureAsync(Target target,CancellationToken token)
    {
        if(!GraphicsCaptureSession.IsSupported()) throw new NotSupportedException("이 시스템에서는 창 캡처를 지원하지 않습니다.");
        if(NativeMethods.GetWindowThreadProcessId(target.Handle,out var pid)==0 || pid!=target.Pid || NativeMethods.IsIconic(target.Handle))
            throw new InvalidOperationException("대상 창을 다시 열어주세요.");
        var item=Item(target.Handle);
        var size=item.Size;
        if(size.Width<=0 || size.Height<=0 || (long)size.Width*size.Height>36000000)
            throw new InvalidOperationException("창 크기를 확인하고 다시 시도하세요.");
        using var device=CreateDevice();
        using var pool=Direct3D11CaptureFramePool.CreateFreeThreaded(device,DirectXPixelFormat.B8G8R8A8UIntNormalized,1,size);
        using var session=pool.CreateCaptureSession(item);
        await CaptureSession.StartAsync(session,token).ConfigureAwait(false);
        long deadline=Environment.TickCount64+3000;
        while(Environment.TickCount64<deadline)
        {
            token.ThrowIfCancellationRequested();
            using var frame=pool.TryGetNextFrame();
            if(frame==null) { await Task.Delay(16,token).ConfigureAwait(false); continue; }
            if(frame.ContentSize.Width!=size.Width || frame.ContentSize.Height!=size.Height)
                throw new InvalidOperationException("창 크기가 달라졌습니다. 화면을 갱신하세요.");
            var area=ClientArea(target.Handle,size.Width,size.Height);
            using var bitmap=await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface);
            token.ThrowIfCancellationRequested();
            int stride=bitmap.PixelWidth*4;
            var data=new Windows.Storage.Streams.Buffer((uint)(stride*bitmap.PixelHeight));
            bitmap.CopyToBuffer(data);
            using var reader=DataReader.FromBuffer(data);
            byte[] pixels=new byte[data.Length];
            reader.ReadBytes(pixels);
            var full=BitmapSource.Create(bitmap.PixelWidth,bitmap.PixelHeight,96,96,PixelFormats.Bgr32,null,pixels,stride);
            full.Freeze();
            var result=new CroppedBitmap(full,area);
            result.Freeze();
            return result;
        }
        throw new TimeoutException("화면 응답이 없습니다. 창 모드에서 다시 갱신하세요.");
    }
}
