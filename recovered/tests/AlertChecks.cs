using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using GameOverlayCapture;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;
using NAudio.Wave;

static class AlertChecks
{
    [System.Runtime.InteropServices.DllImport("winmm.dll")]
    private static extern uint waveOutGetNumDevs();
    private static void Require(bool ok, string label) { if (!ok) throw new Exception(label); }

    private static void ConcurrentAudio(string work,Action pump)
    {
        if(waveOutGetNumDevs()==0) {Console.WriteLine("SKIP no wave output device");return;}
        var path=Path.Combine(work,"channels.wav");
        using(var writer=new WaveFileWriter(path,new WaveFormat(44100,16,1)))
            writer.Write(new byte[176400],0,176400);
        var sound=new AlertSound("test/channels","Silent","Test",path);
        Exception? failure=null;
        bool inGame=true;
        var channels=new AlertChannels(error=>failure??=error,()=>inGame);
        try
        {
            channels.Play(channels.Combat,sound,50,false);
            Require(channels.PlayEffect(sound,50,false,false) && channels.PlayEffect(sound,50,true,false),
                "combat does not suppress immediate buff and debuff audio");
            Require(!channels.PlayEffect(sound,50,true,false) && !channels.PlayEffect(sound,50,false,false),
                "throttle repeat audio within each effect category");
            channels.SetVolume(30);
            pump();
            Require(failure==null && channels.Combat.Playing==sound.Id && channels.Buff.Playing==sound.Id &&
                channels.Debuff.Playing==sound.Id,"three concurrent wave outputs");
            channels.Combat.Stop();
            Require(channels.Buff.Playing!=null && channels.Debuff.Playing!=null,"combat dismissal preserves effect audio");
            channels.Play(channels.Combat,sound,30,false);
            channels.StopEffects();
            Require(channels.Combat.Playing!=null && channels.Buff.Playing==null && channels.Debuff.Playing==null &&
                channels.PlayEffect(sound,30,false,false),"reset only effect audio and cooldowns");
            channels.Play(channels.Party,sound,30,false);
            channels.Play(channels.Boost,sound,30,false);
            channels.Play(channels.Debuff,sound,30,true);
            inGame=false;
            long deadline=Environment.TickCount64+800;
            while(channels.Combat.Playing!=null && Environment.TickCount64<deadline)
            {System.Threading.Thread.Sleep(15);pump();}
            Require(channels.Combat.Playing==null && channels.Buff.Playing==null &&
                channels.Boost.Playing==null && channels.Party.Playing==null && channels.Debuff.Playing!=null,
                "loss of game focus stops live audio while leaving a manual preview alone");
            Require(!channels.Play(channels.Combat,sound,50,false) && !channels.PlayEffect(sound,30,false,false),
                "background cannot start new live audio");
            Console.WriteLine("PASS foreground-only live sound with manual preview");
            Console.WriteLine("PASS independent combat, buff and debuff playback using three silent WAV outputs");
        }
        finally {channels.Combat.Stop();channels.StopEffects();}
    }

    private static void EffectRowAudio(MainWindow main,string work,Action pump)
    {
        var path=Path.Combine(work,"row-preview.wav");
        using(var writer=new WaveFileWriter(path,new WaveFormat(44100,16,1)))
            writer.Write(new byte[176400],0,176400);
        foreach(bool boss in new[]{false,true})
        {
            var rule=EffectCatalog.All.First(r=>r.Boss==boss).Rule with {Alert=new()};
            string defaultId=boss?"tone/3":"tone/2";
            var editor=new PatternAlertWindow(rule,boss,boss?0:20,
                [new(defaultId,"첫 음원","테스트",path),new("test/2","둘째 음원","테스트",path)])
            {
                Owner=main,ShowActivated=false,ShowInTaskbar=false,Left=-4000,Top=0,
                WindowStartupLocation=WindowStartupLocation.Manual
            };
            try
            {
                editor.Show();
                pump();
                Button Row(int i)=>Child<Button>(editor.Choices.ItemContainerGenerator.ContainerFromIndex(i));
                Require(!editor.Play.IsVisible && Row(0).IsVisible && !Row(1).IsVisible &&
                    Row(0).IsEnabled==!boss,"effect row preview honors silent choices and zero volume");
                editor.Search.Text="테스트";
                pump();
                var first=Row(0);
                var second=Row(1);
                Require(Equals(first.Content,"▶") && Equals(second.Content,"▶"),"filtered effect sound rows have play controls");
                if(!boss && waveOutGetNumDevs()>0)
                {
                    void Play(Button b){ b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));pump(); }
                    Play(first);
                    Require(Equals(first.Content,"■"),"inline effect preview starts");
                    Play(second);
                    Require(Equals(first.Content,"▶") && Equals(second.Content,"■"),"inline effect preview switches rows");
                    Play(second);
                    Require(Equals(second.Content,"▶"),"inline effect preview stops on second click");
                }
                editor.Search.Clear();
                pump();
                Require(editor.Choices.SelectedIndex==0,"preview preserves the assigned effect sound through filtering");
            }
            finally { editor.Close(); }
        }
        Console.WriteLine("PASS buff and debuff row previews, mute, filtering and selection");
    }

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

    private static void Wheel(UIElement target,int delta,Action pump)
    {
        var e=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta) { RoutedEvent=Mouse.PreviewMouseWheelEvent };
        target.RaiseEvent(e);
        pump();
        if(!e.Handled) throw new Exception("Wheel gesture was not handled");
    }

    // Route a single press through the real WPF row without moving the system pointer.
    private static void ClickPartialSound(ListBox list,Action pump)
    {
        list.UpdateLayout();
        pump();
        var viewer=Child<ScrollViewer>(list);
        viewer.ScrollToTop();
        pump();
        var first=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
        list.Height=Math.Round(first.ActualHeight*1.7);
        list.UpdateLayout();
        pump();
        try
        {
            var second=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);
            var viewport=Child<ScrollContentPresenter>(viewer);
            double top=second.TranslatePoint(new Point(),viewport).Y;
            if(top>=viewport.ActualHeight || top+second.ActualHeight<=viewport.ActualHeight || list.SelectedIndex==1)
                throw new Exception("Expected an unselected, partially visible row in "+list.Name);
            double offset=viewer.VerticalOffset;
            // The first text in a library row belongs to its separate play button.
            var text=Child<DockPanel>(second).Children.OfType<TextBlock>().Last();
            foreach(var routed in new[]{Mouse.PreviewMouseDownEvent,Mouse.MouseDownEvent,Mouse.PreviewMouseUpEvent,Mouse.MouseUpEvent})
                text.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=routed});
            pump();
            if(list.SelectedIndex!=1 || viewer.VerticalOffset!=offset)
                throw new Exception($"{list.Name} first click selected {list.SelectedIndex}, offset {offset} -> {viewer.VerticalOffset}");
            second.BringIntoView();
            pump();
            if(viewer.VerticalOffset==offset) throw new Exception("Explicit navigation must still scroll in "+list.Name);
            viewer.ScrollToTop();
            pump();
            Wheel(viewer,-60,pump);
            if(viewer.VerticalOffset!=0) throw new Exception("Premature partial wheel step");
            Wheel(viewer,-60,pump);
            if(viewer.VerticalOffset!=1) throw new Exception("Expected one row in "+list.Name+", got "+viewer.VerticalOffset);
            var main=Window.GetWindow(list) as MainWindow ?? (MainWindow)Window.GetWindow(list).Owner;
            main.WheelLines.Value=3;
            Wheel(viewer,120,pump);
            Wheel(viewer,-120,pump);
            if(viewer.VerticalOffset!=3) throw new Exception("Expected three rows in "+list.Name+", got "+viewer.VerticalOffset);
            main.WheelLines.Value=1;
            viewer.ScrollToTop();
            pump();
            Console.WriteLine("PASS partial row click and adjustable wheel in "+list.Name);
        }
        finally { list.ClearValue(FrameworkElement.HeightProperty); pump(); }
    }

    public static void Run(string work, Action<Window,string> snapshot, Action pump)
    {
        void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); pump(); }
        string dir = Path.Combine(work,"alerts");
        string extra = Path.GetFullPath("../../DBM_Alerts");
        var store = new ProfileService(dir,1);
        string old = Path.Combine(dir,"old.json");
        Directory.CreateDirectory(dir);
        File.WriteAllText(old,"""{"Name":"기존","Layers":[],"Alerts":{"Boss":{"Stage":"t-h","Fraction":true,"HpArea":{"X":20,"Y":15,"Width":77,"Height":25}}}}""");
        var migrated=store.ReadProfile(old).Alerts;
        Require(migrated.SelectedDungeon=="탈라 가흐" && migrated.Tala.Boss.Stage=="t-h"
            && migrated.Health?.Area.Width==77 && migrated.LegacyBoss==null,"legacy shared HP area");
        File.WriteAllText(old,"""{"Name":"기존","Layers":[],"Alerts":{"SelectedDungeon":"브리 레흐","Glenn":{"Boss":{"Stage":"g-n2","HpArea":{"Width":70}}},"Bri":{"Boss":{"ClientWidth":1280,"ClientHeight":720,"HpArea":{"Width":81},"NameArea":{"Width":102}}}}}""");
        var previous=store.ReadProfile(old);
        Require(previous.Alerts.Health is { Area.Width:81,ClientWidth:1280,ClientHeight:720 } &&
            previous.Alerts.Glenn.Boss.Stage=="g-w2","prefer last dungeon and migrate winter stage");
        ProfileService.Export(previous,old);
        var json=File.ReadAllText(old);
        Require(!json.Contains("\"HpArea\"") && !json.Contains("\"NameArea\"") &&
            store.ReadProfile(old).Alerts.Health==previous.Alerts.Health,"preserve HP and discard legacy name region");
        previous.Alerts.Health=new(new(796,561,102,31),1280,720,new(382,561,260,31));
        ProfileService.Export(previous,old);
        Require(store.ReadProfile(old).Alerts.Health==previous.Alerts.Health,"round-trip shared name and HP regions");
        var catalog = new SoundCatalog(Path.Combine(dir,"Sounds"), extra);
        var library = new Library {Profiles=[new(),new() { Name="두 번째" }]};
        store.Save(library);
        ConcurrentAudio(work,pump);
        string wav = Path.Combine(work,"사용자.wav");
        using (var writer = new WaveFileWriter(wav,new WaveFormat(44100,16,1))) writer.Write(new byte[22050],0,22050);
        Require(catalog.Import(wav) == "local/사용자.wav" && catalog.Import(wav) == "local/사용자 2.wav","non-destructive sound import");
        var entries = catalog.Scan();
        var combat=new AlertSettings();
        Require(combat.Dungeons.All(d=>d.Sound==SoundCatalog.CombatId &&
            SoundCatalog.FindCombat(PatternAlert.Default.SoundId(d),entries) is {Title:"Alarm",FilePath:not null}),
            "all dungeons inherit BigWigs Alarm");
        File.WriteAllText(old,"""{"Name":"기존","Layers":[],"Alerts":{"Glenn":{"Sound":"tone/1"},"Bri":{"Sound":"tone/2"},"Tala":{"Sound":"tone/3"}}}""");
        var oldDefaults=store.ReadProfile(old);
        Require(oldDefaults.Alerts.Dungeons.All(d=>d.Sound==SoundCatalog.CombatId),"migrate old combat defaults");
        oldDefaults.Alerts.Glenn.Sound="tone/2";
        oldDefaults.Alerts.Bri.Sound="local/사용자.wav";
        oldDefaults.Alerts.Tala.Sound="tone/3";
        oldDefaults.Alerts.Tala.SoundChosen=true;
        ProfileService.Export(oldDefaults,old);
        var overrides=store.ReadProfile(old).Alerts;
        Require(overrides.Glenn.Sound=="tone/2" && overrides.Bri.Sound=="local/사용자.wav" &&
            overrides.Tala.Sound=="tone/3","preserve custom combat sounds including reselected legacy tone");
        var builtins=entries.Where(s=>s.FilePath==null).ToList();
        Require(SoundCatalog.FindCombat(SoundCatalog.CombatId,builtins)?.Id=="tone/1" &&
            SoundCatalog.FindCombat("local/missing.wav",builtins)==null,"only missing combat default falls back");
        Console.WriteLine("PASS BigWigs Alarm defaults, migration, overrides and fallback");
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
            EffectRowAudio(main,work,pump);
            var panel = main.Alerts;
            var rules = ((GameProfile)main.Profiles.SelectedItem).Alerts;
            Require(panel.IsVisible && panel.Dungeons.Items.Count==3 && panel.Sounds.Items.Count>=5,"alert tab");
            var container = panel.Dungeons.ItemContainerGenerator.ContainerFromIndex(0);
            var toggle = Child<CheckBox>(container);
            toggle.IsChecked = true;
            toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Require(rules.Glenn.Enabled && !rules.Bri.Enabled && !rules.Tala.Enabled,"independent switches");
            var boss=panel.Boss;
            Require(boss.IsVisible && boss.FindName("Run")==null && boss.AutoEnabled && boss.Running==(boss.GameTarget!=null) && boss.Stages.Items.Count==2 &&
                !boss.SingleBoss.IsVisible && boss.Stages.IsVisible && boss.Stages.SelectedIndex==0,"Glenn phases");
            var games=main.Targets.Items.OfType<Target>().Where(TargetWindowService.IsMabinogi).ToArray();
            Require(games.Length==1 ? Equals(main.Targets.SelectedItem,games[0]) && boss.GameTarget==games[0] :
                main.Targets.SelectedItem==null && boss.GameTarget==null,"startup chooses only an unambiguous Mabinogi client");
            Require(boss.SelectWindow.IsVisible==(boss.GameTarget==null) && boss.FindName("Targets")==null,
                "show target shortcut only when disconnected");
            Console.WriteLine("PASS startup Mabinogi client selection · matches "+games.Length);
            boss.Stages.SelectedIndex=1;
            Require(boss.Rules.Items.Count==5,"Glenn main fight rules");
            snapshot(main,"glenn");
            boss.Stages.SelectedIndex=0;
            Require(boss.DungeonTitle.Text=="글렌 베르나" && boss.FindName("Format")==null,"automatic HP format");
            RadioButton Difficulty(int i)
            {
                var item=panel.Dungeons.ItemContainerGenerator.ContainerFromIndex(2);
                var group=Child<System.Windows.Controls.Primitives.UniformGrid>(item);
                return (RadioButton)group.Children[i];
            }
            void SelectDifficulty(int i)
            {
                var button=Difficulty(i);
                button.SetCurrentValue(RadioButton.IsCheckedProperty,true);
                button.RaiseEvent(new RoutedEventArgs(RadioButton.ClickEvent));
                pump();
            }
            Require(Difficulty(0).IsChecked==true && Difficulty(1).IsVisible,"difficulty visible before selecting Tala");
            SelectDifficulty(1);
            Require(boss.AutoEnabled && !rules.Tala.Enabled && boss.DungeonTitle.Text=="탈라 가흐" &&
                boss.Stages.Items.Count==2,"browsing Tala does not disable Glenn detection");
            Require(!boss.Stages.IsVisible && boss.SingleBoss.Text.Contains("어려움") && rules.Tala.Boss.Stage=="t-h","sidebar sets difficulty directly");
            SelectDifficulty(0);
            Require(boss.Rules.Items.Count==7 && rules.Tala.Boss.Stage=="t-n","normal mode from sidebar");
            SelectDifficulty(1);
            Require(boss.Stages.SelectedIndex==1 && rules.Tala.Boss.Stage=="t-h","hard mode applied");
            Wheel(boss.EventScroll,-120,pump);
            Require(boss.EventScroll.VerticalOffset>0 && boss.EventScroll.VerticalOffset<=20,"fine scrolling in pattern panel");
            Wheel(boss.EventScroll,120,pump);
            Require(boss.EventScroll.VerticalOffset==0,"reverse pattern scroll");
            var hard=BossPresets.Stages.Single(x=>x.Id=="t-h");
            var normal=BossPresets.Stages.Single(x=>x.Id=="t-n");
            var pattern=hard.Events[0];
            FrameworkElement Row()=> (FrameworkElement)boss.Rules.ItemContainerGenerator.ContainerFromIndex(0);
            var check=Child<CheckBox>(Row());
            check.SetCurrentValue(CheckBox.IsCheckedProperty,false);
            check.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            pump();
            Require(!rules.Pattern(hard,pattern).Enabled,"per-pattern toggle");
            var presenter=(ContentPresenter)Row();
            var edit=(Button)presenter.ContentTemplate.FindName("Edit",presenter);
            bool edited=false;
            Exception? dialogError=null;
            main.Dispatcher.InvokeAsync(()=>{
                var dialog=Application.Current.Windows.OfType<PatternAlertWindow>().Single();
                try
                {
                    ClickPartialSound(dialog.Choices,pump);
                    Require(dialog.Selected.Text=="소리 없음","partial choice applied without a second click");
                    dialog.Search.Text="사용자";
                    if(dialog.Choices.Items.Count!=2) return;
                    dialog.Choices.SelectedValue="local/사용자.wav";
                    dialog.Message.Text="광역기 준비";
                    snapshot(dialog,"pattern-settings");
                    dialog.Apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    edited=true;
                }
                catch(Exception ex) { dialogError=ex; }
                finally { if(dialog.IsVisible) dialog.Close(); }
            },System.Windows.Threading.DispatcherPriority.ContextIdle);
            Click(edit);
            if(dialogError!=null) throw new Exception("Pattern dialog failed",dialogError);
            Require(edited && rules.Pattern(hard,pattern) is {Enabled:false,Message:"광역기 준비",Sound:"local/사용자.wav"} &&
                rules.Pattern(normal,pattern)==PatternAlert.Default,"custom sound and message by difficulty");
            Require(rules.Pattern(hard,hard.Events[1]).SoundId(rules.Tala)==rules.Tala.Sound,"inherit dungeon sound");
            snapshot(main,"tala");
            panel.Dungeons.SelectedIndex=0;
            Require(boss.Stages.SelectedIndex==0 && boss.DungeonTitle.Text=="글렌 베르나" && boss.AutoEnabled,"restore Glenn settings");
            Click(panel.SoundLibrary);
            Require(!boss.IsVisible && panel.Sounds.IsVisible,"open sound library");
            var defaultTitle=File.Exists(Path.Combine(AppContext.BaseDirectory,"DBM_Alerts","AddOns","BigWigs","Alarm.ogg"))
                ? "Alarm" : "맑은 신호";
            Require(panel.SelectedSound.Text==defaultTitle && panel.PreviewCurrent.IsEnabled,"combat default preview");
            Console.WriteLine("PASS combat default preview · "+defaultTitle);
            panel.Dungeons.SelectedIndex=1;
            Require(boss.IsVisible && boss.DungeonTitle.Text=="브리 레흐" && !panel.Sounds.IsVisible,"sidebar returns to dungeon settings");
            panel.Dungeons.SelectedIndex=0;
            Click(panel.SoundLibrary);
            snapshot(main,"alarms");
            ClickPartialSound(panel.Sounds,pump);
            Require(rules.Glenn.Sound=="tone/2" && rules.Glenn.SoundChosen,"apply to dungeon");
            panel.Filter.Text="사용자";
            Require(panel.Sounds.Items.Count==2 && rules.Glenn.Sound=="tone/2","filter never reassigns selection");
            panel.Sounds.SelectedIndex=0;
            string id=rules.Glenn.Sound;
            panel.Volume.Value=37;
            panel.Filter.Clear();
            main.Width=940; main.Height=610;
            snapshot(main,"alarms-small");
            main.Profiles.SelectedIndex=1;
            pump();
            Require(Difficulty(0).IsChecked==true,"default normal in another profile");
            Require(panel.Volume.Value==25 && !((GameProfile)main.Profiles.SelectedItem).Alerts.Glenn.Enabled,"isolated game profiles");
            main.Profiles.SelectedIndex=0;
            pump();
            Require(Difficulty(1).IsChecked==true,"restore hard difficulty in sidebar");
            Require(panel.Volume.Value==37 && panel.SelectedSound.Text.StartsWith("사용자"),"profile restores alert choice");
            var export=Path.Combine(dir,"saved.json");
            ProfileService.Export((GameProfile)main.Profiles.SelectedItem,export);
            var saved=store.ReadProfile(export);
            Require(saved.Alerts.SelectedDungeon=="글렌 베르나" && saved.Alerts.Glenn.Boss is { Stage:"g-w1" }
                && saved.Alerts.Tala.Boss is {Stage:"t-h"},"separate dungeon settings round trip");
            Require(saved.Alerts.Pattern(hard,pattern)==rules.Pattern(hard,pattern) &&
                saved.Alerts.Pattern(hard,pattern).Message=="광역기 준비","pattern override round trip");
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
            Click(panel.SoundLibrary);
            Require(panel.QuickPlay.IsVisible && panel.QuickPlay.IsEnabled,"quick preview available");
            Click(panel.QuickPlay);
            if (waveOutGetNumDevs()>0)
            {
                Require(panel.QuickPlay.Content.Equals("■"),"quick preview started");
                Click(panel.QuickPlay);
                Require(!panel.StopButton.IsEnabled,"quick preview stopped");
            }
            Click(main.OverlayTab);
            Require(main.Workspace.IsVisible && !panel.IsVisible,"return to workspace");
            Console.WriteLine("PASS dungeon toggles, volume, search, switching, persistence, missing files and preview controls");
        }
        finally { main.Close(); }
    }
}
