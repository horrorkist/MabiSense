using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    private readonly Library library;
    private readonly OverlayManager manager;
    private readonly ObservableCollection<LayerRow> rows = new();
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(750) };
    private Forms.NotifyIcon? tray;
    private bool loading, dirty, exiting, picking;
    private Point start;
    private Layer? dragged;
    private GameProfile Active => library.Current;
    private Layer[] Selected => Rows.SelectedItems.Cast<LayerRow>().Select(r => r.Item).ToArray();

    // Keep reading existing v0.6 and v0.7 profiles after the display-name change.
    public MainWindow() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"GameOverlayCapture"),true) {}

    public MainWindow(string directory,bool useTray,Func<nint>? foregroundProvider=null)
    {
        InitializeComponent();
        Width = Math.Min(Width,SystemParameters.WorkArea.Width);
        Height = Math.Min(Height,SystemParameters.WorkArea.Height);
        store = new(directory,System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX);
        library = store.Load();
        manager = new(library,foregroundProvider);
        manager.Changed += () => { UpdateRows(); MarkDirty(); };
        manager.StatusChanged += (item,status) =>
        {
            foreach (var row in rows.Where(r => r.Root == item)) row.Refresh();
        };
        manager.Removal += item => RemoveItems([item]);
        manager.Targets.GameFocused += path =>
        {
            if (picking || !IsEnabled || !library.AutoSwitch) return;
            int index = library.Profiles.FindIndex(p => string.Equals(p.GamePath,path,StringComparison.OrdinalIgnoreCase));
            if (index >= 0 && index != library.Selected) SwitchTo(index);
        };
        Rows.ItemsSource = rows;
        saveTimer.Tick += (_,_) => Save();
        Auto.IsChecked = library.AutoSave;
        Switch.IsChecked = library.AutoSwitch;
        HideInactive.IsChecked = library.HideInactive;
        Storage.Text = store.FileName;
        RefreshTargets(this,new());
        UpdateProfiles();
        UpdateRows();
        Feedback.Text = store.Notice ?? "준비됨";
        if (useTray)
        {
            Application.Current.SessionEnding += (_,_) => { if (library.AutoSave && dirty) Save(); };
            Startup.IsChecked = AutoStartManager.IsEnabled();
            SetupTray();
            StateChanged += (_,_) => { if (WindowState == WindowState.Minimized) Hide(); };
            Closing += (_,e) => { if (!exiting) { e.Cancel = true; Hide(); } };
        }
        Closed += (_,_) => Cleanup();
    }

    private void SetupTray()
    {
        using var stream = Application.GetResourceStream(new Uri("assets/MabiSense.ico",UriKind.Relative)).Stream;
        tray = new() { Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize), Text=Title, Visible=true, ContextMenuStrip=new() };
        void Open() { ShowInTaskbar=true; Show(); WindowState=WindowState.Normal; Activate(); }
        tray.DoubleClick += (_,_) => Open();
        tray.ContextMenuStrip.Items.Add("열기",null,(_,_) => Open());
        tray.ContextMenuStrip.Items.Add("완전히 종료",null,(_,_) =>
        {
            if (dirty)
            {
                var choice = library.AutoSave ? MessageBoxResult.Yes :
                    MessageBox.Show("변경한 프로필을 저장하고 종료할까요?","MabiSense",MessageBoxButton.YesNoCancel);
                if (choice == MessageBoxResult.Cancel) return;
                if (choice == MessageBoxResult.Yes && !Save())
                {
                    Open();
                    if (MessageBox.Show(Feedback.Text + "\n저장하지 않고 종료할까요?","저장 실패",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                }
            }
            exiting = true;
            Cleanup();
            Application.Current.Shutdown();
        });
    }

    private void Cleanup()
    {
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
        library.AutoSwitch = Switch.IsChecked == true;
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

    private void RefreshTargets(object sender,RoutedEventArgs e)
    {
        var list = TargetWindowService.ListWindows();
        foreach (var box in new[]{Targets,Games})
        {
            var last = box.SelectedItem as Target;
            box.ItemsSource = list;
            box.SelectedItem = list.FirstOrDefault(w => w.Handle == last?.Handle && w.Pid == last.Pid);
        }
        manager.Targets.Refresh();
    }

    private void Navigate(object sender,RoutedEventArgs e)
    {
        bool open = Workspace.Visibility == Visibility.Visible;
        Workspace.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        Settings.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        Manage.Content = open ? "← 오버레이" : "프로필 및 설정";
        if (open) { RefreshTargets(sender,e); Games.SelectedItem = Targets.SelectedItem; }
    }

    private void UpdateProfiles()
    {
        loading = true;
        Profiles.ItemsSource = null;
        Profiles.ItemsSource = library.Profiles;
        Profiles.SelectedIndex = library.Selected;
        ProfileName.Text = Active.Name;
        Linked.Text = Active.GamePath.Length == 0 ? "연결된 게임 없음" : Active.GamePath;
        loading = false;
    }

    private void ProfileSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!loading && Profiles.SelectedIndex >= 0) SwitchTo(Profiles.SelectedIndex);
    }

    private void SwitchTo(int index)
    {
        library.Selected = index;
        UpdateProfiles();
        manager.Sync();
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
                GameProfile profile = new() { Name = "새 프로필" };
                if (action == "copy")
                {
                    profile = ProfileService.Copy(Active);
                    profile.Name += " 복사본";
                }
                if (action == "import")
                {
                    var file = new Microsoft.Win32.OpenFileDialog { Filter="JSON|*.json" };
                    if (file.ShowDialog(this) != true) return;
                    profile = store.ReadProfile(file.FileName);
                }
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
            if (action == "unlink") Active.GamePath = "";
            if (action == "link")
            {
                if (Games.SelectedItem is not Target { Path.Length: > 0 } game)
                    throw new InvalidOperationException("실행 경로를 확인할 수 있는 게임을 선택하세요.");
                if (library.Profiles.Any(p => p != Active && string.Equals(p.GamePath,game.Path,StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("이미 다른 프로필에 연결된 게임입니다. 기존 연결을 해제하세요.");
                Active.GamePath = game.Path;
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
        Relink.Visibility = manager.Root(item) == item && item.Source != null ? Visibility.Visible : Visibility.Collapsed;
        Columns.Text = item.Columns.ToString();
        SizeInput.Text = item.CellSize.ToString();
        Gap.Text = item.Gap.ToString();
    }

    private void Edit(object sender,RoutedEventArgs e)
    {
        if (Selected is not [var item]) return;
        if (ItemName.Text.Trim() == "" || !int.TryParse(Percent.Text,out int percent) || percent is < 0 or > 100)
        { Feedback.Text = "이름과 0~100 사이의 불투명도를 입력하세요."; return; }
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
        item.ClickThrough = PassEdit.IsChecked == true;
        item.Label = ItemName.Text.Trim();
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

    private void SelectItem(Layer item)
    {
        Rows.UnselectAll();
        Rows.SelectedItem = rows.First(r => r.Item == item);
        Rows.ScrollIntoView(Rows.SelectedItem);
    }

    private void Pick(object sender,RoutedEventArgs e)
    {
        if (picking || GetTarget() is not Target target) return;
        var picker = new RegionPickerWindow(target,Square.IsChecked == true);
        picking=true;
        manager.SetPicking(true);
        Hide();
        try { picker.ShowDialog(); }
        finally
        {
            // Keep automatic profile switching suspended until the target selection is committed.
            if(!exiting) { Show(); Activate(); manager.SetPicking(false); }
            picking=false;
        }
        if (exiting || picker.Result is not RectData rect) return;
        POINT origin=new();
        if (NativeMethods.GetWindowThreadProcessId(target.Handle,out uint pid)==0 || pid!=target.Pid ||
            !NativeMethods.ClientToScreen(target.Handle,ref origin))
        {
            Feedback.Text="대상 창이 변경되어 캡처를 취소했습니다.";
            return;
        }
        var item = new Layer
        {
            Label=CaptureName.Text.Trim() == "" ? "오버레이" : CaptureName.Text.Trim(),
            Opacity=Alpha.Value/100,
            SourceRect=rect,
            WindowRect=rect with { X=origin.X+rect.X, Y=origin.Y+rect.Y }
        };
        target.Assign(item);
        Square.IsChecked=picker.Square.IsChecked;
        item.Locked = false;
        item.ClickThrough = Pass.IsChecked == true;
        Active.Layers.Add(item);
        manager.Sync();
        SelectItem(item);
    }

    private void NewGroup(object sender,RoutedEventArgs e)
    {
        var group = new Layer { IsGroup=true, Label="새 그룹", Locked=false, WindowRect=new(180,180,100,100) };
        Active.Layers.Add(group);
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

    private Layer? At(object source) =>
        source is DependencyObject d && ItemsControl.ContainerFromElement(Rows,d) is ListBoxItem { DataContext: LayerRow r } ? r.Item : null;

    private void DragStart(object sender,MouseButtonEventArgs e)
    {
        start = e.GetPosition(Rows);
        dragged = At(e.OriginalSource);
    }

    private void Drag(object sender,MouseEventArgs e)
    {
        if (dragged == null || e.LeftButton != MouseButtonState.Pressed ||
            (e.GetPosition(Rows)-start).Length < SystemParameters.MinimumHorizontalDragDistance) return;
        var selection = Selected.ToHashSet();
        var items = selection.Contains(dragged) ? rows.Select(r=>r.Item).Where(selection.Contains).ToArray() : [dragged];
        dragged = null;
        DragDrop.DoDragDrop(Rows,items,DragDropEffects.Move);
    }

    private void Dropped(object sender,DragEventArgs e)
    {
        if (e.Data.GetData(typeof(Layer[])) is not Layer[] items || items.Any(x => !Active.All.Contains(x))) return;
        var target = At(e.OriginalSource);
        Layer? group = target == null || items.Any(x => x.IsGroup) ? null : manager.Root(target);
        if (group?.IsGroup != true) group = null;
        if (items.Any(i => i.IsGroup) && items.Any(i => manager.Root(i) != i))
        { Feedback.Text = "그룹과 그룹 구성 항목은 따로 이동하세요."; return; }
        try { manager.Move(items,group,target == group ? null : target); }
        catch (Exception ex) { Feedback.Text = ex.Message; }
    }
}
