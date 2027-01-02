using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

internal partial class LayoutEditorWindow : Window
{
    private sealed record Choice(string Key,string Label,Layer? Layer=null)
    {
        public override string ToString()=>Label;
    }
    private sealed record Snapshot(DisplaySettings Settings,bool Legacy,string Key);

    private readonly nint clientHandle;
    private readonly GameProfile profile;
    private readonly List<Choice> choices = [new("combat","전투 알림"),new("buff","내 버프"),new("debuff","보스 디버프"),
        new("missing","미적용 디버프"),new("boost","투아림"),new("party","파티원 버프 현황"),new("halo","헤일로 패널")];
    private readonly int captureTab;
    private readonly List<Snapshot> history=[];
    private readonly DispatcherTimer replay = new();
    private LayoutInspector inspector=null!;
    private Choice current;
    private string Key=>current.Key;
    private LayoutItem Item=>Result.Get(Key);
    private bool choosing,restoring;
    private object? lastEdit;
    private long lastEditAt;
    private Layer? simulatedHidden;
    private string? playback;

    internal DisplaySettings Result { get; private set; }
    internal bool UseLegacy { get; private set; }

    internal LayoutEditorWindow(GameProfile source,nint hwnd,string selectedKey,Func<nint>? foregroundProvider=null)
    {
        clientHandle=hwnd;
        readForeground=foregroundProvider??Native.NativeMethods.GetForegroundWindow;
        Native.NativeMethods.GetWindowThreadProcessId(hwnd,out clientPid);
        // Keep source layers untouched even while simulating a disappearing middle slot.
        profile=new() { Layers=ProfileService.Copy(source.Layers), Alerts=source.Alerts };
        Result=DisplaySettings.Draft(source);
        UseLegacy=source.Display is null or {Items.Count:0};
        captureTab=choices.Count;
        choices.AddRange(profile.Layers.Select(l=>new Choice(l.Id,l.Label,l)));
        choices.AddRange(CustomChoices());
        current=choices.FirstOrDefault(c=>c.Key==selectedKey)??choices[0];

        InitializeComponent();
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        SearchBox.Visibility=choices.Count>captureTab?Visibility.Visible:Visibility.Collapsed;
        Search.TextChanged+=(_,_)=>Filter();
        Targets.DropDownOpened+=(_,_)=>TargetCoach.HideFor(profile);
        Targets.SelectionChanged+=(_,_)=>{ if(!choosing && Targets.SelectedItem is Choice c) Select(c); };
        for(int i=0;i<=captureTab;i++)
        {
            var tab=new Button {Content=i==captureTab?"캡처":choices[i].Key=="party"?"파티 현황":choices[i].Label,Margin=new Thickness(0,0,4,0),
                Padding=new Thickness(8,7,8,7),Tag=i,IsEnabled=i<captureTab || profile.Layers.Count>0};
            tab.Click+=(_,_)=>Select(choices[(int)tab.Tag]);
            if(!tab.IsEnabled) tab.ToolTip="오버레이를 만든 후 편집할 수 있습니다.";
            Tabs.Children.Add(tab);
        }
        SampleCount.ItemsSource=new[]{"0개","1개","3개 연속","최대","초과"};
        SampleCount.SelectedIndex=(int)PreviewMode.Series;
        SampleCount.SelectionChanged+=(_,_)=>Render();
        HideMiddle.Click+=(_,_)=>{ SimulateHide(); Render(); };
        Only.Click+=(_,_)=>Render();
        Inspect.Click+=(_,_)=>Render();
        CloseDetail.Click+=(_,_)=>{ Inspect.IsChecked=false; Render(); };
        RaiseBar.Click+=(_,_)=>Render();
        Light.Click+=(_,_)=>Render();
        Reduce.Click+=(_,_)=>{ Remember(); TargetCoach.ReduceMotion=Result.ReduceMotion=Reduce.IsChecked==true; UseLegacy=false; Render(); };
        Recommend.Click+=(_,_)=>Preset(false);
        Classic.Click+=(_,_)=>Preset(true);
        UndoButton.Click+=(_,_)=>Undo();
        ApplyButton.Click+=(_,_)=>
        {
            // Keep the draft open and editable if an extreme group size or a bad
            // link fails validation. Do not replace the live encounter objects.
            try
            {
                var trial=ProfileService.Copy(source);
                Result.ApplyTo(trial,UseLegacy);
                ProfileService.Validate(trial);
            }
            catch(Exception ex)
            {
                MessageBox.Show(this,ex.Message,"화면 배치 편집",MessageBoxButton.OK,MessageBoxImage.Warning);
                return;
            }
            DialogResult=true;
        };
        CancelButton.Click+=(_,_)=>Close();
        ShowRegions.Click+=(_,_)=>Render();
        ShowNameplate.Click+=(_,_)=>Render();
        LiveButton.Click+=(_,_)=>SetLive(live==null);
        PlayAll.Click+=(_,_)=>Play("*");
        PlayOne.Click+=(_,_)=>Play(Key);
        replay.Tick+=(_,_)=>AdvancePlayback(playbackClock.ElapsedMilliseconds);
        PreviewMouseLeftButtonDown+=PointerScroll.KeepPosition;
        PreviewKeyDown+=EditorKey;
        Closing+=ConfirmClose;
        Closed+=(_,_)=>{ StopPlayback(); StopLive(); };
        Stage.MouseLeftButtonDown+=BeginDrag;
        Stage.MouseMove+=Drag;
        Stage.MouseLeftButtonUp+=(_,_)=>EndDrag(false);
        Stage.LostMouseCapture+=(_,_)=>EndDrag(false);
        Loaded+=(_,_)=>
        {
            ReadClient();
            if(UseLegacy) LegacyEntries();
            Select(current);
            if(visibleGame && Native.NativeMethods.IsWindowVisible(clientHandle)) SetLive(true);
            else Stage.Focus();
        };
    }

    private void Filter()
    {
        choosing=true;
        var query=Search.Text.Trim();
        SearchLabel.Visibility=Search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        Targets.ItemsSource=choices.Where(c=>c.Label.Contains(query,StringComparison.OrdinalIgnoreCase)).ToList();
        Targets.SelectedItem=current;
        if(Search.IsKeyboardFocused)
        {
            Targets.IsDropDownOpen=Targets.Items.Count>0 && query!="";
            Search.Focus();
            if(Targets.Items.Count==0) Status.Text="일치하는 대상이 없습니다.";
            else if(inspector!=null) UpdateStatus();
        }
        choosing=false;
    }

    private void Select(Choice selection)
    {
        if(current!=selection && TargetCoach.IsVisible) TargetCoach.HideFor(profile);
        lastEdit=null;
        current=selection;
        Search.Clear();
        Filter();
        foreach(Button tab in Tabs.Children)
        {
            bool selected=(int)tab.Tag==(current.Layer!=null ? captureTab : choices.FindIndex(c=>c.Key==Result.Kind(Key)));
            tab.SetResourceReference(BackgroundProperty,selected?"Selection":"Control");
            tab.SetResourceReference(ForegroundProperty,selected?"AccentText":"Ink");
        }
        HideMiddle.IsEnabled=selection.Layer is { IsGroup:true,Members.Count:>1 };
        Inspect.IsEnabled=selection.Layer==null && !DisplaySettings.Persistent(Key);
        if(!Inspect.IsEnabled) Inspect.IsChecked=false;
        PlayOne.IsEnabled=selection.Layer==null;
        SimulateHide();
        Reduce.IsChecked=Result.ReduceMotion;
        TargetCoach.ReduceMotion=Result.ReduceMotion;
        restoring=true;
        try
        {
            inspector=new LayoutInspector(profile,Result.Kind(Key),Item,item=>
            {
                if(current==selection) UpdateItem(item);
            });
            if(selection.Layer==null && !DisplaySettings.Hud(Key)) GroupActions();
            InspectorView.Content=inspector;
            InspectorView.ScrollToTop();
        }
        finally {restoring=false;}
        Render();
    }

    private void SimulateHide()
    {
        if(simulatedHidden!=null) simulatedHidden.Hidden=false;
        simulatedHidden=null;
        if(HideMiddle.IsEnabled && HideMiddle.IsChecked==true && current.Layer is {} layer)
        {
            var visible=layer.Members.Where(m=>!m.Hidden).ToArray();
            if(visible.Length>0) (simulatedHidden=visible[visible.Length/2]).Hidden=true;
        }
    }

    private void ShowValues()
    {
        restoring=true;
        try { inspector.Update(Item); }
        finally { restoring=false; }
    }

    private void UpdateItem(LayoutItem next)
    {
        if(restoring || next==Item) return;
        var p=next.Place;
        string target=p.Target;
        HashSet<string> path=[Key];
        while(Result.Items.TryGetValue(target,out var other))
        {
            if(!path.Add(target))
            {
                ShowValues();
                Status.Text="서로를 따라가는 연결은 만들 수 없습니다.";
                return;
            }
            target=other.Place.Target;
        }
        var old=Item.Place;
        bool rebase=p.Target!=old.Target || p.Self!=old.Self || p.Anchor!=old.Anchor;
        if(p.Target=="boss" && old.Target!="boss" && bar==null)
            next=next with {Place=new("boss",Pin.Right,Pin.Left,14,0)};
        else if(rebase && rects.TryGetValue(Key,out var rect))
            next=At(next,rect,rect.X,rect.Y);
        Remember(rebase ? null : Keyboard.FocusedElement is TextBox or Slider ? Keyboard.FocusedElement : Mouse.Captured);
        Result.Items[Key]=next;
        if(current.Layer==null && !DisplaySettings.Hud(Key)) UseLegacy=false;
        if(rebase) ShowValues();
        Render();
    }

    private void LegacyEntries()
    {
        for(int i=0;i<3;i++)
        {
            Result.Items[choices[i].Key]=new LayoutItem
            {
                Place=new("client",Pin.Top,Pin.Top,0,(client.Height/7+i*(CoordinateService.Pixels(122,dpi)+8))/dpi),
                Limit=i==0 ? 1 : 3,
                Style=new NoticeStyle {Duration=i==0 ? 3800 : 3200,FontSize=22,IconSize=48,Shadow=false}
            };
        }
    }

    private void Preset(bool legacy)
    {
        if(legacy && (Result.Overrides.Count>0 || Result.Groups.Count>0) &&
            MessageBox.Show(this,"클래식 카드 배치로 전환하면 추가한 표시 그룹과 개별 스타일도 초기화됩니다. 계속할까요?",
                "클래식 카드 배치",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
        Remember();
        var preset=DisplaySettings.Recommended();
        if(!legacy)
            foreach(var key in DisplaySettings.Kinds.Append("missing").Append("boost").Append("party").Append("halo"))
                Result.Items[key]=preset.Get(key);
        UseLegacy=legacy;
        if(legacy)
        {
            LegacyEntries();
            Result.Overrides.Clear();
            Result.Groups.Clear();
            Result.Routes.Clear();
            RefreshGroups();
        }
        Result.ReduceMotion=preset.ReduceMotion;
        Select(current.Layer==null && choices.Contains(current)?current:choices[0]);
    }

    private void Remember(object? edit=null)
    {
        long now=Environment.TickCount64;
        if(edit==null || lastEdit!=edit || now-lastEditAt>700)
        {
            if(history.Count>=80) history.RemoveAt(0);
            history.Add(new(Result.Copy(),UseLegacy,Key));
        }
        lastEdit=edit;
        lastEditAt=now;
        UndoButton.IsEnabled=true;
    }

    private void Undo()
    {
        if(history.Count==0) return;
        var previous=history[^1];
        history.RemoveAt(history.Count-1);
        UndoButton.IsEnabled=history.Count>0;
        lastEdit=null;
        Result=previous.Settings;
        RefreshGroups();
        UseLegacy=previous.Legacy;
        Select(choices.First(c=>c.Key==previous.Key));
    }

    private void ConfirmClose(object? sender,CancelEventArgs e)
    {
        if(DialogResult==true || history.Count==0) return;
        e.Cancel=MessageBox.Show(this,"변경 사항을 적용하지 않고 닫을까요?","화면 배치 편집",
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes;
    }

    private void EditorKey(object sender,KeyEventArgs e)
    {
        if(e.Key==System.Windows.Input.Key.Escape)
        {
            e.Handled=true;
            if(playback!=null) Render();
            else if(drag!=null) EndDrag(true);
            else if(live!=null) SetLive(false);
            else if(Inspect.IsChecked==true){ Inspect.IsChecked=false; Render(); }
            else Close();
            return;
        }
        if(drag!=null || Keyboard.FocusedElement is TextBox or ComboBox) return;
        if(e.Key==System.Windows.Input.Key.Z && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled=true;
            Undo();
            return;
        }
        if(Keyboard.FocusedElement is Slider) return;
        int step=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?10:1;
        if(e.Key==System.Windows.Input.Key.Tab && Stage.IsKeyboardFocusWithin)
        {
            e.Handled=true;
            Select(choices[(choices.IndexOf(current)+(step==10?-1:1)+choices.Count)%choices.Count]);
        }
        int dx=e.Key==System.Windows.Input.Key.Left?-step:e.Key==System.Windows.Input.Key.Right?step:0;
        int dy=e.Key==System.Windows.Input.Key.Up?-step:e.Key==System.Windows.Input.Key.Down?step:0;
        if((dx|dy)==0 || Item.Locked || !rects.TryGetValue(Key,out var r)) return;
        e.Handled=true;
        Remember(Stage);
        Move(Item,r,r.X+CoordinateService.Pixels(dx,dpi),r.Y+CoordinateService.Pixels(dy,dpi));
    }
}
