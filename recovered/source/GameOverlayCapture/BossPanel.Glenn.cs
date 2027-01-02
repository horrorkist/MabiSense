using System;
using System.Windows;
using System.Windows.Controls;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class BossPanel
{
    private GlennMessage? glennMessage;
    private long? lastWinterBar;

    private void ShowGlennOptions()
    {
        bool show=UpdateRelease.Preview && Stage.Id=="g-w2";
        GlennMessageOptions.Visibility=show ? Visibility.Visible : Visibility.Collapsed;
        if(!show) return;
        GlennMessageEnabled.IsChecked=GlennMessageKeyword.IsEnabled=settings.GlennMessageEnabled;
        GlennMessageKeyword.Text=settings.GlennMessageKeyword??"";
    }

    private void ToggleGlennMessage(object sender,RoutedEventArgs e)
    {
        settings.GlennMessageEnabled=GlennMessageKeyword.IsEnabled=GlennMessageEnabled.IsChecked==true;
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
        changed();
    }

    private void ResetGlennMessage()
    {
        lastWinterBar=null;
        glennMessage=null;
        audio.GlennMessage.Stop();
    }

    private void ReceiveGlennMessage(GlennMessageScan scan,BossReading reading,Target target)
    {
        long now=Environment.TickCount64;
        if(DetectedStage?.Id!="g-w2" || !settings.Glenn.Enabled || !settings.GlennMessageEnabled ||
            reading.BossName is not (null or "불완전한 공상" or "겨울의 찬탈자") || reading.Percent==0)
        {
            scan.Enabled=false;
            if(lastWinterBar!=null) ResetGlennMessage();
            return;
        }
        if(reading is {BossName:not null,Percent:>0}) lastWinterBar=reading.SampledAt;
        bool active=lastWinterBar is long seen && now-seen<=4000 && Effects?.Editing!=true &&
            reading.Foreground && Notices.IsForeground(target.Handle);
        scan.UseNative=string.IsNullOrWhiteSpace(settings.GlennMessageKeyword);
        bool wasEnabled=scan.Enabled;
        scan.Enabled=active;
        if(!active || !wasEnabled || reading.Message is not {} text) return;
        glennMessage??=new();
        if(!glennMessage.Observe(text,settings.GlennMessageKeyword??"",now)) return;

        Notices.PresentGlennMessage(DisplayProfile,target.Handle,text.SampledAt);
        if(Stage.Id=="g-w2") Last.Text=$"{DateTime.Now:HH:mm:ss}  ·  칼창 사념파 감지";
        if(settings.Volume==0) return;
        try
        {
            if(SoundCatalog.FindCombat(settings.Glenn.Sound,sounds) is {} sound)
                audio.Play(audio.GlennMessage,sound,settings.Volume,false);
        }
        catch(Exception ex) { Last.Text="칼창 알림음 재생 실패 · "+ex.Message; }
    }
}
