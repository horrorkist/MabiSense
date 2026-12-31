using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameOverlayCapture;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;
using NAudio.Wave;

static class AlertChecks
{
    [System.Runtime.InteropServices.DllImport("winmm.dll")]
    private static extern uint waveOutGetNumDevs();
    private static T Child<T>(DependencyObject parent) where T:DependencyObject
    {
        for (int i=0; i<VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent,i);
            if (child is T match) return match;
            if (Child<T>(child) is T nested) return nested;
        }
        return null!;
    }

    public static void Run(string work, Action<Window,string> snapshot, Action pump)
    {
        void Require(bool ok, string label) { if (!ok) throw new Exception(label); }
        void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); pump(); }
        string dir = Path.Combine(work,"alerts");
        string extra = Path.GetFullPath("../../DBM_Alerts");
        var store = new ProfileService(dir,1);
        var catalog = new SoundCatalog(Path.Combine(dir,"Sounds"), extra);
        var library = new Library {Profiles=[new(),new() { Name="두 번째" }]};
        store.Save(library);
        string wav = Path.Combine(work,"사용자.wav");
        using (var writer = new WaveFileWriter(wav,new WaveFormat(44100,16,1))) writer.Write(new byte[22050],0,22050);
        Require(catalog.Import(wav) == "local/사용자.wav" && catalog.Import(wav) == "local/사용자 2.wav","non-destructive sound import");
        var entries = catalog.Scan();
        // MPEG-1 Layer III silence, 128 kbps at 44.1 kHz, no padding.
        string mp3 = Path.Combine(work,"silence.mp3");
        byte[] frame = new byte[417];
        frame[0]=0xff; frame[1]=0xfb; frame[2]=0x90;
        File.WriteAllBytes(mp3, Enumerable.Repeat(frame,20).SelectMany(f=>f).ToArray());
        entries.Add(new AlertSound("test/mp3","Silence","Test",mp3));
        int decoded=0;
        foreach (var sound in entries)
        {
            var samples = AlertPreview.Open(sound,out var stream);
            using (stream)
            {
                float[] data = new float[4096];
                Require(samples.Read(data,0,data.Length)>0, "decode "+sound.Id);
                if (sound.FilePath == null) Require(data.Any(x=>Math.Abs(x)>.02), "audible built-in tone");
                decoded++;
            }
        }
        Console.WriteLine($"PASS decoded {decoded} catalog sounds and preserved existing files");
        var main = new MainWindow(dir,false) { ShowActivated=false,ShowInTaskbar=false,Left=-3000,Top=0,WindowStartupLocation=WindowStartupLocation.Manual };
        main.Show();
        pump();
        try
        {
            Click(main.AlertTab);
            var panel = main.Alerts;
            var rules = ((GameProfile)main.Profiles.SelectedItem).Alerts;
            Require(panel.IsVisible && panel.Dungeons.Items.Count==3 && panel.Sounds.Items.Count>=5,"alert tab");
            var container = panel.Dungeons.ItemContainerGenerator.ContainerFromIndex(0);
            var toggle = Child<CheckBox>(container);
            toggle.IsChecked = true;
            toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Require(rules.Glenn.Enabled && !rules.Bri.Enabled && !rules.Tala.Enabled,"independent switches");
            snapshot(main,"alarms");
            panel.Sounds.SelectedIndex=1;
            Require(rules.Glenn.Sound=="tone/2","apply to dungeon");
            panel.Filter.Text="사용자";
            Require(panel.Sounds.Items.Count==2 && rules.Glenn.Sound=="tone/2","filter never reassigns selection");
            panel.Sounds.SelectedIndex=0;
            string id=rules.Glenn.Sound;
            panel.Volume.Value=37;
            panel.Filter.Clear();
            main.Width=940; main.Height=610;
            snapshot(main,"alarms-small");
            main.Profiles.SelectedIndex=1;
            Require(panel.Volume.Value==25 && !((GameProfile)main.Profiles.SelectedItem).Alerts.Glenn.Enabled,"isolated game profiles");
            main.Profiles.SelectedIndex=0;
            Require(panel.Volume.Value==37 && panel.SelectedSound.Text.StartsWith("사용자"),"profile restores alert choice");
            var export=Path.Combine(dir,"saved.json");
            ProfileService.Export((GameProfile)main.Profiles.SelectedItem,export);
            var saved=store.ReadProfile(export);
            Require(saved.Alerts.Volume==37 && saved.Alerts.Glenn.Enabled && saved.Alerts.Glenn.Sound==id &&
                !File.ReadAllText(export).Contains(dir.Replace("\\","\\\\")),"relative file reference and export");
            File.Delete(entries.Single(s=>s.Id==id).FilePath!);
            Click(panel.Refresh);
            Require(!panel.PreviewCurrent.IsEnabled && rules.Glenn.Sound==id,"missing sound retained");
            panel.Import([wav]);
            Require(panel.PreviewCurrent.IsEnabled && panel.Sounds.Items.Count==2,"restored sound");
            panel.Volume.Value=0;
            panel.Category.SelectedIndex=0;
            pump();
            panel.Sounds.ScrollIntoView(panel.Sounds.Items[0]);
            main.UpdateLayout();
            var sample=Child<Button>(panel.Sounds.ItemContainerGenerator.ContainerFromIndex(0));
            sample.Focus();
            Click(sample);
            Require(rules.Glenn.Sound==id && panel.SelectedSound.Text.StartsWith("사용자"), "row preview preserves assigned alarm");
            Click(panel.PreviewCurrent);
            if (waveOutGetNumDevs()>0) Require(panel.StopButton.IsEnabled,"start playback: "+panel.Status.Text);
            else Require(panel.Status.Text.Contains("실패"),"no audio device handling");
            Click(panel.StopButton);
            Require(!panel.StopButton.IsEnabled,"stop playback");
            Click(main.OverlayTab);
            Require(main.Workspace.IsVisible && !panel.IsVisible,"return to workspace");
            Console.WriteLine("PASS dungeon toggles, volume, search, switching, persistence, missing files and preview controls");
        }
        finally { main.Close(); }
    }
}
