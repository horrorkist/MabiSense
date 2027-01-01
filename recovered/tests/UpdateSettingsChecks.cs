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
                Check(!new UpdateService.RestartGate(first,true).Ready(true) && File.ReadAllText(store.FileName)==original,
                    "manual game-on update never discards unsaved changes");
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
                var gate=new UpdateService.RestartGate(second,false);
                Check(!gate.Ready(true) && !gate.Ready(true) && second.CheckUpdates.IsEnabled &&
                    second.RestartUpdate.Visibility==Visibility.Visible,"game stays running without a forced application restart");
                second.RestartUpdate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(gate.Ready(true) && gate.Ready(true) && requests==1 &&
                    second.RestartUpdate.Visibility==Visibility.Collapsed && !second.CheckUpdates.IsEnabled,
                    "footer resumes the existing download through both restart checks");
                gate=new(second,false);
                Check(gate.Ready(false) && !gate.Ready(true),"game opened during verification defers handoff");
                second.CheckUpdates.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(gate.Ready(true) && requests==1,"settings accepts application-only restart without downloading twice");
                Check(new UpdateService.RestartGate(second,true).Ready(true),"explicit manual update accepts an open game");
                gate=new(second,false);
                Check(!gate.Ready(true) && gate.Ready(false),"new update requires fresh consent or game exit");
                second.SetUpdateStatus("취소",false);
                Check(second.RestartUpdate.Visibility==Visibility.Collapsed && (string)second.CheckUpdates.Content=="지금 확인",
                    "cancellation clears ready action");
            }
            finally { second.Close(); }

            var skill=new GameOverlayCapture.Models.Layer {Label="Skill",SourceRect=new(5,7,42,42)};
            var group=new GameOverlayCapture.Models.Layer {IsGroup=true,Members=[skill]};
            store.Save(new() {AutoSave=true,Profiles=[new() {Layers=[group]}]});
            var editor=Open();
            try
            {
                editor.Rows.SelectedIndex=0;
                Check(editor.SkillOptions.Visibility==Visibility.Collapsed,"groups have no shared cooldown");
                editor.Rows.SelectedIndex=1;
                Check(editor.SkillOptions.Visibility==Visibility.Visible && editor.SkillAudio.IsChecked==false &&
                    editor.SkillBorder.IsChecked==false && editor.SkillSound.Items.Count>=3,"skill options are opt-in per tile");
                editor.SkillAudio.IsChecked=true;
                editor.SkillSound.SelectedValue="tone/3";
                editor.SkillBorder.IsChecked=true;
                Check(editor.SkillStyles.Items.Count==4,"four skill effect previews");
                editor.SkillStyles.SelectedIndex=2;
                editor.EditButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(editor.PrepareForUpdate() && store.Load().Current.Layers[0].Members[0] is
                    {ReadySound:"tone/3",ReadyBorder:true,HighlightStyle:GameOverlayCapture.Models.ReadyStyle.Orbit,Highlighted:false},
                    "skill style and sound survive save, transient readiness does not");
            }
            finally { editor.Close(); }
        }
        finally { directory.Delete(recursive:true); }
    }
}
