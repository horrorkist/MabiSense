using System;
using System.Linq;
using System.Windows;
using GameOverlayCapture;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

internal static class GlennMessageChecks
{
    private static void Check(bool ok,string name)
    {
        if(!ok) throw new Exception("Glenn message: "+name);
    }

    internal static void Run()
    {
        var area=GlennMessageScan.Area(new(11,23,3840,2160));
        Check(area==new Int32Rect(1381,893,1100,420),"bounded centre crop");
        var scan=new GlennMessageScan();
        Check(scan.Poll([],0,new(0,0,1024,720),1,true,default)==null,"idle skips capture");
        scan.Enabled=true;
        Check(scan.Poll([],0,new(0,0,1024,720),2,false,default)==null,"background skips capture");
        // Synthetic phrases exercise the matcher, not a transcript of the fight.
        const string hit="머리 위로 얼음 칼이 떨어집니다!";
        Check(GlennMessage.Matches(hit,"") && GlennMessage.Matches("빙 각 이 낙 하 합니다.",""),"spacing");
        Check(!GlennMessage.Matches("시간의 뒤섞임과 함께 호수 어딘가에 빛을 띠는 문양이 나타났다.","") &&
            !GlennMessage.Matches("한기가 쌓입니다.","") &&
            !GlennMessage.Matches("빙각\n다른 대상을 조준합니다",""),"other messages and line boundaries");
        Check(!GlennMessage.Matches(hit,"빙각 낙하") && GlennMessage.Matches("빙 각, 낙하!", "빙각 낙하"),
            "custom phrase replaces the default");
        var gate=new GlennMessage();
        Check(gate.Observe(new(100,hit),"",200),"first hit");
        for(int ms=500;ms<6500;ms+=400)
            Check(!gate.Observe(new(ms,hit),"",ms+50),"stays on screen");
        Check(!gate.Observe(new(6500,""),"",6700) && !gate.Observe(new(7900,hit),"",9800),"blank and obsolete");
        Check(gate.Observe(new(11200,hit),"",11400),"repeat mechanic");
        var settings=new AlertSettings();
        settings.Glenn.Boss.Stage="g-w2";
        var panel=new BossPanel();
        panel.Initialize(Environment.CurrentDirectory,()=>{},(_,_)=>null,()=>{});
        var stages=BossPresets.Stages.Where(s=>s.Id.StartsWith("g-w")).ToArray();
        panel.UseDungeon(settings,stages);
        Check((panel.GlennMessageOptions.Visibility==Visibility.Visible)==UpdateRelease.Preview,"preview-only controls");
        if(UpdateRelease.Preview)
        {
            panel.GlennMessageKeyword.Text="빙각 낙하";
            Check(ProfileService.Copy(settings).GlennMessageKeyword=="빙각 낙하","profile keyword");
            settings.Glenn.Boss.Stage="g-w1";
            panel.UseDungeon(settings,stages);
            Check(panel.GlennMessageOptions.Visibility==Visibility.Collapsed,"exclude first encounter");
        }
        var notice=NoticeVisual.ForGlennMessage(null);
        Check(notice.Pattern.Text.Contains("칼창") && !notice.Hp.Text.Contains('%'),"no fabricated health");
        Console.WriteLine("PASS Glenn message filters, deduplication, custom text and stage UI");
    }
}
