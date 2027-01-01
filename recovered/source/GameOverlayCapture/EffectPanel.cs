using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class EffectPanel : UserControl
{
    private sealed class Row(EffectRule rule,string sound) : INotifyPropertyChanged
    {
        public EffectRule Rule=>rule;
        public string NameHint=>EffectCatalog.Lookup(rule) is {Boss:false} entry && entry.Name!=rule.Name
            ? $"{rule.Name}\n게임 내 이름  ·  {entry.Name}" : rule.Name;
        public string Summary=>rule.Arcana==null ? rule.Condition+"  ·  "+sound :
            string.Join("  ·  ",new[]{rule.Arcana,EffectCatalog.Lookup(rule)?.Duration,rule.Condition,sound}.Where(s=>s!=null));
        public string Status {get;private set;}=rule.Alert.Enabled?"대기":"꺼짐";
        public string Detail {get;private set;}="";
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Show(string status,string detail="")
        {
            if(status==Status && detail==Detail) return;
            Status=status; Detail=detail;
            PropertyChanged?.Invoke(this,new(null));
        }
    }

    private readonly Dictionary<EffectRule,EffectTracker> trackers=new();
    internal bool Editing {get;set;}
    private bool boost=>Groups.SelectedItem==BoostPage;
    private bool party=>Groups.SelectedItem==PartyPage;
    internal string DisplayKey=>party?"party":boost?"boost":boss?"debuff":"buff";
    private Row[] rows=[];
    private AlertSettings settings=null!;
    private BossPanel host=null!;
    private Action changed=null!,stopPreview=null!;
    private SoundCatalog catalog=null!;
    private PatternAlertWindow? editor;
    private List<AlertSound> sounds=[];
    private bool boss=>Groups.SelectedItem==DebuffPage;
    private MainWindow Main=>(MainWindow)Window.GetWindow(this);
    private EffectGroup Group=>boss ? settings.Debuffs : settings.Buffs;
    private EffectArea? Area=>boss ? settings.DebuffArea : settings.CurrentBuffs;

    public EffectPanel()
    {
        InitializeComponent();
        AreaMenu.Attach(Pick,PickArea);
        AreaMenu.Attach(PartyPick,PickPartyArea);
        AreaMenu.Attach(BoostPick,PickBoost);
        BoostWindow.Click+=(_,_)=>SelectWindow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        foreach(string label in EffectCatalog.Arcanas.Prepend(""))
        {
            var option=new RadioButton {Tag=label,Content=label};
            option.Click+=ToggleArcana;
            ArcanaOptions.Children.Add(option);
        }
        IsVisibleChanged+=(_,_)=> { if(IsVisible && settings!=null) OpenGroup(); };
    }
    internal void Initialize(BossPanel monitor,SoundCatalog library,Action dirty,Action stop)
    {
        host=monitor;
        catalog=library;
        changed=dirty;
        stopPreview=stop;
        host.Effects=this;
    }

    internal void UseProfile(AlertSettings profile)
    {
        if(settings==profile) return;
        settings=profile;
        boostTracker=new();
        Stop();
        if(IsVisible) OpenGroup();
    }

    private void GroupChanged(object sender,SelectionChangedEventArgs e)
    {
        if(settings!=null && Groups.SelectedItem!=null) OpenGroup();
    }

    private void OpenGroup()
    {
        BoostPanel.Visibility=boost?Visibility.Visible:Visibility.Collapsed;
        PartyPanel.Visibility=party?Visibility.Visible:Visibility.Collapsed;
        EffectBody.Visibility=boost || party?Visibility.Collapsed:Visibility.Visible;
        MissingOptions.Visibility=boss?Visibility.Visible:Visibility.Collapsed;
        BoostFeedback.Text="";
        FilterBox.Clear();
        RuleScroll.ScrollToTop();
        Add.Content=boss?"＋ 디버프 추가":"＋ 버프 추가";
        Heading.Text=boss?"보스 디버프":"내 버프";
        Help.ToolTip=boss?"보스 이름과 체력이 보이면 체력바 위의 디버프를 감지합니다.\n던전 패턴 알람을 꺼도 동작합니다.":
            "버프 목록 창을 펼쳐 두세요. 같은 아이콘은 옆의 이름으로 구분합니다.\n직접 지정할 때는 이름과 남은 시간까지 포함하세요.";
        Feedback.Text="";
        RefreshRows();
    }

    private AlertSound? ResolveSound(EffectRule rule,bool debuff)
    {
        var id=rule.Alert.Sound??SoundCatalog.EffectDefault(debuff,sounds,rule.When);
        return sounds.Find(s=>s.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
    }

    private string SoundName(EffectRule rule)=>rule.Alert.Sound==PatternAlert.Silent ? "소리 없음" :
        ResolveSound(rule,boss)?.Title??"파일 없음";

    private void ToggleArcana(object sender,RoutedEventArgs e)
    {
        if(boss || settings==null) return;
        var group=settings.Buffs;
        if(sender==CommonBuffs) group.IncludeCommon=CommonBuffs.IsChecked==true;
        else if(sender is RadioButton {Tag:string name,IsChecked:true} && group.SelectedArcana!=name)
            group.SelectedArcana=name;
        else return;
        FilterBox.Clear();
        RuleScroll.ScrollToTop();
        SaveChanges();
        Feedback.Text=sender!=CommonBuffs && group.SelectedArcana is {Length:>0} label && !group.Rules.Any(r=>r.Arcana==label)
            ? $"{label}에 등록된 버프가 없습니다. 버프 설정에서 분류를 지정하세요." : "";
    }

    private void RefreshRows()
    {
        static void ShowGroup(TextBlock label,EffectGroup group)
        {
            var selected=group.SelectedRules.ToArray();
            label.Text=group.Rules.Count==0 ? "미등록" : !group.Enabled ? "끔" :
                $"켬  ·  {selected.Count(r=>r.Alert.Enabled)}/{selected.Length}";
            label.SetResourceReference(ForegroundProperty,group.Active?"Accent":"Muted");
        }
        ShowGroup(BuffStatus,settings.Buffs);
        ShowGroup(DebuffStatus,settings.Debuffs);
        Enable.IsChecked=Group.Enabled;
        ShowMissing.IsChecked=settings.ShowMissingDebuffs;
        RefreshBoost();
        RefreshParty();
        ArcanaPanel.Visibility=boss || boost || party?Visibility.Collapsed:Visibility.Visible;
        if(!boss)
        {
            var buffs=settings.Buffs;
            CommonBuffs.Content=$"{EffectCatalog.Common}  ·  {buffs.Rules.Count(r=>r.Arcana==null)}";
            CommonBuffs.IsChecked=buffs.IncludeCommon;
            foreach(RadioButton option in ArcanaOptions.Children)
            {
                string label=(string)option.Tag;
                option.Content=label=="" ? "선택 안 함" : $"{label}  ·  {buffs.Rules.Count(r=>r.Arcana==label)}";
                option.IsChecked=label==(buffs.SelectedArcana??"");
            }
        }
        rows=Group.SelectedRules.OrderBy(r=>r.Arcana==null ? int.MaxValue : Array.IndexOf(EffectCatalog.Arcanas,r.Arcana))
            .Select(r=>new Row(r,SoundName(r))).ToArray();
        FilterRows();
        UpdateTarget();
    }

    private void FilterChanged(object sender,TextChangedEventArgs e)
    {
        if(settings==null) return;
        FilterRows();
        RuleScroll.ScrollToTop();
    }

    private void FilterRows()
    {
        string key=FilterBox.Text.Replace(" ","");
        FilterPrompt.Visibility=key.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        var visible=rows;
        if(key.Length>0)
        {
            var matches=EffectCatalog.All.Where(e=>e.Boss==boss && e.Matches(key)).ToArray();
            visible=rows.Where(r=>r.Rule.Name.Replace(" ","").Contains(key,StringComparison.OrdinalIgnoreCase) ||
                (r.Rule.Arcana??EffectCatalog.Common).Replace(" ","").Contains(key,StringComparison.OrdinalIgnoreCase) ||
                (r.Rule.Arcana!=null && key=="아르카나") ||
                matches.Any(e=>EffectCatalog.SameEffect(r.Rule,e.Rule,boss))).ToArray();
        }
        Rows.ItemsSource=visible;
        BatchSound.IsEnabled=visible.Length>0;
        Count.Text=key.Length>0 ? $"{visible.Length}/{rows.Length}개" :
            Group.Rules.Count==EffectGroup.MaxRules ? $"{rows.Length}개 (등록 한도)" : $"{rows.Length}개";
        Empty.Visibility=visible.Length==0 ? Visibility.Visible:Visibility.Collapsed;
        Step.Text=key.Length>0 ? "검색 결과가 없습니다" : !boss && Group.Rules.Count>0 ?
            "선택한 분류에 버프가 없습니다" : "아직 등록한 효과가 없습니다";
        EmptyHint.Text=key.Length>0 ? "다른 이름으로 검색하거나 검색어를 지워 보세요." : !boss ? "왼쪽에서 감지할 버프를 선택하거나 버프를 추가하세요." : "효과 이름을 검색하거나 게임 화면에서 직접 캡처하세요.";
    }

    internal void SetSounds(List<AlertSound> list)
    {
        sounds=list;
        if(IsVisible && settings!=null) RefreshRows();
    }

    internal void UpdateTarget()
    {
        if(settings==null || Visibility!=Visibility.Visible) return;
        var target=host.GameTarget;
        if(boost) { UpdateBoostTarget(target);return; }
        if(party) { UpdatePartyTarget(target);return; }
        var area=Area;
        bool minimized=target!=null && NativeMethods.IsIconic(target.Handle);
        bool ready=target!=null && !minimized && NativeMethods.GetClientRect(target.Handle,out var client) &&
            area!=null && area.Width==client.Width && area.Height==client.Height;
        SelectWindow.Visibility=target==null?Visibility.Visible:Visibility.Collapsed;
        AutoArea.Content=Group.Area==null ? "다시 탐색" : "자동 복원";
        AutoArea.IsEnabled=Group.Area!=null || target!=null;
        Pick.IsEnabled=target!=null && !minimized;
        AreaText.Text=ready && area!=null ?
            $"{(Group.Area==area?"직접 지정":"자동 감지")}   ·   {area.Box.Width} × {area.Box.Height} px" :
            boss ? "체력바 위 자동 감지" : "버프 목록 자동 감지";
        AreaText.ToolTip=ready && area!=null ? $"X {area.Box.X}   Y {area.Box.Y}" : null;
        Add.IsEnabled=Group.Rules.Count<EffectGroup.MaxRules;
        CaptureIcon.IsEnabled=ready && Group.Rules.Count<EffectGroup.MaxRules;
        Monitor.Text=target==null?"대상 창 연결 대기":minimized?"창 복원 대기":
            !Group.Enabled?"알람 꺼짐":!Group.Active?"켜진 아이콘 없음":
            !host.Running?"감지 대기":ready?"아이콘 감지 중":"자동 탐색 중";
        Monitor.Visibility=Visibility.Visible;
    }

    private void SaveChanges()
    {
        changed();
        host.Stop();
        RefreshRows();
        host.RefreshRule();
    }

    private void ToggleGroup(object sender,RoutedEventArgs e)
    {
        Group.Enabled=Enable.IsChecked==true;
        SaveChanges();
    }

    private void ResetArea(object sender,RoutedEventArgs e)
    {
        Group.Area=null;
        SaveChanges();
    }

    private void PickArea(object sender,RoutedEventArgs e)
    {
        if(host.GameTarget is not {} target) return;
        var picker=Main.PickEffect(target,Heading.Text,null);
        if(picker.SelectedArea is not {} area) return;
        if(!area.Valid) { Feedback.Text="목록의 테두리에 맞춰 더 작은 영역을 선택하세요.";return; }
        Group.Area=area;
        Feedback.Text=Group.Rules.Count==0 ? "영역을 저장했습니다. 감지할 효과를 추가하세요." : Group.Enabled ? "" : "영역을 저장했습니다. 상단 스위치로 감지를 켜세요.";
        SaveChanges();
    }

    private void Register(object sender,RoutedEventArgs e)
    {
        if(Group.Rules.Count>=EffectGroup.MaxRules) return;
        var group=Group;
        try
        {
            var picker=new EffectCatalogWindow(boss,group.Rules){Owner=Main};
            Main.ConfigureScrolling(picker);
            if(picker.ShowDialog()==true && picker.Result is {} rule && group==Group)
                Configure(rule,true);
        }
        catch(Exception ex) { Feedback.Text="아이콘 목록을 열지 못했습니다 · "+ex.Message; }
    }

    private void CaptureEffect(object sender,RoutedEventArgs e)
    {
        if(!CaptureIcon.IsEnabled || host.GameTarget is not {} target || Area is not {} area || Group.Rules.Count>=EffectGroup.MaxRules) return;
        var picker=Main.PickEffect(target,Heading.Text,area);
        if(picker.SelectedIcon is not {} icon) return;
        int w=icon.PixelWidth,h=icon.PixelHeight;
        var pixels=new byte[w*h*4];
        icon.CopyPixels(pixels,w*4,0);
        var light=Enumerable.Range(0,w*h).Select(i=>(pixels[4*i]+pixels[4*i+1]+pixels[4*i+2])/3);
        if(light.Max()-light.Min()<32)
        { Feedback.Text="아이콘의 색상 차이가 부족합니다. 그림 전체를 다시 선택하세요.";return; }
        var captured=new EffectRule("",w,h,pixels,new());
        if(!boss)
        {
            // A captured icon can be shared by multiple effects. Keep the typed
            // in-game name editable even when the picture suggests a skill.
            var suggested=EffectCatalog.ArcanaMatch(captured)?.Rule;
            Configure(captured with {Name=suggested?.Name??"",Arcana=suggested?.Arcana,
                Timing=suggested?.When??EffectCatalog.Recommend(captured,false)},true);
            return;
        }
        if(Group.Rules.FirstOrDefault(r=>EffectScan.SameIcon(r,captured)) is {} existing)
        {
            Feedback.Text=Group.Includes(existing) ? $"이미 등록한 효과입니다 · {existing.Name}" :
                $"이미 등록한 효과입니다. 왼쪽에서 {existing.Arcana??EffectCatalog.Common} 항목을 켜세요.";
            return;
        }
        int number=1;
        string name;
        do { name="디버프 "+number++; } while(Group.Rules.Any(r=>r.Name==name));
        Configure(captured with {Name=name,Timing=EffectCatalog.Recommend(captured,boss)},true);
    }

    private void ToggleRule(object sender,RoutedEventArgs e)
    {
        if(sender is not CheckBox {DataContext:Row row} box) return;
        int i=Group.Rules.IndexOf(row.Rule);
        Group.Rules[i]=row.Rule with {Alert=row.Rule.Alert with {Enabled=box.IsChecked==true}};
        SaveChanges();
    }

    private void Edit(object sender,RoutedEventArgs e)=>Configure(((Row)((Button)sender).DataContext).Rule,false);

    private void EditSounds(object sender,RoutedEventArgs e)
    {
        var profile=settings;
        var group=Group;
        stopPreview();
        try
        {
            sounds=catalog.Scan();
            var targets=Rows.Items.Cast<Row>().Select(r=>
                PatternAlertWindow.SoundTarget.ForEffect(group,r.Rule,SoundName(r.Rule),SoundCatalog.EffectDefault(boss,sounds,r.Rule.When))).ToArray();
            if(targets.Length==0) return;
            var dialog=new PatternAlertWindow(Heading.Text,targets,settings.Volume,sounds,
                SoundCatalog.EffectDefault(boss,sounds),"기본 알람음"){Owner=Main};
            Main.ConfigureScrolling(dialog);
            editor=dialog;
            if(dialog.ShowDialog()!=true || settings!=profile || group!=Group) return;
            int count=dialog.CommitSounds();
            SaveChanges();
            Feedback.Text=$"{count}개 항목의 알람음을 변경했습니다.";
        }
        catch(Exception ex) { Feedback.Text="알람음 변경 실패 · "+ex.Message; }
        finally { editor=null; }
    }

    private void Configure(EffectRule rule,bool adding)
    {
        var profile=settings;
        var group=Group;
        stopPreview();
        try
        {
            sounds=catalog.Scan();
            if(adding) rule=rule with {Id=Guid.NewGuid().ToString("N")};
            var dialog=new PatternAlertWindow(rule,boss,settings.Volume,sounds){Owner=Main,RegisteredEffects=group.Rules};
            dialog.ConfigureDisplay(host.DisplayProfile,DisplayKey,rule.Id);
            Main.ConfigureScrolling(dialog);
            editor=dialog;
            if(dialog.ShowDialog()!=true || dialog.EffectResult is not {} edited || settings!=profile) return;
            dialog.CommitDisplay();
            if(adding)
            {
                if(group.Rules.Count==0 && edited.Alert.Enabled) group.Enabled=true;
                group.Rules.Add(edited);
                FilterBox.Clear();
            }
            else group.Rules[group.Rules.IndexOf(rule)]=edited;
            Feedback.Text=!group.Includes(edited) ? $"저장했습니다. 왼쪽에서 {edited.Arcana??EffectCatalog.Common} 항목을 선택하면 감지합니다." :
                group.Enabled ? "" : "상단 스위치로 감지를 켜세요.";
            SaveChanges();
        }
        catch(Exception ex) { Feedback.Text="아이콘 설정 실패 · "+ex.Message; }
        finally {editor=null;}
    }

    private void Delete(object sender,RoutedEventArgs e)
    {
        var row=(Row)((Button)sender).DataContext;
        if(MessageBox.Show(Main,$"‘{row.Rule.Name}’ 아이콘과 알람 설정을 삭제할까요?",Heading.Text,MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
        Group.Rules.Remove(row.Rule);
        host.DisplayProfile.Display?.Overrides.Remove(row.Rule.Id);
        host.DisplayProfile.Display?.Routes.Remove(row.Rule.Id);
        SaveChanges();
    }

    private void Test(object sender,RoutedEventArgs e)
    {
        var rule=((Row)((Button)sender).DataContext).Rule;
        var handle=host.GameTarget is {} t && NativeMethods.IsWindowVisible(t.Handle) && !NativeMethods.IsIconic(t.Handle) ?
            t.Handle:new WindowInteropHelper(Main).Handle;
        Notify(handle,rule,boss,true);
    }

    internal void Receive(BossReading reading,Target target)
    {
        if(reading.Effects==null) { Pause();return; }
        if(settings.ScanTuairim) ReadBoost(reading,target);
        if(settings.Party.Enabled) ReadParty(reading,target);
        var missing=new List<EffectRule>();
        foreach(var sample in reading.Effects.OrderByDescending(s=>s.Boss))
        {
            if(!trackers.TryGetValue(sample.Rule,out var tracker)) trackers[sample.Rule]=tracker=new();
            bool fire=tracker.Observe(sample,reading.SampledAt??Environment.TickCount64);
            if(sample.Boss && sample.Rule.Alert.Enabled && tracker.Present==false && sample.Present!=null &&
                reading.BossName!=null && reading.Percent>0) missing.Add(sample.Rule);
            if(!boost && !party && sample.Boss==boss && Visibility==Visibility.Visible)
            {
                var row=rows.FirstOrDefault(r=>r.Rule==sample.Rule);
                row?.Show(sample.Present==null ? sample.State : tracker.Present==sample.Present ?
                    sample.Present==true ? sample.Rule.When==EffectTiming.Expiry ? sample.TimeLabel : "적용 중" : "없음":"확인 중",sample.Score>0?$"유사도 {sample.Score}%":sample.State);
            }
            if(fire && reading.Foreground && host.Notices.IsForeground(target.Handle))
            {
                var rule=sample.Rule;
                if(rule.When==EffectTiming.Both)
                    rule=rule with { Timing=sample.Present==true ? EffectTiming.Gain : EffectTiming.Loss };
                Notify(target.Handle,rule,sample.Boss,false,sample.Seconds!=null?sample.TimeLabel:null,reading.SampledAt);
            }
        }
        host.Notices.UpdateMissing(host.DisplayProfile,target.Handle,Editing ? [] : missing.ToArray());
    }

    private void Notify(nint handle,EffectRule rule,bool debuff,bool demo,string? remaining=null,long? sampledAt=null)
    {
        host.Notices.PresentEffect(host.DisplayProfile,handle,rule,debuff,demo,remaining,sampledAt);
        Feedback.Text=$"{(demo?"미리보기":DateTime.Now.ToString("HH:mm:ss"))}  ·  {rule.Name}  ·  {rule.Condition}  ·  {rule.Message}";
        if(rule.Alert.Sound==PatternAlert.Silent || settings.Volume==0) return;
        try
        {
            var sound=ResolveSound(rule,debuff);
            if(sound==null) {Feedback.Text+="  ·  파일 없음";return;}
            if(host.PlayEffect(sound,debuff,demo)) {editor?.StopPreview();stopPreview();}
        }
        catch(Exception ex) { Feedback.Text="알람음 재생 실패 · "+ex.Message; }
    }

    internal void Pause()
    {
        trackers.Clear();
        ResetParty();
        host?.Notices.ClearMissing();
        host?.Notices.ClearParty();
        boostState="게이지 확인 대기";
        boostTracker.Interrupt();
        foreach(var row in rows) if(row.Rule.Alert.Enabled) row.Show("대기");
    }

    internal void Stop()
    {
        Pause();
        host?.DismissEffects();
    }
}
