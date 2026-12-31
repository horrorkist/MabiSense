using System;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Interop;

namespace GameOverlayCapture.Services;

// The main window may not have a handle yet (start minimized), and the process
// can own many overlay windows. Give activation a dedicated message-only HWND.
internal sealed class SingleInstance : IDisposable
{
    private const int ActivateMessage=0x8001; // WM_APP + 1
    private static readonly nint MessageOnly=-3;
    private readonly Mutex mutex;
    private readonly HwndSource receiver;
    internal event Action? Requested;

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent,nint after,string? className,string title);
    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("user32.dll")]
    private static extern bool PostMessage(nint hwnd,int message,nint wParam,nint lParam);

    internal static SingleInstance? Start(string name="MabiSense")
    {
        using var user=WindowsIdentity.GetCurrent();
        string id=name+"."+user.User!.Value;
        var gate=new Mutex(false,@"Local\"+id);
        try
        {
            // A concurrent launch can own the mutex before it creates the receiver.
            for(int i=0;i<100;i++)
            {
                bool acquired;
                try { acquired=gate.WaitOne(i==0?0:40); }
                catch(AbandonedMutexException) { acquired=true; }
                if(acquired) return new(gate,id);
                var hwnd=FindWindowEx(MessageOnly,0,null,id);
                if(hwnd==0 || Native.NativeMethods.GetWindowThreadProcessId(hwnd,out var pid)==0) continue;
                AllowSetForegroundWindow(pid);
                if(PostMessage(hwnd,ActivateMessage,0,0)) break;
            }
        }
        catch {gate.Dispose();throw;}
        gate.Dispose();
        return null;
    }

    private SingleInstance(Mutex gate,string id)
    {
        mutex=gate;
        receiver=new(new HwndSourceParameters(id){ParentWindow=MessageOnly,WindowStyle=0});
        receiver.AddHook(Receive);
    }

    private nint Receive(nint hwnd,int message,nint wParam,nint lParam,ref bool handled)
    {
        if(message==ActivateMessage)
        {
            handled=true;
            receiver.Dispatcher.InvokeAsync(()=>Requested?.Invoke());
        }
        return 0;
    }

    public void Dispose()
    {
        receiver.Dispose();
        mutex.ReleaseMutex();
        mutex.Dispose();
    }
}
