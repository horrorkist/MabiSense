using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;

namespace GameOverlayCapture.Services;

// A copy of the current single-file program waits outside the installation.
// No scripts, shell commands, elevated privileges or target paths from the network.
internal static class UpdateInstaller
{
    internal const string Prefix=".mabisense-update-";
    internal const string Exe="MabiSense.exe";
    private static readonly string[] Files=[
        "README.txt","Notices/THIRD-PARTY-NOTICES.txt","Notices/AUDIO-SOURCES.txt",
        "Notices/DOTNET-LICENSE.txt","Notices/DOTNET-THIRD-PARTY-NOTICES.txt","Notices/WINDOWSDESKTOP-LICENSE.txt",
        "DBM_Alerts/AddOns/BigWigs/Alarm.ogg","DBM_Alerts/AddOns/BigWigs/Info.ogg",
        "DBM_Alerts/AddOns/BigWigs/Long.ogg","DBM_Alerts/AddOns/BigWigs/Alert.ogg",
        "DBM_Alerts/AddOns/NSRT/Debuff.ogg","DBM_Alerts/AddOns/NSRT/Charge.ogg",Exe
    ];

    internal static void Extract(UpdateRelease release,string stage)
    {
        using var stream=File.OpenRead(Path.Combine(stage,"update.zip"));
        release.CheckArchive(stream);
        using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
        var expected=Files.ToDictionary(f=>release.Folder+"/"+f,StringComparer.Ordinal);
        long remaining=512L*1024*1024;
        foreach(var entry in zip.Entries)
        {
            if(!expected.Remove(entry.FullName.Replace('\\','/'),out var name) ||
               entry.Length<=0 || (remaining-=entry.Length)<0) throw new InvalidDataException();
            string dest=Path.Combine(stage,"new",name);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest);
        }
        if(expected.Count!=0 || FileVersionInfo.GetVersionInfo(Path.Combine(stage,"new",Exe)).ProductVersion!=release.Version)
            throw new InvalidDataException();
    }

    private static void RejectLinks(string root,string relative)
    {
        string path=root;
        foreach(string part in relative.Split('/'))
        {
            path=Path.Combine(path,part);
            if((Directory.Exists(path) || File.Exists(path)) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Linked update destination");
        }
    }

    // Record only successful replacements and reverse them if any file is locked
    // or the new process exits before its main window is initialized.
    internal static void Replace(string root,string stage,Func<bool> launch)
    {
        var done=new Stack<(string Destination,string? Backup)>();
        try
        {
            foreach(string name in Files)
            {
                RejectLinks(root,name);
                string file=Path.Combine(root,name),source=Path.Combine(stage,"new",name);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                if(File.Exists(file))
                {
                    string backup=Path.Combine(stage,"backup",name);
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    File.Replace(source,file,backup);
                    done.Push((file,backup));
                }
                else
                {
                    File.Move(source,file);
                    done.Push((file,null));
                }
            }
            if(!launch()) throw new IOException("New version failed to start");
        }
        catch
        {
            bool recovered=true;
            foreach(var (file,backup) in done)
            {
                try
                {
                    if(backup==null) File.Delete(file);
                    else File.Move(backup,file,true);
                }
                catch { recovered=false; }
            }
            if(!recovered) File.WriteAllText(Path.Combine(stage,"keep-backup"),"");
            throw;
        }
    }

    internal static Process Start(string exe,params string[] args)
    {
        var start=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)!};
        foreach(string arg in args) start.ArgumentList.Add(arg);
        return Process.Start(start) ?? throw new IOException("Cannot launch MabiSense");
    }

    internal static string Signal(string id,string state)=>@"Local\MabiSense.Update."+id+"."+state;
    internal static int Run(string[] args)
    {
        var stage=new DirectoryInfo(AppContext.BaseDirectory);
        if(args.Length!=3 || !int.TryParse(args[1],out int pid) ||
           !stage.Name.StartsWith(Prefix,StringComparison.Ordinal) ||
           !Guid.TryParseExact(stage.Name[Prefix.Length..],"N",out var guid) || stage.Parent==null ||
           (stage.Attributes&FileAttributes.ReparsePoint)!=0) return 1;
        string id=guid.ToString("N"),root=stage.Parent.FullName;
        string exe=Path.Combine(root,Exe);
        try
        {
            using var parent=Process.GetProcessById(pid);
            if(!string.Equals(parent.MainModule?.FileName,exe,StringComparison.OrdinalIgnoreCase)) return 1;
            using var ready=EventWaitHandle.OpenExisting(Signal(id,"ready"));
            using var commit=EventWaitHandle.OpenExisting(Signal(id,"commit"));
            using var abort=EventWaitHandle.OpenExisting(Signal(id,"abort"));
            var release=UpdateRelease.Parse(File.ReadAllBytes(Path.Combine(stage.FullName,"update.json")));
            if(UpdateRelease.CurrentBuild is not {} build || !release.NewerThan(UpdateRelease.CurrentVersion,build)) return 1;
            Extract(release,stage.FullName);
            ready.Set();
            // A late game launch or unsaved edit can defer consent indefinitely.
            // An explicit cancellation or a crashed parent must never install.
            WaitHandle[] signals=[commit,abort];
            int decision;
            while((decision=WaitHandle.WaitAny(signals,1000))==WaitHandle.WaitTimeout)
                if(parent.HasExited) return 1;
            if(decision!=0 || !parent.WaitForExit(30000)) return 1;
            using var started=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(id,"started"));
            bool Launch(string state)
            {
                using var child=Start(exe,state,id,Environment.ProcessId.ToString(),args[2]);
                // Never replace a live process just because startup is slow.
                for(int i=0;i<300;i++)
                {
                    if(started.WaitOne(100)) return true;
                    if(child.HasExited) return false;
                }
                return !child.HasExited;
            }
            try { Replace(root,stage.FullName,()=>Launch("--updated")); }
            catch { Launch("--update-failed"); return 1; }
            return 0;
        }
        catch { return 1; }
    }

    internal static void Cleanup(string stage)
    {
        try
        {
            var dir=new DirectoryInfo(stage);
            if(!dir.Exists || !dir.Name.StartsWith(Prefix,StringComparison.Ordinal) ||
               !Guid.TryParseExact(dir.Name[Prefix.Length..],"N",out _) ||
               (dir.Attributes&FileAttributes.ReparsePoint)!=0 || File.Exists(Path.Combine(stage,"keep-backup"))) return;
            dir.Delete(true);
        }
        catch(IOException) {}
        catch(UnauthorizedAccessException) {}
    }
}
