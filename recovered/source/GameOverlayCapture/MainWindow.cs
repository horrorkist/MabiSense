using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;
using GameOverlayCapture.ViewModels;
using Forms = System.Windows.Forms;

namespace GameOverlayCapture;

public partial class MainWindow : Window
{
    private readonly ProfileService store;
    private readonly MainWindowPlacement placement;
    private readonly Library library;
    private readonly OverlayManager manager;
    private readonly ObservableCollection<LayerRow> rows = new();
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(750) };
    private Forms.NotifyIcon? tray;
    private Forms.ToolStripItem? trayUpdate;
    private Action? restartUpdate;
    private bool loading, dirty, exiting, picking;
    private Layer? firstCapture;
    private readonly string guideFile;
    private bool targetGuidePending;
    private GameProfile Active => library.Current;
    private Layer[] Selected => Rows.SelectedItems.Cast<LayerRow>().Select(r => r.Item).ToArray();
    internal bool AutoUpdateEnabled { get; private set; }
    internal event Action? UpdateCheckRequested;
    internal bool GameRunningForUpdate => manager.Targets.Windows.Any(t=>TargetWindowService.IsMabinogi(t)
        && (!UpdateRelease.Preview || t.Handle==manager.Targets.ReadForeground()));

    // Keep reading existing v0.6 and v0.7 profiles after the display-name change.
    public MainWindow() : this(DefaultDirectory(),true) {}
    private static string DefaultDirectory()
    {
        var roaming=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return UpdateRelease.Preview ? ProfileService.PreviewDirectory(roaming) : ProfileService.UserDirectory(roaming);
    }

    public MainWindow(string directory,bool useTray,Func<nint>? foregroundProvider=null)
    {
        InitializeComponent();
        VersionLabel.Text="v"+typeof(MainWindow).Assembly.GetName().Version!.ToString(3);
        if(UpdateRelease.Preview)
        {
            VersionLabel.Text=$"Preview  {VersionLabel.Text}  ·  {UpdateRelease.CurrentBuild}";
            if(useTray) Title="MabiSense Preview";
            Startup.Visibility=Visibility.Collapsed;
            AutoUpdate.Content="프리뷰 자동 업데이트 · 1분마다 확인";
            AutoUpdate.ToolTip="게임에서 다른 창으로 전환하면 저장 후 프리뷰만 다시 시작해요.";
        }
        PreviewMouseDown += PointerScroll.KeepPosition;
        Width = Math.Min(Width,SystemParameters.WorkArea.Width);
        Height = Math.Min(Height,SystemParameters.WorkArea.Height);
        placement=new(this,directory);
        guideFile=Path.Combine(directory,"layout-guide.seen");
        targetGuidePending=!File.Exists(guideFile);
        store = new(directory,System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX);
        library = store.Load();
        var palette=InterfacePalette.Find(library.ThemeColor);
        palette.Apply(Application.Current.Resources);
        PaletteChoices.ItemsSource=InterfacePalette.All;
        PaletteChoices.SelectedItem=palette;
        PaletteChoices.SelectionChanged+=(_,_) =>
        {
            if (PaletteChoices.SelectedItem is not InterfacePalette choice)
            {
                PaletteChoices.SelectedItem=InterfacePalette.Find(library.ThemeColor);
                return;
            }
            if (library.ThemeColor==choice.Hex) return;
            library.ThemeColor=choice.Hex;
            choice.Apply(Application.Current.Resources);
            MarkDirty();
        };
        ConfigureScrolling(this);
        var catalog = new SoundCatalog(Path.Combine(directory,"Sounds"),Path.Combine(AppContext.BaseDirectory,"DBM_Alerts"));
        Alerts.Initialize(catalog, MarkDirty, PickBossArea);
        Effects.Initialize(Alerts.Boss,catalog,MarkDirty,Alerts.Stop);
        Effects.Volume.SetBinding(Slider.ValueProperty,new System.Windows.Data.Binding(nameof(Slider.Value))
            { Source=Alerts.Volume, Mode=System.Windows.Data.BindingMode.TwoWay });
        Alerts.SoundsChanged += Effects.SetSounds;
        Alerts.SoundsChanged += sounds=>
        {
            var id=SkillSound.SelectedValue;
            SkillSound.ItemsSource=sounds;
            SkillSound.SelectedValue=id??"tone/2";
        };
        Activated += (_,_) => Alerts.RefreshSounds(onlyIfChanged:true);
        manager = new(library,foregroundProvider);
        Alerts.Boss.ShowSkills=manager.ShowSkills;
        Alerts.Boss.Notices.ReadForeground=manager.Targets.ReadForeground;
        manager.Targets.Changed += RefreshCombatTarget;
        Alerts.Boss.SelectWindow.Click += ChooseGame;
        Effects.SelectWindow.Click += ChooseGame;
        void ChooseGame(object sender,RoutedEventArgs e)
        {
            Navigate(OverlayTab,new());
            RefreshTargets(this,new());
            Targets.Focus();
            Targets.IsDropDownOpen = true;
        }
        manager.Changed += () => { UpdateRows(); MarkDirty(); RefreshCombatTarget(); };
        manager.StatusChanged += (item,status) =>
        {
            foreach (var row in rows.Where(r => r.Root == item)) row.Refresh();
        };
        manager.Removal += item => RemoveItems([item]);
        Rows.ItemsSource = rows;
        saveTimer.Tick += (_,_) => Save();
        Auto.IsChecked = library.AutoSave;
        HideInactive.IsChecked = library.HideInactive;
        AutoUpdate.IsChecked = AutoUpdateEnabled = store.AutoUpdateEnabled;
        Storage.ToolTip = "저장 시 이전 버전을 백업합니다. 가져온 설정은 새 프로필로 추가됩니다.\n"+store.FileName;
        UpdateProfiles();
        if(SkillSound.ItemsSource==null) Alerts.RefreshSounds();
        RefreshTargets(this,new());
        UpdateRows();
        Feedback.Text = store.Notice ?? "준비됨";
        if (useTray)
        {
            Application.Current.SessionEnding += (_,_) => { placement.Flush(); if (library.AutoSave && dirty) Save(); };
            if(!UpdateRelease.Preview) Startup.IsChecked = AutoStartManager.IsEnabled();
            SetupTray();
            StateChanged += (_,_) => { if (WindowState == WindowState.Minimized) Hide(); };
            Closing += (_,e) => { if (!exiting) { e.Cancel = true; Hide(); } };
        }
        Closed += (_,_) => { if (!exiting) Cleanup(); };
    }

    internal void OpenExisting()
    {
        if(exiting) return;
        // A modal picker or editor temporarily hides/disables the main window.
        Window active=this;
        if(picking)
        {
            if(Application.Current.Windows.OfType<RegionPickerWindow>().FirstOrDefault(w=>w.IsVisible) is {} picker)
                active=picker;
            else if(OwnedWindows.OfType<LayoutEditorWindow>().FirstOrDefault(w=>w.IsVisible) is {} editor)
            {
                editor.Reactivate();
                return;
            }
        }
        while(active.OwnedWindows.OfType<Window>().FirstOrDefault(w=>w.IsVisible) is {} dialog)
            active=dialog;
        if(active==this) ShowInTaskbar=true;
        if(!active.IsVisible) active.Show();
        if(active.WindowState==WindowState.Minimized)
            active.WindowState=active==this && placement.Maximized ? WindowState.Maximized : WindowState.Normal;
        active.Activate();
    }

    private void SetupTray()
    {
        using var stream = Application.GetResourceStream(new Uri("assets/MabiSense.ico",UriKind.Relative)).Stream;
        tray = new() { Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize), Text=Title, Visible=true, ContextMenuStrip=new() };
        tray.DoubleClick += (_,_) => OpenExisting();
        tray.ContextMenuStrip.Items.Add("열기",null,(_,_) => OpenExisting());
        trayUpdate=tray.ContextMenuStrip.Items.Add("마비센스 업데이트 후 재시작",null,(_,_) => restartUpdate?.Invoke());
        trayUpdate.Visible=false;
        tray.ContextMenuStrip.Items.Add("현재 던전 알람 끄기",null,(_,_) => Alerts.DisableCurrent());
        tray.ContextMenuStrip.Items.Add("완전히 종료",null,(_,_) =>
        {
            if (dirty)
            {
                var choice = library.AutoSave ? MessageBoxResult.Yes :
                    MessageBox.Show("변경한 프로필을 저장하고 종료할까요?","MabiSense",MessageBoxButton.YesNoCancel);
                if (choice == MessageBoxResult.Cancel) return;
                if (choice == MessageBoxResult.Yes && !Save())
                {
                    OpenExisting();
                    if (MessageBox.Show(Feedback.Text + "\n저장하지 않고 종료할까요?","저장 실패",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                }
            }
            ExitApplication();
        });
    }

    internal bool PrepareForUpdate()
    {
        // A download may complete while the user is typing, picking a region
        // or editing a dialog. Never discard or implicitly commit manual edits.
        if (exiting || picking || Effects.Editing || moving != null ||
            System.Windows.Interop.ComponentDispatcher.IsThreadModal ||
            System.Windows.Input.Keyboard.FocusedElement is TextBox) return false;
        return !dirty || (library.AutoSave && Save());
    }

    internal void ExitForUpdate() => ExitApplication();

    private void ExitApplication()
    {
        if (exiting) return;
        exiting = true;
        Cleanup();
        Application.Current.Shutdown();
    }

    private void Cleanup()
    {
        placement.Flush();
        Alerts.Boss.Stop();
        Alerts.Stop();
        saveTimer.Stop();
        manager.Dispose();
        var trayIcon=tray?.Icon;
        tray?.Dispose();
        trayIcon?.Dispose();
        tray = null;
    }

    private void MarkDirty()
    {
        dirty = true;
        Feedback.Text = "저장하지 않은 변경 사항이 있습니다.";
        saveTimer.Stop();
        if (library.AutoSave) saveTimer.Start();
    }

    private bool Save()
    {
        saveTimer.Stop();
        try
        {
            store.Save(library);
            dirty = false;
            Feedback.Text = $"저장 완료  ·  {DateTime.Now:HH:mm:ss}";
            return true;
        }
        catch (Exception ex) { Feedback.Text = "저장 실패  ·  " + ex.Message; return false; }
    }

    private void SaveClick(object sender,RoutedEventArgs e) => Save();

    private void Options(object sender,RoutedEventArgs e)
    {
        library.AutoSave = Auto.IsChecked == true;
        library.HideInactive = HideInactive.IsChecked == true;
        manager.Targets.Refresh();
        MarkDirty();
        if (sender == Auto && !library.AutoSave) Feedback.Text = "자동 저장 해제도 상단 저장 버튼으로 저장하세요.";
    }

    private void StartupClick(object sender,RoutedEventArgs e)
    {
        try { AutoStartManager.SetEnabled(Startup.IsChecked == true); }
        catch (Exception ex) { Startup.IsChecked = AutoStartManager.IsEnabled(); Feedback.Text = ex.Message; }
    }

    private void AutoUpdateClick(object sender,RoutedEventArgs e)
    {
        try
        {
            store.AutoUpdateEnabled = AutoUpdate.IsChecked == true;
            AutoUpdateEnabled = store.AutoUpdateEnabled;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AutoUpdate.IsChecked = AutoUpdateEnabled;
            Feedback.Text = "자동 업데이트 설정을 저장할 수 없습니다. " + ex.Message;
        }
    }

    private void CheckUpdatesClick(object sender,RoutedEventArgs e)
    {
        if(restartUpdate is {} restart) restart();
        else if(CheckUpdates.IsEnabled) UpdateCheckRequested?.Invoke();
    }

    internal void SetUpdateStatus(string message,bool busy,Action? restart=null)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => SetUpdateStatus(message,busy,restart));
            return;
        }
        if (exiting) return;
        UpdateStatus.Text = message;
        CheckUpdates.IsEnabled = !busy || restart!=null;
        if(restartUpdate==restart) return;
        restartUpdate=restart;
        RestartUpdate.Visibility=restart==null ? Visibility.Collapsed : Visibility.Visible;
        if(trayUpdate!=null) trayUpdate.Visible=restart!=null;
        CheckUpdates.Content=restart==null ? "지금 확인" : "마비센스만 재시작";
        System.Windows.Automation.AutomationProperties.SetName(CheckUpdates,restart==null ? "업데이트 확인" : "업데이트 후 마비센스만 재시작");
    }

    private void RefreshTargets(object sender,RoutedEventArgs e)
    {
        manager.Targets.Refresh();
        var list = manager.Targets.Windows;
        var last = Targets.SelectedItem as Target;
        Targets.ItemsSource = list;
        Targets.SelectedItem = list.FirstOrDefault(w => w.Handle == last?.Handle && w.Pid == last.Pid);
    }

    private void RefreshCombatTarget()
    {
        if (exiting || picking) return;
        var selected = Targets.SelectedItem as Target;
        var target = manager.Targets.GameTarget(Active,selected);
        // The same poll also covers a client started after MabiSense. Leave an
        // open drop-down and a live manual selection untouched.
        if (!Targets.IsDropDownOpen && !ReferenceEquals(target,selected))
        {
            if (target!=null)
            {
                var list = manager.Targets.Windows;
                Targets.ItemsSource = list;
                Targets.SelectedItem = list.FirstOrDefault(w=>w.Handle==target.Handle && w.Pid==target.Pid);
            }
            else if (selected!=null) Targets.SelectedItem = null;
        }
        Alerts.Boss.SetSkills(target!=null && TargetWindowService.IsMabinogi(target)
            ? SkillSlot.Select(Active,target) : []);
        if (Alerts.Boss.GameTarget!=target || Alerts.IsVisible || Effects.IsVisible || Alerts.Boss.AutoEnabled)
            Alerts.Boss.SetTarget(target);
    }

    private const string IconHint="스킬 아이콘에 마우스를\n올리면 캡처 영역을\n자동으로 인식합니다.";
    private const string LayoutHint="알림과 오버레이 그룹을 게임 위에서\n원하는 위치로 옮길 수 있어요.";

    private void Navigate(object sender,RoutedEventArgs e)
    {
        bool settings = sender == Manage && Settings.Visibility != Visibility.Visible;
        bool alarms = sender == AlertTab;
        bool effects = sender == EffectTab;
        Workspace.Visibility = settings || alarms || effects ? Visibility.Collapsed : Visibility.Visible;
        Settings.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        Alerts.Visibility = alarms ? Visibility.Visible : Visibility.Collapsed;
        Effects.Visibility = effects ? Visibility.Visible : Visibility.Collapsed;
        if (effects) Alerts.RefreshSounds(onlyIfChanged:true);
        if (alarms || effects) RefreshCombatTarget();
        Manage.Content = settings ? "← 오버레이" : "프로필 및 설정";
        static void SelectTab(Button tab,bool selected)
        {
            if (selected) tab.SetResourceReference(Control.BackgroundProperty,"HeaderTab");
            else tab.Background=System.Windows.Media.Brushes.Transparent;
        }
        SelectTab(OverlayTab,Workspace.Visibility==Visibility.Visible);
        SelectTab(AlertTab,alarms);
        SelectTab(EffectTab,effects);
    }

    private void EditDisplayClick(object sender,RoutedEventArgs e)=>OpenLayout();

    // Record the first visible live session separately from profile edits, even on Cancel.
    internal bool TakeTargetGuide()
    {
        if(!targetGuidePending) return false;
        targetGuidePending=false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(guideFile)!);
            File.WriteAllText(guideFile,"1");
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
        }
        return true;
    }

    internal void OpenLayout(string? selected=null)
    {
        if(picking || exiting) return;
        var profile=Active;
        LayoutCoach.HideFor(profile);
        string key=selected??(Effects.IsVisible ? Effects.DisplayKey :
            Workspace.IsVisible && Selected.FirstOrDefault() is {} layer ? manager.Root(layer).Id : "combat");
        var game=manager.Targets.GameTarget(profile,Targets.SelectedItem as Target);
        manager.SetPicking(true);
        Effects.Editing=true;
        Alerts.Boss.Notices.ClearMissing();
        Alerts.Boss.Notices.ClearParty();
        try
        {
            var editor=new LayoutEditorWindow(profile,game?.Handle??0,key,manager.Targets.ReadForeground){Owner=this};
            ConfigureScrolling(editor);
            bool hideMain=game!=null && NativeMethods.IsWindowVisible(game.Handle) &&
                DisplayGeometry.TryClient(game.Handle,out _);
            if(hideMain) Hide();
            try
            {
                if(editor.ShowDialog()!=true || exiting || Active!=profile) return;
            }
            finally
            {
                if(hideMain && !exiting) { Show(); Activate(); }
            }
            editor.Result.ApplyTo(profile,editor.UseLegacy);
            UpdateCoachMotion();
            Alerts.Boss.Notices.DismissBoss();
            Alerts.Boss.Notices.DismissEffects();
            manager.Sync();
        }
        catch(Exception ex)
        {
            MessageBox.Show(this,ex.Message,"화면 배치 편집",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        finally { Effects.Editing=false; if(!exiting) manager.SetPicking(false); }
    }

    private void UpdateCoachMotion()
    {
        bool reduce=Active.Display?.ReduceMotion==true;
        OverlayCoach.ReduceMotion=reduce;
        GroupCoach.ReduceMotion=reduce;
        LayoutCoach.ReduceMotion=reduce;
        UpdateSkillSamples(reduce);
    }

    private void UpdateSkillSamples(bool reduce)
    {
        var selected=SkillStyles.SelectedIndex;
        SkillStyles.Items.Clear();
        foreach(var style in Enum.GetValues<ReadyStyle>())
        {
            string name=style switch {
                ReadyStyle.March=>"행진 점선",ReadyStyle.Orbit=>"별빛 궤도",
                ReadyStyle.Corners=>"붉은 모서리",_=>"황금 파동"
            };
            var panel=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center };
            panel.Children.Add(new SkillGlow(style,5,reduce,sample:true){Width=44,Height=44});
            panel.Children.Add(new TextBlock { Text=name,FontSize=12,VerticalAlignment=VerticalAlignment.Center,Margin=new(7,0,0,0) });
            var option=new ListBoxItem { Content=new Viewbox { Child=panel,StretchDirection=StretchDirection.DownOnly },
                Tag=style,ToolTip=name };
            System.Windows.Automation.AutomationProperties.SetName(option,name);
            SkillStyles.Items.Add(option);
        }
        SkillStyles.SelectedIndex=Math.Max(0,selected);
    }

    private void UpdateProfiles()
    {
        loading = true;
        Profiles.ItemsSource = null;
        Profiles.ItemsSource = library.Profiles;
        Profiles.SelectedIndex = library.Selected;
        ProfileName.Text = Active.Name;
        LayoutCoach.Update(Active,targetGuidePending || !Active.All.Any(l=>!l.IsGroup) ? LayoutHint : null);
        UpdateCoachMotion();
        Alerts.Boss.DisplayProfile=Active;
        Effects.UseProfile(Active.Alerts);
        Alerts.UseProfile(Active.Alerts);
        loading = false;
    }

    private void ProfileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!loading && Profiles.SelectedIndex >= 0) SwitchTo(Profiles.SelectedIndex);
    }

    private void SwitchTo(int index)
    {
        Targets.IsDropDownOpen = false;
        Targets.SelectedItem = null;
        library.Selected = index;
        UpdateProfiles();
        // Resolve the new profile's sources before choosing a client for capture and alerts.
        manager.Sync();
        RefreshTargets(this,new());
    }

    private string Unique(string name)
    {
        string proposed = name;
        for (int i=2; library.Profiles.Any(p => p.Name == proposed); i++) proposed = $"{name} {i}";
        return proposed;
    }

    private void ProfileAction(object sender,RoutedEventArgs e)
    {
        try
        {
            var action = (string)((Button)sender).Tag;
            if (action == "export")
            {
                var file = new Microsoft.Win32.SaveFileDialog { Filter="JSON|*.json", FileName="overlay-profile.json" };
                if (file.ShowDialog(this) == true)
                {
                    if (string.Equals(file.FileName,store.FileName,StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(file.FileName,Path.Combine(Path.GetDirectoryName(store.FileName)!,"profiles.json"),StringComparison.OrdinalIgnoreCase))
                        throw new IOException("설정 파일과 다른 이름을 선택하세요.");
                    ProfileService.Export(Active,file.FileName);
                    Feedback.Text = "내보내기 완료";
                }
                return;
            }
            if (action is "new" or "copy" or "import")
            {
                GameProfile profile;
                if (action == "copy")
                {
                    profile = ProfileService.Copy(Active);
                    profile.Name += " 복사본";
                }
                else if (action == "import")
                {
                    var file = new Microsoft.Win32.OpenFileDialog { Filter="JSON|*.json" };
                    if (file.ShowDialog(this) != true) return;
                    profile = store.ReadProfile(file.FileName);
                }
                else profile=GameProfile.Create("새 프로필");
                profile.GamePath = "";
                profile.Name = Unique(profile.Name);
                library.Profiles.Add(profile);
                SwitchTo(library.Profiles.Count-1);
                ProfileName.Focus();
                ProfileName.SelectAll();
                return;
            }
            if (action == "delete")
            {
                if (library.Profiles.Count == 1) throw new InvalidOperationException("프로필은 하나 이상 필요합니다.");
                if (MessageBox.Show(this,$"‘{Active.Name}’ 프로필을 삭제할까요?","프로필 삭제",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                library.Profiles.RemoveAt(library.Selected);
                SwitchTo(Math.Min(library.Selected,library.Profiles.Count-1));
                return;
            }
            if (action == "rename")
            {
                string name = ProfileName.Text.Trim();
                if (name == "" || library.Profiles.Any(p => p != Active && p.Name == name))
                    throw new InvalidOperationException("중복되지 않는 이름을 입력하세요.");
                Active.Name = name;
            }
            UpdateProfiles();
            MarkDirty();
        }
        catch (Exception ex) { Feedback.Text = ex.Message; }
    }

    private void UpdateRows()
    {
        var wanted = Active.All.ToArray();
        var selected = Selected;
        loading = true;
        foreach (var old in rows.Where(r => !wanted.Contains(r.Item)).ToArray()) rows.Remove(old);
        for (int i=0; i<wanted.Length; i++)
        {
            var existing = rows.FirstOrDefault(r => r.Item == wanted[i]);
            if (existing == null) rows.Insert(i,new(wanted[i],manager));
            else
            {
                if (rows[i] != existing) rows.Move(rows.IndexOf(existing),i);
                existing.Refresh();
            }
        }
        foreach (var r in rows.Where(r => selected.Contains(r.Item) && !Rows.SelectedItems.Contains(r))) Rows.SelectedItems.Add(r);
        loading = false;
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        OverlayCoach.Update(Active,wanted.Any(x=>!x.IsGroup) ? null :
            IconHint+"\n직접 드래그해도 됩니다.");
        if(firstCapture!=null && (!Active.Layers.Contains(firstCapture) || wanted.Count(x=>!x.IsGroup)>1))
            firstCapture=null;
        GroupCoach.Update(Active,firstCapture==null ? null :
            !wanted.Any(x=>x.IsGroup) ? "‘＋ 새 그룹’으로 그룹을 만들고 정방형 오버레이를 그룹 위로 끌어 놓으세요." :
            firstCapture.SourceRect.Width!=firstCapture.SourceRect.Height ? "정방형으로 캡처한 오버레이는 그룹 위로 끌어 놓아 묶을 수 있어요." :
            "새 오버레이를 그룹 이름 위로 드래그해 놓으세요.");
        Count.Text = $"{wanted.Count(x => !x.IsGroup)}개   ·   그룹 {wanted.Count(x => x.IsGroup)}개";
        LoadEditor();
    }

    private void Selection(object sender,SelectionChangedEventArgs e)
    {
        if (!loading) LoadEditor();
    }

    private void LoadEditor()
    {
        var list = Selected;
        Editor.Visibility = list.Length == 1 ? Visibility.Visible : Visibility.Collapsed;
        if (list.Length != 1) return;
        var item = list[0];
        ItemName.Text = item.Label;
        Percent.Text = Math.Round(item.Opacity * 100).ToString();
        PassEdit.IsChecked = item.ClickThrough;
        PassEdit.Visibility = manager.Root(item) == item ? Visibility.Visible : Visibility.Collapsed;
        GroupFields.Visibility = item.IsGroup ? Visibility.Visible : Visibility.Collapsed;
        SkillOptions.Visibility = !item.IsGroup && SkillSlot.Supported(item.SourceRect) ? Visibility.Visible : Visibility.Collapsed;
        SkillBorder.IsChecked=item.ReadyBorder;
        SkillStyles.SelectedIndex=Enum.IsDefined(item.HighlightStyle) ? (int)item.HighlightStyle : 0;
        SkillAudio.IsChecked=item.ReadySound!=null;
        SkillSound.SelectedValue=item.ReadySound??"tone/2";
        SkillSound.ToolTip=SkillSound.SelectedItem==null && item.ReadySound!=null ? "파일 없음 · "+item.ReadySound : null;
        Relink.Visibility = manager.Root(item) == item && item.Source != null ? Visibility.Visible : Visibility.Collapsed;
        Columns.Text = item.Columns.ToString();
        SizeInput.Text = item.CellSize.ToString();
        Gap.Text = item.Gap.ToString();
    }

    private void PreviewSkill(object sender,RoutedEventArgs e)
    {
        if(SkillSound.SelectedItem is AlertSound sound) Alerts.Play(sound);
        else Feedback.Text="완료음을 선택하세요.";
    }

    private void Edit(object sender,RoutedEventArgs e)
    {
        if (Selected is not [var item]) return;
        string name = ItemName.Text.Trim();
        if (name == "" || !int.TryParse(Percent.Text,out int percent) || percent is < 0 or > 100)
        { Feedback.Text = "이름과 0~100 사이의 불투명도를 입력하세요."; return; }
        if (!string.Equals(name,item.Label.Trim(),StringComparison.OrdinalIgnoreCase) &&
            Active.All.Any(x => string.Equals(x.Label.Trim(),name,StringComparison.OrdinalIgnoreCase)))
        {
            Feedback.Text = "이 프로필에서 이미 사용 중인 이름입니다. 다른 이름을 입력하세요.";
            ItemName.Focus();
            ItemName.SelectAll();
            return;
        }
        if (item.IsGroup)
        {
            if (!int.TryParse(Columns.Text,out int columns) || !int.TryParse(SizeInput.Text,out int size) ||
                !int.TryParse(Gap.Text,out int gap) || columns is < 1 or > 256 || size is < 20 or > 8192 || gap is < 0 or > 4096)
            { Feedback.Text = "열 1~256, 칸 크기 20~8192px, 간격 0~4096px 범위로 입력하세요."; return; }
            var trial = ProfileService.Copy(item);
            trial.Columns = columns; trial.CellSize = size; trial.Gap = gap;
            if (CoordinateService.Bounds(trial) is { Width: > 32768 } or { Height: > 32768 })
            { Feedback.Text = "그룹 크기를 줄이세요."; return; }
            item.Columns = columns; item.CellSize = size; item.Gap = gap;
        }
        if(SkillOptions.Visibility==Visibility.Visible)
        {
            if(SkillAudio.IsChecked==true && SkillSound.SelectedItem==null)
            { Feedback.Text="스킬 완료음을 선택하세요."; return; }
            var root=manager.Root(item);
            if(root.IsGroup && !item.ReadyBorder && SkillBorder.IsChecked==true)
            {
                var trial=ProfileService.Copy(root);
                trial.Members[root.Members.IndexOf(item)].ReadyBorder=true;
                if(CoordinateService.Bounds(trial) is {Width:>32768} or {Height:>32768})
                { Feedback.Text="강조 여백을 확보하려면 그룹 크기를 줄이세요."; return; }
            }
            item.ReadySound=SkillAudio.IsChecked==true ? (string)SkillSound.SelectedValue : null;
            item.ReadyBorder=SkillBorder.IsChecked==true;
            if(SkillStyles.SelectedItem is ListBoxItem {Tag:ReadyStyle style}) item.HighlightStyle=style;
        }
        item.ClickThrough = PassEdit.IsChecked == true;
        item.Label = name;
        item.Opacity = percent / 100d;
        manager.Sync();
    }

    private Target? GetTarget()
    {
        if (Targets.SelectedItem is Target target && NativeMethods.IsWindow(target.Handle) &&
            NativeMethods.GetWindowThreadProcessId(target.Handle,out uint pid) != 0 && pid == target.Pid &&
            !NativeMethods.IsIconic(target.Handle) && NativeMethods.GetClientRect(target.Handle,out var r) && r.Width>0 && r.Height>0)
            return target;
        Feedback.Text = "대상 창을 열고 새로고침한 뒤 선택하세요.";
        Targets.Focus();
        return null;
    }

    private void Reconnect(object sender,RoutedEventArgs e)
    {
        if (Selected is not [var item] || GetTarget() is not Target target) return;
        foreach (var tile in item.Tiles) target.Assign(tile);
        manager.Targets.Refresh();
        manager.Sync();
    }

    private void SelectItem(Layer item,bool reveal=true)
    {
        Rows.UnselectAll();
        Rows.SelectedItem = rows.First(r => r.Item == item);
        if (reveal) Rows.ScrollIntoView(Rows.SelectedItem);
    }

    internal RegionPickerWindow PickEffect(Target target,string title,EffectArea? area,bool gauge=false,bool party=false)
    {
        var picker=new RegionPickerWindow(target,area!=null);
        picker.ConfigureEffect(title,area,gauge,party);
        ShowPicker(picker);
        if(!exiting && picker.Result!=null && area==null) Active.GamePath=target.Path;
        return picker;
    }

    private HealthRegion? PickBossArea(Target target,BossAreaFinder finder)
    {
        var picker = new RegionPickerWindow(target,finder);
        ShowPicker(picker);
        if (exiting || picker.BossResult == null) return null;
        // Keep the capture target for OCR-only profiles without changing profiles on focus.
        Active.GamePath = target.Path;
        return picker.BossResult;
    }

    internal void ConfigureScrolling(Window window) => PointerScroll.AttachWheel(window);

    private void ShowPicker(RegionPickerWindow picker)
    {
        ConfigureScrolling(picker);
        Alerts.Boss.Stop();
        picking=true;
        manager.SetPicking(true);
        Hide();
        try { picker.ShowDialog(); }
        finally
        {
            if(!exiting) { Show(); Activate(); manager.SetPicking(false); }
            picking=false;
        }
    }

    private void Pick(object sender,RoutedEventArgs e)
    {
        if (picking || GetTarget() is not Target target) return;
        var picker = new RegionPickerWindow(target,Square.IsChecked == true);
        ShowPicker(picker);
        if (exiting || picker.Result is not RectData rect) return;
        if (NativeMethods.GetWindowThreadProcessId(target.Handle,out uint pid)==0 || pid!=target.Pid ||
            !DisplayGeometry.TryClient(target.Handle,out var client))
        {
            Feedback.Text="대상 창이 변경되어 캡처를 취소했습니다.";
            return;
        }
        var occupied=manager.VisibleBounds;
        if(NativeMethods.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(this).Handle,out var frame))
            occupied=occupied.Append(new(frame.Left,frame.Top,frame.Width,frame.Height));
        var item = new Layer
        {
            Label=CaptureName.Text,
            Opacity=Alpha.Value/100,
            SourceRect=rect,
            WindowRect=CoordinateService.NewOverlay(rect,client,occupied)
        };
        target.Assign(item);
        Square.IsChecked=picker.Square.IsChecked;
        item.Locked = false;
        item.ClickThrough = Pass.IsChecked == true;
        if(!Active.All.Any(x=>!x.IsGroup)) firstCapture=item;
        Active.AddLayer(item);
        manager.Sync();
        SelectItem(item);
    }

    private void NewGroup(object sender,RoutedEventArgs e)
    {
        var group = new Layer { IsGroup=true, Label="새 그룹", Locked=false, WindowRect=new(180,180,100,100) };
        Active.AddLayer(group);
        manager.Sync();
        SelectItem(group);
        ItemName.Focus();
        ItemName.SelectAll();
    }

    private void RemoveItems(Layer[] items)
    {
        if (MessageBox.Show(this,$"선택한 {items.Length}개 항목을 제거할까요? 그룹은 해제되고 구성 항목은 유지됩니다.",
            "항목 제거",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        manager.Remove(items);
    }

    private void ActionClick(object sender,RoutedEventArgs e)
    {
        var action = (string)((Button)sender).Tag;
        if (action is "lockAll" or "unlockAll")
        {
            foreach (var item in Active.Layers) item.Locked = action == "lockAll";
            manager.Sync();
            return;
        }
        var selected = Selected;
        if (selected.Length == 0) { Feedback.Text = "목록에서 항목을 선택하세요."; return; }
        switch (action)
        {
            case "lock":
                foreach (var item in selected.Select(manager.Root).Distinct()) item.Locked = !item.Locked;
                break;
            case "hide":
                foreach (var item in selected) item.Hidden = !item.Hidden;
                break;
            case "copy":
                foreach (var item in selected) manager.Duplicate(item);
                return;
            case "remove":
                RemoveItems(selected.Where(x => manager.Root(x) == x || !selected.Contains(manager.Root(x))).ToArray());
                return;
            case "detach":
                manager.Move(selected.Where(x => manager.Root(x) != x).ToArray(),null);
                return;
        }
        manager.Sync();
    }

}
