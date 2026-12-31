using System;
using System.Collections.Generic;
using System.Linq;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

public sealed class OverlayManager : IDisposable
{
    public Library Library { get; }
    public GameProfile Profile => Library.Current;
    public TargetWindowService Targets { get; }
    private readonly Dictionary<Layer,OverlayWindow> windows = new();
    private readonly Dictionary<Layer,string> statuses = new();
    public event Action? Changed;
    public event Action<Layer,string>? StatusChanged;
    public event Action<Layer>? Removal;
    public int WindowCount => windows.Count;

    public OverlayManager(Library library, Func<nint>? foregroundProvider=null)
    {
        Targets = new(foregroundProvider);
        Library = library;
        Targets.Changed += Present;
        Targets.Refresh();
        Sync(false);
    }

    public Layer Root(Layer item) => Profile.Layers.FirstOrDefault(g => g.Members.Contains(item)) ?? item;
    public string Status(Layer item) => item.Hidden ? "숨김" : statuses.GetValueOrDefault(Root(item),"대기");

    public void Sync(bool dirty = true)
    {
        foreach (var old in windows.Keys.Except(Profile.Layers).ToArray())
        {
            windows[old].Destroy();
            windows.Remove(old);
            statuses.Remove(old);
        }
        foreach (var layer in Profile.Layers)
        {
            if (!windows.TryGetValue(layer,out var window))
            {
                window = new(layer);
                windows.Add(layer,window);
                window.Changed += () => { window.Apply(); Present(); Changed?.Invoke(); };
                window.RemoveRequested += item => Removal?.Invoke(item);
            }
            window.Apply();
        }
        Present();
        if (dirty) Changed?.Invoke();
    }

    private bool picking;
    public void SetPicking(bool value)
    {
        picking=value;
        if(value)
        {
            foreach(var window in windows.Values)
                if(window.IsVisible) window.Hide();
        }
        else Targets.Refresh();
    }

    private void Present()
    {
        if(picking) return;
        foreach (var (layer,window) in windows.ToArray())
        {
            var status = window.Present(Targets.Resolve(layer,Library.HideInactive));
            if (statuses.GetValueOrDefault(layer) == status) continue;
            statuses[layer] = status;
            StatusChanged?.Invoke(layer,status);
        }
    }

    private static bool SameTarget(Layer a, Layer b) =>
        a.Handle != 0 && b.Handle != 0 ? a.Handle == b.Handle && a.Pid == b.Pid :
        a.TargetWindowTitle == b.TargetWindowTitle && a.TargetWindowClass == b.TargetWindowClass &&
        (a.GamePath == "" || b.GamePath == "" || string.Equals(a.GamePath,b.GamePath,StringComparison.OrdinalIgnoreCase));

    internal void ValidateGroupMove(Layer[] items, Layer group)
    {
        var source = group.Source ?? items[0];
        if (!group.IsGroup || items.Any(x => x.IsGroup || x.SourceRect.Width != x.SourceRect.Height || !SameTarget(source,x)))
            throw new InvalidOperationException("같은 창에서 캡처한 정방형 오버레이만 그룹에 넣을 수 있습니다.");
        var trial = ProfileService.Copy(group);
        trial.Members.AddRange(items.Where(x => Root(x) != group));
        ProfileService.Validate(new() { Layers = [trial] });
    }

    public void Move(Layer[] items, Layer? group, Layer? before = null)
    {
        if (items.Length == 0 || (before != null && items.Contains(before))) return;
        if (group != null) ValidateGroupMove(items,group);
        if (group == null)
            foreach (var item in items)
                if (Root(item) != item) Detach(Root(item),item);
        foreach (var item in items)
        {
            var parent = Root(item);
            if (parent == item) Profile.Layers.Remove(item);
            else parent.Members.Remove(item);
        }
        var list = group?.Members ?? Profile.Layers;
        int index = before == null ? -1 : list.IndexOf(before);
        list.InsertRange(index < 0 ? list.Count : index,items);
        Sync();
    }

    private static void Detach(Layer parent,Layer child)
    {
        var tile = CoordinateService.Tile(parent,parent.Members.IndexOf(child));
        child.WindowRect = tile with { X=parent.WindowRect.X + tile.X, Y=parent.WindowRect.Y + tile.Y };
        child.Locked = parent.Locked;
    }

    public void Remove(Layer[] items)
    {
        foreach (var item in items)
        {
            if (item.IsGroup)
            {
                foreach (var child in item.Members) Detach(item,child);
                Profile.Layers.InsertRange(Profile.Layers.IndexOf(item),item.Members);
                item.Members.Clear();
            }
            if (!Profile.Layers.Remove(item)) Root(item).Members.Remove(item);
        }
        Sync();
    }

    public void Duplicate(Layer item)
    {
        var copy = ProfileService.Copy(item);
        foreach (var (from,to) in item.Tiles.Zip(copy.Tiles))
        {
            to.Handle = from.Handle;
            to.Pid = from.Pid;
        }
        foreach (var layer in copy.Members.Prepend(copy)) layer.Id = Guid.NewGuid().ToString("N");
        var r = item.WindowRect;
        if (Root(item) != item) r = Root(item).WindowRect with { Width=Root(item).CellSize, Height=Root(item).CellSize };
        copy.WindowRect = r with { X=r.X+24, Y=r.Y+24 };
        Profile.AddLayer(copy,isCopy:true);
        Sync();
    }

    public void Dispose()
    {
        Targets.Dispose();
        foreach (var window in windows.Values) window.Destroy();
        windows.Clear();
    }
}
