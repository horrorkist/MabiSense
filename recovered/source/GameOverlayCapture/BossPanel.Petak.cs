using System;
using System.Linq;
using System.Windows;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class BossPanel
{
    private void TogglePetak(object sender,RoutedEventArgs e)
    {
        settings.PetakDodgeEnabled=PetakDodge.IsChecked==true;
        if(!settings.PetakDodgeEnabled) Fight.Petak.Interrupt();
        changed();
    }

    private void ReceivePetak(PetakScan scan,BossReading reading,Target target)
    {
        var window=Fight.Petak;
        long now=Environment.TickCount64;
        if(DetectedStage is not {Id:"b1"} stage || !window.Searching(now) ||
            !settings.Bri.Enabled || !settings.PetakDodgeEnabled || Effects?.Editing==true ||
            !reading.Foreground || GameTarget?.Handle!=target.Handle || GameTarget.Pid!=target.Pid ||
            !Notices.IsForeground(target.Handle))
        {
            scan.Enabled=false;
            window.Interrupt();
            return;
        }

        var pattern=stage.Events.First(p=>p.Hp==85);
        var options=settings.Pattern(stage,pattern);
        bool scanned=scan.Enabled;
        bool active=options.Enabled && (reading.BossName is null or PetakScan.Boss) &&
            (reading.Percent==null || PetakScan.InRange(reading.Percent));
        scan.Enabled=active;
        if(scanned) window.RecordScan(scan);
        bool fire=window.Observe(reading.PetakPose,reading.SampledAt??now,now,active && scanned);
        PetakStatus.Text=options.Enabled ? window.Summary : "광물 타수 1 꺼짐";
        PetakStatus.ToolTip=window.Details;
        if(!fire) return;
        scan.Enabled=false;
        Notices.PresentPetak(DisplayProfile,target.Handle,reading.SampledAt??now);
        if(Stage==stage) Last.Text=$"{DateTime.Now:HH:mm:ss}  ·  광물 · 무적기 사용";
        if(settings.Volume==0 || options.Sound==PatternAlert.Silent) return;
        try
        {
            if(SoundCatalog.FindCombat(options.SoundId(settings.Bri),catalog.Scan()) is {} sound)
                audio.Play(audio.Combat,sound,settings.Volume,false);
        }
        catch(Exception ex) { Last.Text="광물 알림음 재생 실패 · "+ex.Message; }
    }
}
