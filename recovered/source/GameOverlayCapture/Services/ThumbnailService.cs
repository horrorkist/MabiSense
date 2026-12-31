using System;
using System.Collections.Generic;
using System.Linq;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;

namespace GameOverlayCapture.Services;

public sealed class ThumbnailService(nint destination) : IDisposable
{
    private readonly Dictionary<string,nint> handles = new();
    private nint target;
    public int Registered => handles.Count;

    public bool Render(Layer layer, nint source)
    {
        if (source != target) { Dispose(); target = source; }
        var tiles = layer.Tiles.ToArray();
        foreach (var id in handles.Keys.Except(tiles.Select(t => t.Id)).ToArray()) Release(id);
        if (source == 0) return tiles.Length == 0;
        if (!NativeMethods.GetClientRect(destination, out var client)) return false;
        var cells = CaptureLayout.Tiles(layer);
        for (int i = 0; i < tiles.Length; i++)
        {
            var item = tiles[i];
            if (!handles.TryGetValue(item.Id, out nint handle))
            {
                if (NativeMethods.DwmRegisterThumbnail(destination, source, out handle) != 0) return false;
                handles.Add(item.Id,handle);
            }
            var s = item.SourceRect;
            var d = cells[i];
            DWM_THUMBNAIL_PROPERTIES props = new()
            {
                dwFlags = DwmThumbnailFlags.All,
                rcSource = new RECT(s.X,s.Y,s.X+s.Width,s.Y+s.Height),
                rcDestination = layer.IsGroup ? new RECT(d.X,d.Y,d.X+d.Width,d.Y+d.Height) : client,
                fVisible = !item.Hidden,
                fSourceClientAreaOnly = true,
                opacity = (byte)Math.Round(255 * item.Opacity * (layer.IsGroup ? layer.Opacity : 1))
            };
            if (NativeMethods.DwmUpdateThumbnailProperties(handle, ref props) != 0)
            { Release(item.Id); return false; }
        }
        return true;
    }

    private void Release(string id)
    {
        if (handles.Remove(id,out var handle)) NativeMethods.DwmUnregisterThumbnail(handle);
    }

    public void Dispose()
    {
        foreach (var handle in handles.Values) NativeMethods.DwmUnregisterThumbnail(handle);
        handles.Clear();
        target = 0;
    }
}
