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
        Check(area==new Int32Rect(1419,623,1024,240),"upper third in an offset client");
        var box=GlennMessageScan.Area(new(0,0,3818,1994));
        Check(box.Y<=618 && box.Y+box.Height>688,"both lines inside the captured band");
        // Only a subset of stroke positions, with a 2px shift and muted background.
        const int stride=1040;
        byte[] pixels=new byte[stride*260*4];
        Array.Fill(pixels,(byte)115);
        var testBox=new Int32Rect(8,10,box.Width,box.Height);
        void Strokes((int x,int y)[] points)
        {
            foreach(var (x,y) in points)
                Array.Fill(pixels,(byte)239,4*((y+618-box.Y+10)*stride+x+522),4);
        }
        Strokes([(-279,16),(-232,5),(-219,8),(-184,17),(-132,16),(-122,12),(-97,10),(-80,3),(-14,11),(18,5),(25,10),(66,3),(113,17),(125,3),(153,10),(188,16),(241,2),(249,21),(277,9)]);
        Check(!GlennLettering.Read(pixels,stride,testBox),"one row cannot trigger the native detector");
        Strokes([(-268,48),(-232,56),(-210,55),(-188,49),(-146,60),(-122,61),(-99,58),(-67,48),(-9,48),(-1,69),(22,54),(50,62),(113,57),(144,49),(169,61),(175,61),(221,53),(258,66),(280,54)]);
        Check(GlennLettering.Read(pixels,stride,testBox),"partially obscured native two-line strokes");
        Array.Fill(pixels,(byte)255);
        Check(!GlennLettering.Read(pixels,stride,testBox),"white flash without outlines");
        var scan=new GlennMessageScan();
        Check(scan.Poll([],0,new(0,0,1024,720),1,true,default)==null,"idle skips capture");
        scan.Enabled=true;
        Check(scan.Poll([],0,new(0,0,1024,720),2,false,default)==null,"background skips capture");
        const string hit="투명한 검이 떨어진 곳에 한기가 여전히 남아있다.";
        Check(GlennMessage.Matches(hit,"") &&
            GlennMessage.Matches("칼 리 아 흐 가 창 을 던 지 기 전 에 피할 방법을 찾아보자.",""),"either line with arbitrary spacing");
        Check(!GlennMessage.Matches("시간의 뒤섞임과 함께 호수 어딘가에 빛을 띠는 문양이 나타났다.","") &&
            !GlennMessage.Matches("한기가 쌓입니다.","") &&
            !GlennMessage.Matches("투명한 검\n한기가 쌓입니다",""),"other messages and line boundaries");
        Check(!GlennMessage.Matches(hit,"빙각 낙하") && GlennMessage.Matches("빙 각, 낙하!", "빙각 낙하"),
            "custom phrase replaces the default");
        var gate=new GlennMessage();
        Check(gate.Observe(new(100,hit),"",200),"first hit");
        for(int ms=500;ms<6500;ms+=400)
            Check(!gate.Observe(new(ms,hit),"",ms+50),"stays on screen");
        Check(!gate.Observe(new(6500,""),"",6700) && !gate.Observe(new(7900,hit),"",9800),"blank and obsolete");
        Check(!gate.Observe(new(9400,"",true),"",9500),"interrupted but still same warning");
        Check(gate.Observe(new(41800,"",true),"",41850),"second phase of the clip");
        Check(!new GlennMessage().Observe(new(100,"",true),"직접 입력",110),"native hit must not bypass custom filter");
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
