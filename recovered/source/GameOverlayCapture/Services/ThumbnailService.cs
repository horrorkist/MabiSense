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
    internal static int Rim(Layer tile,int width,int height) =>
        tile.Highlighted && tile.ReadyBorder && !tile.Hidden ? Math.Clamp(Math.Min(width,height)/16,2,5) : 0;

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
            var d = layer.IsGroup ? cells[i] : new RectData(0,0,client.Width,client.Height);
            // DWM composites the thumbnail above WPF. Leave a rim visible underneath.
            int edge=Rim(item,d.Width,d.Height);
            DWM_THUMBNAIL_PROPERTIES props = new()
            {
                dwFlags = DwmThumbnailFlags.All,
                rcSource = new RECT(s.X,s.Y,s.X+s.Width,s.Y+s.Height),
                rcDestination = new RECT(d.X+edge,d.Y+edge,d.X+d.Width-edge,d.Y+d.Height-edge),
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
