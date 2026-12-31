using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class EffectPanel
{
    private TuairimTracker boostTracker=new();
    private string boostState="게이지 확인 대기";
    private nint boostTarget;
    private bool loadingBoost;

    private void EditHud(object sender,RoutedEventArgs e)=>Main.OpenLayout(party?"party":boost?"boost":"missing");

    private void ToggleMissing(object sender,RoutedEventArgs e)
    {
        settings.ShowMissingDebuffs=ShowMissing.IsChecked==true;
        if(!settings.ShowMissingDebuffs) host.Notices.ClearMissing();
        changed();
    }

    private void RefreshBoost()
    {
        BoostStatus.Text=settings.TuairimEnabled?"켬":"끔";
        BoostStatus.SetResourceReference(ForegroundProperty,settings.TuairimEnabled?"Accent":"Muted");
        if(!boost) return;
        BoostEnable.IsChecked=settings.TuairimEnabled;
        loadingBoost=true;
        try
        {
            BoostThreshold.Value=settings.TuairimThreshold;
            BoostNumber.Text=settings.TuairimThreshold.ToString();
            var list=new List<AlertSound>{new(PatternAlert.Silent,"무음","")};
            list.AddRange(sounds);
            var id=SoundCatalog.ResolveTuairim(settings.TuairimSound,sounds);
            var selected=list.FirstOrDefault(s=>s.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
            if(selected==null) list.Add(selected=new(settings.TuairimSound,"파일 없음 · "+settings.TuairimSound,""));
            BoostSound.ItemsSource=list;
            BoostSound.SelectedItem=selected;
        }
        finally {loadingBoost=false;}
    }

    private void UpdateBoostTarget(Target? target)
    {
        bool ready=target!=null && NativeMethods.IsWindowVisible(target.Handle) && !NativeMethods.IsIconic(target.Handle);
        BoostPick.IsEnabled=ready;
        BoostWindow.Visibility=target==null?Visibility.Visible:Visibility.Collapsed;
        var area=settings.TuairimArea;
        bool outside=area!=null && ready && NativeMethods.GetClientRect(target!.Handle,out var bounds) &&
            TuairimGauge.Region(area,bounds.Width,bounds.Height)==null;
        BoostClear.Visibility=area==null?Visibility.Collapsed:Visibility.Visible;
        BoostPick.Content=area==null?"영역 지정":"영역 변경";
        BoostCoach.Update(settings,5,area==null ? "투아림 게이지의 숫자 세 자리와 %가 들어가도록 지정하세요." :
            outside ? "투아림 게이지가 창 밖에 있습니다. 영역을 다시 지정하세요." : null);
        BoostRegion.Text=area==null ? "투아림 영역 미지정" : outside ? "투아림 영역 재지정 필요" :
            $"직접 지정  ·  {area.Box.Width} × {area.Box.Height} px";
        BoostReading.Visibility=area==null || outside ? Visibility.Collapsed : Visibility.Visible;
        BoostReading.Text=!settings.TuairimEnabled ? "알람 꺼짐" : target==null ? "대상 창 연결 대기" :
            !ready ? "게임 창 복원 대기" : !host.Running ? "감지 대기" : boostState;
    }

    private void ChangeThreshold(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(loadingBoost || settings==null) return;
        int value=Math.Clamp((int)Math.Round(e.NewValue),1,99);
        BoostNumber.Text=value.ToString();
        if(settings.TuairimThreshold==value) return;
        settings.TuairimThreshold=value;
        boostTracker.Interrupt();
        BoostFeedback.Text="";
        changed();
    }

    private void CommitThreshold(object sender,RoutedEventArgs e)
    {
        if(settings==null) return;
        if(int.TryParse(BoostNumber.Text,out var value))
            BoostThreshold.Value=Math.Clamp(value,1,99);
        BoostNumber.Text=settings.TuairimThreshold.ToString();
    }

    private void ThresholdKey(object sender,System.Windows.Input.KeyEventArgs e)
    {
        if(e.Key!=System.Windows.Input.Key.Enter) return;
        CommitThreshold(sender,e);
        BoostNumber.SelectAll();
        e.Handled=true;
    }

    private void ChooseBoostSound(object sender,SelectionChangedEventArgs e)
    {
        if(loadingBoost || settings==null || BoostSound.SelectedItem is not AlertSound sound) return;
        settings.TuairimSound=sound.Id;
        settings.TuairimSoundChosen=true;
        changed();
    }

    private void ToggleBoost(object sender,RoutedEventArgs e)
    {
        settings.TuairimEnabled=BoostEnable.IsChecked==true;
        if(settings.TuairimEnabled && host.GameTarget is {} target && string.IsNullOrEmpty(host.DisplayProfile.GamePath))
            host.DisplayProfile.GamePath=target.Path;
        boostTracker=new();
        BoostFeedback.Text="";
        SaveChanges();
    }

    private void ClearBoost(object sender,RoutedEventArgs e)
    {
        settings.TuairimArea=null;
        boostTracker=new();
        BoostFeedback.Text="";
        SaveChanges();
    }

    private void PickBoost(object sender,RoutedEventArgs e)
    {
        if(host.GameTarget is not {} target) return;
        var picker=Main.PickEffect(target,"투아림 게이지",null,true);
        if(picker.SelectedArea is not {} area) return;
        if(!TuairimGauge.Valid(area))
        {
            BoostFeedback.Text="40 × 13 ~ 320 × 160 px 안에서 숫자와 %를 선택하세요.";
            return;
        }
        settings.TuairimArea=area;
        boostTracker=new();
        BoostFeedback.Text="감지 영역을 저장했습니다.";
        SaveChanges();
    }

    private void ReadBoost(BossReading reading,Target target)
    {
        if(boostTarget!=target.Handle)
        {
            boostTarget=target.Handle;
            boostTracker=new();
        }
        var value=reading.TuairimPercent;
        boostState=value switch
        {
            100=>"100%  ·  충전 완료",
            int n=>$"{n}%  ·  충전 중",
            _=>"수치 확인 대기"
        };
        if(boost && IsVisible) BoostReading.Text=boostState;
        if(boostTracker.Observe(value,settings.TuairimThreshold,reading.SampledAt??Environment.TickCount64)
            && value is int percent)
            NotifyBoost(target.Handle,percent,false);
    }

    private void TestBoost(object sender,RoutedEventArgs e)
    {
        var target=host.GameTarget;
        NotifyBoost(target!=null && DisplayGeometry.TryClient(target.Handle,out _) && NativeMethods.IsWindowVisible(target.Handle)
            ? target.Handle : new WindowInteropHelper(Main).Handle,settings.TuairimThreshold,true);
    }

    private void NotifyBoost(nint hwnd,int percent,bool demo)
    {
        host.Notices.PresentBoost(host.DisplayProfile,hwnd,percent,demo);
        BoostFeedback.Text=demo?$"투아림 {percent}% 알림 미리보기":$"{DateTime.Now:HH:mm:ss}  ·  투아림 {percent}%";
        if(settings.Volume==0 || settings.TuairimSound==PatternAlert.Silent) return;
        try
        {
            var id=SoundCatalog.ResolveTuairim(settings.TuairimSound,sounds);
            var sound=sounds.Find(s=>s.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
            if(sound==null) { BoostFeedback.Text+="  ·  알람음 파일 없음";return; }
            stopPreview();
            host.PlayBoost(sound);
        }
        catch(Exception ex) { BoostFeedback.Text="알람음 재생 실패 · "+ex.Message; }
    }
}
