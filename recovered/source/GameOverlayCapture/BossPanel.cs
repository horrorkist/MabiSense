using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class BossPanel : UserControl
{
    private sealed record PatternRow(BossPattern Event, bool Passed, bool Latest,PatternAlert Options,string SoundTitle)
    {
        public string Message=>Options.Action(Event);
    }
    private System.Collections.Generic.List<AlertSound> sounds=[];
    private PatternAlertWindow? editor;
    private BossPattern? latestPattern;
    private readonly ConditionalWeakTable<AlertSettings,Encounter> fights=new();
    private readonly AlertChannels audio;
    internal NoticePresenter Notices { get; } = new();
    internal GameProfile DisplayProfile { get; set; } = new();
    private SoundCatalog catalog=null!;
    private AlertSettings settings=null!;
    private BossSettings Options=>Rule.Boss;
    private BossStage Stage= null!;
    private Encounter Fight=>fights.GetOrCreateValue(settings);
    private DungeonAlert Rule=>Stage.Alert(settings);
    private Action changed=null!, stopPreview=null!;
    private Func<Target,BossAreaFinder,HealthRegion?> pick=null!;
    private CancellationTokenSource? current;
    private long retryAfter;
    private ReentryDetector reentry=new();
    private HpGuard guard=new();
    private long? lastSample;
    private BossRoute route=new();
    internal BossStage? DetectedStage=>Running ? route.Current : null;
    internal event Action<string>? DungeonDetected;
    private bool loading;
    internal bool Running {get; private set;}
    internal EffectPanel? Effects {get;set;}
    private bool PatternsEnabled=>settings!=null && settings.Dungeons.Any(d=>d.Enabled);
    private bool WantHealth=>PatternsEnabled || settings?.Debuffs.Active==true;
    internal bool AutoEnabled=>WantHealth || settings!=null &&
        (settings.Party.Enabled || settings.ScanTuairim || settings.Buffs.Active || slots.Length!=0);
    private volatile SkillSlot[] slots=[];
    internal Action<SkillState[]>? ShowSkills;

    internal void SetSkills(SkillSlot[] next)
    {
        if(slots.SequenceEqual(next)) return;
        slots=next;
        ShowSkills?.Invoke([]);
        audio.Skill.Stop();
        if(Running && !AutoEnabled) Stop();
    }

    private void ReceiveSkills(SkillFrame? frame,Target target)
    {
        if(slots.Length==0) return;
        if(frame==null || !ReferenceEquals(slots,frame.Slots) || !Notices.IsForeground(target.Handle))
        {
            ShowSkills?.Invoke([]);
            return;
        }
        ShowSkills?.Invoke(frame.States);
        if(settings.Volume==0) return;
        foreach(var state in frame.States)
        {
            if(!state.Completed || state.Tile.ReadySound is not string id) continue;
            var sound=sounds.Find(s=>s.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
            if(sound==null) continue;
            try { audio.Play(audio.Skill,sound,settings.Volume,false); }
            catch(Exception ex) { Last.Text="스킬 준비 알림음 재생 실패 · "+ex.Message; }
            break; // Multiple skills completing on one frame share one cue.
        }
    }
    private bool captureHealth;
    internal void PlayBoost(AlertSound sound,bool demo)=>audio.Play(audio.Boost,sound,settings.Volume,demo);
    internal void PlayParty(AlertSound sound,bool demo)=>audio.Play(audio.Party,sound,settings.Volume,demo);
    internal bool PlayEffect(AlertSound sound,bool debuff,bool demo)
    {
        if(!audio.PlayEffect(sound,settings.Volume,debuff,demo)) return false;
        editor?.StopPreview();
        return true;
    }

    internal void DismissEffects()
    {
        audio.StopEffects();
        Notices.DismissEffects();
    }

    private const string WaitingForEntry="재입장 대기  ·  100% 확인 시 자동 초기화";
    internal Target? GameTarget {get; private set;}

    public BossPanel()
    {
        InitializeComponent();
        AreaMenu.Attach(PickHp,PickArea);
        GlennMessageKeyword.TextChanged+=ChangeGlennKeyword;
        audio=new(error=>{ if(error!=null) Last.Text="알람음 재생 실패 · "+error.Message; },
            ()=>GameTarget is {} target && Notices.IsForeground(target.Handle));
    }

    internal void Initialize(string folder,Action dirty,Func<Target,BossAreaFinder,HealthRegion?> selectArea,Action stop)
    {
        catalog=new(folder,System.IO.Path.Combine(AppContext.BaseDirectory,"DBM_Alerts"));
        changed=dirty;
        pick=selectArea;
        stopPreview=stop;
    }

    internal void UseDungeon(AlertSettings value,BossStage[] choices)
    {
        if(settings!=value)
        {
            Stop();
            SetTarget(null);
            route=new();
            PetakStatus.Text="";
            PetakStatus.ToolTip=null;
        }
        settings=value;
        var options=choices[0].Alert(value).Boss;
        var stage=choices.FirstOrDefault(s=>s==DetectedStage)??choices.FirstOrDefault(s=>s.Id==options.Stage)
            ??choices.FirstOrDefault(s=>!s.PreviewOnly)??choices[0];
        SwitchStage(stage,choices);
        if(current==null) ShowReady();
        UpdateAreas();
    }

    internal void SetTarget(Target? target)
    {
        if(GameTarget!=target)
        {
            bool different=GameTarget?.Handle!=target?.Handle || GameTarget?.Pid!=target?.Pid;
            if(different) Stop();
            GameTarget=target;
            SelectWindow.Visibility=target==null ? Visibility.Visible : Visibility.Collapsed;
            WindowTitle.Visibility=target==null ? Visibility.Collapsed : Visibility.Visible;
            WindowTitle.Text=target?.Title ?? "";
            WindowTitle.ToolTip=target?.ToString();
            if(different) ShowReady();
        }
        TryMonitor();
        PickHp.IsEnabled=target!=null;
        ResetHp.IsEnabled=settings?.Health!=null || target!=null;
        Effects?.UpdateTarget();
        // Static loading screens may produce no new frames while the gap elapses.
        if(Running && reentry.Waiting(Environment.TickCount64)) Readout.Text=WaitingForEntry;
    }

    // Called on configuration changes and by the existing window poll, including in the tray.
    private void TryMonitor()
    {
        if(loading || !AutoEnabled || current!=null || GameTarget==null ||
           Environment.TickCount64<retryAfter) return;
        Start(false);
    }

    private void ShowReady() => ClearReadout(GameTarget==null ? "오버레이에서 대상 창을 연결하세요." :
        settings.Health==null ? "보스 체력바 자동 감지" : "판독 테스트로 체력을 확인하세요.");

    private void ChooseStage(object sender,SelectionChangedEventArgs e)
    {
        if(loading || Stages.SelectedItem is not BossStage stage) return;
        if(DetectedStage==Stage) Fight.Interrupt();
        route.Choose(stage);
        SwitchStage(stage);
        if(current==null) ShowReady();
        Options.Stage=stage.Id;
        changed();
    }
    private void SwitchStage(BossStage stage,BossStage[]? choices=null)
    {
        if(choices!=null)
        {
            loading=true;
            Stages.ItemsSource=choices;
            Stages.SelectedItem=stage;
            DungeonTitle.Text=stage.Dungeon;
            bool tala=stage.Dungeon=="탈라 가흐";
            StageLabel.Text=tala ? "보스" : stage.Dungeon=="글렌 베르나" ? "단계" : "관문";
            Stages.Visibility=tala ? Visibility.Collapsed : Visibility.Visible;
            SingleBoss.Visibility=tala ? Visibility.Visible : Visibility.Collapsed;
            loading=false;
        }
        SingleBoss.Text=stage.Boss+"  ·  "+stage.Stage;
        if(DetectedStage==null || DetectedStage==stage) DismissNotice();
        Stage=stage;
        ShowHaloOptions();
        ShowGlennOptions();
        PetakDodge.Visibility=UpdateRelease.Preview && stage.Id=="b1" ? Visibility.Visible : Visibility.Collapsed;
        PetakDodge.IsChecked=settings.PetakDodgeEnabled;
        UpdateRows();
        EventScroll.ScrollToHome();
        Last.Text="";
        RefreshRule();
    }

    private void Follow(BossStage stage)
    {
        if(Stage==stage) return;
        SwitchStage(stage,BossPresets.Stages.Where(s=>s.Dungeon==stage.Dungeon).ToArray());
        DungeonDetected?.Invoke(stage.Dungeon);
    }

    internal void RefreshRule()
    {
        if(!settings.Bri.Enabled) ResetHalo();
        if(!settings.Glenn.Enabled) ResetGlennMessage();
        if(Running && (!AutoEnabled || captureHealth!=WantHealth)) { Stop(); ShowReady(); }
        else if(Running && !(DetectedStage??Stage).Alert(settings).Enabled)
        {
            Fight.Interrupt();
            guard.Interrupt();
            DismissNotice();
        }
        audio.SetVolume(settings.Volume);
        RuleHint.Text=Rule.Enabled ? "" : "알람 꺼짐";
        StageInfo.ToolTip=Stage.Id switch
        {
            "t-n" or "t-h" => "왼쪽에서 일반 또는 어려움을 선택하세요.",
            "g-w1" or "g-w2" => "보스 이름과 체력으로 단계 자동 전환",
            _ => "보스 이름으로 관문 자동 전환"
        };
        TryMonitor();
    }

    private void UpdateAreas()
    {
        static string Describe(RectData area) => $"{area.X}, {area.Y}  ·  {area.Width} × {area.Height}";
        ResetHp.Content=settings.Health==null ? "다시 탐색" : "자동 복원";
        ResetHp.IsEnabled=settings.Health!=null || GameTarget!=null;
        PickHp.ToolTip=settings.Health is {} hp ? "보스 체력  ·  "+Describe(hp.Area)+
            (hp.NameArea is {} name ? "\n보스 이름  ·  "+Describe(name) : "") :
            "감지 영역 옵션";
    }


    private void ResetHealth(object sender,RoutedEventArgs e)
    {
        Stop();
        if(settings.Health!=null)
        {
            settings.Health=null;
            changed();
        }
        UpdateAreas();
        ShowReady();
        TryMonitor();
    }

    private void PickArea(object sender,RoutedEventArgs e)
    {
        if(GameTarget is not Target target) { ClearReadout("오버레이에서 대상 창을 선택하세요."); return; }
        if(!NativeMethods.GetClientRect(target.Handle,out var client)) { ClearReadout("게임 창을 확인하세요."); return; }
        var previous=settings.Health is {} hp && hp.ClientWidth==client.Width && hp.ClientHeight==client.Height ? hp.Area : null;
        var selection=pick(target,new(previous));
        if(selection==null) return;
        if(selection.Area is not {Width:>=5 and <=1600,Height:>=5 and <=300} || !NativeMethods.GetClientRect(target.Handle,out var bounds))
        { ClearReadout("영역 크기를 확인하세요. 너비 5~1600px, 높이 5~300px"); return; }
        if(selection.ClientWidth!=bounds.Width || selection.ClientHeight!=bounds.Height)
        { ClearReadout("창 크기가 바뀌었습니다. 영역을 다시 지정하세요."); return; }
        settings.Health=selection;
        changed();
        UpdateAreas();
        Start(!AutoEnabled);
    }

    internal void SetSounds(System.Collections.Generic.List<AlertSound> entries)
    {
        sounds=entries;
        if(Stage!=null) UpdateRows(latestPattern,false);
    }

    private string SoundTitle(PatternAlert rule)=>rule.Sound switch
    {
        null=>"던전 기본음",
        PatternAlert.Silent=>"소리 없음",
        _=>sounds.Find(s=>s.Id.Equals(rule.Sound,StringComparison.OrdinalIgnoreCase))?.Title??"파일 없음"
    };

    private void TogglePattern(object sender,RoutedEventArgs e)
    {
        if(sender is not CheckBox {DataContext:PatternRow row} check) return;
        SavePattern(Stage,row.Event,row.Options with {Enabled=check.IsChecked==true});
    }

    private void EditPattern(object sender,RoutedEventArgs e)
    {
        if(sender is not Button {DataContext:PatternRow row}) return;
        OpenPattern(row.Event);
    }

    private void AddPattern(object sender,RoutedEventArgs e)=>
        OpenPattern(new(0,CustomPattern.DefaultName,CustomPattern.DefaultAction,Guid.NewGuid().ToString("N")));

    private void OpenPattern(BossPattern pattern)
    {
        var stage=Stage;
        var profile=settings;
        stopPreview();
        try
        {
            sounds=catalog.Scan();
            var dialog=new PatternAlertWindow(stage,pattern,profile,sounds) {Owner=Window.GetWindow(this)};
            if(dialog.Owner is MainWindow main) main.ConfigureScrolling(dialog);
            dialog.ConfigureDisplay(DisplayProfile,"combat",DisplaySettings.RuleKey(stage,pattern),stage);
            editor=dialog;
            if(dialog.ShowDialog()!=true || profile!=settings) return;
            if(dialog.DeleteRequested)
            {
                profile.RemoveCustom(stage,pattern,DisplayProfile.Display);
                if(Stage==stage) UpdateRows(latestPattern==pattern ? null : latestPattern,false);
                changed();
                return;
            }
            if(dialog.Result is {} result)
            {
                var saved=dialog.CustomResult??pattern;
                if(saved.Custom)
                {
                    profile.SaveCustom(stage,saved);
                    if(Stage==stage && latestPattern==pattern) latestPattern=saved;
                }
                dialog.CommitDisplay();
                SavePattern(stage,saved,result);
            }
        }
        catch(Exception ex) { Last.Text="알람 설정 오류  ·  "+ex.Message; }
        finally { editor=null; }
    }

    private void SavePattern(BossStage stage,BossPattern pattern,PatternAlert value)
    {
        settings.SetPattern(stage,pattern,value);
        if(Stage==stage) UpdateRows(latestPattern,false);
        changed();
    }

    private void EditSounds(object sender,RoutedEventArgs e)
    {
        var stage=Stage;
        var profile=settings;
        stopPreview();
        try
        {
            sounds=catalog.Scan();
            var targets=PatternAlertWindow.SoundTarget.ForDungeon(profile,stage,SoundTitle);
            if(targets.Length==0) return;
            string scope=stage.Dungeon switch { "탈라 가흐"=>stage.Stage, "글렌 베르나"=>"전체 단계", _=>"전체 관문" };
            var dialog=new PatternAlertWindow($"{stage.Dungeon}  ·  {scope}",targets,
                profile.Volume,sounds,stage.Alert(profile).Sound,"던전 기본음"){Owner=Window.GetWindow(this)};
            if(dialog.Owner is MainWindow main) main.ConfigureScrolling(dialog);
            editor=dialog;
            if(dialog.ShowDialog()!=true || profile!=settings) return;
            int count=dialog.CommitSounds();
            if(Stage.Dungeon==stage.Dungeon)
            {
                UpdateRows(latestPattern,false);
                Last.Text=$"패턴 {count}개의 알람음을 변경했습니다.";
            }
            changed();
        }
        catch(Exception ex) { Last.Text="알람음 변경 실패 · "+ex.Message; }
        finally { editor=null; }
    }

    private void UpdateRows(BossPattern? latest=null,bool scroll=true)
    {
        latestPattern=latest;
        var rows=settings.Events(Stage).Select(p=>{
            var options=settings.Pattern(Stage,p);
            return new PatternRow(p,Fight.Passed(Stage,p),latest==p,options,SoundTitle(options));
        }).ToArray();
        Rules.ItemsSource=rows;
        BatchSound.IsEnabled=rows.Length>0;
        Count.Text=$"통과 {rows.Count(r=>r.Passed)} / {rows.Length}";
        if(latest!=null && scroll)
        {
            int index=Array.FindIndex(rows,row=>row.Latest);
            Dispatcher.InvokeAsync(()=>
            {
                if(Rules.ItemsSource==rows && Rules.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement element)
                    element.BringIntoView();
            },System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void ClearReadout(string note)
    {
        ShowName(null);
        Percent.Text="— %";
        State.Text="감지 대기";
        Readout.Text=note;
        Gauge.Value=0;
        Sample.Source=null;
        Placeholder.Visibility=Visibility.Visible;
    }

    private void ShowName(BossReading? reading)
    {
        string? name=reading?.BossName;
        DetectedName.Text=name ?? "";
        DetectedName.Visibility=name==null ? Visibility.Collapsed : Visibility.Visible;
        NameSample.Source=name==null ? reading?.NameImage : null;
        NameSample.Visibility=NameSample.Source==null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ResetClick(object sender,RoutedEventArgs e)
    {
        Stop();
        Fight.Reset(Stage.Id);
        UpdateRows();
        Last.Text="현재 단계의 통과 기록을 초기화했습니다.";
        TryMonitor();
    }

    private void ReadClick(object sender,RoutedEventArgs e) => Start(true);

    private async void Start(bool once)
    {
        if(current!=null) return;
        if(GameTarget is not Target target) { ClearReadout("오버레이에서 대상 창을 선택하세요."); return; }
        if(!NativeMethods.GetClientRect(target.Handle,out var size) || size.Width<1 || size.Height<1) return;
        var hp=settings.Health;
        if(hp!=null && (hp.ClientWidth!=size.Width || hp.ClientHeight!=size.Height)) hp=null;
        var scan=once?null:new EffectScan(settings,size.Width,size.Height);
        captureHealth=once || WantHealth;
        if(!captureHealth && scan?.HasWork!=true && slots.Length==0) return;
        var capture=new BossCapture(target,hp?.Area??new(),size.Width,size.Height,hp?.NameArea)
            {Scan=scan,ReadHealth=captureHealth,ReadForeground=Notices.ReadForeground,Slots=once?null:()=>slots,
                GlennScan=UpdateRelease.Preview && !once && captureHealth ? new() : null,
                Petak=UpdateRelease.Preview && !once && captureHealth ? new() : null};
        using var request=new CancellationTokenSource();
        current=request;
        Running=!once;
        ReadOnce.IsEnabled=false;
        reentry=new();
        guard=new();
        lastSample=null;
        Fight.Interrupt();
        route=new();
        // Independent status monitors also run when all dungeons are muted.
        if(captureHealth)
        {
            ClearReadout("게임 창에서 숫자를 읽고 있습니다.");
            State.Text=once ? "테스트 중" : "체력 대기";
        }
        else ShowReady();
        Effects?.UpdateTarget();
        try
        {
            await Task.Run(()=>capture.RunAsync(reading=>Dispatcher.InvokeAsync(()=>
            {
                if(current==request && !request.IsCancellationRequested && (reading.Image==null || capture.WindowReady()))
                {
                    if(!once && settings.Live!=reading.Regions)
                    {
                        settings.Live=reading.Regions;
                        Effects?.UpdateTarget();
                    }
                    if(captureHealth) Receive(reading,once,target);
                    if(!once && captureHealth) ReceiveHalo(reading,target);
                    if(capture.GlennScan is {} reader) ReceiveGlennMessage(reader,reading,target);
                    if(capture.Petak is {} petak) ReceivePetak(petak,reading,target);
                    if(!once) ReceiveSkills(reading.Skills,target);
                    if(!once && scan?.HasWork==true) Effects?.Receive(reading,target);
                }
            }).Task,once,request.Token));
        }
        catch(Exception ex)
        {
            if(current==request)
            {
                retryAfter=Environment.TickCount64+3000;
                ClearReadout(ex.Message);
                State.Text=once ? "판독 실패" : "재연결 대기";
            }
        }
        finally { if(current==request) Finish(); }
    }

    internal void Receive(BossReading reading,bool once,Target target)
    {
        bool missingName=reading.BossName==null &&
            (reading.NameImage!=null || settings.Health?.NameArea!=null || route.Current!=null);
        long now=reading.SampledAt??Environment.TickCount64;
        if(!once)
        {
            if(lastSample is long last && now<=last) return;
            bool gap=lastSample is long prior && now-prior>BossSampling.MaxGapMs;
            lastSample=now;
            if(gap || reading.Image==null || reading.Percent==null || missingName)
            {
                guard.Interrupt();
                Fight.Interrupt(keepPetak:!gap && DetectedStage?.Id=="b1");
            }
            if(reading.Image!=null && reading.Percent!=null && !missingName)
            {
                if(reentry.Waiting(now)) guard=new();
                if(!guard.Accept(reading.BossName??Stage.Id,reading.Percent.Value))
                {
                    Fight.Interrupt();
                    Readout.Text="체력 급감  ·  다음 판독으로 확인 중";
                    return;
                }
            }
        }
        ShowName(reading);
        Sample.Source=reading.Image;
        Placeholder.Visibility=reading.Image==null ? Visibility.Visible : Visibility.Collapsed;
        State.Text=once ? "판독 테스트" : reading.Percent==null ? "체력 대기" : "감지 중";
        Gauge.Value=(double)(reading.Percent??0);
        Percent.Text=reading.Percent is decimal value ? $"{value:0.####}%" : "— %";
        Readout.Text=reading.Image==null ? reading.Note :
            $"OCR  { (reading.Raw.Length==0 ? "—" : reading.Raw) }   ·   {reading.Note}   ·   {reading.Elapsed}ms";
        if(once)
        {
            // A one-shot test can preview a match without advancing a live fight.
            if(!Running && reading.BossName is string label && reading.Percent is decimal testHp &&
                new BossRoute().Resolve(label,settings,testHp) is BossStage preview)
            {
                Follow(preview);
                Readout.Text=$"{preview.Dungeon}  ·  {preview.Stage}  ·  판독 테스트";
            }
            return;
        }
        if(reading.Image==null)
        {
            // A sampled client without a bar is a gap. Minimization is not.
            if(reading.Regions!=null) reentry.Observe(null,now);
            else reentry.Interrupt();
            return;
        }
        if(reading.Percent is not decimal hp)
        {
            reentry.Observe(null,now);
            Readout.Text=reentry.Waiting(now) ? WaitingForEntry : "보스 체력이 나타나면 자동으로 감지합니다.";
            return;
        }
        // Never apply an unreadable boss label to another boss's thresholds.
        // Digit-only HUDs can still use the manually selected stage.
        var previous=route.Current;
        if(missingName)
        {
            Readout.Text="보스 이름 확인 중  ·  알람 대기";
            return;
        }
        bool returned=reentry.Waiting(now);
        bool restart=reentry.Observe(hp,now);
        var active=reading.BossName is string name ? route.Resolve(name,settings,hp,restart,returned) : Stage;
        if(active==null) { Fight.Interrupt(); Readout.Text="등록되지 않은 보스  ·  알람 대기"; return; }
        bool switched=reading.BossName!=null && previous!=active;
        if(switched || returned)
        {
            DismissNotice();
            if(reading.BossName!=null) Follow(active);
        }
        if(UpdateRelease.Preview && returned && active.Id=="b1") Fight.ResumePetakPractice(hp,now);
        bool enteredWinter=previous?.Id=="g-w1" && active.Id=="g-w2";
        if(restart || enteredWinter || (switched && previous!=null && hp==100))
        {
            Fight.Reset(active.Id);
            if(Stage==active)
            {
                UpdateRows();
                EventScroll.ScrollToHome();
                Last.Text="새 전투 감지  ·  통과 기록을 초기화했습니다.";
            }
        }
        string location=$"{active.Dungeon}  ·  {active.Stage}";
        if(!active.Alert(settings).Enabled)
        {
            Fight.Interrupt();
            Readout.Text=location+"  ·  알람 꺼짐";
            return;
        }
        if(reading.BossName!=null) Readout.Text=location+"  ·  자동 감지";
        if(Fight.Observe(active,hp,now,reading.BossName,settings) is not BossPattern pattern)
        {
            if(Stage==active && Rules.ItemsSource is PatternRow[] rows &&
                rows.Any(r=>!r.Passed && Fight.Passed(active,r.Event))) UpdateRows(null,false);
            return;
        }
        if(Stage==active) UpdateRows(pattern);
        // Consume background crossings without queueing them for the return to the game.
        if(reading.Foreground && Notices.IsForeground(target.Handle))
            Notify(active,pattern,target.Handle,false,reading.SampledAt,reading.BossName);
    }

    private void TestPattern(object sender,RoutedEventArgs e)
    {
        if(((Button)sender).DataContext is not PatternRow row) return;
        var hwnd=GameTarget is Target t && NativeMethods.IsWindowVisible(t.Handle) && !NativeMethods.IsIconic(t.Handle)
            ? t.Handle : new WindowInteropHelper(Window.GetWindow(this)).Handle;
        Notify(Stage,row.Event,hwnd,true);
    }

    private void Notify(BossStage stage,BossPattern pattern,nint anchor,bool demo,long? sampledAt=null,string? bossName=null)
    {
        var options=settings.Pattern(stage,pattern);
        if(!demo && !options.Enabled) return;
        pattern=pattern with { Action=options.Action(pattern) };
        if(stage==Stage) Last.Text=$"{(demo ? "시험" : DateTime.Now.ToString("HH:mm:ss"))}  ·  {pattern.Hp}%  {pattern.Pattern}  ·  {pattern.Action}";
        Notices.Present(DisplayProfile,anchor,stage,pattern,demo,sampledAt,bossName);
        editor?.StopPreview();
        stopPreview();
        audio.Combat.Stop();
        if(stage.PreviewOnly || settings.Volume==0 || options.Sound==PatternAlert.Silent) return;
        try
        {
            var selected=options.SoundId(stage.Alert(settings));
            var sound=SoundCatalog.FindCombat(selected,catalog.Scan());
            if(sound==null) { Last.Text+="  ·  음원 없음"; return; }
            audio.Play(audio.Combat,sound,settings.Volume,demo);
        }
        catch(Exception ex) { Last.Text+="  ·  소리 오류 "+ex.Message; }
    }

    private void Finish()
    {
        ResetHalo();
        ResetGlennMessage();
        ShowSkills?.Invoke([]);
        audio.Skill.Stop();
        current=null;
        Running=false;
        settings.Live=null;
        ReadOnce.IsEnabled=true;
        Effects?.Pause();
    }

    private void DismissNotice()
    {
        audio.Combat.Stop();
        Notices.DismissBoss();
    }

    internal void Stop()
    {
        if(Effects!=null) Effects.Stop();
        else DismissEffects();
        retryAfter=0;
        if(current!=null)
        {
            current.Cancel();
            Finish();
            State.Text="감지 중지";
        }
        audio.Combat.Stop();
        Notices.Stop();
    }
}
