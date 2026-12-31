using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Windows.Graphics.Capture;
using Windows.Security.Authorization.AppCapabilityAccess;

namespace GameOverlayCapture.Services;

internal static class CaptureSession
{
    // One Windows consent request per process, shared by the picker and live monitors.
    private static readonly Lazy<Task<bool>> borderless = new(RequestAsync);

    internal static Task<bool> BorderlessAllowed => borderless.Value;

    private static async Task<bool> RequestAsync()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10,0,20348)) return false;
        try
        {
            var dispatcher = Application.Current.Dispatcher;
            var request = await dispatcher.InvokeAsync(() =>
                GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless));
            return await request == AppCapabilityAccessStatus.Allowed;
        }
        catch (Exception ex)
        {
            // Missing capability or a blocked request must not disable capture.
            Debug.WriteLine($"Capture border access unavailable: {ex.Message}");
            return false;
        }
    }

    internal static async Task StartAsync(GraphicsCaptureSession session,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        session.IsCursorCaptureEnabled=false;
        if (OperatingSystem.IsWindowsVersionAtLeast(10,0,20348) &&
            await BorderlessAllowed.WaitAsync(token).ConfigureAwait(false))
        {
            try { session.IsBorderRequired=false; }
            catch (Exception ex) { Debug.WriteLine($"Using Windows capture border: {ex.Message}"); }
        }
        token.ThrowIfCancellationRequested();
        session.StartCapture();
    }
}
