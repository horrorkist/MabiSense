using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using GameOverlayCapture;
using GameOverlayCapture.Services;

internal static class UpdateSettingsChecks
{
    private static void Check(bool ok,string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    private static void Toggle(CheckBox option,bool value)
    {
        option.IsChecked=value;
        option.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
    }

    internal static void Run()
    {
        var directory=Directory.CreateTempSubdirectory("MabiSense-UpdateSettings-");
        try
        {
            var path=directory.FullName;
            var store=new ProfileService(path,1);
            Check(store.AutoUpdateEnabled && !File.Exists(store.FileName),
                "updates default on before a profile has been saved");
            // Existing v2 library with no overlays, capture or active alerts.
            store.Save(new() {AutoSave=false,Profiles=[new() {Name="A"},new() {Name="B"}]});
            string original=File.ReadAllText(store.FileName);
            MainWindow Open()=>new(path,useTray:false,foregroundProvider:()=>0);
            var first=Open();
            try
            {
                Check(first.AutoUpdateEnabled && first.AutoUpdate.IsChecked==true,
                    "legacy profiles start with updates enabled");
                first.Profiles.SelectedIndex=1;
                Toggle(first.AutoUpdate,false);
                Check(!first.AutoUpdateEnabled && !new ProfileService(path,1).AutoUpdateEnabled &&
                    !first.PrepareForUpdate() && File.ReadAllText(store.FileName)==original,
                    "opt-out persists immediately while unsaved edits defer restart and stay unsaved");
                first.Profiles.SelectedIndex=0;
                Check(first.AutoUpdate.IsChecked==false && !first.AutoUpdateEnabled,
                    "switching profiles keeps the global update preference");
            }
            finally { first.Close(); }

            var second=Open();
            try
            {
                Check(!second.AutoUpdateEnabled && second.AutoUpdate.IsChecked==false,
                    "opt-out survives restart");
                int requests=0;
                second.UpdateCheckRequested+=()=>requests++;
                second.CheckUpdates.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(requests==1 && !second.AutoUpdateEnabled,"manual update check works while opted out");
                second.SetUpdateStatus("확인 중",true);
                Check(!second.CheckUpdates.IsEnabled && second.UpdateStatus.Text=="확인 중",
                    "busy state disables the check button and shows progress");
                second.SetUpdateStatus("최신 버전",false);
                Check(second.CheckUpdates.IsEnabled && second.UpdateStatus.Text=="최신 버전",
                    "completed check restores manual checks");
                Toggle(second.AutoUpdate,true);
                Check(second.AutoUpdateEnabled && new ProfileService(path,1).AutoUpdateEnabled &&
                    File.ReadAllText(store.FileName)==original,"opt-in also persists without changing profiles");
                Toggle(second.Auto,true);
                second.Profiles.SelectedIndex=1;
                Check(second.PrepareForUpdate() && store.Load().Selected==1,
                    "restart preparation flushes pending automatic saves");
            }
            finally { second.Close(); }
        }
        finally { directory.Delete(recursive:true); }
    }
}
