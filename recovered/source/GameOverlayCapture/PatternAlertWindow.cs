using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class PatternAlertWindow : Window
{
    private sealed record Choice(string? Id,string Title,string Source,AlertSound? Sound)
    {
        public string Detail=>Sound?.Detail??Title;
    }

    private readonly List<Choice> choices=[];
    private readonly BossPattern pattern;
    private readonly AlertPreview player=new();
    private readonly int volume;
    private Choice selected=null!;
    internal PatternAlert? Result {get;private set;}

    internal PatternAlertWindow(BossStage stage,BossPattern pattern,AlertSettings settings,List<AlertSound> sounds)
    {
        InitializeComponent();
        PreviewMouseDown += PointerScroll.KeepPosition;
        this.pattern=pattern;
        volume=settings.Volume;
        Location.Text=$"{stage.Dungeon}  ·  {stage.Stage}  ·  {stage.Boss}";
        Pattern.Text=pattern.Pattern;
        Threshold.Text=pattern.Hp+"%";
        var rule=stage.Alert(settings);
        var fallback=sounds.Find(s=>s.Id.Equals(rule.Sound,StringComparison.OrdinalIgnoreCase));
        choices.Add(new(null,"던전 기본음",fallback?.Title??"파일 없음",fallback));
        choices.Add(new(PatternAlert.Silent,"소리 없음","화면만 표시",null));
        choices.AddRange(sounds.Select(s=>new Choice(s.Id,s.Title,s.Source,s)));
        var options=settings.Pattern(stage,pattern);
        if(options.Sound is string id && !choices.Any(c=>string.Equals(c.Id,id,StringComparison.OrdinalIgnoreCase)))
            choices.Add(new(id,"파일 없음",id,null));
        player.Finished+=error=>Update(error?.Message);
        Closed+=(_,_)=>player.Dispose();
        LoadOptions(options);
    }

    private void LoadOptions(PatternAlert options)
    {
        player.Stop();
        EnabledBox.IsChecked=options.Enabled;
        Message.Text=options.Action(pattern);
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
        Choices.SelectedItem=selected;
        if(Choices.SelectedItem!=null) Choices.ScrollIntoView(selected);
        Update();
    }

    private void SelectSound(object sender,SelectionChangedEventArgs e)
    {
        if(Choices.SelectedItem is not Choice next || next==selected) return;
        player.Stop();
        selected=next;
        Update();
    }

    private void Update(string? error=null)
    {
        Selected.Text=selected.Title;
        Play.IsEnabled=selected.Sound!=null && volume>0;
        Play.Content=player.Playing!=null ? "■ 정지" : "▶ 미리듣기";
        Status.Text=error??(Choices.Items.Count==0 ? "검색 결과가 없습니다." :
            selected.Id==PatternAlert.Silent ? "화면 알림만 표시합니다." :
            selected.Sound==null ? "파일을 찾지 못했습니다. 다른 알람음을 선택하세요." :
            volume==0 ? "전체 음량이 0%입니다." : "알람음 설정에서 로컬 파일을 추가할 수 있습니다.");
    }

    internal void StopPreview()
    {
        player.Stop();
        Update();
    }

    private void Preview(object sender,RoutedEventArgs e)
    {
        try
        {
            if(player.Playing!=null) player.Stop();
            else if(selected.Sound!=null) player.Play(selected.Sound,volume);
            Update();
        }
        catch(Exception ex) { Update(ex.Message); }
    }

    private void Restore(object sender,RoutedEventArgs e)=>LoadOptions(PatternAlert.Default);

    private void Save(object sender,RoutedEventArgs e)
    {
        string message=Message.Text.Trim();
        Result=new(EnabledBox.IsChecked==true,selected.Id,
            message.Length==0 || message==pattern.Action ? null : message);
        DialogResult=true;
    }
}
