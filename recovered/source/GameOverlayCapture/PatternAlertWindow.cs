using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class PatternAlertWindow : Window
{
    private sealed class Choice(string? id,string title,string source,AlertSound? sound,int? rowVolume=null) : INotifyPropertyChanged
    {
        public string? Id=>id;
        public string Title=>title;
        public string Source=>source;
        public AlertSound? Sound=>sound;
        public string Detail=>Sound?.Detail??Title;
        public Visibility PreviewVisibility=>rowVolume!=null && Sound!=null ? Visibility.Visible : Visibility.Collapsed;
        public bool CanPreview=>rowVolume>0 && Sound!=null;
        private bool playing;
        public string Icon=>playing?"■":"▶";
        public string PreviewLabel=>Title+(playing?" 재생 정지":" 재생");
        public event PropertyChangedEventHandler? PropertyChanged;
        public void SetPlaying(bool value)
        {
            playing=value;
            PropertyChanged?.Invoke(this,new(null));
        }
    }

    private readonly List<Choice> choices=[];
    private readonly BossPattern? pattern;
    private readonly EffectRule? effect;
    private readonly bool debuff;
    internal IReadOnlyList<EffectRule>? RegisteredEffects {get;init;}
    internal EffectRule? EffectResult {get;private set;}
    private readonly AlertPreview player=new();
    private readonly int volume;
    private Choice selected=null!;
    private Choice? previewing;
    internal PatternAlert? Result {get;private set;}
    internal BossPattern? CustomResult {get;private set;}
    internal bool DeleteRequested {get;private set;}
    private readonly AlertSettings? customSettings;
    private readonly BossStage? customStage;

    internal PatternAlertWindow(BossStage stage,BossPattern pattern,AlertSettings settings,List<AlertSound> sounds)
        : this(settings.Volume,sounds,stage.Alert(settings).Sound,"던전 기본음",settings.Pattern(stage,pattern),pattern,null)
    {
        Location.Text=$"{stage.Dungeon}  ·  {stage.Stage}  ·  {stage.Boss}";
        Pattern.Text=pattern.Pattern;
        Threshold.Text=pattern.Hp+"%";
        if(!pattern.Custom) return;
        customSettings=settings;
        customStage=stage;
        bool adding=pattern.Hp==0;
        Title=adding?"패턴 알람 추가":"사용자 패턴 설정";
        Threshold.Visibility=Pattern.Visibility=Visibility.Collapsed;
        CustomFields.Visibility=Visibility.Visible;
        CustomName.Text=pattern.Pattern;
        if(adding) Apply.Content="추가";
        else
        {
            CustomHp.Text=pattern.Hp.ToString("0.##",CultureInfo.InvariantCulture);
            DeleteCustom.Visibility=Visibility.Visible;
        }
        Loaded+=(_,_)=>{CustomHp.Focus();CustomHp.SelectAll();};
    }

    private bool ReadCustomPattern()
    {
        if(pattern?.CustomId is not string id || customStage==null || customSettings==null) return true;
        string text=CustomHp.Text.Trim().Replace(',','.');
        if(text.EndsWith('%') || text.EndsWith('％')) text=text[..^1].TrimEnd();
        int point=text.IndexOf('.');
        string? error=null;
        if(!decimal.TryParse(text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var hp) ||
           !CustomPattern.ValidHp(hp) || (point>=0 && text.Length>point+3))
            error="체력은 0.01~100 사이로 소수 둘째 자리까지 입력하세요.";
        else if(customSettings.HasThreshold(customStage,hp,id))
            error=$"{hp:0.##}% 알람이 이미 있습니다. 다른 체력을 입력하세요.";
        if(error!=null)
        {
            Status.Text=error;
            CustomHp.Focus();
            CustomHp.SelectAll();
            return false;
        }
        string name=CustomName.Text.Trim();
        CustomResult=pattern with {Hp=hp,Pattern=name.Length==0 ? CustomPattern.DefaultName : name};
        return true;
    }

    private void DeletePattern(object sender,RoutedEventArgs e)
    {
        if(pattern is not {Custom:true,Hp:>0} ||
           MessageBox.Show(this,$"{pattern.Hp:0.##}% ‘{pattern.Pattern}’ 알람을 삭제할까요?",
               "패턴 알람 삭제",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
        DeleteRequested=true;
        DialogResult=true;
    }

    internal PatternAlertWindow(EffectRule rule,bool boss,int volume,List<AlertSound> sounds)
        : this(volume,sounds,SoundCatalog.EffectDefault(boss,sounds,rule.When),"기본 알람음",rule.Alert,null,rule)
    {
        debuff=boss;
        Condition.SelectionChanged+=(_,_)=>SetDefaultSound(SoundCatalog.EffectDefault(boss,sounds,(EffectTiming)Condition.SelectedIndex));
        Title=boss?"보스 디버프 설정":"내 버프 설정";
        Location.Text=Title+"  ·  이름과 알림 조건";
        EffectIcon.Source=rule.Icon;
        EffectName.Text=rule.Name;
        Play.Visibility=Visibility.Collapsed;
        Pattern.Visibility=Threshold.Visibility=Visibility.Collapsed;
        EffectFields.Visibility=Visibility.Visible;
        if(!boss)
        {
            bool fromCatalog=EffectCatalog.Lookup(rule) is {Boss:false};
            Location.Text=fromCatalog ? $"게임 내 이름  ·  {EffectCatalog.GameName(rule)}" :
                "게임에서 아이콘 옆에 표시된 버프 이름을 입력하세요.";
            EffectName.ToolTip=fromCatalog ? "알림에 표시할 이름입니다. 게임에서 찾는 이름은 그대로 유지됩니다." :
                "같은 아이콘을 쓰는 버프는 이 이름으로 구분합니다.";
            System.Windows.Automation.AutomationProperties.SetName(EffectName,fromCatalog?"알림 표시 이름":"게임 내 버프 이름");
            ArcanaFields.Visibility=Visibility.Visible;
            ArcanaChoice.ItemsSource=EffectCatalog.Arcanas.Prepend(EffectCatalog.Common).ToArray();
            ArcanaChoice.SelectedItem=rule.Arcana??EffectCatalog.Common;
            DurationHint.Text=EffectCatalog.Lookup(rule)?.Duration is string duration
                ? $"최고 랭크 기준  ·  {duration}" : "버프 분류";
        }
        RuleLabel.Text="효과 알람";
        Message.ToolTip="비우면 알림 조건에 맞는 문구가 표시됩니다.";
        Loaded+=(_,_)=>{EffectName.Focus();EffectName.SelectAll();};
    }

    private PatternAlertWindow(int volume,List<AlertSound> sounds,string sound,string label,PatternAlert options,BossPattern? pattern,EffectRule? effect)
    {
        InitializeComponent();
        PreviewMouseDown += PointerScroll.KeepPosition;
        this.volume=volume;
        this.pattern=pattern;
        this.effect=effect;
        Condition.ItemsSource=new[]{"해제 시","적용 시","적용·해제 시","만료 30초 전"};
        var fallback=effect==null ? SoundCatalog.FindCombat(sound,sounds) :
            sounds.Find(s=>s.Id.Equals(sound,StringComparison.OrdinalIgnoreCase));
        int? rowVolume=pattern!=null ? null : volume;
        choices.Add(new(null,label,fallback?.Title??"파일 없음",fallback,rowVolume));
        choices.Add(new(PatternAlert.Silent,"소리 없음","화면만 표시",null));
        choices.AddRange(sounds.Select(s=>new Choice(s.Id,s.Title,s.Source,s,rowVolume)));
        if(options.Sound is string id && !choices.Any(c=>string.Equals(c.Id,id,StringComparison.OrdinalIgnoreCase)))
            choices.Add(new(id,"파일 없음",id,null));
        player.Finished+=error=>Update(error?.Message);
        Closed+=(_,_)=>player.Dispose();
        LoadOptions(options);
    }

    private void SetDefaultSound(string? id)
    {
        var old=choices[0];
        var sound=id==null ? null : choices.Find(c=>string.Equals(c.Id,id,StringComparison.OrdinalIgnoreCase))?.Sound;
        string source=id==null ? "조건별 기본음" : sound?.Title??"파일 없음";
        if(old.Sound==sound && old.Source==source) return;
        if(previewing==old) player.Stop();
        choices[0]=new(null,old.Title,source,sound,volume);
        if(selected==old) selected=choices[0];
        Filter(this,new RoutedEventArgs());
    }

    private void LoadOptions(PatternAlert options)
    {
        player.Stop();
        EnabledBox.IsChecked=options.Enabled;
        Message.Text=pattern!=null?options.Action(pattern):options.Message??"";
        Condition.SelectedIndex=(int)(effect?.When??EffectTiming.Loss);
        selected=choices.First(c=>string.Equals(c.Id,options.Sound,StringComparison.OrdinalIgnoreCase));
        Search.Clear();
        Filter(this,new RoutedEventArgs());
        Update();
    }

    private void Filter(object sender,RoutedEventArgs e)
    {
        if(Choices==null || selected==null) return;
        var query=Search.Text.Trim();
        Choices.ItemsSource=choices.Where(c=>c.Title.Contains(query,StringComparison.OrdinalIgnoreCase) ||
            c.Source.Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(pattern==null && previewing!=null && !Choices.Items.Contains(previewing)) player.Stop();
        Choices.SelectedItem=awaitingChoice ? null : selected;
        if(Choices.SelectedItem!=null) Choices.ScrollIntoView(selected);
        Update();
    }

    private void SelectSound(object sender,SelectionChangedEventArgs e)
    {
        if(Choices.SelectedItem is not Choice next || (!awaitingChoice && next==selected)) return;
        awaitingChoice=false;
        player.Stop();
        selected=next;
        Update();
    }

    private void Update(string? error=null)
    {
        if(player.Playing==null && previewing!=null)
        {
            previewing.SetPlaying(false);
            previewing=null;
        }
        Selected.Text=awaitingChoice ? "변경할 소리를 선택하세요" : selected.Title;
        if(batch.Length>0) UpdateBatch();
        Play.IsEnabled=selected.Sound!=null && volume>0;
        Play.Content=player.Playing!=null ? "■ 정지" : "▶ 미리듣기";
        Status.Text=error??(pattern==null && previewing!=null ? "재생 중  ·  "+previewing.Sound!.Title :
            Choices.Items.Count==0 ? "검색 결과가 없습니다." :
            awaitingChoice ? "" :
            selected.Id==PatternAlert.Silent ? "화면 알림만 표시합니다." :
            selected.Id==null && batch.Length>0 && selected.Sound==null ? "항목별 알림 조건에 맞춰 기본음을 적용합니다." :
            selected.Sound==null ? "파일을 찾지 못했습니다. 다른 알람음을 선택하세요." :
            volume==0 ? "전체 음량이 0%입니다." : "");
    }

    internal void StopPreview()
    {
        player.Stop();
        Update();
    }

    private void Preview(object sender,RoutedEventArgs e)
    {
        // Audition a row without selecting it. The default row can point at the
        // same sound as a library row, so track the actual row that started it.
        var row=sender is Button { DataContext: Choice choice } ? choice : selected;
        if(row.Sound==null || volume==0) return;
        bool stop=previewing==row;
        StopPreview();
        if(stop) return;
        try
        {
            player.Play(row.Sound,volume);
            previewing=row;
            row.SetPlaying(true);
            Update();
        }
        catch(Exception ex) { Update(ex.Message); }
    }

    private void Restore(object sender,RoutedEventArgs e)
    {
        ResetDisplay();
        LoadOptions(effect==null ? PatternAlert.Default : EffectCatalog.Lookup(effect)?.Rule.Alert??PatternAlert.Default);
        if(effect!=null)
        {
            Condition.SelectedIndex=(int)EffectCatalog.Recommend(effect,debuff);
            if(!debuff) ArcanaChoice.SelectedItem=EffectCatalog.Lookup(effect)?.Rule.Arcana??EffectCatalog.Common;
        }
    }

    private void Save(object sender,RoutedEventArgs e)
    {
        if(batch.Length>0)
        {
            if(!awaitingChoice && selection.Count>0) DialogResult=true;
            return;
        }
        if(!ReadCustomPattern()) return;
        string message=Message.Text.Trim();
        Result=new(EnabledBox.IsChecked==true,selected.Id,
            message.Length==0 || message==pattern?.Action ? null : message);
        if(effect!=null)
        {
            string name=EffectName.Text.Trim();
            if(name.Length==0) { Status.Text="효과 이름을 입력하세요."; EffectName.Focus();return; }
            var edited=effect with {Name=name,Arcana=ArcanaChoice.SelectedIndex>0 ? (string)ArcanaChoice.SelectedItem : null,OnGain=Condition.SelectedIndex==1,Timing=(EffectTiming)Condition.SelectedIndex,Alert=Result};
            if(!debuff && RegisteredEffects?.FirstOrDefault(r=>r.Id!=effect.Id && EffectCatalog.SameEffect(r,edited,false)) is {} existing)
            {
                Status.Text=$"‘{existing.Name}’으로 이미 등록된 버프입니다.";
                EffectName.Focus();
                EffectName.SelectAll();
                return;
            }
            EffectResult=edited;
        }
        DialogResult=true;
    }
}
