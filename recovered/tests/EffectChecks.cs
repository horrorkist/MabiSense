using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GameOverlayCapture;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;

internal static class EffectChecks
{
    private static void Check(bool ok,string label)
    {
        if(!ok) throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }

    internal static void Draw(int[] pixels,int width,int height,string state)
    {
        if(state=="hide") return;
        for(int y=123;y<Math.Min(177,height);y++) for(int x=7;x<245;x++)
            pixels[y*width+x]=state=="dark" ? 0x060507 :
                x>=14 && x<238 && y>=130 && y<170 ? 0x282830:0xBBBCC4;
        if(state=="off") return;
        if(state is "expires" or "before-gap" or "after-gap")
        {
            var icon=EffectCatalog.All.Single(e=>e.Id==1138).Rule.Pixels;
            for(int y=0;y<16;y++) Buffer.BlockCopy(icon,y*64,pixels,((y+139)*width+23)*4,64);
            if(state=="expires") RedTime((x,y)=>pixels[(y+159)*width+23+x]=0xff0000,true);
            else
            {
                int[] columns=state=="before-gap"
                    ? [0x404,0x444,0x444,0x3f8,0x100,0,0x478,0x484,0x484,0x284,0xf8]
                    : [0x608,0x704,0x484,0x478,0,0,4,0x704,0x1c4,0x3c,4];
                for(int x=0;x<columns.Length;x++) for(int y=0;y<12;y++)
                    if((columns[x]&(1<<y))!=0) pixels[(157+y)*width+26+x]=0xffffff;
            }
            return;
        }
        int start=state=="move"?176:23;
        for(int y=0;y<16;y++) for(int x=0;x<16;x++)
            pixels[(y+139)*width+start+x]= Math.Abs(x-8)+Math.Abs(y-8)<5?0xE9FAFF:
                Math.Abs(x-8)+Math.Abs(y-8)<8?0x159EEC:0x163658;
    }

    // Draw independent anti-aliased numerals over light and dark scenes.
    // Use a fixed outlined percent sign so this also checks digit spacing.
    private static void GaugeDigits()
    {
        const int w=64,h=22;
        var image=new byte[w*h*4];
        using var raster=new System.Drawing.Bitmap(80,22);
        using var dc=System.Drawing.Graphics.FromImage(raster);
        using var font=new System.Drawing.Font("Malgun Gothic",12,System.Drawing.GraphicsUnit.Pixel);
        dc.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        dc.Clear(System.Drawing.Color.Black);
        using var format=System.Drawing.StringFormat.GenericTypographic;
        for(int d=0;d<10;d++)
            dc.DrawString(d.ToString(),font,System.Drawing.Brushes.White,d*8,0,format);
        int top=Enumerable.Range(0,22).First(y=>Enumerable.Range(0,7).Any(x=>raster.GetPixel(x,y).G>100));
        foreach(byte background in new byte[]{45,220})
        for(int value=0;value<=100;value++)
        {
            Array.Fill(image,background);
            void Dot(int x,int y,int light)=>Array.Fill(image,(byte)light,((y+5)*w+x)*4,3);
            string[] suffix=["8743479733689","8479738487599","5684954594899","3773863956989","3684957833479",
                "4489749479847","5743387594865","6886594683774","8883954594865","8856848479837","8863379843478"];
            for(int y=0;y<11;y++) for(int x=0;x<13;x++) Dot(35+x,y,(suffix[y][x]-'0')*28);
            int left=35;
            foreach(char c in value.ToString().Reverse())
            {
                left-=7;
                double Ink(int x,int y)=>x is <0 or >6 || y is <1 or >9 ? 0 :
                    raster.GetPixel((c-'0')*8+x,top+y-1).G/255d;
                for(int y=0;y<11;y++) for(int x=0;x<7;x++)
                {
                    double edge=0;
                    for(int dy=-1;dy<=1;dy++) for(int dx=-1;dx<=1;dx++) edge=Math.Max(edge,Ink(x+dx,y+dy));
                    double ink=Ink(x,y);
                    Dot(left+x,y,(int)(255*ink+(1-ink)*(70*edge+background*(1-edge))));
                }
            }
            int? read=TuairimGauge.Read(image,w,new(0,0,w,h),new(0,0,w,h));
            if(read!=value) throw new Exception($"Boost {value}% on {background} read as {read}%");
            // Place the same percentage below a 25px arrow button. Random percentages
            // in chat or on a boss bar must not acquire the gauge.
            var hud=new byte[64*42*4];
            Buffer.BlockCopy(image,3*64*4,hud,17*64*4,(h-3)*64*4);
            var client=new Int32Rect(0,0,64,42);
            if(HudDiscovery.Gauge(hud,64,client,null,default)!=null) throw new Exception("bare percentage");
            for(int x=23;x<46;x++) Array.Fill(hud,(byte)221,(4*64+x)*4,3);
            var found=HudDiscovery.Gauge(hud,64,client,null,default);
            if(found==null || TuairimGauge.Read(hud,64,client,found)!=value)
                throw new Exception($"Auto gauge {value}% on {background}");
        }
        Console.WriteLine("PASS boost 0–100% over light and dark backgrounds");
    }

    private static void BlinkingBuffList()
    {
        const int stride=374;
        var client=new Int32Rect(9,7,350,336);
        var pixels=new byte[stride*350*4];
        int At(int x,int y)=>((client.Y+y)*stride+client.X+x)*4;
        var song=EffectCatalog.All.Single(e=>e.Id==192).Rule;
        var march=EffectCatalog.All.Single(e=>e.Id==193).Rule;
        var settings=new AlertSettings();
        settings.Buffs.Enabled=true;
        settings.Buffs.Rules=[march];
        var scan=new EffectScan(settings,client.Width,client.Height);
        var expected=new RectData(20,18,300,288);
        RectData? Frame(int ms,int hidden=0,int count=11,bool divider=true)
        {
            Array.Fill(pixels,(byte)24);
            if(divider)
                for(int j=0;j<2;j++) Array.Fill(pixels,(byte)9,At(33,18+230+j),275*4);
            for(int row=0;row<count;row++)
            {
                if((hidden&(1<<row))!=0) continue;
                int y=18+13+row*24+(row>=9 && divider?10:0);
                var icon=row==10?march:song;
                for(int j=0;j<16;j++) Buffer.BlockCopy(icon.Pixels,j*64,pixels,At(33,y+j),64);
            }
            return scan.Locate(pixels,stride,client,null,ms,default).Buffs?.Box;
        }
        const int aroundDivider=(1<<7)|(1<<8)|(1<<9);
        Check(Frame(0,aroundDivider)==null && Frame(200,aroundDivider)==expected,
            "locate past blinking favourites and first unpinned row on a dim background");
        Check(scan.Read(pixels,stride,client,new(null,"",null,"",0),default)
            .Any(e=>e.Rule==march && e.Present==true),"unpinned buff remains readable during favourite blink");
        Check(Frame(400)==expected && Frame(600,1<<8)==expected && Frame(800,1<<10)==expected &&
            Frame(1000)==expected,"internal and trailing gaps keep the full buff panel");
        Check(Frame(1200,0,10)==expected && Frame(1800,0,10)==expected &&
            Frame(2000,0,10)==(expected with {Height=264}) && Frame(2200)==expected,
            "sustained shrink is confirmed and growth is immediate");
        Check(Frame(2400,0,0,false)==null,"do not keep a hidden panel during shrink delay");
        Check(Frame(3800,1<<6,9,false)==null && Frame(4000,1<<6,9,false)==(expected with {Height=230}),
            "a single group can blink without creating a divider");
    }

    internal static void ChargeImmunity()
    {
        var gain=EffectCatalog.All.Single(e=>e.Id==1215).Rule with { Timing=EffectTiming.Gain };
        var tracker=new EffectTracker();
        long now=0;
        bool Step(bool? present,int? seconds=null,bool row=false,int delta=200)=>
            tracker.Observe(new(gain,false,"self",present,present==true?100:0,"",seconds){UncertainRow=row},now+=delta);
        void Absent(int count)
        {
            for(int i=0;i<count;i++)
                if(Step(false)) throw new Exception("Gain alert on loss");
        }
        Absent(4);
        Check(!Step(true,14) && !Step(false) && !Step(null,row:true) && !Step(false) && Step(true,13),
            "charge immunity gain across missing and obscured samples");
        for(int i=12;i>=1;i--)
        {
            Absent(4);
            if(tracker.Present!=true || Step(true,i)) throw new Exception("Blink rearmed charge immunity");
        }
        Check(!Step(true,0) && !Step(true,0),"no repeated gain at expiry");
        Absent(10);
        Check(tracker.Present==false && !Step(true,12) && Step(true,12),"rearm only after real loss");
        Absent(10);
        Check(!Step(true,1) && !Step(true,0),"late flash cannot trigger a gain");
        Absent(10);
        Check(!Step(true,1) && !Step(true),"late flash with a missing final digit is silent");
        Absent(10);
        Check(!Step(true,15) && !Step(null) && !Step(true,14) && !Step(true,14),
            "hidden list invalidates partial evidence");
        Absent(10);
        Check(!Step(true,13) && !Step(true,12,delta:900) && !Step(true,12),"capture gap invalidates partial evidence");

        // Exercise the real icon and the timer reader with a padded capture.
        const int stride=376;
        var client=new Int32Rect(6,5,360,180);
        var pixels=new byte[stride*200*4];
        int At(int x,int y)=>((client.Y+y)*stride+client.X+x)*4;
        var settings=new AlertSettings();
        settings.Buffs.Enabled=true;
        settings.Buffs.Area=new(new(20,20,300,96),client.Width,client.Height);
        settings.Buffs.Rules=[gain];
        var scan=new EffectScan(settings,client.Width,client.Height);
        EffectSample Frame(bool dim,int timerY=0)
        {
            Array.Fill(pixels,(byte)180);
            for(int y=20;y<116;y++) Array.Fill(pixels,(byte)40,At(20,y),300*4);
            for(int y=0;y<16;y++) for(int x=0;x<64;x++)
                pixels[At(33,38+y)+x]=(byte)(gain.Pixels[64*y+x]/(dim?2:1));
            if(timerY!=0) RedTime((x,y)=>pixels[At(284+x,timerY+y)+2]=255,false,shortBuff:true);
            return scan.Read(pixels,stride,client,new(null,"",null,"",0),default).Single();
        }
        var idle=Frame(true);
        var adjacent=Frame(true,66);
        var dimmed=Frame(true,42);
        var bright=Frame(false,42);
        Check(idle.Present==false && adjacent.Present==false &&
            dimmed is {Present:true,Seconds:20} && bright is {Present:true,Seconds:20},
            $"charge immunity requires same-row timer when dim ({idle.Present},{adjacent.Present},{dimmed.Present}/{dimmed.Seconds},{bright.Present}/{bright.Seconds})");
        tracker=new();
        Check(!tracker.Observe(idle,0) && !tracker.Observe(idle,200) && !tracker.Observe(idle,400) &&
            !tracker.Observe(dimmed,600) && tracker.Observe(bright,800) && !tracker.Observe(dimmed,1000),
            "charge immunity fires once at onset when the first sample is dim");
        foreach(var timing in new[]{EffectTiming.Loss,EffectTiming.Both})
        {
            tracker=new();
            var rule=gain with {Timing=timing};
            int gains=0,losses=0;
            for(int i=0;i<21;i++)
            {
                var frame=i is 4 or 8 or 9 ? bright : idle;
                if(!tracker.Observe(frame with {Rule=rule},i*200)) continue;
                if(frame.Present==true) gains++; else losses++;
            }
            Check(gains==(timing==EffectTiming.Both ? 1 : 0) && losses==1,
                $"charge immunity {timing} distinguishes a blink from final loss");
        }
    }

    internal static void Logic()
    {
        ChargeImmunity();
        BuffLabelChecks.Run();
        GaugeDigits();
        BlinkingBuffList();
        var discovery=new HudSearch(1400);
        var anchor=new RectData(60,80,300,264);
        int searches=0;
        RectData? visible=null;
        RectData? Probe(RectData? prior)
        {
            if(prior==null) { searches++;return visible; }
            return prior==visible ? prior : null;
        }
        Check(discovery.Track(0,Probe)==null && discovery.Track(1200,Probe)==null && searches==1,
            "missing list retries at a bounded rate");
        visible=anchor;
        Check(discovery.Track(1400,Probe)==null && discovery.Track(1600,Probe)==anchor &&
            discovery.Track(1800,Probe)==anchor && searches==2,"verify twice then only inspect cached list");
        visible=anchor with {X=250};
        Check(discovery.Track(2000,Probe)==null && discovery.Track(2200,Probe)==visible && searches==3,
            "discard old coordinates and verify a moved list again");
        visible=null;
        Check(discovery.Track(2400,Probe)==null,"hide stale list on the first missing frame");
        var charge=new TuairimTracker();
        Check(!charge.Observe(89,90,0) && !charge.Observe(90,90,200) && charge.Observe(91,90,400) &&
            !charge.Observe(null,90,600) && !charge.Observe(92,90,800) && !charge.Observe(93,90,1000),
            "confirm threshold before full, no duplicate after occlusion");
        Check(!charge.Observe(10,90,1200) && !charge.Observe(11,90,1400) && !charge.Observe(12,90,1600) &&
            !charge.Observe(90,90,1800) && charge.Observe(90,90,2000),"rearm after confirmed charge drop");
        var late=new TuairimTracker();
        Check(!late.Observe(99,99,0) && !late.Observe(100,99,200) && !late.Observe(100,99,400) &&
            !late.Observe(99,99,600) && !late.Observe(99,99,800),"no late alarm on full or falling gauge");
        Check(new EffectScan(new(){TuairimEnabled=true},960,540).HasWork && TuairimGauge.Region(null,960,540)==null,
            "auto Tuairim sampling without assumed coordinates");
        var chargeOnly=new EffectScan(new(){TuairimEnabled=true,TuairimArea=new(new(450,240,100,32),960,540)},960,540);
        Check(chargeOnly.HasWork && !chargeOnly.NeedsBoss && chargeOnly.ReadTuairim(new byte[960*540*4],960,new(0,0,960,540))==null &&
            TuairimGauge.Region(new(new(450,240,100,32),960,540),1160,640)==new RectData(550,290,100,32),
            "standalone gauge ignores blank frames and follows the client center");
        var catalog=EffectCatalog.All;
        Check(catalog.Count(e=>!e.Boss)==134 && catalog.Count(e=>e.Boss)==54 &&
            catalog.Select(e=>e.Id).Distinct().Count()==catalog.Count && catalog.All(e=>e.Rule.Valid && e.Icon.IsFrozen),
            "packaged KR status names and 16px icons");
        Check(catalog.Where(e=>e.Boss && e.Matches("잿빛 연막술")).Select(e=>e.Id).SequenceEqual(new[]{1164,1165,351})
            && catalog.First(e=>e.Boss && e.Matches("데마")).Id==1166,"grouped debuffs searchable by skill name");
        EffectRule Icon(int id)=>catalog.Single(e=>e.Id==id).Rule;
        Check(catalog.Where(e=>e.Boss && e.Matches("카트물풍선")).Select(e=>e.Id).SequenceEqual(new[]{598,594}) &&
            !EffectScan.SameIcon(Icon(598),Icon(594)) && Icon(598).When==EffectTiming.Expiry && Icon(594).When==EffectTiming.Loss,
            "distinct Kart defense and slow icons searchable together");
        Check(EffectScan.SameIcon(Icon(406),Icon(407)) && EffectScan.SameIcon(Icon(59),Icon(676)) &&
            !EffectScan.SameIcon(Icon(1186),Icon(1225)), "distinguish similar pet buffs and flag icon conflicts");
        Check(Icon(63).Name=="공격력 증가" && catalog.Single(e=>e.Id==63).Matches("물리 공격력 강화") &&
            EffectCatalog.GameName(Icon(63) with {Name="내 물공포"})=="공격력 증가" &&
            EffectCatalog.GameName(Icon(476) with {Name="나의 특성"})=="급소 관통",
            "canonical buff names survive renames while old labels remain searchable");
        Check(EffectScan.SameIcon(Icon(63),Icon(476)) &&
            !EffectCatalog.SameEffect(Icon(63),Icon(476),false) &&
            !EffectCatalog.SameEffect(Icon(63),Icon(985),false) &&
            !EffectCatalog.SameEffect(Icon(59),Icon(676),false) &&
            EffectCatalog.SameEffect(Icon(177),Icon(649),false) &&
            EffectCatalog.SameEffect(Icon(392),Icon(504),true),
            "buff identity includes the label and shared boss icons remain one rule");
        var capturedAttack=Icon(63) with {CatalogId=0,Name="공격력증가"};
        Check(EffectCatalog.SameEffect(Icon(63) with {Name="물공포"},capturedAttack,false) &&
            !EffectCatalog.SameEffect(Icon(476),capturedAttack,false) &&
            EffectCatalog.SameEffect(Icon(476),capturedAttack with {Name="급소 관통"},false),
            "manual captures use the submitted game label independently of catalog display names");
        Check(new[]{192,193,680,511,177,63,1150,435,1040,1186,1225,645,406,407,408,1164,1165,1166,392,912,1138}
            .All(id=>Icon(id).When==EffectTiming.Expiry) && Icon(59).When==EffectTiming.Both &&
            new[]{938,1120,1179}.All(id=>Icon(id).When==EffectTiming.Both) &&
            new[]{943,796,802,1177,1189,1208,1209,1256,1224,1257,1061,1222,1223,1255,1221}.All(id=>Icon(id).When==EffectTiming.Loss) &&
            new[]{800,1123,1144,1146,1159}.All(id=>Icon(id).When==EffectTiming.Expiry),"timed and toggle defaults");
        var old=new AlertSettings();
        old.Buffs.Rules.Add(Icon(59) with {Timing=null});
        old.Buffs.Rules.Add(Icon(177) with {Timing=null,OnGain=true});
        old.Buffs.Rules.Add(Icon(680) with {Timing=EffectTiming.Loss});
        old.Normalize();
        Check(old.Buffs.Rules.Take(3).Select(r=>r.When).SequenceEqual(new[]{EffectTiming.Both,EffectTiming.Gain,EffectTiming.Loss}),
            "migrate legacy defaults while keeping explicit conditions");
        var fresh=new GameProfile().Alerts;
        var buffs=fresh.Buffs.Rules;
        var debuffs=fresh.Debuffs.Rules;
        bool Included(int id)
        {
            var entry=catalog.Single(e=>e.Id==id);
            return (entry.Boss?debuffs:buffs).Count(r=>EffectCatalog.SameEffect(r,entry.Rule,entry.Boss))==1;
        }
        Check(new[]{192,193,680,511,177,63,1150,435,1040,1160,1186,1225,645,406,407,408,59,1164,1165,1166,392,504,912,913,211,1138,1026,1093,1094}.All(Included)
            && catalog.Where(e=>e.Rule.Arcana!=null).All(e=>Included(e.Id)) &&
            buffs.Concat(debuffs).All(r=>r.Valid && r.Alert.Enabled==(r.CatalogId is not (1026 or 1176)) && r.When==Icon(r.CatalogId).When),
            $"unique default effects ({buffs.Count} buffs, {debuffs.Count} debuffs) including Hanged Man");
        Check(catalog.Single(e=>e.Id==1026).Matches("매달린남자") && Icon(1026).Name.Contains("공통"),"shared card shown by name");
        var priorBuffs=new EffectGroup {DefaultsAdded=true,SelectedArcana="알케믹 스팅어",Rules=[
            Icon(63) with {Name="물리 공격력 강화",Alert=new(true,"tone/2","물공")},
            Icon(406) with {Name="라데카 · 브레스/비전/마이트",Alert=new(false,"tone/1","내 라데카"),Timing=EffectTiming.Gain},
            Icon(1224) with {Name="흐름 / 격류",Alert=new(true,PatternAlert.Silent)},
            Icon(1040) with {Name="대 축복의 코르플레 나팔",Alert=new(false,"tone/2")},
            Icon(1120) with {Name="엘레멘탈 인젝션"}
        ]};
        var retained=priorBuffs.Rules.ToArray();
        priorBuffs.Normalize(false);
        EffectRule Upgraded(int id)=>priorBuffs.Rules.Single(r=>r.CatalogId==id);
        Check(priorBuffs.Rules.Count==9 && priorBuffs.Rules.Select(r=>r.Id).Distinct().Count()==9 &&
            retained.All(r=>Upgraded(r.CatalogId).Id==r.Id) && Upgraded(63).Alert==retained[0].Alert &&
            new[]{63,406,407,408,1224,1204,1040,1160,1120}.All(id=>Upgraded(id).Name==Icon(id).Name),
            "split combined buff names once, preserving original IDs and correcting stock names");
        Check(new[]{406,407,408}.All(id=>Upgraded(id).When==EffectTiming.Gain && Upgraded(id).Alert==retained[1].Alert) &&
            Upgraded(1204).Alert==retained[2].Alert && Upgraded(1160).Alert==retained[3].Alert &&
            priorBuffs.SelectedRules.Count(r=>r.Arcana=="알케믹 스팅어")==2,
            "new sibling rules inherit timing, enabled state, sound and message");
        priorBuffs.Rules.Remove(Upgraded(407));
        priorBuffs=ProfileService.Copy(priorBuffs);
        priorBuffs.Normalize(false);
        Check(priorBuffs.Rules.Count==8 && priorBuffs.Rules.All(r=>r.CatalogId!=407),
            "deleted shared-icon buff stays deleted after reload");
        var retainedBuff=new EffectGroup {DefaultsAdded=true,SelectedArcana="",Rules=[
            Icon(63) with {Name="내 포션",Alert=new(false,"tone/3")},Icon(476) with {Alert=new(true,PatternAlert.Silent)}
        ]};
        retainedBuff.Normalize(false);
        Check(retainedBuff.Rules.Count==2 && retainedBuff.Rules[0].Name=="내 포션" &&
            retainedBuff.Rules[0].Alert.Sound=="tone/3" && retainedBuff.Rules[1].Alert.Sound==PatternAlert.Silent,
            "custom display names and independent sounds survive migration without restoring missing families");
        var migrated=new AlertSettings();
        var prior=new EffectGroup {DefaultsAdded=true, Enabled=true,Rules=[
            Icon(938) with {Timing=EffectTiming.Expiry,CatalogId=0,Arcana=null,Name="마나피어싱",Alert=new(false,"tone/2","내 문구")},
            Icon(943) with {Timing=EffectTiming.Gain,CatalogId=0,Arcana=null},
            Icon(1058) with {Timing=EffectTiming.Expiry,CatalogId=0},
            Icon(939) with {Timing=EffectTiming.Expiry,CatalogId=0,Name="직접 설정"}
        ]};
        prior.Normalize(false);
        Check(prior.Rules.Count==3 && prior.Rules[0].When==EffectTiming.Both && prior.Rules[0].Alert==new PatternAlert(false,"tone/2","내 문구")
            && prior.Rules[1].When==EffectTiming.Gain && prior.Rules[2].Name=="직접 설정" && prior.SelectedRules.Count()==1,
            "0.11.1 defaults migrate once without restoring deleted or overwriting custom rules");
        prior.SelectedArcana="다크 메이지";
        prior.Rules[0]=prior.Rules[0] with {Timing=EffectTiming.Expiry};
        var saved=ProfileService.Copy(prior);
        saved.Normalize(false);
        Check(saved.SelectedRules.Count()==3 && saved.Rules[0].When==EffectTiming.Expiry,"arcana and later explicit choice survive reload");
        fresh.Buffs.Enabled=true;
        fresh.Buffs.Area=new(new(0,0,64,64),64,64);
        EffectSample[] Scanned()=>new EffectScan(fresh,64,64).Read(new byte[64*64*4],64,new(0,0,64,64),new(null,"",100,"",0,null),default);
        Check(Scanned().Length==17 && Scanned().All(s=>s.Rule.Arcana==null),"only common buffs scanned by default");
        fresh.Buffs.IncludeCommon=false;
        Check(!fresh.Buffs.Active && Scanned().Length==0,"no work without a selected category");
        fresh.Buffs.SelectedArcana="다크 메이지";
        Check(Scanned().Select(s=>s.Rule.CatalogId).Order().SequenceEqual(new[]{938,943}),"only selected arcana sent to scanner");
        fresh.Buffs.SelectedArcana="세인트 바드";
        Check(Scanned().Length==4 && Scanned().All(s=>s.Rule.Arcana=="세인트 바드"),"switching arcana excludes previous group");
        var legacy=System.Text.Json.JsonSerializer.Deserialize<EffectGroup>(
            """{"SelectedArcanas":["다크 메이지","세인트 바드","미지원"],"IncludeCommon":false}""")!;
        legacy.Normalize(false);
        Check(legacy.SelectedArcana=="세인트 바드" && !legacy.IncludeCommon &&
            ProfileService.Copy(legacy).SelectedArcanas is ["세인트 바드"],"last supported legacy selection survives round trip");
        var existing=new EffectGroup {DefaultsAdded=true,Rules=[Icon(1164)]};
        existing.Normalize(true);
        Check(debuffs.Count==12 && Included(598) && !Included(594) && existing.Rules.Count==5 && existing.Rules.Any(r=>r.CatalogId==598),
            "Kart defense is a default, slow is optional");
        Check(debuffs.Count(r=>(r.CatalogId is 1093 or 1094) && r.Name.Contains("프라가라흐") &&
            r.Alert==PatternAlert.Default && r.When==EffectTiming.Loss)==2,"Fragarach protection and magic protection enabled separately");
        Check(Included(1176) && existing.Rules[1].CatalogId==1176
            && existing.Rules[1].When==EffectTiming.Expiry && existing.Rules[1].Alert.Sound==null,"add Dissonance once without restoring other defaults");
        Check(!existing.Rules[1].Alert.Enabled,"Dissonance off when added to legacy list");
        var enabledPair=new EffectGroup {DefaultsAdded=true,DefaultRevision=1,Enabled=true,Rules=[
            Icon(1026) with {CatalogId=0,Alert=new()},Icon(1176) with {Alert=new()}]};
        enabledPair.Normalize(true);
        Check(enabledPair.Active && enabledPair.Enabled && enabledPair.Rules.Count==5 &&
            enabledPair.Rules.Take(2).All(r=>!r.Alert.Enabled),"disable both unchanged defaults without touching master switch");
        enabledPair.Rules[0]=enabledPair.Rules[0] with {Alert=new()};
        enabledPair.Rules.RemoveRange(1,enabledPair.Rules.Count-1);
        var optedIn=ProfileService.Copy(enabledPair);
        optedIn.Normalize(true);
        Check(optedIn.Active && optedIn.Rules.Single().CatalogId==1026,"keep manual opt-in and deletion across reload");
        var userSound=Icon(1176) with {Alert=new(true,"tone/2")};
        var configured=new EffectGroup {DefaultsAdded=true,DefaultRevision=1,Rules=[userSound]};
        configured.Normalize(true);
        Check(configured.Rules.Count==4 && configured.Rules[0]==userSound,"keep customized active Dissonance and missing Hanged Man");
        existing.Rules.RemoveAt(1);
        existing=ProfileService.Copy(existing);
        existing.Normalize(true);
        Check(existing.Rules.Count==4 && existing.Rules.All(r=>r.CatalogId!=1176),"Dissonance stays deleted after reload");
        var personal=Icon(1176) with {Name="내 불협",Timing=EffectTiming.Loss,Alert=new(false,PatternAlert.Silent)};
        var custom=new EffectGroup {DefaultsAdded=true,Rules=[personal]};
        custom.Normalize(true);
        Check(custom.Rules.Count==4 && custom.Rules[0]==personal,"preserve customized Dissonance");
        var previous=new EffectGroup {DefaultsAdded=true,DefaultRevision=2,Rules=[Icon(1176) with {Alert=new()}]};
        previous.Normalize(true);
        previous.Normalize(true);
        Check(previous.Rules.Count==4 && previous.Rules[0].Alert.Enabled &&
            previous.Rules.Single(r=>r.CatalogId==598).Alert==PatternAlert.Default,"add Kart once, keep manual Dissonance opt-in and previous deletions");
        var kart=Icon(598) with {Name="내 물풍선",CatalogId=0,Alert=new(false,"tone/2")};
        var manual=new EffectGroup {DefaultsAdded=true,DefaultRevision=2,Rules=[kart]};
        manual.Normalize(true);
        Check(manual.Rules.Count==3 && manual.Rules.Single(r=>EffectScan.SameIcon(kart,r))==kart,"preserve custom Kart icon without a duplicate");
        var customProtection=Icon(1093) with {Name="내 프라",Timing=EffectTiming.Gain,Alert=new(false,PatternAlert.Silent)};
        var priorStrip=new EffectGroup {DefaultsAdded=true,DefaultRevision=3,Rules=[customProtection]};
        priorStrip.Normalize(true);
        Check(priorStrip.Rules.Count==2 && priorStrip.Rules[0]==customProtection &&
            priorStrip.Rules[1].CatalogId==1094,"add only missing Fragarach debuff to existing profile");
        priorStrip.Rules.RemoveAt(1);
        priorStrip.Normalize(true);
        Check(priorStrip.Rules.Single()==customProtection,"do not resurrect a deleted Fragarach debuff");
        Check(SoundCatalog.EffectDefault(true,[])=="tone/3" && SoundCatalog.EffectDefault(false,[])=="tone/2","missing library uses built-in effect tones");
        var oldBoost=new AlertSettings{TuairimSound="tone/1"};
        oldBoost.Normalize();
        Check(oldBoost.TuairimSound==SoundCatalog.TuairimId &&
            SoundCatalog.ResolveTuairim(oldBoost.TuairimSound,[])=="tone/1","migrate former Tuairim default with built-in fallback");
        foreach(string id in new[]{PatternAlert.Silent,"local/custom.wav","tone/2"})
        {
            var boostChoice=new AlertSettings{TuairimSound=id};
            boostChoice.Normalize();
            Check(boostChoice.TuairimSound==id && SoundCatalog.ResolveTuairim(id,[])==id,"preserve Tuairim choice "+id);
        }
        var mine=Icon(192) with {Name="내 비바체",Alert=new(false,"tone/2","직접 지정"),Timing=EffectTiming.Gain};
        migrated.Buffs.Rules.Add(mine);
        migrated.Buffs.Enabled=true;
        migrated.Normalize();
        Check(migrated.Buffs.Enabled && migrated.Buffs.Rules.First()==mine && migrated.Buffs.Rules.Count==buffs.Count &&
            !migrated.Debuffs.Enabled && migrated.Debuffs.Rules.Count==debuffs.Count,"preserve renamed, disabled and customized existing rules");
        migrated.Buffs.Rules.Clear();
        migrated.Debuffs.Rules.RemoveAt(0);
        var copy=ProfileService.Copy(migrated);
        copy.Normalize();
        Check(copy.Buffs.Rules.Count==0 && copy.Debuffs.Rules.Count==debuffs.Count-1,"saved deletions do not resurrect");
        var rule=new EffectRule("테스트",16,16,new byte[1024],new());
        var tracker=new EffectTracker();
        long clock=0;
        bool Step(bool? visible,string name="A",int delta=200)=>
            tracker.Observe(new(rule,true,name,visible,0,""),clock+=delta);
        Check(!Step(false)&&!Step(false)&&!Step(false)&&!Step(true)&&!Step(true)&&tracker.Present==true,
            "baseline and confirmed application");
        Check(!Step(false)&&!Step(true)&&!Step(false)&&!Step(false)&&Step(false)&&!Step(false),
            "three consecutive missing frames and no repeat");
        Check(!Step(true)&&!Step(true)&&!Step(false)&&!Step(false)&&Step(false),"re-arm on application");
        Check(!Step(true)&&!Step(true)&&!Step(null)&&!Step(false)&&!Step(false)&&!Step(false),
            "hidden panel resets baseline");
        Check(!Step(true)&&!Step(true)&&!Step(false,"B")&&!Step(false,"B")&&!Step(false,"B"),
            "different boss does not trigger removal");
        Check(!Step(true)&&!Step(true)&&!Step(false,"A",1000)&&!Step(false)&&!Step(false),"stale frames discarded");
        rule=rule with {OnGain=true};
        Check(!Step(true)&&Step(true)&&!Step(true),"application rule fires only once");
        rule=Icon(59);
        tracker=new();
        Check(!Step(false)&&!Step(false)&&!Step(false)&&!Step(true)&&Step(true)&&!Step(true)&&
            !Step(false)&&!Step(false)&&Step(false)&&!Step(false),"mana shield gain and loss once each");
        tracker=new();
        bool Time(int? seconds,string name="B",bool minutes=false) =>
            tracker.Observe(new(Icon(1164),true,name,true,100,"",seconds,minutes),clock+=200);
        Check(!Time(240,minutes:true)&&!Time(32)&&!Time(30)&&!Time(31)&&!Time(30)&&Time(30)
            &&!Time(29)&&!Time(null)&&!Time(29)&&!Time(29),"stable deadline with no repeat or spurious early warning");
        Check(!tracker.Observe(new(Icon(1164),true,null,null,0,""),clock+=200) && !Time(29) && !Time(29),
            "no duplicate expiry after a missed boss name");
        Check(!Time(120)&&!Time(120)&&!Time(31)&&!Time(29)&&Time(28),"re-arm refreshed duration and tolerate dropped 30");
        Check(!Time(30,"C")&&!Time(30,"D")&&!Time(null,"D")&&!Time(14,"D")&&!Time(14,"D"),
            "different boss, unreadable timer and short remaining duration are silent");
        bool Hidden()=>tracker.Observe(new(Icon(1164),true,null,null,0,"보스 확인 대기"),clock+=200);
        tracker=new();
        Check(!Hidden()&&!Time(17)&&!Time(17),"initial boss discovery is not a return");
        Check(!Time(39)&&!Time(39)&&!Hidden()&&!Hidden()&&!Time(null)&&!Time(27)&&Time(26)&&!Time(26),
            "return at 27s confirms once even after an unreadable frame");
        Check(!Hidden()&&!Time(14)&&!Time(14)&&!Hidden()&&!Time(4)&&!Time(3),
            "repeated boss disappearances cannot replay a warning");
        Check(!Time(120,minutes:true)&&!Time(120,minutes:true)&&!Hidden()&&!Time(30)&&Time(30),
            "refreshed debuff can warn at exactly 30s after return");
        tracker=new();
        Check(!Time(39)&&!Hidden()&&!Time(19,"C")&&!Time(19,"C"),"different boss does not inherit a missed deadline");
        Check(!Hidden()&&!Time(45,"C")&&!Time(45,"C")&&!Time(18,"C")&&!Time(18,"C"),
            "return above 30 closes the catch-up window");
        Check(!Hidden()&&!Time(3,"C")&&!Time(25,"C")&&Time(25,"C"),"reject isolated low reading after return");
        tracker=new();
        rule=Icon(1164);
        Check(!Time(39)&&!Hidden()&&!Step(false,"B")&&!Step(false,"B")&&!Step(false,"B")&&!Time(14)&&!Time(14),
            "confirmed absent effect does not warn on a later short application");
        tracker=new();
        bool Buff(int? seconds)=>tracker.Observe(new(Icon(177),false,"self",seconds.HasValue?true:null,0,"",seconds),clock+=200);
        Check(!Buff(39)&&!Buff(null)&&!Buff(27)&&!Buff(27),"personal buff timing stays unchanged");
        var area=EffectArea.Above(new(new(2076,1971,102,30),3840,2160,new(1659,1971,261,30)));
        Check(area?.Box==new RectData(1657,1930,523,36),"derive debuff band from boss frame");
        DarkPanels();
    }

    internal static void DarkPanels()
    {
        const int w=640,h=280,stride=664;
        var client=new Int32Rect(8,3,w,h);
        var pixels=new byte[stride*(h+10)*4];
        var settings=new AlertSettings{Health=new(new(469,228,102,30),w,h,new(52,228,260,30))};
        EffectRule Icon(int id)=>EffectCatalog.All.Single(e=>e.Id==id).Rule with {Alert=new(),Timing=EffectTiming.Expiry};
        var buff=Icon(177);
        var debuff=Icon(1164);
        settings.Buffs.Enabled=settings.Debuffs.Enabled=true;
        settings.Buffs.Area=new(new(20,20,300,128),w,h);
        settings.Buffs.Rules=[buff];
        settings.Debuffs.Rules=[debuff];
        var panel=settings.Buffs.Area.Box;
        var strip=settings.DebuffArea!.Box;
        int At(int x,int y)=>((y+client.Y)*stride+x+client.X)*4;
        void Fill(RectData box,byte value)
        {
            for(int y=box.Y;y<box.Y+box.Height;y++) Array.Fill(pixels,value,At(box.X,y),box.Width*4);
        }
        void Stamp(EffectRule icon,int x,int y)
        {
            for(int row=0;row<16;row++) Array.Copy(icon.Pixels,row*64,pixels,At(x,y+row),64);
        }
        void Red(int x,int y)=>pixels[At(x,y)+2]=255;
        var scan=new EffectScan(settings,w,h);
        EffectSample[] Read(bool boss=true)=>scan.Read(pixels,stride,client,new(null,"",boss?85:null,"",0,boss?"보스":null),default);
        Array.Fill(pixels,(byte)12);
        Fill(panel,7);
        Fill(strip,7);
        Check(Read().All(s=>s.Present==false),"low-contrast empty buff and boss panels");
        var image=BitmapSource.Create(stride,h+10,96,96,PixelFormats.Bgr32,null,pixels,stride*4);
        Check(EffectRegion.Refine(image,new(panel.X+client.X-4,panel.Y+client.Y-4,panel.Width+8,panel.Height+8))==
            new Int32Rect(panel.X+client.X,panel.Y+client.Y,panel.Width,panel.Height),"refine dim buff panel");
        Array.Clear(pixels);
        var blank=Read();
        Check(blank[0].Present==null && blank[1].Present==false && Read(false)[1].Present==null,
            "blank buffs wait, empty automatic strip requires a recognized boss");
        settings.Debuffs.Area=settings.DebuffArea;
        scan=new(settings,w,h);
        Check(Read().All(s=>s.Present==null),"blank manual regions never report loss");
        Stamp(buff,33,38);
        Stamp(debuff,strip.X+8,strip.Y+4);
        RedTime((x,y)=>Red(284+x,42+y),false);
        RedTime((x,y)=>Red(strip.X+8+x,strip.Y+24+y),true);
        var active=Read();
        Check(active.All(s=>s.Present==true && s.Seconds==30),"icons and red timers on black, both panels");
        EffectSample WhiteTime(int offset,params int[] columns)
        {
            int left=strip.X+8;
            Fill(new(left-1,strip.Y+20,18,15),0);
            for(int x=0;x<columns.Length;x++) for(int y=0;y<12;y++)
                if((columns[x]&(1<<y))!=0) Array.Fill(pixels,(byte)255,At(left+offset+x,strip.Y+22+y),3);
            return Read().Single(s=>s.Boss);
        }
        EffectSample WhiteSeconds(params int[] columns)=>WhiteTime(3,columns);
        Check(WhiteSeconds(0x180,0x120,0x118,0x7fc,0x100,0,0x43c,0x424,0x424,0x244,0x180).Seconds==45 &&
            WhiteSeconds(0,8,0x7fc,0,0,0,0,8,0x7fc,0,0).Seconds==11,"white boss seconds without a suffix");
        var thirty=WhiteSeconds(0x404,0x444,0x444,0x3f8,0x100,0,0x3f8,0x404,0x404,0x404,0x3f8);
        var expiry=new EffectTracker();
        Check(thirty.Seconds==30 && !expiry.Observe(thirty,100) && expiry.Observe(thirty,300) &&
            !expiry.Observe(thirty,500) && WhiteSeconds().Seconds==null,"white boss 30 fires once, blank remains unknown");
        EffectSample Minutes(int[] digit,int gap)
        {
            int[] m=[0x7fc,0x1c,0x60,0x180,0x600,0x180,0x60,0x3c,0x7fc];
            return WhiteTime(1,digit.Concat(new int[gap]).Concat(m).ToArray());
        }
        Check(Minutes([0x43c,0x424,0x424,0x244,0x180],1) is {MinutesOnly:true,Seconds:300} &&
            Minutes([0x3f0,0x408,0x424,0x424,0x3c4],2) is {MinutesOnly:true,Seconds:360},"compact 5M and wider 6M");
        Check(Read(false)[1].State=="보스 확인 대기","visible icon cannot bypass boss identity");
        Stamp(Icon(59),33,38);
        Stamp(Icon(1166),strip.X+8,strip.Y+4);
        Check(Read().All(s=>s.Present==false),"untracked native icons keep both panels verifiable");
        settings.Debuffs.Rules=[Icon(598),Icon(594)];
        RedTime((x,y)=>Red(strip.X+8+x,strip.Y+24+y),true);
        scan=new(settings,w,h);
        foreach(int id in new[]{598,594})
        {
            Stamp(Icon(id),strip.X+8,strip.Y+4);
            var samples=Read().Where(s=>s.Boss).ToArray();
            Check(samples.Length==2 && samples.Single(s=>s.Rule.CatalogId==id) is {Present:true,Seconds:30} &&
                samples.Single(s=>s.Rule.CatalogId!=id).Present==false,"distinguish Kart icon on black "+id);
        }
        Array.Clear(pixels);
        for(int x=30;x<210;x++) Red(x,42);
        Check(Read().All(s=>s.Present==null),"unrelated bright detail on dark screen is not a panel");

        // Keep other native rows visible so that a panel-wide visibility test
        // alone cannot distinguish an inventory window from an actual toggle.
        // Use a unique toggle icon in this text-free fixture. The real frame below covers Mana Shield.
        var shield=Icon(938) with {Timing=EffectTiming.Both,Arcana=null};
        settings.Buffs.Rules=[shield,buff];
        settings.Debuffs.Rules=[debuff];
        scan=new(settings,w,h);
        var shieldTracker=new EffectTracker();
        long tick=0;
        bool Shield(bool? expected)
        {
            var samples=Read();
            if(samples[0].Present!=expected || samples[1].Present!=true || samples[2].Present!=true)
                throw new Exception($"Unexpected shield state {samples[0].State}, visible={samples[0].Present}, expected {expected}");
            return shieldTracker.Observe(samples[0],tick+=200);
        }
        Array.Fill(pixels,(byte)170);
        Fill(panel,65);
        Fill(strip,65);
        Stamp(debuff,strip.X+8,strip.Y+4);
        Stamp(buff,33,33);
        Stamp(shield,33,57);
        Stamp(Icon(192),33,81);
        var uncovered=(byte[])pixels.Clone();
        Check(!Shield(true)&&!Shield(true),"shield visible before inventory");
        foreach(byte theme in new byte[]{220,18})
        {
            Fill(new(10,51,160,27),theme);
            Check(!Shield(null)&&!Shield(null)&&!Shield(null)&&!Shield(null),"partial inventory suppresses shield loss "+theme);
            Array.Copy(uncovered,pixels,pixels.Length);
            Check(!Shield(true)&&!Shield(true),"revealing the same shield is silent "+theme);
        }
        Fill(new(33,51,215,27),65);
        Check(!Shield(null)&&!Shield(null)&&!Shield(null),"missing row inside an otherwise visible list is unknown");
        Array.Copy(uncovered,pixels,pixels.Length);
        Check(!Shield(true)&&!Shield(true),"no gain on clearing an internal obstruction");
        Stamp(Icon(192),33,57);
        Fill(new(33,81,16,16),65);
        Check(!Shield(false)&&!Shield(false)&&Shield(false)&&!Shield(false),"genuine removal compacts the list and fires once");
        Stamp(shield,33,57);
        Check(!Shield(true)&&Shield(true)&&!Shield(true),"genuine shield reapplication still fires once");
        for(int y=57;y<73;y++) for(int x=33;x<49;x++)
            for(int c=0;c<3;c++) pixels[At(x,y)+c]/=2;
        Check(!Shield(false)&&!Shield(false)&&Shield(false),"dimmed native frame is a visible disabled buff");
        Array.Clear(pixels);
        Stamp(debuff,strip.X+8,strip.Y+4);
        Stamp(buff,33,33);
        Stamp(shield,33,57);
        Stamp(Icon(192),33,81);
        Check(!Shield(true)&&Shield(true),"dark panel remains readable");
        Fill(new(25,51,150,27),0);
        Check(!Shield(null)&&!Shield(null)&&!Shield(null),"dark inventory over the middle row is not a toggle");
    }

    private static void RedTime(Action<int,int> put,bool boss,bool shortBuff=false)
    {
        string[] digits=["####...###..","...##.#...#.","...##.#...#.","...#..#...#.",".###..#...#.","...##.#...#.","...##.#...#.","...##.#...#.","####...###.."];
        string[] two=[".###.","#...#","....#","....#","...#.","..#..",".#...","#....","#####"];
        string[] unit=boss ? ["....","....","....",".###","#...","###.","...#","...#","###."] :
            ["...##....",".........",".######..",".....#...","...###...","###...##.","....#....","....#....","#########"];
        for(int y=0;y<9;y++)
        {
            string line=(shortBuff ? two[y]+digits[y][5..] : digits[y])+unit[y];
            for(int x=0;x<line.Length;x++) if(line[x]=='#') put(x,y-(x>=12 && !boss ? 1 : 0));
        }
    }

    private static void CheckDiscovery(byte[] pixels,int width,int height,bool brontanas,int? percent)
    {
        var automatic=GameProfile.Create().Alerts;
        automatic.Party.Enabled=true;
        var live=new BossCapture(new Target(0,0,"","","",""),new(),width,height)
            { Scan=new EffectScan(automatic,width,height) };
        var engine=BossOcr.CreateEngine();
        var client=new Int32Rect(0,0,width,height);
        BossReading Frame(long now)=>live.ReadHudAsync(engine,pixels,width,client,now,default).GetAwaiter().GetResult();
        var clock=Stopwatch.StartNew();
        var pending=Frame(0);
        var first=clock.ElapsedMilliseconds;
        var result=Frame(200);
        Console.WriteLine($"Auto HUD {first}/{clock.ElapsedMilliseconds-first} ms {result.BossName} {result.Percent}% {result.Regions} gauge={result.TuairimPercent}");
        Check(pending.TuairimPercent==null && pending.Party?.Length==0 && pending.Regions?.Buffs==null,"wait for stable HUD anchors");
        Check(result.BossName==(brontanas?"브론타나스":"고목의 페타크") && result.Percent==(brontanas?12:100) &&
            result.Regions?.Debuffs!=null,"automatic HP and debuff strip without saved regions");
        Check(result.TuairimPercent==percent && result.Party is [{IsSelf:true,Life:PartyLife.Alive}],"automatic gauge and party");
        Check(result.Regions?.Buffs?.Box is {} list && list.X==(brontanas?441:445) && list.Y==(brontanas?785:778) &&
            result.Effects!.Any(e=>!e.Boss && e.Present==true),"automatic movable buff list");
        Check(automatic.Health==null && automatic.Buffs.Area==null && automatic.TuairimArea==null && automatic.Party.Area==null,
            "discovery never overwrites saved areas");
        if(!brontanas) return;
        Check(result.Effects!.Any(s=>s.Boss && s.Present==true && s.Seconds==45),
            "automatic strip reads white seconds under a boss icon");

        // Exercise loss, translation and reacquisition using only the supplied UI in memory.
        var original=(byte[])pixels.Clone();
        void Move(int x,int y,int w,int h,int dx,int dy)
        {
            for(int j=0;j<h;j++)
                Buffer.BlockCopy(original,((y+j)*width+x)*4,pixels,((dy+j)*width+dx)*4,w*4);
        }
        Array.Clear(pixels);
        // Keep party and overhead icons, but no buff list or gauge button.
        Move(0,110,340,110,0,110);
        Move(3250,470,250,120,3250,470);
        Move(2088,1092,48,18,2088,1092);
        var hidden=Frame(400);
        hidden=Frame(600);
        Check(hidden.Percent==null && hidden.TuairimPercent==null && hidden.Regions?.Buffs==null &&
            hidden.Effects!.All(e=>e.Present==null),"hidden panels are unknown, unrelated icons and bare percent ignored");
        Array.Clear(pixels);
        Move(0,110,340,110,2720,1120);
        Move(425,770,340,310,3000,200);
        Move(2060,1035,110,86,400,1520);
        Move(1620,1750,590,130,120,75);
        var reacquiring=Frame(2900);
        var moved=Frame(3100);
        Console.WriteLine($"Moved {moved.BossName} {moved.Percent} {moved.Regions} gauge {reacquiring.TuairimPercent}/{moved.TuairimPercent} party {moved.Party?.Length}");
        Check(reacquiring.TuairimPercent==null && moved.TuairimPercent==64 && moved.BossName=="브론타나스" &&
            moved.Percent==12 && moved.Regions?.Buffs?.Box.X==3016 && moved.Regions.Debuffs?.Box.X==147 &&
            moved.Party is [{March:true,IsSelf:true}] && moved.Effects!.Any(s=>!s.Boss && s.Present==true),
            "full client reacquisition after moving all four panels");
        automatic.Buffs.Area=result.Regions!.Buffs;
        var manual=new EffectScan(automatic,width,height);
        Check(manual.Locate(pixels,width,client,null,0,default).Buffs==automatic.Buffs.Area,
            "matching manual area has priority even after the list moves");
        var alt=new EffectScan(new(){Buffs=automatic.Buffs,TuairimEnabled=true,Party=automatic.Party},width-10,height-10);
        var inset=new Int32Rect(3,5,width-10,height-10);
        alt.Locate(pixels,width,inset,null,0,default);
        var located=alt.Locate(pixels,width,inset,null,200,default);
        Check(located.Buffs?.Box.X==3013 && located.Gauge?.Box.Y==1571 && alt.ReadParty(pixels,width,inset)?.Length==1 &&
            alt.ReadTuairim(pixels,width,inset)==64,"client-local coordinates after resize with window borders");
        automatic.Live=located;
        var saved=ProfileService.Copy(automatic);
        Check(saved.Live==null && saved.Buffs.Area==result.Regions.Buffs && saved.TuairimArea==null,
            "resize fallback and live discovery do not overwrite manual areas on save");
        original.CopyTo(pixels,0);
    }

    // Optional local reference frame, never copied into the repository.
    internal static void Reference(string path)
    {
        var image=new FormatConvertedBitmap(new BitmapImage(new Uri(path)),PixelFormats.Bgr32,null,0);
        int width=image.PixelWidth,height=image.PixelHeight;
        var pixels=new byte[width*height*4];
        image.CopyPixels(pixels,width*4,0);
        var settings=new AlertSettings();
        var gauge=new EffectScan(new(){TuairimEnabled=true,TuairimArea=new(new(2080,1085,80,32),width,height)},width,height);
        var percent=gauge.ReadTuairim(pixels,width,new(0,0,width,height));
        bool brontanas=Path.GetFileName(path).EndsWith("_204842.png",StringComparison.OrdinalIgnoreCase);
        Check(percent==(width==3840?100:brontanas?64:90),"Tuairim reference "+width+" result="+percent);
        CheckDiscovery(pixels,width,height,brontanas,percent);
        var bar=BossBarDetector.Find(image,new(1500,height-265,840,200),default).First();
        RectData Box(Int32Rect r)=>new(r.X,r.Y,r.Width,r.Height);
        settings.Health=new(Box(bar.Hp),width,height,Box(bar.Label));
        Console.WriteLine("Debuffs "+settings.DebuffArea?.Box);
        if(brontanas)
        {
            image.Freeze();
            var choice=new BossAreaFinder().FindAsync(image,default).GetAwaiter().GetResult().First();
            Check(choice.BossName=="브론타나스" && HpText.Parse(choice.Text)==12 && choice.Box==bar.Hp,
                "partial red fill and empty track preserve 12.00% and boss name");
            settings.Debuffs.Enabled=true;
            settings.Debuffs.Rules=new[]{1165,1166,392,426,598,912,1138}
                .Select(id=>EffectCatalog.All.Single(e=>e.Id==id).Rule with {Timing=EffectTiming.Expiry}).ToList();
            var bossTimes=new EffectScan(settings,width,height).Read(pixels,width,new(0,0,width,height),
                new(null,"",12,"",0,choice.BossName),default);
            Check(bossTimes.All(s=>s.Present==true) && bossTimes.Select(s=>s.Seconds).SequenceEqual(new int?[]{180,120,45,120,null,45,11})
                && bossTimes.Count(s=>s.MinutesOnly)==3,"mixed boss timers: 3M 2M 45 2M blank Kart 45 and 11");
            return;
        }
        if(width==3818 && height==1998)
        {
            settings.Buffs.Area=new(new(445,778,300,360),width,height);
            settings.Buffs.Enabled=settings.Debuffs.Enabled=true;
            EffectRule Timed(int id)=>EffectCatalog.All.Single(e=>e.Id==id).Rule with {Timing=EffectTiming.Expiry};
            var defaults=new GameProfile().Alerts;
            defaults.Health=settings.Health;
            defaults.Buffs.SelectedArcana="다크 메이지";
            defaults.Buffs.Area=settings.Buffs.Area;
            defaults.Buffs.Enabled=defaults.Debuffs.Enabled=true;
            var initial=new EffectScan(defaults,width,height).Read(pixels,width,new(0,0,width,height),new(null,"",100,"",0,"고목의 페타크"),default);
            Check(initial.Count(s=>s.Boss)==10 && initial.All(s=>s.Rule.CatalogId is not (1026 or 1176)),
                "optional debuffs excluded from scan by default");
            defaults.Debuffs.Rules=defaults.Debuffs.Rules.Select(r=>r with {Alert=new()}).ToList();
            var allScan=new EffectScan(defaults,width,height);
            var watch=Stopwatch.StartNew();
            var all=allScan.Read(pixels,width,new(0,0,width,height),new(null,"",100,"",0,"고목의 페타크"),default);
            Console.WriteLine($"Default scan {all.Length} rules in {watch.ElapsedMilliseconds}ms");
            Check(new[]{177,435,1150,1164,1165,1166,392,912,1138}.All(id=>all.Any(s=>s.Present==true && EffectScan.SameIcon(s.Rule,Timed(id)))) &&
                all.Single(s=>s.Rule.CatalogId==598).Present==false &&
                all.Single(s=>EffectScan.SameIcon(s.Rule,Timed(1026))).Present==false,"full defaults find expected effects without false Kart or Hanged Man");
            settings.Buffs.Rules=new[]{177,612,1150,435}.Select(Timed).ToList();
            settings.Debuffs.Rules=new[]{1164,1165,1166,392,426,912,1094,1138}.Select(Timed).ToList();
            var scan2=new EffectScan(settings,width,height);
            EffectSample[] Frame()=>scan2.Read(pixels,width,new(0,0,width,height),new(null,"",100,"",0,"고목의 페타크"),default);
            var rows=Frame();
            Check(rows.All(s=>s.Present==true) && rows.Take(4).Select(s=>s.Seconds).SequenceEqual(new int?[]{481,157,1478,1483}),
                "reference: 8m01, 2m37, 24m38, 24m43");
            Check(rows.Skip(4).Select(s=>s.Seconds).SequenceEqual(new int?[]{240,240,240,540,240,540,null,240})
                && rows.Count(s=>s.MinutesOnly)==7,"reference: eight aligned boss icons, seven M labels and one blank");
            var dark=new byte[pixels.Length];
            // Preserve the actual game glyphs and icon pixels without the surrounding panel edges.
            foreach(var patch in new[]{new RectData(458,790,16,336),new(679,910,56,172),new(1654,1772,142,30)})
                for(int y=patch.Y;y<patch.Y+patch.Height;y++)
                    Array.Copy(pixels,(y*width+patch.X)*4,dark,(y*width+patch.X)*4,patch.Width*4);
            var night=scan2.Read(dark,width,new(0,0,width,height),new(null,"",100,"",0,"고목의 페타크"),default);
            Check(night.All(s=>s.Present==true) && night.Select(s=>s.Seconds).SequenceEqual(rows.Select(s=>s.Seconds)),
                "reference: four buff and eight boss icons keep their timers without backlight");
            for(int y=1789;y<1803;y++) for(int x=1653;x<1671;x++)
                Array.Fill(pixels,(byte)80,(y*width+x)*4,3);
            RedTime((x,y)=>{int i=((1792+y)*width+1654+x)*4;pixels[i]=pixels[i+1]=0;pixels[i+2]=255;},true);
            var changed=Frame();
            Check(changed[4].Seconds==30 && !changed[4].MinutesOnly && changed[5].Seconds==240,
                "synthetic 30s under first icon doesn't leak to neighboring 4M");
            var card=Timed(1026);
            for(int y=0;y<16;y++) Array.Copy(card.Pixels,y*64,pixels,((1772+y)*width+1654)*4,64);
            var simulated=allScan.Read(pixels,width,new(0,0,width,height),new(null,"",100,"",0,"고목의 페타크"),default);
            Check(simulated.Single(s=>EffectScan.SameIcon(s.Rule,card)).Seconds==30 &&
                simulated.Single(s=>EffectScan.SameIcon(s.Rule,Timed(1164))).Present==false,
                "synthetic Hanged Man card uses its own red 30s countdown");
            var dissonance=Timed(1176);
            for(int y=0;y<16;y++) Array.Copy(dissonance.Pixels,y*64,pixels,((1772+y)*width+1654)*4,64);
            var result=allScan.Read(pixels,width,new(0,0,width,height),new(null,"",100,"",0,"고목의 페타크"),default);
            var sample=result.Single(s=>s.Rule.CatalogId==1176);
            var tracker=new EffectTracker();
            Check(sample.Seconds==30 && !tracker.Observe(sample,100) && tracker.Observe(sample,300)
                && !tracker.Observe(sample,500),"synthetic Dissonance 30s fires once");
            return;
        }
        var suggested=EffectRegion.Refine(image,new(435,768,320,284));
        Check(suggested==new Int32Rect(445,778,300,264),"snap 4K buff window "+suggested);
        settings.Buffs.Area=new(new(445,778,300,264),width,height);
        foreach(int y in new[]{862,886,910,934,958,982,1017})
        {
            var icon=new byte[16*16*4];
            image.CopyPixels(new(458,y,16,16),icon,64,0);
            string label=y switch
            {
                862=>"마나 피어스",886=>"마나실드",910=>"마법 공격력 강화",934=>"브레스 오브 라데카",
                958=>"햄 아드레날린",982=>"햄 버닝",_=>"이동 속도 증가 포션 사용"
            };
            settings.Buffs.Rules.Add(new(label,16,16,icon,new()));
        }
        settings.Debuffs.Rules.Add(settings.Buffs.Rules[2]);
        settings.Buffs.Enabled=settings.Debuffs.Enabled=true;
        var scan=new EffectScan(settings,width,height);
        EffectSample[] Read()=>scan.Read(pixels,width,new(0,0,width,height),new(null,"",100,"",0,"고목의 페타크"),default);
        var timer=Stopwatch.StartNew();
        var hits=Read();
        Console.WriteLine(string.Join(" ",hits.Select(h=>h.Rule.Name+" "+h.Score+" "+h.State))+" "+timer.ElapsedMilliseconds+"ms");
        Check(hits.Take(7).All(h=>h.Present==true)&&hits.Last().Present==false,"local 4K buff icons and empty debuff band");
        bool allAbsent=true;
        for(int i=0;i<7;i++)
        {
            int top=i<6?862+i*24:1017;
            for(int y=top;y<top+16;y++) Array.Copy(pixels,(y*width+500)*4,pixels,(y*width+458)*4,64);
            hits=Read();
            Console.WriteLine("removed: "+i+" "+hits[i].Score);
            allAbsent&=hits[i].Present==false;
            image.CopyPixels(new(458,top,16,16),pixels,width*4,(top*width+458)*4);
        }
        Check(allAbsent,"removed icon not confused with nearby effects");
        settings.Buffs.SelectedArcana="다크 메이지";
        settings.Buffs.Rules=new[]{938,59,177,406,1186,1225,176}.Select(id=>EffectCatalog.All.Single(e=>e.Id==id).Rule).ToList();
        settings.Debuffs.Rules=EffectCatalog.All.Where(e=>e.Boss && (e.Category=="공통 효과" || e.Id is 594 or 598)).Select(e=>e.Rule).ToList();
        scan=new EffectScan(settings,width,height);
        Check(Read().Count(s=>!s.Boss)==7 && Read().All(s=>s.Present==!s.Boss),"packaged buffs on 4K reference and empty boss area");
        var durations=Read();
        Check(durations[2].Seconds==1204 && durations[3].Seconds==252 && durations[4].Seconds==32 && durations[5].Seconds==32,
            "reference: minutes and two adjacent red 32s buff labels");
        var clean=(byte[])pixels.Clone();
        var occlusion=new EffectTracker();
        bool ObserveShield(int time)=>occlusion.Observe(Read().Single(s=>s.Rule.CatalogId==59),time);
        Check(!ObserveShield(0)&&!ObserveShield(200)&&occlusion.Present==true,"reference: mana shield initially visible");
        for(int y=883;y<1008;y++) Array.Fill(pixels,(byte)215,(y*width+330)*4,275*4);
        Check(!ObserveShield(400)&&!ObserveShield(600)&&!ObserveShield(800)&&occlusion.Present==null &&
            Read().Single(s=>s.Rule.CatalogId==938).Present==true,
            "reference: inventory covering mana shield leaves another row readable without firing loss");
        Array.Copy(clean,pixels,pixels.Length);
        Check(!ObserveShield(1000)&&!ObserveShield(1200)&&occlusion.Present==true,"reference: closing inventory is silent");
        for(int y=959;y<975;y++) for(int x=704;x<734;x++) Array.Fill(pixels,(byte)70,(y*width+x)*4,3);
        RedTime((x,y)=>{int i=((962+y)*width+709+x)*4;pixels[i]=pixels[i+1]=0;pixels[i+2]=255;},false);
        var timed=Read();
        Check(timed[4].Seconds==30 && timed[5].Seconds==32,"synthetic red Korean 30s stays on matched buff row");
        pixels=clean;
        foreach(int i in Enumerable.Range(0,7))
        {
            int top=i<6?863+i*24:1017;
            for(int y=top;y<top+16;y++) Array.Copy(pixels,(y*width+560)*4,pixels,(y*width+458)*4,64);
            var result=Read();
            if(!result.Take(7).Select((s,k)=>s.Present==(k!=i)).All(b=>b)) throw new Exception("catalog removal "+i);
            image.CopyPixels(new(458,top,16,16),pixels,width*4,(top*width+458)*4);
        }
        Check(true,"seven independent removals with embedded icons");
        foreach(var debuff in settings.Debuffs.Rules)
        {
            var box=settings.DebuffArea!.Box;
            for(int y=0;y<16;y++) Array.Copy(debuff.Pixels,y*64,pixels,((y+box.Y+4)*width+box.X+8)*4,64);
            var result=Read().Where(s=>s.Boss);
            if(!result.All(s=>s.Present==(s.Rule==debuff))) throw new Exception("debuff mismatch "+debuff.Name);
        }
        Check(true,"five simulated common debuffs on 4K reference");
        var strip=settings.DebuffArea!.Box;
        var region=new Int32Rect(strip.X,strip.Y,strip.Width,strip.Height);
        foreach(int size in new[]{24,32})
        {
            foreach(var debuff in settings.Debuffs.Rules)
            {
                image.CopyPixels(region,pixels,width*4,(strip.Y*width+strip.X)*4);
                for(int y=0;y<size;y++)
                for(int x=0;x<size;x++)
                {
                    int src=(((2*y+1)*8/size)*16+(2*x+1)*8/size)*4;
                    int dst=((strip.Y+2+y)*width+strip.X+64+x)*4;
                    Array.Copy(debuff.Pixels,src,pixels,dst,4);
                }
                if(!Read().Where(s=>s.Boss).All(s=>s.Present==(s.Rule==debuff)))
                    throw new Exception($"mismatch at {size}px: {debuff.Name}");
            }
            Check(true,$"independent {size}px common debuffs on 4K reference");
        }
    }
    internal static void Live(string work,Func<string,Process> start,Action<Window,string> snapshot,Action pump)
    {
        string title="BossFixture-"+Guid.NewGuid().ToString("N");
        using var process=start(title);
        var target=TargetWindowService.ListWindows().Single(t=>t.Title==title);
        NativeMethods.GetClientRect(target.Handle,out var bounds);
        var store=new ProfileService(Path.Combine(work,"effects"),1);
        var library=new Library();
        library.Current.GamePath=target.Path;
        library.Current.Alerts.Volume=0;
        library.HideInactive=false;
        store.Save(library);
        void Scene(string state,string name="고목의 페타크")=>process.StandardInput.WriteLine($"96%|{name}|{state}");
        void Wait(Func<bool> done,string label,int timeout=6000)
        {
            var t=Stopwatch.StartNew();
            while(!done() && t.ElapsedMilliseconds<timeout) {pump();Thread.Sleep(20);}
            Check(done(),label);
        }
        void Click(Button b){ b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); pump(); }
        Scene("on");
        nint foreground=target.Handle;
        var main=new MainWindow(Path.Combine(work,"effects"),false,()=>foreground)
        {ShowInTaskbar=false,ShowActivated=false,Left=-3000,Top=0,WindowStartupLocation=WindowStartupLocation.Manual};
        var tabs=main.Alerts;
        var panel=main.Effects;
        var profile=((GameProfile)main.Profiles.SelectedItem).Alerts;
        void CompletePick(Button button,RectData crop,bool edit)
        {
            Exception? error=null;
            main.Dispatcher.InvokeAsync(async ()=>
            {
                var picker=Application.Current.Windows.OfType<RegionPickerWindow>().FirstOrDefault();
                if(picker==null) return;
                try
                {
                    var t=Stopwatch.StartNew();
                    while(!picker.Ready && t.ElapsedMilliseconds<5000) await System.Threading.Tasks.Task.Delay(30);
                    if(!picker.Ready) throw new Exception("No effect frame: "+picker.Status.Text);
                    picker.XTextBox.Text=crop.X.ToString();picker.YTextBox.Text=crop.Y.ToString();
                    picker.WidthTextBox.Text=crop.Width.ToString();picker.HeightTextBox.Text=crop.Height.ToString();
                    if(!picker.Confirm.IsEnabled) throw new Exception("Invalid selection "+picker.Status.Text);
                    if(edit) _=main.Dispatcher.InvokeAsync(()=>
                    {
                        var dialog=Application.Current.Windows.OfType<PatternAlertWindow>().FirstOrDefault();
                        if(dialog==null) return;
                        dialog.EffectName.Text="마나 실드";
                        dialog.Message.Text="보호 효과를 갱신하세요";
                        dialog.Choices.SelectedValue=PatternAlert.Silent;
                        snapshot(dialog,"buff-settings");
                        dialog.Apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    },DispatcherPriority.ContextIdle);
                    picker.Confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch(Exception ex) {error=ex;}
                finally {if(picker.IsVisible) picker.Close();}
            },DispatcherPriority.ContextIdle);
            if(button==panel.Pick || button==panel.BoostPick || button==panel.PartyPick) Program.PickArea(button);
            else Click(button);
            if(error!=null) throw error;
        }
        void FromCatalog(string query,int id,string? picture,bool duplicate=false)
        {
            Exception? failure=null;
            bool completed=false;
            main.Dispatcher.InvokeAsync(()=>
            {
                var picker=Application.Current.Windows.OfType<EffectCatalogWindow>().SingleOrDefault();
                if(picker==null) return;
                try
                {
                    if(picture=="buff-catalog") snapshot(picker,"buff-library");
                    picker.Category.SelectedIndex=1;
                    Check(picker.Items.Items.Count>0 && picker.Items.Items.Count<EffectCatalog.All.Count(e=>e.Boss==panel.DebuffPage.IsSelected),"category filter");
                    picker.Category.SelectedIndex=0;
                    picker.Search.Text="없는상태xyz";
                    Check(!picker.Next.IsEnabled && picker.Items.Items.Count==0,"no result disables add");
                    picker.Search.Text=query;
                    if(picture!=null) snapshot(picker,picture);
                    if(duplicate)
                    {
                        completed=!picker.Next.IsEnabled && picker.Hint.Text.Contains("이미 등록");
                        return;
                    }
                    if(!picker.Next.IsEnabled) return;
                    main.Dispatcher.InvokeAsync(()=>
                    {
                        var dialog=Application.Current.Windows.OfType<PatternAlertWindow>().SingleOrDefault();
                        if(dialog==null) return;
                        var option=EffectCatalog.All.Single(e=>e.Id==id);
                        completed=dialog.EffectName.Text==option.Name && dialog.Condition.SelectedIndex==(int)option.Rule.When;
                        if(id==1164) snapshot(dialog,"expiry-settings");
                        if(id==59) snapshot(dialog,"toggle-settings");
                        if(id==938)
                        {
                            completed&=dialog.ArcanaChoice.SelectedItem as string=="다크 메이지" && dialog.DurationHint.Text.Contains("토글");
                            snapshot(dialog,"mana-pierce");
                        }
                        if(completed) dialog.Apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        else dialog.Close();
                    },DispatcherPriority.ContextIdle);
                    picker.Next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch(Exception ex){failure=ex;}
                finally {if(picker.IsVisible) picker.Close();}
            },DispatcherPriority.ContextIdle);
            Click(panel.Add);
            if(failure!=null) throw failure;
            Check(completed,"catalog selection "+query);
        }
        bool Status(string label)=>panel.Rows.Items.Count>0 &&
            (string?)panel.Rows.Items[0].GetType().GetProperty("Status")?.GetValue(panel.Rows.Items[0])==label;
        bool ActiveNotice(string title)=>Application.Current.Windows.OfType<BossNotice>()
            .Any(n=>n.IsVisible && n.Pattern.Text==title);
        try
        {
            main.Show();
            Click(main.EffectTab);
            Check(!tabs.IsVisible && panel.BuffPage.IsSelected && !main.Workspace.IsVisible,"independent effects tab");
            panel.Volume.SetCurrentValue(System.Windows.Controls.Slider.ValueProperty,35d);
            Check(tabs.Volume.Value==35 && profile.Volume==35,"shared alarm volume from effects");
            tabs.Volume.Value=0;
            Check(panel.Volume.Value==0,"shared alarm volume from combat");
            Check(panel.IsVisible && panel.Pick.IsEnabled,"buff page shares overlay target");
            Check(panel.Add.IsEnabled && !panel.CaptureIcon.IsEnabled,"catalog before region selection");
            Check(panel.Rows.Items.Count==17 && panel.ArcanaOptions.Children.Count==11,"common buffs and arcana choices before capture");
            var sounds=new SoundCatalog(Path.Combine(work,"Sounds"),Path.GetFullPath("../../DBM_Alerts")).Scan();
            panel.SetSounds(sounds);
            pump();
            bool CorrectSound(object row,string other)
            {
                var summary=(string)row.GetType().GetProperty("Summary")!.GetValue(row)!;
                return summary.Contains(other=="Info" && summary.Contains("만료 30초 전") ? "Charge" : other);
            }
            var withoutCharge=sounds.Where(s=>s.Id!=SoundCatalog.ChargeId).ToList();
            Check(SoundCatalog.EffectDefault(false,withoutCharge,EffectTiming.Expiry)==SoundCatalog.BuffId &&
                SoundCatalog.EffectDefault(true,withoutCharge,EffectTiming.Expiry)==SoundCatalog.DebuffId &&
                SoundCatalog.EffectDefault(true,[],EffectTiming.Expiry)=="tone/3","Charge falls back to category defaults");
            Check(SoundCatalog.EffectDefault(false,sounds)==SoundCatalog.BuffId &&
                SoundCatalog.EffectDefault(false,sounds,EffectTiming.Expiry)==SoundCatalog.ChargeId &&
                panel.Rows.Items.Cast<object>().All(row=>CorrectSound(row,"Info")),
                "default buffs resolve by timing");
            var attack=profile.Buffs.Rules.Single(r=>r.CatalogId==63) with {Name="내 포션"};
            var buffEditor=new PatternAlertWindow(attack,false,0,sounds)
                {Owner=main,ShowActivated=false,Left=-3000,Top=0,WindowStartupLocation=WindowStartupLocation.Manual};
            buffEditor.Show();pump();
            string? BuffSource()=>buffEditor.Choices.SelectedItem?.GetType().GetProperty("Source")?.GetValue(buffEditor.Choices.SelectedItem)?.ToString();
            Check(buffEditor.Location.Text.Contains("공격력 증가") && buffEditor.EffectName.Text=="내 포션" && BuffSource()=="Charge",
                "renamed potion still shows the game label and expiry preview");
            buffEditor.Condition.SelectedIndex=(int)EffectTiming.Loss;
            Check(BuffSource()=="Info","non-expiry self buffs use Info");
            buffEditor.Close();
            snapshot(main,"default-buffs");
            Check(panel.FindName("EffectCoach")==null && panel.AreaText.Text.Contains("자동 감지"),"buff discovery without setup");
            panel.BoostPage.IsSelected=true;pump();
            profile.TuairimArea=new(new(40,40,80,32),bounds.Width,bounds.Height);
            panel.UpdateTarget();
            Check(panel.FindName("BoostCoach")==null,"manual gauge region hides coach");
            profile.TuairimArea=null;
            panel.UpdateTarget();
            Check(panel.BoostPanel.IsVisible && !panel.EffectBody.IsVisible && !profile.TuairimEnabled &&
                panel.BoostSound.SelectedValue as string==SoundCatalog.TuairimId &&
                panel.BoostSound.SelectedItem is AlertSound {Title:"Long"},"standalone Tuairim defaults to BigWigs Long");
            panel.BoostSound.SelectedValue="tone/1";
            var explicitTone=ProfileService.Copy(profile);
            explicitTone.Normalize();
            Check(explicitTone.TuairimSound=="tone/1","explicit former Tuairim tone survives profile reload");
            panel.BoostSound.SelectedValue=SoundCatalog.TuairimId;
            void SetBoost(bool value)
            {
                panel.BoostEnable.IsChecked=value;
                panel.BoostEnable.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            }
            SetBoost(true);
            Check(tabs.Boss.Running && panel.BoostRegion.Text=="투아림 자동 감지" && panel.FindName("BoostCoach")==null &&
                panel.BoostReading.IsVisible && panel.BoostClear.IsVisible,"gauge starts without manual selection");
            CompletePick(panel.BoostPick,new(40,40,80,32),false);
            Wait(()=>tabs.Boss.Running && panel.BoostReading.Text.Contains("수치 확인"),"gauge-only window capture");
            Check(tabs.Boss.Readout.Text=="보스 체력바 자동 감지","gauge-only capture preserves automatic HP mode");
            Check(panel.BoostThreshold.Value==90 && profile.TuairimThreshold==90,"default boost alert at 90%");
            panel.BoostNumber.Text="85";
            panel.BoostNumber.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
            Check(profile.TuairimThreshold==85 && panel.BoostThreshold.Value==85,"type a custom alert threshold");
            panel.BoostThreshold.Value=95;
            Check(profile.TuairimThreshold==95 && panel.BoostNumber.Text=="95","slider updates boost threshold");
            snapshot(main,"tuairim");
            Check(panel.FindName("BoostCoach")==null && panel.BoostClear.IsVisible,"manual gauge selection enables clearing");
            panel.Receive(new(null,"",null,"",0,SampledAt:Environment.TickCount64+1000,Effects:[],TuairimPercent:95),target);
            panel.Receive(new(null,"",null,"",0,SampledAt:Environment.TickCount64+1200,Effects:[],TuairimPercent:96),target);
            panel.UpdateTarget();
            Check(ActiveNotice("투아림 부스트") && Application.Current.Windows.OfType<BossNotice>()
                .Any(n=>n.IsVisible && n.Hp.Text=="96%" && n.ActionText.Text.Contains("4%")),"live percent on boost preview");
            foreground=0;
            Wait(()=>!ActiveNotice("투아림 부스트"),"focus loss removes a boost notice");
            long boostNow=Environment.TickCount64+3000;
            void Gauge(int n,bool capturedInGame=true)=>panel.Receive(new(null,"",null,"",0,
                SampledAt:boostNow+=200,Effects:[],TuairimPercent:n,Foreground:capturedInGame),target);
            Gauge(20); Gauge(21); Gauge(22); Gauge(95); Gauge(96);
            foreground=target.Handle;
            Gauge(97);
            Check(!ActiveNotice("투아림 부스트"),"background boost does not replay");
            Gauge(20); Gauge(21); Gauge(22); Gauge(95,false); Gauge(96,false);
            Check(!ActiveNotice("투아림 부스트"),"background frames finishing after return stay silent");
            Click(panel.BoostClear);
            Check(tabs.Boss.Running && profile.TuairimArea==null && panel.FindName("BoostCoach")==null &&
                panel.BoostRegion.Text.Contains("자동 감지"),"clearing the gauge resumes discovery");
            SetBoost(false);
            panel.BuffPage.IsSelected=true;pump();
            panel.FilterBox.Text="라데카";pump();
            Check(panel.Rows.Items.Count==3,"three independent Ladeca buff rules");
            void SelectGroup(string name)
            {
                System.Windows.Controls.Primitives.ToggleButton box=name==EffectCatalog.Common ? panel.CommonBuffs :
                    panel.ArcanaOptions.Children.OfType<RadioButton>().Single(c=>(string)c.Tag==name);
                box.IsChecked=box is RadioButton || box.IsChecked!=true;
                box.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                pump();
            }
            SelectGroup("다크 메이지");
            Check(panel.Rows.Items.Count==19 && profile.Buffs.SelectedArcana=="다크 메이지","activate dark mage and clear search");
            snapshot(main,"arcana-mage");
            panel.FilterBox.Text="마나피어싱";pump();
            Check(panel.Rows.Items.Count==1,"mana piercing alias");
            panel.FilterBox.Text="아르카나";pump();
            Check(panel.Rows.Items.Count==2,"filter only selected arcana");
            SelectGroup(EffectCatalog.Common);
            SelectGroup("세인트 바드");
            Check(panel.Rows.Items.Count==4 && profile.Buffs.SelectedArcana=="세인트 바드" &&
                panel.ArcanaOptions.Children.OfType<RadioButton>().Count(c=>c.IsChecked==true)==1,"single arcana-only view");
            snapshot(main,"arcana-only");
            SelectGroup(EffectCatalog.Common);
            SelectGroup("");
            Check(panel.Rows.Items.Count==17 && profile.Buffs.SelectedArcana=="","common buffs without an arcana");
            panel.DebuffPage.IsSelected=true; pump();
            panel.SetSounds(sounds);
            pump();
            Check(panel.Rows.Items.Count==12 && SoundCatalog.EffectDefault(true,sounds)==SoundCatalog.DebuffId &&
                SoundCatalog.EffectDefault(true,sounds,EffectTiming.Expiry)==SoundCatalog.DebuffId &&
                panel.Rows.Items.Cast<object>().All(row=>CorrectSound(row,"Debuff")),
                "default debuffs resolve by timing");
            var dissonance=profile.Debuffs.Rules.Single(r=>r.CatalogId==1176);
            var editor=new PatternAlertWindow(dissonance,true,0,sounds){Owner=main,ShowActivated=false,Left=-3000,Top=0,WindowStartupLocation=WindowStartupLocation.Manual};
            editor.Show();pump();
            string? Source()=>editor.Choices.SelectedItem?.GetType().GetProperty("Source")?.GetValue(editor.Choices.SelectedItem)?.ToString();
            Check(editor.Condition.SelectedIndex==(int)EffectTiming.Expiry && Source()=="Debuff","debuff expiry previews Debuff");
            editor.Condition.SelectedIndex=(int)EffectTiming.Loss;
            Check(Source()=="Debuff","changing debuff condition keeps the Debuff preview");
            editor.Choices.SelectedValue=PatternAlert.Silent;
            editor.Condition.SelectedIndex=(int)EffectTiming.Expiry;
            Check(editor.Choices.SelectedValue as string==PatternAlert.Silent,"timing change preserves explicit silence");
            editor.Choices.SelectedValue=SoundCatalog.BuffId;
            editor.Condition.SelectedIndex=(int)EffectTiming.Loss;
            Check(editor.Choices.SelectedValue as string==SoundCatalog.BuffId,"timing change preserves explicit sound");
            Check(editor.EnabledBox.IsChecked==false,"Dissonance editor initially disabled");
            editor.EnabledBox.IsChecked=true;
            Click(editor.Defaults);
            Check(editor.EnabledBox.IsChecked==false && Source()=="Debuff","restore disables optional debuff and previews Debuff");
            snapshot(editor,"dissonance");
            editor.Close();
            snapshot(main,"default-debuffs");
            Check(panel.FindName("EffectCoach")==null && panel.AreaText.Text.Contains("자동 감지"),"automatic debuff mode");
            profile.Health=new(new(270,145,82,20),bounds.Width,bounds.Height,new(30,145,100,20));
            panel.UpdateTarget();
            Check(profile.DebuffArea!=null && panel.FindName("EffectCoach")==null,"automatic debuff area hides coach");
            profile.Health=profile.Health with {NameArea=null};
            panel.UpdateTarget();
            Check(panel.FindName("EffectCoach")==null && panel.Pick.IsEnabled,"debuff manual override remains available");
            profile.Debuffs.Area=new(new(30,90,150,35),bounds.Width,bounds.Height);
            panel.UpdateTarget();
            Check(panel.FindName("EffectCoach")==null,"manual debuff area hides coach");
            profile.Debuffs.Area=null;
            profile.Health=null;
            panel.UpdateTarget();
            panel.UpdateTarget();
            Check(panel.FindName("EffectCoach")==null,"automatic debuff detection needs no setup prompt");
            panel.FilterBox.Text="카트 물풍선";pump();
            Check(panel.Rows.Items.Count==1,"find Kart defense in active list");
            snapshot(main,"kart-debuff");
            panel.FilterBox.Text="매달린남자";pump();
            Check(panel.Rows.Items.Count==1,"find shared card in active list");
            profile.Buffs.Rules.Clear();
            profile.Debuffs.Rules.Clear();
            panel.BuffPage.IsSelected=true; pump();
            FromCatalog("마나피어싱",938,null);
            Check(profile.Buffs.Rules.Single().Arcana=="다크 메이지" && panel.Rows.Items.Count==0 && profile.Buffs.SelectedArcana=="",
                "adding hidden buff keeps inactive group off");
            profile.Buffs.Rules.Clear();
            profile.Buffs.Enabled=false;
            FromCatalog("마나 실드",59,"buff-catalog");
            Check(profile.Buffs.Area==null && profile.Buffs.Rules.Single().Name=="마나실드" && profile.Buffs.Rules[0].When==EffectTiming.Both,"register before capture");
            FromCatalog("#676",676,null);
            FromCatalog("#676",676,null,true);
            FromCatalog("#63",63,null);
            FromCatalog("#476",476,null);
            FromCatalog("#63",63,null,true);
            Check(profile.Buffs.Rules.Select(r=>r.CatalogId).SequenceEqual(new[]{59,676,63,476}),
                "same-icon buffs register independently while true duplicates remain blocked");
            panel.FilterBox.Text="급소 관통";pump();
            Check(panel.Rows.Items.Count==1,"shared icon search finds only the selected buff name");
            panel.FilterBox.Text="물리 공격력 강화";pump();
            Check(panel.Rows.Items.Count==1,"old potion search still finds only the attack buff");
            profile.Buffs.Rules.Clear();
            panel.DebuffPage.IsSelected=true; pump();
            FromCatalog("연막",1164,"debuff-catalog");
            Check(profile.Debuffs.Rules.Single().Name=="방어/보호 감소" && profile.Health==null && profile.Debuffs.Rules[0].When==EffectTiming.Expiry,"debuff catalog without HP");
            var catalogExport=Path.Combine(work,"catalog.json");
            ProfileService.Export((GameProfile)main.Profiles.SelectedItem,catalogExport);
            Check(store.ReadProfile(catalogExport).Alerts.Debuffs.Rules.Single().Pixels.SequenceEqual(
                EffectCatalog.All.Single(e=>e.Id==1164).Rule.Pixels),"export and restore embedded icon");
            profile.Debuffs.Rules.Clear();profile.Debuffs.Enabled=false;
            panel.BuffPage.IsSelected=true; pump();
            Check(panel.FindName("EffectCoach")==null && panel.Pick.IsEnabled,"manual buff override available");
            CompletePick(panel.Pick,new(14,130,224,40),false);
            Check(panel.FindName("EffectCoach")==null,"buff capture hides coach");
            Check(profile.Buffs.Area?.Box.Width==224 && panel.CaptureIcon.IsEnabled,"select movable buff area");
            CompletePick(panel.CaptureIcon,new(9,9,16,16),true);
            Check(profile.Buffs.Enabled && profile.Buffs.Rules.Count==1 && profile.Health==null,"register icon in zoomed picker without HP");
            Wait(()=>Status("적용 중"),"live buff confirmed");
            snapshot(main,"buffs");
            Scene("move");
            Thread.Sleep(240);pump();
            Scene("hide");
            Wait(()=>Status("영역 확인 대기"),"hidden buff panel held");
            Scene("off");
            Wait(()=>Status("없음"),"silent baseline after obstruction");
            Check(!ActiveNotice("마나 실드"),"no disappearance alert across obstruction");
            Scene("dark");
            Wait(()=>Status("적용 중"),"live custom buff on dark background without panel edges");
            Scene("hide");
            Wait(()=>Status("영역 확인 대기"),"hidden panel still blocks a loss after a dark scene");
            Scene("move");
            Wait(()=>Status("적용 중"),"icon found at new position");
            Click(main.AlertTab);
            Check(tabs.Boss.IsVisible && !panel.IsVisible && tabs.Dungeons.SelectedIndex>=0,"dungeon stays selected");
            Scene("off");
            Wait(()=>ActiveNotice("마나 실드"),"buff removal while viewing combat tab");
            snapshot(Application.Current.Windows.OfType<BossNotice>().First(n=>n.IsVisible),"buff-notice");

            tabs.Boss.Stop();
            profile.Buffs.Enabled=false;
            profile.Health=new(new(bounds.Width/2-25,20,72,36),bounds.Width,bounds.Height,new(18,80,170,36));
            profile.Debuffs.Area=profile.Buffs.Area;
            profile.Debuffs.Rules.Add(profile.Buffs.Rules[0] with {Name="방어 약화",Alert=new(true,PatternAlert.Silent)});
            profile.Debuffs.Enabled=true;
            Scene("on");
            Click(main.EffectTab);
            panel.DebuffPage.IsSelected=true; pump();
            tabs.Boss.RefreshRule();
            Wait(()=>Status("적용 중"),"debuff confirmed without enabled HP patterns");
            bool Missing()=>Application.Current.Windows.OfType<MissingWindow>().Any(w=>w.IsVisible);
            Check(!Missing(),"applied debuff excluded from strip");
            snapshot(main,"debuffs");
            Scene("off","브론타나스");
            Wait(()=>Status("없음"),"new boss re-baseline");
            Check(!ActiveNotice("방어 약화"),"no false debuff removal on target change");
            Check(Missing(),"new boss baseline displays missing debuffs without firing loss");
            foreground=new System.Windows.Interop.WindowInteropHelper(main).Handle;
            Wait(()=>!Missing(),"settings focus hides debuffs even when capture overlays stay visible");
            foreground=target.Handle;
            Wait(Missing,"restore missing strip on return to game");
            Scene("dark","브론타나스");
            Wait(()=>Status("적용 중"),"live manual boss strip on black with an unframed icon");
            Check(!Missing(),"reapplication removes the icon and hides the empty strip");
            Click(main.OverlayTab);
            Scene("off","브론타나스");
            Wait(()=>ActiveNotice("방어 약화"),"same-boss debuff removal while viewing overlay tab");
            var exported=Path.Combine(work,"effects.json");
            ProfileService.Export((GameProfile)main.Profiles.SelectedItem,exported);
            var restored=store.ReadProfile(exported).Alerts;
            Check(restored.Debuffs.Rules[0].Pixels.SequenceEqual(profile.Buffs.Rules[0].Pixels) &&
                restored.Buffs.Rules[0].Alert.Message=="보호 효과를 갱신하세요" && restored.Debuffs.Enabled,"portable icon profile");
            Click(main.AlertTab);
            tabs.Dungeons.SelectedIndex=1; pump();
            Click(main.EffectTab);
            Check(panel.DebuffPage.IsSelected && !tabs.IsVisible,"remember debuff selection");
            Click(main.AlertTab);
            Check(tabs.Boss.IsVisible && !panel.IsVisible && tabs.Dungeons.SelectedIndex==1,"remember dungeon selection");

            tabs.Boss.Stop();
            var clover=EffectCatalog.All.Single(e=>e.Id==1138).Rule with {Alert=new(true,PatternAlert.Silent)};
            profile.Debuffs.Rules[0]=clover;
            Click(main.EffectTab);
            panel.BuffPage.IsSelected=true;
            panel.DebuffPage.IsSelected=true;
            pump();
            Scene("expires","브론타나스");
            tabs.Boss.RefreshRule();
            Wait(()=>Status("30초") && ActiveNotice(clover.Name),"red 30s boss countdown triggers expiry notice");
            var expiry=Application.Current.Windows.OfType<BossNotice>().Single(n=>n.IsVisible && n.Pattern.Text==clover.Name);
            Check(expiry.Caption.Text.Contains("만료 30초 전"),"expiry notice caption");
            snapshot(expiry,"expiry-notice");
            snapshot(main,"expiry-live");
            tabs.Boss.Stop();
            Scene("before-gap","브론타나스");
            tabs.Boss.RefreshRule();
            Wait(()=>Status("39초"),"boss shows 39s before disappearing");
            process.StandardInput.WriteLine("||hide");
            Wait(()=>Status("보스 확인 대기"),"hidden boss interrupts the countdown");
            Scene("after-gap","브론타나스");
            Wait(()=>Status("27초") && Application.Current.Windows.OfType<BossNotice>().Any(n=>
                n.IsVisible && n.Pattern.Text==clover.Name && n.Caption.Text.Contains("만료 27초 전")),
                "same boss returns at 27s and shows the actual remaining time");

            tabs.Boss.Stop();
            profile.Party.Enabled=true;
            profile.Party.Sound=PatternAlert.Silent;
            panel.PartyPage.IsSelected=true;
            pump();
            long partyStart=Environment.TickCount64;
            for(int tick=0;tick<=10;tick++)
            {
                PartySample[] members=[new(1,192,true,true),new(2,680,true),
                    new(3,null,true),new(4,192,false),new(5,null,false)];
                panel.Receive(new(null,"",null,"",0,SampledAt:partyStart+tick*200,Effects:[],Party:members),target);
            }
            panel.UpdateTarget();
            Check(panel.PartyRows.Children.Count==3 && panel.PartyCount.Text=="3명" &&
                panel.PartyFeedback.Text=="" && !Application.Current.Windows.OfType<BossNotice>().Any(n=>
                    n.IsVisible && n.Caption.Text.Contains("파티원")),"only missing music rows and no popup");
            snapshot(main,"party-buffs");
            var partyHud=Application.Current.Windows.OfType<PartyWindow>().Single();
            Check(partyHud.IsVisible && !partyHud.IsHitTestVisible && !partyHud.ShowActivated &&
                panel.DisplayKey=="party","persistent party HUD is independent of timed notices");
            snapshot(partyHud,"party-overlay");
            for(int tick=11;tick<=20;tick++)
            {
                PartySample[] members=[new(1,192,true,true),new(2,680,tick%4!=1),
                    new(3,680,true),new(4,192,true),new(5,192,true)];
                panel.Receive(new(null,"",null,"",0,SampledAt:partyStart+tick*200,Effects:[],Party:members),target);
            }
            Check(!partyHud.IsVisible && panel.PartyRows.Children.Count==0 &&
                panel.PartyFeedback.Text.Contains("만료 임박"),"reapplied music hides the HUD and blinking still alerts");
            panel.PartyOverlay.IsChecked=false;
            panel.PartyOverlay.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Check(!partyHud.IsVisible && profile.Party.Enabled,"hiding party HUD leaves alerts enabled");
            ProfileService.Export((GameProfile)main.Profiles.SelectedItem,exported);
            var party=store.ReadProfile(exported).Alerts.Party;
            Check(party.Enabled && !party.ShowOverlay && party.Sound==PatternAlert.Silent && !party.IncludeSelf,"portable party preferences");
            profile.Party.Enabled=false;
            panel.Pause();
        }
        finally {main.Close();process.StandardInput.Close();process.WaitForExit(5000);}
    }
}
