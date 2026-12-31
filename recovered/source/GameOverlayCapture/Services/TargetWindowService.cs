using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Threading;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;

namespace GameOverlayCapture.Services;

public record Target(nint Handle, uint Pid, string Title, string Class, string Path, string ProcessName)
{
    public override string ToString() => $"{Title}   ·   {ProcessName}  #{Pid}";
    public void Assign(Layer layer)
    {
        layer.Handle = Handle;
        layer.Pid = Pid;
        layer.TargetWindowTitle = Title;
        layer.TargetWindowClass = Class;
        layer.GamePath = Path;
        layer.ProcessName = ProcessName;
    }
}

public record struct Connection(nint Handle, string Status, bool Show);

public sealed class TargetWindowService : IDisposable
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly Dictionary<nint,Connection> states = new();
    private List<Target>? candidates;
    private nint foreground;
    private uint foregroundPid;
    private uint previousPid;
    public event Action? Changed;
    public event Action<string>? GameFocused;

    private readonly Func<nint> readForeground;

    public TargetWindowService(Func<nint>? foregroundProvider=null)
    {
        readForeground = foregroundProvider ?? NativeMethods.GetForegroundWindow;
        timer.Tick += (_,_) => Poll(false);
        timer.Start();
    }

    private long nextSearch;
    public void Refresh() => Poll(true);

    private void Poll(bool force)
    {
        states.Clear();
        if (force || Environment.TickCount64 >= nextSearch)
        {
            candidates = null;
            nextSearch = Environment.TickCount64 + 1600;
        }
        foreground = readForeground();
        NativeMethods.GetWindowThreadProcessId(foreground, out foregroundPid);
        if ((foregroundPid != previousPid || force) && foregroundPid != 0 && foregroundPid != Environment.ProcessId)
        {
            var path = Identity(foregroundPid).Path;
            if (path.Length > 0) GameFocused?.Invoke(path);
        }
        previousPid = foregroundPid;
        Changed?.Invoke();
    }

    private static (string Path, string Name) Identity(uint pid)
    {
        string name = "";
        try
        {
            using var process = Process.GetProcessById((int)pid);
            name = process.ProcessName;
            return (process.MainModule?.FileName ?? "", name);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { return ("",name); }
    }

    public static List<Target> ListWindows()
    {
        List<Target> result = [];
        foreach (var w in NativeMethods.GetTopLevelWindows())
        {
            NativeMethods.GetWindowThreadProcessId(w.Handle, out uint pid);
            if (pid == Environment.ProcessId || pid == 0) continue;
            var identity = Identity(pid);
            result.Add(new(w.Handle, pid, w.Title, w.ClassName, identity.Path, identity.Name));
        }
        return result.OrderBy(x => x.Title).ToList();
    }

    public static Target? Match(Layer l, IEnumerable<Target> windows)
    {
        var possible = windows.Where(t =>
            (l.GamePath != "" ? string.Equals(l.GamePath,t.Path,StringComparison.OrdinalIgnoreCase) :
             l.ProcessName != "" ? l.ProcessName == t.ProcessName : l.TargetWindowTitle == t.Title)).ToList();
        // WPF appends a process-specific GUID to the class name.
        var sameClass = possible.Where(t => t.Class == l.TargetWindowClass || l.TargetWindowClass == "" ||
            (t.Class.StartsWith("HwndWrapper[") && l.TargetWindowClass.StartsWith("HwndWrapper[") &&
             t.Class.Split(';')[0] == l.TargetWindowClass.Split(';')[0])).ToList();
        if (sameClass.Count == 0)
            return l.GamePath != "" && possible.Count == 1 && possible[0].Title == l.TargetWindowTitle ? possible[0] : null;
        possible = sameClass;
        var exact = possible.Where(t => t.Title == l.TargetWindowTitle).ToList();
        return exact.Count == 1 ? exact[0] : possible.Count == 1 ? possible[0] : null;
    }

    // Reuse the overlay selection and resolved sources. Never guess between game clients.
    internal Target? GameTarget(GameProfile profile, Target? selection)
    {
        static bool Alive(nint handle, uint pid) => handle != 0 &&
            NativeMethods.GetWindowThreadProcessId(handle,out var actual) != 0 && actual == pid;
        if (selection != null && Alive(selection.Handle,selection.Pid)) return selection;
        var sources = profile.Layers.Select(l => l.Source).OfType<Layer>()
            .Where(l => Alive(l.Handle,l.Pid))
            .Select(l => new Target(l.Handle,l.Pid,l.TargetWindowTitle,l.TargetWindowClass,l.GamePath,l.ProcessName));
        IEnumerable<Target> Candidates()
        {
            foreach (var window in candidates ??= ListWindows()) yield return window;
        }
        var target = SelectGame(profile.GamePath,sources,Candidates());
        return target != null && Alive(target.Handle,target.Pid) ? target : null;
    }

    internal static Target? SelectGame(string path, IEnumerable<Target> sources, IEnumerable<Target>? windows)
    {
        bool Linked(Target t) => string.Equals(t.Path,path,StringComparison.OrdinalIgnoreCase);
        var connected = sources.Where(t => path.Length == 0 || Linked(t)).DistinctBy(t => t.Handle).Take(2).ToArray();
        if (connected.Length != 0) return connected.Length == 1 ? connected[0] : null;
        if (path.Length == 0 || windows == null) return null;
        var linked = windows.Where(Linked).Take(2).ToArray();
        return linked.Length == 1 ? linked[0] : null;
    }

    public Connection Resolve(Layer layer, bool hideInactive)
    {
        if (layer.Source is not Layer source) return new(0, "빈 그룹", !layer.Locked);
        if (!states.TryGetValue(source.Handle, out var connection))
        {
            NativeMethods.GetWindowThreadProcessId(source.Handle, out uint pid);
            if (source.Handle == 0 || pid == 0 || pid != source.Pid)
            {
                var found = Match(source, candidates ??= ListWindows());
                if (found == null || NativeMethods.GetWindowThreadProcessId(found.Handle,out var foundPid) == 0 || foundPid != found.Pid) return new(0, "연결 대기", false);
                foreach (var item in layer.Tiles) found.Assign(item);
            }
            bool minimized = NativeMethods.IsIconic(source.Handle) || !NativeMethods.IsWindowVisible(source.Handle);
            bool inactive = hideInactive && foreground != source.Handle && foregroundPid != Environment.ProcessId;
            connection = new(source.Handle, minimized ? "최소화" : inactive ? "대기 중" : "연결됨", !minimized && !inactive);
            states[source.Handle] = connection;
        }
        return connection;
    }

    public void Dispose() => timer.Stop();
}
