using System;
using System.Windows;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class BossPanel
{
    private HaloClock? halo;

    private void ShowHaloOptions()
    {
        HaloOptions.Visibility=Stage.Id=="b4" ? Visibility.Visible : Visibility.Collapsed;
        HaloPanelEnabled.IsChecked=settings.HaloPanelEnabled;
        HaloSoundEnabled.IsChecked=settings.HaloSoundEnabled;
    }

    private void ChangeHalo(object sender,RoutedEventArgs e)
    {
        settings.HaloPanelEnabled=HaloPanelEnabled.IsChecked==true;
        settings.HaloSoundEnabled=HaloSoundEnabled.IsChecked==true;
        if(!settings.HaloPanelEnabled) Notices.ClearHalo();
        if(!settings.HaloSoundEnabled) audio.Halo.Stop();
        changed();
    }

    private void ResetHalo()
    {
        if(halo==null) return;
        settings.ClockBottom=null;
        halo=null;
        audio.Halo.Stop();
        Notices.ClearHalo();
    }

    private void ReceiveHalo(BossReading reading,Target target)
    {
        if(!settings.Bri.Enabled || !settings.HaloPanelEnabled && !settings.HaloSoundEnabled ||
            DetectedStage?.Id!="b4" || reading.BossName is not (null or BossPresets.MuirRegret))
        {
            ResetHalo();
            return;
        }
        if(!reading.Foreground || !Notices.IsForeground(target.Handle))
        {
            Notices.ClearHalo();
            return;
        }
        if(reading.Clock is not RaidTime clock || reading.SampledAt is not long time ||
            Environment.TickCount64-time>1200) return;
        settings.ClockBottom=clock.Bottom;
        halo??=new();
        if(halo.Observe(clock.Seconds,time) is not HaloPrediction next)
        {
            if(clock.Seconds<11) Notices.ClearHalo();
            return;
        }
        if(settings.HaloPanelEnabled && Effects?.Editing!=true)
            Notices.UpdateHalo(DisplayProfile,target.Handle,next,time);
        if(!settings.HaloSoundEnabled || !next.Warn || settings.Volume==0) return;
        try
        {
            if(SoundCatalog.FindCombat(settings.Bri.Sound,sounds) is {} sound)
                audio.Play(audio.Halo,sound,settings.Volume,false);
        }
        catch(Exception ex) { Last.Text="헤일로 알림음 재생 실패 · "+ex.Message; }
    }
}
