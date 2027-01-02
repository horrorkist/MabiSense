using System;
using System.Windows;
using System.Windows.Controls;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class BossPanel
{
    private GlennMessage? glennMessage;
    private long? lastWinterBar;
    private GlennWindow? pendingWindow;
    private System.Windows.Threading.DispatcherTimer? dodgeTimer;

    private void ShowGlennOptions()
    {
        bool show=UpdateRelease.Preview && Stage.Id=="g-w2";
        GlennMessageOptions.Visibility=show ? Visibility.Visible : Visibility.Collapsed;
        if(!show) return;
        GlennMessageEnabled.IsChecked=GlennLead.IsEnabled=GlennMessageKeyword.IsEnabled=settings.GlennMessageEnabled;
        GlennLead.SelectedIndex=settings.GlennLeadMs/500-1;
        GlennMessageKeyword.Text=settings.GlennMessageKeyword??"";
    }

    private void ChangeGlennLead(object sender,SelectionChangedEventArgs e)
    {
        if(settings==null || GlennLead.SelectedIndex<0) return;
        int ms=500*(GlennLead.SelectedIndex+1);
        if(ms==settings.GlennLeadMs) return;
        settings.GlennLeadMs=ms;
        settings.GlennLeadChosen=true;
        changed();
    }

    private void ToggleGlennMessage(object sender,RoutedEventArgs e)
    {
        settings.GlennMessageEnabled=GlennLead.IsEnabled=GlennMessageKeyword.IsEnabled=GlennMessageEnabled.IsChecked==true;
        if(!settings.GlennMessageEnabled) ResetGlennMessage();
        changed();
    }

    private void ChangeGlennKeyword(object sender,TextChangedEventArgs e)
    {
        string value=GlennMessageKeyword.Text;
        bool shortKey=!string.IsNullOrWhiteSpace(value) && GlennMessage.Compact(value).Length<2;
        GlennMessageHint.Visibility=string.IsNullOrEmpty(value) || shortKey ? Visibility.Visible : Visibility.Collapsed;
        GlennMessageHint.Text=shortKey ? "두 글자 이상" : "자동 · 직접 입력 가능";
        GlennMessageHint.HorizontalAlignment=shortKey ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        if(settings==null || value==settings.GlennMessageKeyword) return;
        settings.GlennMessageKeyword=value;
        ResetGlennMessage();
        changed();
    }

    private void CancelDodge()
    {
        dodgeTimer?.Stop();
        pendingWindow?.Cancel();
        pendingWindow=null;
    }

    private void ResetGlennMessage()
    {
        CancelDodge();
        lastWinterBar=null;
        glennMessage=null;
        audio.GlennMessage.Stop();
    }

    private bool CanDodge(Target target,long now) =>
        DetectedStage?.Id=="g-w2" && settings.Glenn.Enabled && settings.GlennMessageEnabled &&
        lastWinterBar is long seen && now-seen<=1500 && Effects?.Editing!=true &&
        GameTarget==target && Notices.IsForeground(target.Handle);

    private void ReceiveGlennMessage(GlennMessageScan scan,BossReading reading,Target target)
    {
        long now=Environment.TickCount64;
        var window=Fight.Glenn;
        if(DetectedStage?.Id!="g-w2" || !settings.Glenn.Enabled || !settings.GlennMessageEnabled ||
            reading.BossName is not (null or "불완전한 공상" or "겨울의 찬탈자") || reading.Percent==0)
        {
            scan.Enabled=false;
            window.Cancel();
            if(lastWinterBar!=null) ResetGlennMessage();
            return;
        }
        if(reading is {BossName:not null,Percent:>0}) lastWinterBar=reading.SampledAt;
        bool active=window.Update(Fight.WinterLow,now,reading.Foreground && CanDodge(target,now));
        if(window.Due==null && pendingWindow!=null) CancelDodge();
        scan.UseNative=string.IsNullOrWhiteSpace(settings.GlennMessageKeyword);
        bool wasEnabled=scan.Enabled;
        scan.Enabled=active;
        if(!active || !wasEnabled || reading.Message is not {} text) return;
        glennMessage??=new();
        if(!glennMessage.Observe(text,settings.GlennMessageKeyword??"",now) ||
            !window.Schedule(text.SampledAt,now,settings.GlennLeadMs)) return;

        scan.Enabled=false;
        pendingWindow=window;
        if(dodgeTimer==null)
        {
            dodgeTimer=new() { Interval=TimeSpan.FromMilliseconds(33) };
            dodgeTimer.Tick+=DodgeTick;
        }
        dodgeTimer.Start();
    }

    private void DodgeTick(object? sender,EventArgs e)
    {
        long now=Environment.TickCount64;
        if(pendingWindow is not {} window || GameTarget is not {} target || window!=Fight.Glenn)
        {
            CancelDodge();
            return;
        }
        bool fire=window.Take(now,CanDodge(target,now) && lastSample is long sample && now-sample<=900);
        if(window.Due==null) CancelDodge();
        if(!fire) return;
        Notices.PresentGlennMessage(DisplayProfile,target.Handle,now);
        if(Stage.Id=="g-w2") Last.Text=$"{DateTime.Now:HH:mm:ss}  ·  칼창 회피";
        if(settings.Volume==0) return;
        try
        {
            if(SoundCatalog.FindCombat(settings.Glenn.Sound,sounds) is {} sound)
                audio.Play(audio.GlennMessage,sound,settings.Volume,false);
        }
        catch(Exception ex) { Last.Text="칼창 알림음 재생 실패 · "+ex.Message; }
    }
}
