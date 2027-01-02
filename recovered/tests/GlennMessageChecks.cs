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
        Check(area.X+area.Width/2==1931 && area.Y==455 && area.Y+area.Height==1103,"offset client");
        var box=GlennMessageScan.Area(new(0,0,3818,1994));
        Check(box.Y<=618 && box.Y+box.Height>688,"both lines inside the captured band");
        foreach(var (w,h,scale) in new[]{(960,720,0.75),(1920,1080,1.0),(3440,1440,1.5),(3840,2160,2.0)})
        {
            var band=GlennMessageScan.Area(new(17,8,w,h));
            int stride=band.Width+16;
            byte[] pixels=new byte[stride*(band.Height+20)*4];
            Array.Fill(pixels,(byte)115);
            var testBox=new Int32Rect(8,10,band.Width,band.Height);
            int baseline=10+band.Height/2;
            void Strokes((int x,int y)[] points)
            {
                foreach(var (x,y) in points)
                    Array.Fill(pixels,(byte)239,4*((baseline+(int)Math.Round(y*scale))*stride+
                        (int)Math.Round(x*scale)+10+band.Width/2),4);
            }
            Strokes([(-279,16),(-232,5),(-219,8),(-184,17),(-132,16),(-122,12),(-97,10),(-80,3),(-14,11),(18,5),(25,10),(66,3),(113,17),(125,3),(153,10),(188,16),(241,2),(249,21),(277,9)]);
            Check(!GlennLettering.Read(pixels,stride,testBox),"one row cannot trigger the native detector");
            Strokes([(-268,48),(-232,56),(-210,55),(-188,49),(-146,60),(-122,61),(-99,58),(-67,48),(-9,48),(-1,69),(22,54),(50,62),(113,57),(144,49),(169,61),(175,61),(221,53),(258,66),(280,54)]);
            Check(GlennLettering.Read(pixels,stride,testBox),"shifted and scaled strokes "+scale);
            Array.Fill(pixels,(byte)255);
            Check(!GlennLettering.Read(pixels,stride,testBox),"white flash without outlines");
            Check(GlennMessageScan.Focus(pixels,stride,testBox)==testBox,"unreliable rows use full band");
            for(int line=0;line<2;line++)
            for(int y=baseline+line*45;y<baseline+line*45+22;y++)
            for(int x=stride/2-270;x<stride/2+270;x+=6)
                Array.Fill(pixels,(byte)20,4*(y*stride+x),2*4);
            var crop=GlennMessageScan.Focus(pixels,stride,testBox);
            Check(crop.Height<testBox.Height && crop.Y<=baseline && crop.Y+crop.Height>=baseline+67,
                "follow both outlined rows at displaced height");
        }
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
        Check(settings.GlennLeadMs==1300,"default reaction lead");
        foreach(var (saved,expected) in new[]{(500,500),(1000,1300),(1500,1300),(2000,2000),
            (400,1300),(1250,1300),(2100,1300)})
        {
            var legacy=new AlertSettings {GlennLeadMs=saved};
            legacy.Normalize();
            Check(legacy.GlennLeadMs==expected,"previous profile lead "+saved);
        }
        var fight=new Encounter();
        var winter=BossPresets.Stages.Single(s=>s.Id=="g-w2");
        var cue=fight.Glenn;
        fight.Observe(winter,70,8100);
        Check(!cue.Update(fight.WinterLow,8100,true),"ignore single reading");
        fight.Observe(winter,70,8300);
        Check(cue.Update(fight.WinterLow,8300,true),"confirmed first phase");
        Check(cue.Schedule(12900,13250,settings.GlennLeadMs) && cue.Due==16050,"first throw, account for OCR latency");
        Check(!cue.Update(70,14000,true) && !cue.Take(16049,true) && cue.Take(16050,true) &&
            !cue.Take(16051,true) && !cue.Update(70,17200,true),"stop scanning and issue only one cue");
        Check(!cue.Update(57,22300,true) && !cue.Update(36.21m,42500,true),"no scanning outside phases");
        Check(cue.Update(29.74m,43200,true) && cue.Schedule(54350,54600,settings.GlennLeadMs) &&
            cue.Due==57500 && !cue.Take(57499,true) && cue.Take(57500,true),"second throw");
        fight.Reset("g-w2");
        Check(cue.Update(70,60000,true) && cue.Schedule(61000,61400,1500) && cue.Due==63950 &&
            !cue.Take(63000,false) && !cue.Take(63950,true),"cancel on focus loss");
        Check(cue.Update(30,70000,true) && !cue.Update(30,90000,true),"bounded pattern search");
        var late=new GlennWindow();
        Check(late.Update(70,100,true) && !late.Schedule(50,200,500) &&
            late.Schedule(500,550,500) && !late.Take(5100,true),"ignore stale frames and late dispatch");
        var exited=new GlennWindow();
        Check(exited.Update(30,100,true) && exited.Schedule(500,550,1000) &&
            !exited.Update(23,1000,true) && !exited.Take(3950,true),"cancel on phase exit");
        settings.Glenn.Boss.Stage="g-w2";
        var panel=new BossPanel();
        panel.Initialize(Environment.CurrentDirectory,()=>{},(_,_)=>null,()=>{});
        var stages=BossPresets.Stages.Where(s=>s.Id.StartsWith("g-w")).ToArray();
        panel.UseDungeon(settings,stages);
        Check((panel.GlennMessageOptions.Visibility==Visibility.Visible)==UpdateRelease.Preview,"preview-only controls");
        if(UpdateRelease.Preview)
        {
            var slider=panel.GlennLead;
            panel.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ContextIdle);
            Check(slider.Value==1.3 && !settings.GlennLeadChosen,"loading a default is not a manual choice");
            Check(panel.GlennLeadValue.Text=="1.3초 전","show the default in seconds");
            Check(slider.Minimum==0.5 && slider.Maximum==2 && slider.IsSnapToTickEnabled &&
                slider.TickFrequency==0.1 && slider.SmallChange==0.1 && slider.LargeChange==0.1,"tenth-second slider");
            for(int ms=500;ms<=2000;ms+=100)
            {
                slider.Value=ms/1000d;
                var saved=ProfileService.Copy(settings);
                saved.Normalize();
                Check(saved.GlennLeadChosen && saved.GlennLeadMs==ms,"slider round trip "+ms);
                var scheduled=new GlennWindow();
                Check(scheduled.Update(70,100,true) && scheduled.Schedule(500,550,saved.GlennLeadMs) &&
                    scheduled.Due==4950-ms,"exact slider timing "+ms);
            }
            var other=new AlertSettings {GlennLeadMs=1100,GlennLeadChosen=true};
            other.Glenn.Boss.Stage="g-w2";
            panel.UseDungeon(other,stages);
            Check(slider.Value==1.1,"restore another profile's timing");
            panel.UseDungeon(settings,stages);
            Check(slider.Value==2 && panel.GlennLeadValue.Text=="2.0초 전","restore original timing and label");
            panel.GlennMessageKeyword.Text="빙각 낙하";
            Check(ProfileService.Copy(settings).GlennMessageKeyword=="빙각 낙하","profile keyword");
            settings.Glenn.Boss.Stage="g-w1";
            panel.UseDungeon(settings,stages);
            Check(panel.GlennMessageOptions.Visibility==Visibility.Collapsed,"exclude first encounter");
        }
        var notice=NoticeVisual.ForGlennMessage(null);
        Check(notice.Pattern.Text.Contains("칼창") && !notice.Hp.Text.Contains('%'),"no fabricated health");
        Console.WriteLine("PASS Glenn scaled detection, phase gates, dodge timing, slider and profile settings");
    }
}
