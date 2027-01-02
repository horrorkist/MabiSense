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
    private readonly Dictionary<Layer,(RectData Client,double Scale)> lastClient = new();
    public event Action? Changed;
    public event Action<Layer,string>? StatusChanged;
    public event Action<Layer>? Removal;
    public int WindowCount => windows.Count;
    internal IEnumerable<RectData> VisibleBounds => windows.Values.Where(w=>w.IsVisible).Select(w=>w.DisplayBounds);

    public OverlayManager(Library library, Func<nint>? foregroundProvider=null)
    {
        Targets = new(foregroundProvider);
        Library = library;
        Targets.Changed += Present;
        Targets.Refresh();
        Sync(false);
    }

    public Layer Root(Layer item) => Profile.Layers.FirstOrDefault(g => g.Members.Contains(item)) ?? item;
    internal void ShowSkills(SkillState[] states)
    {
        foreach(var (root,window) in windows)
        {
            bool changed=false;
            foreach(var tile in root.Tiles)
            {
                bool highlight=tile.ReadyBorder && !root.Hidden && !tile.Hidden &&
                    Array.Exists(states,s=>s.Tile==tile && s.Ready);
                if(tile.Highlighted==highlight) continue;
                tile.Highlighted=highlight;
                changed=true;
            }
            if(changed) window.RefreshSkills();
        }
    }
    public string Status(Layer item) => item.Hidden ? "숨김" : statuses.GetValueOrDefault(Root(item),"대기");

    public void Sync(bool dirty = true)
    {
        foreach (var old in windows.Keys.Except(Profile.Layers).ToArray())
        {
            windows[old].Destroy();
            windows.Remove(old);
            statuses.Remove(old);
            lastClient.Remove(old);
        }
        foreach (var layer in Profile.Layers)
        {
            // Establish the pivot before the first edit, including for an empty group.
            if (layer.IsGroup || layer.Layout!=null) layer.Layout = DisplaySettings.Capture(layer);
            if (layer.IsGroup && layer.Layout?.Place.Target=="absolute")
                layer.WindowRect=CaptureLayout.Bounds(layer);
            if (!windows.TryGetValue(layer,out var window))
            {
                window = new(layer);
                windows.Add(layer,window);
                window.Moved += (x,y) =>
                {
                    if (layer.Layout is {} item)
                        layer.Layout = MoveTo(layer,item,window.DisplayBounds,x,y);
                };
                window.Changed += () => Sync();
                window.RemoveRequested += item => Removal?.Invoke(item);
            }
        }
        Present(refresh:true);
        if (dirty) Changed?.Invoke();
    }

    private bool picking, pendingRefresh;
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

    private void Present() => Present(refresh:false);

    private void Present(bool refresh)
    {
        // The editor applies its draft while capture windows are still hidden.
        // Reproject absolute positions as well on the first poll after it closes.
        if (picking) { pendingRefresh |= refresh; return; }
        refresh |= pendingRefresh;
        pendingRefresh = false;
        var projections = new Dictionary<nint,(RectData Client,double Scale,IReadOnlyDictionary<string,RectData> Bounds)>();
        IReadOnlyDictionary<string,RectData>? disconnected = null;
        bool linked = Profile.Layers.Any(l=>l.Layout!=null) || Profile.Display!=null;
        foreach (var (layer,window) in windows.ToArray())
        {
            window.ReduceMotion=Profile.Display?.ReduceMotion==true;
            var state = Targets.Resolve(layer,Library.HideInactive);
            nint handle = state.Handle;
            // An unlocked empty group has no thumbnail source yet. Drag it relative
            // to the same client it will follow once the first tile is added.
            if (layer.Source==null && state.Show && layer.Layout is { Place.Target: not "absolute" })
            {
                handle=Targets.GameTarget(Profile,null)?.Handle??0;
                state.Show=handle!=0 && !Native.NativeMethods.IsIconic(handle) &&
                    (!Library.HideInactive || Targets.IsActive(handle));
            }
            if (linked && handle!=0 && !projections.ContainsKey(handle) &&
                DisplayGeometry.TryClient(handle,out var client))
            {
                double scale = CoordinateService.Scale(handle);
                projections.Add(handle,(client,scale,CaptureLayout.Project(Profile,client,scale,DisplayGeometry.Boss(Profile,client))));
            }
            if (projections.TryGetValue(handle,out var projection))
            {
                lastClient[layer] = (projection.Client,projection.Scale);
                if (refresh || layer.Layout is { Place.Target: not "absolute" })
                    window.Position(projection.Bounds[layer.Id],refresh);
            }
            else if (refresh)
            {
                var bounds = CaptureLayout.Bounds(layer);
                if (layer.Layout is { Place.Target: "absolute" })
                    bounds = (disconnected ??= CaptureLayout.Project(Profile,new(),1,null))[layer.Id];
                else if (lastClient.ContainsKey(layer))
                    bounds = bounds with { X=window.DisplayBounds.X, Y=window.DisplayBounds.Y };
                window.Position(bounds,true);
            }
            var status = window.Present(state);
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
        if (group != null)
        {
            ValidateGroupMove(items,group);
            foreach (var item in items.Where(Profile.Layers.Contains))
            {
                UnlinkFollowers(item);
                item.Layout = null; // A tile's position is owned by its new parent.
            }
        }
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

    private RectData Current(Layer root) => windows.TryGetValue(root,out var window)
        ? window.DisplayBounds : CaptureLayout.Bounds(root);

    private LayoutItem MoveTo(Layer layer,LayoutItem item,RectData current,int x,int y)
    {
        if (item.Place.Target=="absolute" || !lastClient.TryGetValue(layer,out var frame))
            return CaptureLayout.Move(layer,item,current,x,y,1);
        if (item.Place.Target=="boss" && DisplayGeometry.Boss(Profile,frame.Client)==null)
            item = item with { Place=NoticeLayout.Fallback };
        var target = DisplayGeometry.Target(item.Place.Target,Profile,frame.Client,frame.Scale);
        return CaptureLayout.Move(layer,item,current,x,y,frame.Scale,target);
    }

    private RectData Cell(Layer parent,Layer child)
    {
        var tile = CoordinateService.Tile(parent,parent.Members.IndexOf(child));
        var bounds = Current(parent);
        return tile with { X=bounds.X + tile.X, Y=bounds.Y + tile.Y };
    }

    private void Detach(Layer parent,Layer child)
    {
        child.WindowRect = Cell(parent,child);
        child.Layout = null;
        child.Locked = parent.Locked;
    }

    // Remove references before deleting a root or making it a member. Preserve the
    // follower's screen position even when its parent was following the boss bar.
    private void UnlinkFollowers(Layer removed)
    {
        foreach (var layer in Profile.Layers)
        {
            if (layer.Layout?.Place.Target != removed.Id) continue;
            var current = Current(layer);
            var item = DisplaySettings.Capture(layer);
            layer.Layout = CaptureLayout.Move(layer,item with { Place=item.Place with {Target="absolute"} },
                current,current.X,current.Y,1);
            layer.WindowRect = current;
        }
        if (Profile.Display is not {} display) return;
        LayoutItem Rebase(LayoutItem item)
        {
            var place = item.Place;
            if (place.Target != removed.Id) return item;
            var next = new Placement("client",Pin.Center,place.Self,0,0);
            if (lastClient.TryGetValue(removed,out var frame))
            {
                var pivot = DisplayGeometry.Place(place,Current(removed),0,0,frame.Scale);
                next = new Placement("client",Pin.TopLeft,place.Self,
                    (pivot.X-frame.Client.X)/frame.Scale,(pivot.Y-frame.Client.Y)/frame.Scale);
            }
            return item with { Place=next };
        }
        foreach (var (key,item) in display.Items.ToArray()) display.Items[key]=Rebase(item);
        if(display.Missing!=null) display.Missing=Rebase(display.Missing);
        if(display.Boost!=null) display.Boost=Rebase(display.Boost);
        if(display.Party!=null) display.Party=Rebase(display.Party);
        if(display.Halo!=null) display.Halo=Rebase(display.Halo);
    }

    public void Remove(Layer[] items)
    {
        foreach (var item in items)
        {
            if (Profile.Layers.Contains(item)) UnlinkFollowers(item);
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
        var root = Root(item);
        var r = root == item ? Current(root) : Cell(root,item);
        copy.WindowRect = r with { X=r.X+24, Y=r.Y+24 };
        if (copy.Layout is {} layout)
            copy.Layout = MoveTo(root,layout,r,r.X+24,r.Y+24);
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
