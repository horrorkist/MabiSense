using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class AlertPanel : UserControl
{
    private sealed class Dungeon(BossStage[] stages, AlertSettings settings)
    {
        public BossStage[] Stages { get; } = stages;
        public string Name => Stages[0].Dungeon;
        public DungeonAlert Rule { get; } = stages[0].Alert(settings);
        public bool Hard => Rule.Boss.Stage=="t-h";
        public bool Normal => !Hard;
    }

    private SoundCatalog catalog = null!;
    private Action changed = null!;
    private AlertSettings? settings;
    private readonly AlertPreview preview = new();
    private List<AlertSound> sounds = [];
    private Dungeon[] entries = [];
    private Dungeon? Current => Dungeons.SelectedItem as Dungeon;
    private bool loading;

    public AlertPanel()
    {
        InitializeComponent();
        Boss.DungeonDetected+=FollowDungeon;
        Category.ItemsSource = new[] { "전체", "내 알람음", "기본 신호음", "비교 음원" };
        Category.SelectedIndex = 0;
        IsVisibleChanged += (_,_) => { if (IsVisible) RefreshSounds(); else Stop(); };
        preview.Finished += error => ShowStatus(error == null ? null : "재생 실패 · " + error.Message);
    }

    internal void Initialize(string folder, Action dirty, Func<Target,BossAreaFinder,HealthRegion?> pick)
    {
        Boss.Initialize(folder,dirty,pick,Stop);
        catalog = new(folder, Path.Combine(AppContext.BaseDirectory, "DBM_Alerts"));
        Effects.Initialize(Boss,catalog,dirty,Stop);
        Effects.SelectWindow.Click+=(_,_)=>Boss.SelectWindow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        OpenFolder.ToolTip = folder;
        changed = dirty;
    }

    internal void UseProfile(AlertSettings value)
    {
        if (settings == value) return;
        Stop();
        loading = true;
        settings = value;
        Effects.UseProfile(value);
        if(Effects.Visibility==Visibility.Visible) ShowLibrary(false);
        Volume.Value = value.Volume;
        entries = BossPresets.Stages.GroupBy(s => s.Dungeon).Select(g => new Dungeon(g.ToArray(),value)).ToArray();
        Dungeons.ItemsSource = entries;
        var selected = entries.FirstOrDefault(d => d.Name == value.SelectedDungeon) ?? entries[0];
        Dungeons.SelectedItem = selected;
        Boss.UseDungeon(value,selected.Stages);
        loading = false;
        if (IsVisible || value.Buffs.Active || value.Debuffs.Active) RefreshSounds();
    }

    private AlertSound? Find(string id) => sounds.Find(s => string.Equals(s.Id,id,StringComparison.OrdinalIgnoreCase));

    internal void RefreshSounds(bool onlyIfChanged=false)
    {
        try
        {
            var next = catalog.Scan();
            if (onlyIfChanged && sounds.SequenceEqual(next)) return;
            sounds = next;
            Boss.SetSounds(next);
            Effects.SetSounds(next);
            if (preview.Playing is string playing && Find(playing) == null) Stop();
            UpdateDisplay();
        }
        catch (Exception ex) { ShowStatus("목록을 읽지 못했습니다 · " + ex.Message); }
    }

    private void UpdateDisplay()
    {
        if (loading || Current is not Dungeon dungeon) return;
        DisplayCurrent(dungeon);
        FilterChanged(this, new RoutedEventArgs());
    }

    private void DisplayCurrent(Dungeon dungeon)
    {
        SelectedDungeon.Text = dungeon.Name + "   ·   " + (dungeon.Rule.Enabled ? "알람 켬" : "알람 끔");
        var selected = Find(dungeon.Rule.Sound);
        SelectedSound.Text = selected?.Title ?? "파일 없음 · " + Path.GetFileName(dungeon.Rule.Sound);
        PreviewCurrent.IsEnabled = selected != null;
        SelectedSound.ToolTip = selected?.Detail ?? dungeon.Rule.Sound;
    }

    private void FilterChanged(object sender, RoutedEventArgs e)
    {
        if (loading || Current is not Dungeon dungeon) return;
        string prefix = Category.SelectedIndex switch { 1 => "local/", 2 => "tone/", 3 => "library/", _ => "" };
        string search = Filter.Text.Trim();
        var filtered = sounds.Where(s => s.Id.StartsWith(prefix,StringComparison.Ordinal)
            && (s.Title.Contains(search,StringComparison.OrdinalIgnoreCase)
                || s.Source.Contains(search,StringComparison.OrdinalIgnoreCase)
                || s.Id.Contains(search,StringComparison.OrdinalIgnoreCase))).ToList();
        loading = true;
        Sounds.ItemsSource = filtered;
        Sounds.SelectedItem = Find(dungeon.Rule.Sound);
        if (Sounds.SelectedItem != null) Sounds.ScrollIntoView(Sounds.SelectedItem);
        EmptySounds.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        loading = false;
        ShowStatus();
    }

    private void ShowStatus(string? message=null)
    {
        StopButton.IsEnabled = preview.Playing != null;
        QuickPlay.Content = preview.Playing == null ? "▶" : "■";
        QuickPlay.ToolTip = preview.Playing == null ? "선택한 던전 알람음 미리듣기" : "미리듣기 정지";
        PreviewNote.Text = message ?? "";
        PreviewNote.Visibility = message != null && Boss.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        Status.Text = message ?? (preview.Playing is string id ? "재생 중  ·  " + Find(id)?.Title :
            $"알람음 {Sounds.Items.Count}개  ·  내 알람음 {sounds.Count(s => s.Id.StartsWith("local/",StringComparison.Ordinal))}개");
    }

    private void DifficultyClick(object sender, RoutedEventArgs e)
    {
        if (loading || sender is not RadioButton { DataContext: Dungeon dungeon, Tag: string id }) return;
        if (Current!=dungeon) Dungeons.SelectedItem=dungeon;
        else if (Library.IsVisible) ShowLibrary(false);
        Boss.Stages.SelectedItem=dungeon.Stages.Single(s=>s.Id==id);
    }

    private void ToggleDungeon(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: Dungeon dungeon } box) return;
        dungeon.Rule.Enabled = box.IsChecked == true;
        Dungeons.SelectedItem = dungeon;
        DisplayCurrent(dungeon);
        changed();
        Boss.RefreshRule();
    }

    internal void DisableCurrent()
    {
        var dungeon=entries.FirstOrDefault(d=>d.Name==Boss.DetectedStage?.Dungeon)??Current;
        if (dungeon==null || !dungeon.Rule.Enabled) return;
        dungeon.Rule.Enabled = false;
        Boss.RefreshRule();
        if(Current==dungeon) DisplayCurrent(dungeon);
        changed();
    }

    private void FollowDungeon(string name)
    {
        var dungeon=entries.Single(d=>d.Name==name);
        if(Current==dungeon || Effects.Visibility==Visibility.Visible) return;
        // Do not invoke DungeonChanged or close the sound library mid-frame.
        loading=true;
        try { Dungeons.SelectedItem=dungeon; }
        finally { loading=false; }
        UpdateDisplay();
    }

    private void DungeonChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || Current is not Dungeon dungeon || settings == null) return;
        ShowLibrary(false);
        settings.SelectedDungeon = dungeon.Name;
        Boss.UseDungeon(settings,dungeon.Stages);
        UpdateDisplay();
        changed();
    }

    private void OpenEffects(object sender,RoutedEventArgs e)
    {
        Stop();
        bool boss=sender==DebuffPage;
        Dungeons.SelectedIndex=-1;
        Library.Visibility=Boss.Visibility=QuickPlay.Visibility=SoundLibrary.Visibility=Visibility.Collapsed;
        Effects.Visibility=Visibility.Visible;
        foreach(var button in new[]{BuffPage,DebuffPage})
        {
            button.SetResourceReference(BackgroundProperty,button==sender?"Accent":"Control");
            if(button==sender) button.Foreground=System.Windows.Media.Brushes.White;
            else button.SetResourceReference(ForegroundProperty,"Ink");
        }
        Effects.Open(boss);
    }

    private void ToggleLibrary(object sender, RoutedEventArgs e) => ShowLibrary(Library.Visibility != Visibility.Visible);

    private void ShowLibrary(bool open)
    {
        Stop();
        Effects.Visibility=Visibility.Collapsed;
        SoundLibrary.Visibility=Visibility.Visible;
        foreach(var button in new[]{BuffPage,DebuffPage})
        {
            button.SetResourceReference(BackgroundProperty,"Control");
            button.SetResourceReference(ForegroundProperty,"Ink");
        }
        Boss.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        Library.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        QuickPlay.Visibility = Boss.Visibility;
        SoundLibrary.Content = open ? "← 체력 · 패턴" : "알람음 설정";
        if (open) RefreshSounds();
    }

    private void SoundChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || Current is not Dungeon d || Sounds.SelectedItem is not AlertSound sound) return;
        if (d.Rule.Sound == sound.Id) return;
        Stop();
        d.Rule.Sound = sound.Id;
        DisplayCurrent(d);
        changed();
    }

    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (loading || settings == null) return;
        settings.Volume = (int)Math.Round(e.NewValue);
        preview.SetVolume(settings.Volume);
        changed();
        Boss.RefreshRule();
    }

    internal void Stop()
    {
        preview.Stop();
        ShowStatus();
    }

    private void StopClick(object sender, RoutedEventArgs e) => Stop();
    private void QuickPreview(object sender, RoutedEventArgs e)
    {
        if (preview.Playing != null) Stop();
        else PlaySelected(sender,e);
    }
    private void PlaySelected(object sender, RoutedEventArgs e)
    {
        if (Current != null && Find(Current.Rule.Sound) is AlertSound sound) Play(sound);
    }
    private void PlayRow(object sender, RoutedEventArgs e) => Play((AlertSound)((Button)sender).DataContext);
    private void Play(AlertSound sound)
    {
        try
        {
            preview.Play(sound, settings!.Volume);
            ShowStatus(settings.Volume == 0 ? "음량이 0%입니다. 슬라이더로 조절하세요." : null);
        }
        catch (Exception ex) { ShowStatus("재생 실패 · " + ex.Message); }
    }

    private void RefreshClick(object sender, RoutedEventArgs e) => RefreshSounds();

    private void OpenSounds(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(catalog.Folder);
            Process.Start(new ProcessStartInfo(catalog.Folder) { UseShellExecute=true });
            Filter.Clear();
            Category.SelectedIndex = 1;
            ShowStatus("폴더에 파일을 넣고 돌아오면 목록이 갱신됩니다.");
        }
        catch (Exception ex) { ShowStatus("폴더 열기 실패 · " + ex.Message); }
    }

    private void AddSounds(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog {
            Title="내 알람음 폴더로 복사", Multiselect=true, Filter="알람음|*.ogg;*.wav;*.mp3"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Import(dialog.FileNames);
    }

    internal void Import(IEnumerable<string> files)
    {
        int count=0;
        string? last=null, failure=null;
        foreach (string file in files)
        {
            try { last = catalog.Import(file); count++; }
            catch (Exception ex) { failure = ex.Message; }
        }
        Filter.Clear();
        Category.SelectedIndex = 1;
        RefreshSounds();
        if (last != null && Find(last) is AlertSound newest) Sounds.ScrollIntoView(newest);
        ShowStatus(failure == null ? $"{count}개 추가 완료 · 목록에서 소리를 선택하세요." : $"{count}개 추가 · 복사 실패 · {failure}");
    }
}
