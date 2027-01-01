using System;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameOverlayCapture.Services;
using System.Globalization;
using System.Threading.Tasks;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Controls;
using GameOverlayCapture;
using GameOverlayCapture.Native;
using GameOverlayCapture.Models;

static class BossChecks
{
    internal static void MuirFrame(string path)
    {
        var bitmap=new FormatConvertedBitmap(new BitmapImage(new Uri(Path.GetFullPath(path))),PixelFormats.Bgr32,null,0);
        int w=bitmap.PixelWidth,h=bitmap.PixelHeight;
        var pixels=new byte[w*h*4];
        bitmap.CopyPixels(pixels,w*4,0);
        var capture=new BossCapture(new Target(0,0,"","","",""),new(),w,h);
        var engine=BossOcr.CreateEngine();
        var route=new BossRoute();
        var settings=new AlertSettings();
        Require(route.Resolve(BossPresets.Muir,settings)?.Id=="b3","third gate before transition");
        for(int frame=0;frame<2;frame++)
        {
            var reading=capture.ReadFrameAsync(engine,pixels,w,new(0,0,w,h),default,frame*200).GetAwaiter().GetResult();
            Require(reading.Percent==81.41m && reading.BossName==BossPresets.MuirRegret &&
                route.Resolve(reading.BossName,settings,reading.Percent)?.Id=="b4","discover and track Muir Regret at 81.41%");
        }
        Console.WriteLine("PASS native Muir Regret discovery and tracking");
    }

    internal static void WinterFrame(string path)
    {
        var bitmap=new FormatConvertedBitmap(new BitmapImage(new Uri(Path.GetFullPath(path))),PixelFormats.Bgr32,null,0);
        int w=bitmap.PixelWidth,h=bitmap.PixelHeight;
        Require(w==3818 && h==1998,"expected native Glenn reference size");
        var pixels=new byte[w*h*4];
        bitmap.CopyPixels(pixels,w*4,0);
        var capture=new BossCapture(new Target(0,0,"","","",""),new(2064,1809,102,31),w,h,new(1649,1809,260,31));
        var reading=capture.ReadFrameAsync(BossOcr.CreateEngine(),pixels,w,new(0,0,w,h),default).GetAwaiter().GetResult();
        Require(reading.Percent==0 && reading.BossName=="겨울의 찬탈자" &&
            new BossRoute().Resolve(reading.BossName,new(),reading.Percent)?.Id=="g-w2","winter reference name, HP and route");
        Console.WriteLine($"PASS {reading.BossName} {reading.Raw} -> g-w2");
    }

    internal static BitmapSource TextImage(string text)
    {
        var v=new DrawingVisual();
        using(var g=v.RenderOpen())
        {
            g.DrawRectangle(Brushes.Black,null,new(0,0,170,36));
            var label=new FormattedText(text,CultureInfo.InvariantCulture,System.Windows.FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Malgun Gothic"),System.Windows.FontStyles.Normal,System.Windows.FontWeights.Bold,
                    System.Windows.FontStretches.Normal),18,Brushes.White,1);
            g.DrawText(label,new(6,4));
        }
        var bmp=new RenderTargetBitmap(170,36,96,96,PixelFormats.Pbgra32);
        bmp.Render(v);
        bmp.Freeze();
        return bmp;
    }

    private static BitmapSource OutlinedBar(string text,int size,byte shade)
    {
        var visual=new DrawingVisual();
        using(var g=visual.RenderOpen())
        {
            g.DrawRectangle(new SolidColorBrush(Color.FromRgb(shade,shade,shade)),null,new(0,0,102,31));
            var label=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                new Typeface("Malgun Gothic"),size,Brushes.White,1);
            var point=new Point(94-label.Width,(31-label.Height)/2);
            g.DrawGeometry(Brushes.Black,new Pen(Brushes.Black,2),label.BuildGeometry(point));
            g.DrawText(label,point);
        }
        var bmp=new RenderTargetBitmap(102,31,96,96,PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    // Boss bar with a competing percentage in the debuff strip and a movable
    // buff panel. The right edge is empty (dark) once the boss has taken damage.
    private static BitmapSource BarScene(int hp,int buffX)
    {
        var visual=new DrawingVisual();
        using(var g=visual.RenderOpen())
        {
            g.DrawRectangle(Brushes.Wheat,null,new(0,0,1280,720));
            g.DrawRectangle(Brushes.DimGray,null,new(380,520,520,36));
            g.DrawImage(TextImage("75%"),new(730,520,170,36));
            g.DrawImage(TextImage("25%"),new(buffX,400,170,36));
            g.DrawRectangle(Brushes.Black,null,new(380,556,520,41));
            g.DrawRectangle(Brushes.DarkViolet,null,new(380,558,520*Math.Max(0,hp)/100,37));
            g.DrawRectangle(Brushes.LightGray,null,new(380,557,520,1));
            g.DrawRectangle(Brushes.Gray,null,new(380,595,520,1));
            g.DrawImage(TextImage(hp==0 ? "미등록 보스" : "고목의 페타크"),new(386,559,170,36));
            if(hp>=0)
            {
                var label=new FormattedText(hp+".00 %",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                    new Typeface("Malgun Gothic"),18,Brushes.White,1);
                g.DrawText(label,new(892-label.Width,564));
            }
        }
        var bmp=new RenderTargetBitmap(1280,720,96,96,PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    private static void NativeTrack()
    {
        // Foreground columns of a live 50.16 % that generic OCR rejected.
        int[] ink=[0,4159,8255,8225,8225,8225,6337,4033,768,0,0,1008,4092,6150,8193,8193,8193,6150,8188,1008,
            0,0,0,28672,28672,0,0,0,0,12,6,16383,16383,0,0,0,0,0,992,4092,6222,8226,8225,8225,4193,8129,1920,
            0,0,0,0,0,0,0,0,0,28,62,65,8257,14463,3646,1792,448,112,1084,7950,12675,8320,12672,7936];
        const int w=540,h=52,left=8,top=5;
        var pixels=new byte[w*h];
        for(int y=top;y<top+39;y++) Array.Fill(pixels,(byte)55,y*w+left,521);
        Array.Fill(pixels,(byte)155,top*w+left,415);
        for(int x=0;x<ink.Length;x++) for(int y=0;y<15;y++)
            if((ink[x]&(1<<y))!=0) pixels[(top+14+y)*w+left+439+x]=255;
        BitmapSource Scene()=>BitmapSource.Create(w,h,96,96,PixelFormats.Gray8,null,pixels,w);
        var bar=BossBarDetector.Find(Scene(),new(0,0,w,h),default).First();
        Require(bar.Hp==new Int32Rect(left+417,top+4,102,31) &&
            BossHudDigits.Read(new CroppedBitmap(Scene(),bar.Hp))==50.16m,"recover native digits past a broken bar edge");
        pixels[(top+26)*w+left+462]=55;
        Require(BossHudDigits.Read(new CroppedBitmap(Scene(),bar.Hp))==null,"never infer a missing decimal point");
    }

    public static void Run()
    {
        NativeTrack();
        var stages=BossPresets.Stages;
        var route=new BossRoute();
        var alarms=new AlertSettings();
        foreach(var gate in stages.Where(s=>s.Id.StartsWith("b")))
            Require(route.Resolve(gate.Boss,alarms)==gate,"exact gate "+gate.Id);
        Require(route.Resolve("미등록",alarms)==null && route.Current?.Id=="b4","unknown name");
        alarms.Tala.Boss.Stage="t-h";
        Require(route.Resolve("엇갈린 운명의 포인셰",alarms)?.Id=="t-h","retain hard mode");
        alarms.Tala.Boss.Stage="t-n";
        Require(route.Resolve("엇갈린 운명의 포인셰",alarms)?.Id=="t-n","retain normal mode");
        var middle=stages.Single(s=>s.Id=="g-w1");
        var winter=stages.Single(s=>s.Id=="g-w2");
        const string dream="불완전한 공상";
        alarms.Glenn.Boss.Stage="g-w2";
        Require(BossPresets.Identify("불완전한공상")==dream && route.Resolve(dream,alarms,100)==middle &&
            middle.Events.Single().Hp==90,"start Glenn in middle even with old winter profile");
        Require(route.Resolve(dream,alarms,30)==middle && route.Resolve(dream,alarms,100)==middle,"healing is not a phase change");
        Require(route.Resolve(dream,alarms,0)==middle && route.Resolve(dream,alarms,100,true)==winter &&
            route.Resolve(dream,alarms,79)==winter,"Glenn phase transition across a gap");
        Require(route.Resolve("겨울의 찬탈자",alarms,60)==winter && winter.Events.Select(p=>p.Hp).SequenceEqual(new decimal[]{80,70,60,30,20}),
            "winter follows the same stage");
        Require(route.Resolve(dream,alarms,100,true)==middle,"fresh Glenn attempt");
        route.Choose(winter);
        Require(route.Resolve(dream,alarms,75)==winter,"manual phase correction");
        Require(BossPresets.Identify("겨을의 찬탈자")=="겨울의 찬탈자" &&
            BossPresets.Identify("져 을의찬탈자")=="겨울의 찬탈자" &&
            BossPresets.Identify("다른 찬탈자")==null && BossPresets.Identify("겨울의 찬")==null,"Winter OCR substitutions");
        foreach(var (oldHp,newHp,returned) in new[]{(0m,97.5m,false),(3m,100m,false),(6m,79m,false),(31m,97m,true)})
        {
            var phase=new BossRoute();
            Require(phase.Resolve(dream,alarms,100)==middle && phase.Resolve(dream,alarms,90)==middle &&
                phase.Resolve(dream,alarms,oldHp)==middle && phase.Resolve(dream,alarms,newHp,false,returned)==winter &&
                phase.Resolve(dream,alarms,newHp-1)==winter,"missed bar endpoints still enter main fight");
        }
        var paused=new BossRoute();
        Require(paused.Resolve(dream,alarms,100)==middle && paused.Resolve(dream,alarms,89)==middle &&
            paused.Resolve(dream,alarms,79,false,true)==middle,"a hidden bar without a refill must not advance Glenn");
        var defeated=new Encounter();
        Require(defeated.Observe(winter,0,200)==null && defeated.Observe(winter,0,400)==null,
            "defeated boss must not emit a late pattern");
        Console.WriteLine("PASS Glenn partial bar resets, Winter OCR variants and silent defeat");
        var oldGlenn=new AlertSettings{LegacyBoss=new(){Stage="g-w1"}};
        oldGlenn.Normalize();
        Require(oldGlenn.Glenn.Boss.Stage=="g-w1" && oldGlenn.SelectedDungeon=="글렌 베르나","migrate Glenn");
        Console.WriteLine("PASS boss routing, Glenn phases, manual difficulty and legacy migration");
        Require(BossPresets.Identify(" 고목의페 타크 ")=="고목의 페타크" &&
            BossPresets.Identify("레넨의 미이르 회한")=="레넨의 미이르 회한" &&
            BossPresets.Identify("겨울의 찬탈자")=="겨울의 찬탈자" &&
            BossPresets.Identify("고목의 페다크")=="고목의 페타크","normalize whitespace and substitutions");
        Require(BossPresets.Identify("레넨의 미이르 : 회한")==BossPresets.MuirRegret &&
            BossPresets.Identify("레넨의미이르：회한")==BossPresets.MuirRegret &&
            BossPresets.Identify("레넨의 미이르 · 회한")==BossPresets.MuirRegret &&
            BossPresets.Identify("레넨의 미이르")==BossPresets.Muir &&
            BossPresets.Identify("레넨의 미이르 :")==null &&
            BossPresets.Identify("레넨의 미이르 : 회")==null &&
            BossPresets.Identify("레넨의 미이르 : 분신")==null &&
            BossPresets.Identify("레넨의 : 미이르 회한")==null,"only the fourth gate accepts a separator before the complete qualifier");
        Require(BossPresets.Identify("브론타너스")=="브론타나스" && BossPresets.Identify("브룬타너스")==null &&
            BossPresets.Identify("불완젼한 궁상")==dream && BossPresets.Identify("져을의 간탈자")==null &&
            BossPresets.Identify("레넨의 미이르 회") == null && BossPresets.Identify("겨울의 찬탈자들")==null,
            "limit replacements and reject inserted or missing characters");
        const string usurper="겨울의 찬탈자";
        Require(BossPresets.Identify(usurper.Normalize(System.Text.NormalizationForm.FormD))==usurper &&
            BossPresets.Identify("겨울의 찬타자")==usurper && BossPresets.Identify("겨울의 찬달자")==usurper &&
            BossPresets.Identify("겨울의 찬탈쟈")==usurper,"NFC and individual final, initial and medial slots");
        Require(BossPresets.Identify("겨울의 분신자")==null && BossPresets.Identify("겨울의 힣탈자")==null &&
            BossPresets.Identify("겨울의 찬탈Z")==null && BossPresets.Identify("브론타너즈")==null,
            "reject unrelated syllables, non-Hangul replacements and excess jamo changes");
        var labels=stages.SelectMany(stage=>stage.Boss.Split('→',StringSplitOptions.TrimEntries)).Distinct();
        int checkedReplacements=0;
        foreach(var label in labels)
        {
            string key=label.Replace(" ","");
            Require(BossPresets.Identify(key)==label,"exact canonical name");
            for(int i=0;i<key.Length;i++)
            {
                var chars=key.ToCharArray();
                // Every other modern Hangul syllable: 18 possible initial,
                // 20 medial and 27 final substitutions at distance one.
                int accepted=0;
                for(char c='가';c<='힣';c++)
                {
                    if(c==key[i]) continue;
                    chars[i]=c;
                    var match=BossPresets.Identify(new(chars));
                    Require(match==null || match==label,"substitution must not route to another boss");
                    if(match!=null) accepted++;
                    checkedReplacements++;
                }
                int one=18+20+27, two=18*20+18*27+20*27;
                Require(accepted==(key.Length<6?one:one+two),"bounded jamo changes at every position");
                char ToggleFinal(char syllable)=>(char)(syllable+((syllable-'가')%28==0?1:-1));
                chars[i]=ToggleFinal(key[i]);
                for(int j=i+1;j<key.Length;j++)
                {
                    chars[j]=ToggleFinal(key[j]);
                    Require(BossPresets.Identify(new(chars))==(key.Length<6?null:label),"one total budget across positions");
                    chars[j]=key[j];
                }
            }
        }
        Console.WriteLine($"PASS {checkedReplacements} Hangul substitutions across the full roster");
        Require(stages.Length==8 && stages.Sum(s=>s.Events.Length)==44,"embedded rules");
        var fight=new Encounter();
        long clock=0;
        BossPattern? Read(BossStage stage,decimal hp,string? name=null,int gap=BossSampling.IntervalMs)
            =>fight.Observe(stage,hp,clock+=gap,name);
        foreach(var stage in stages)
        {
            foreach(var pattern in stage.Events)
            {
                Require(Read(stage,pattern.Hp+0.1001m)==null && !fight.Passed(stage,pattern),"early alert");
                Require(Read(stage,pattern.Hp+0.10m)==null && !fight.Passed(stage,pattern),"first frame pending");
                Require(Read(stage,pattern.Hp+0.02m)==pattern && fight.Passed(stage,pattern),"two inclusive readings");
                Require(Read(stage,pattern.Hp)==null && Read(stage,pattern.Hp-1)==null && Read(stage,100)==null &&
                    Read(stage,pattern.Hp)==null && Read(stage,pattern.Hp)==null,"duplicate after recovery");
            }
            fight.Reset(stage.Id);
            Require(Read(stage,1)==null && Read(stage,0)==stage.Events.Last() && Read(stage,0)==null,"multi-threshold jump");
        }
        var bri=stages.Single(s=>s.Id=="b2");
        var crossing=new Encounter();
        decimal[] observed=[41.21m,40.54m,40.45m,40.10m,40.06m,40.05m,40.00m,39.92m];
        long[] times=[0,286,570,849,1130,1405,1692,2527];
        var hits=observed.Select((hp,i)=>crossing.Observe(bri,hp,times[i],bri.Boss)?.Hp).ToArray();
        Require(hits[3]==null && hits[4]==40 && hits.Count(h=>h==40)==1,"Brontanas live crossing confirms 40.10 then 40.06 once");
        Console.WriteLine("PASS native track, strict digit cells and live Brontanas 40% crossing");
        var silent=new Encounter();
        var at50=bri.Events.Single(p=>p.Hp==50);
        alarms.SetPattern(bri,at50,new(false));
        silent.Observe(bri,61,0,null,alarms);
        silent.Observe(bri,61,200,null,alarms);
        silent.Observe(bri,49,400,null,alarms);
        Require(silent.Observe(bri,49,600,null,alarms)?.Hp==60 && silent.Passed(bri,at50),
            "skipped muted pattern cannot hide an enabled one");
        alarms.SetPattern(bri,at50,PatternAlert.Default);
        Require(silent.Observe(bri,49,800,null,alarms)==null,"no replay after unmuting");
        var guard=new HpGuard();
        Require(guard.Accept("A",75.02m) && !guard.Accept("A",15.02m) && guard.Accept("A",70.02m),
            "reject one bad leading digit");
        Require(!guard.Accept("A",15) && !guard.Accept("A",27) && guard.Accept("A",26.02m),
            "require similar readings after a large drop");
        Require(guard.Accept("A",100) && !guard.Accept("A",15),"pending low");
        guard.Interrupt();
        Require(!guard.Accept("A",15) && guard.Accept("A",14.5m) && guard.Accept("A",95) && guard.Accept("B",15),
            "interrupted confirmation and independent bosses");
        var firstGate=stages.Single(s=>s.Id=="b1");
        fight.Reset(firstGate.Id);
        Require(Read(firstGate,75)==null && Read(firstGate,74)?.Hp==85 &&
            Read(firstGate,70.02m)==null && Read(firstGate,70.11m)==null &&
            Read(firstGate,70.10m)==null && Read(firstGate,70.02m)?.Hp==70 &&
            Read(firstGate,70)==null,"threshold rebound must restart confirmation");
        Console.WriteLine("PASS +0.10 pp, transient misread, genuine drop and new boss");
        fight.Reset(bri.Id);
        Require(Read(bri,49)==null && Read(bri,49,gap:0)==null,"same frame never counts twice");
        Require(Read(bri,49,gap:BossSampling.MaxGapMs+1)==null,"stale sample");
        fight.Interrupt();
        Require(Read(bri,49)==null && Read(bri,48,"A")==null && Read(bri,49,"B")==null,
            "capture gap and boss changes break the streak");
        Require(Read(bri,49,"B")?.Hp==50 && Read(bri,49,"B")==null,"in-progress encounter");
        fight.Reset(bri.Id);
        Require(Read(bri,49)==null && Read(bri,39)?.Hp==50 && Read(bri,38)?.Hp==40,
            "confirm only thresholds reached in both frames");
        fight.Reset(bri.Id);
        Require(Read(bri,49)==null && Read(firstGate,10)==null && Read(bri,49)==null,"stage change");
        fight.Reset(bri.Id);
        Require(Read(bri,49)==null && Read(bri,48)?.Hp==50,"reset clears pending sample");
        Console.WriteLine("PASS two-frame confirmation, rebound, stale/duplicate frames, interruption and routing");
        var entry=new ReentryDetector();
        Require(!entry.Observe(null,0) && !entry.Observe(100,4000),"first sighting");
        Require(!entry.Observe(49,4100) && !entry.Observe(100,4200),"healing to full is not reentry");
        entry.Observe(null,5000);
        Require(!entry.Observe(100,7999),"briefly hidden HP");
        entry.Observe(null,8000);
        entry.Interrupt();
        Require(!entry.Observe(100,12000),"capture interruption");
        entry.Observe(null,13000);
        Require(!entry.Observe(50,17000) && !entry.Observe(100,18000),"return at partial HP and heal");
        entry.Observe(null,19000);
        Require(entry.Waiting(22000) && entry.Observe(100,22000) && !entry.Observe(100,22100),"single reset after absence");
        Require(HpText.Parse("50.1 %")==50.1m && HpText.Parse("1,234 / 5,000")==24.68m &&
            HpText.Parse("0%")==0 && HpText.Parse("0 / 50")==0,"percent and ratio");
        foreach(string bad in new[]{"","-1%","101%","7596","1/0","3/2","2,5/300","0/0","12% 99%","5 0%","NaN","0.1/5","10/50%","50% 1/2"})
            Require(HpText.Parse(bad)==null,"invalid "+bad);
        Console.WriteLine("PASS all 44 thresholds, skipped values, recovery, reset and input validation");
        var inputs=new[]{"50.1%","25.5%","1,234/5,000"};
        var images=inputs.Select(TextImage).ToArray();
        var range=Enumerable.Range(0,101).Select(i=>TextImage(i+"%")).ToArray();
        var bright=(from size in new[]{18,20}
                    from text in new[]{"70.00 %","70.02 %","70.10 %","69.98 %","15.00 %"}
                    select (text,image:OutlinedBar(text,size,175))).Concat(
                        new[]{"40.02 %","42.02 %","46.45 %","48.45 %","49.45 %"}
                        .Select(text=>(text,image:OutlinedBar(text,20,100)))).ToArray();
        Require(HpText.RepairHudSign("42.02 0/0")=="42.02%" && HpText.RepairHudSign("48.45 %0")=="48.45%" &&
            HpText.RepairHudSign("4245 %0")==null && HpText.RepairHudSign("42.00 / 50")==null,"split percent sign only after two decimals");
        Require(HpText.ParseHud("70.02 %")==70.02m && HpText.ParseHud("7002 %")==null &&
            HpText.ParseHud("70.109%")==null && HpText.ParseHud("10 %")==null,"reject malformed high-contrast readings");
        Task.Run(async ()=>{
            var ocr=BossOcr.CreateEngine();
            for(int i=0;i<range.Length;i++)
            {
                var (read,percent)=await BossOcr.ReadHpAsync(ocr,range[i],default);
                Require(percent==i,$"expected {i}%, OCR read '{read}'");
            }
            for(int i=0;i<inputs.Length;i++)
            {
                var (raw,value)=await BossOcr.ReadHpAsync(ocr,images[i],default);
                Require(value==HpText.Parse(inputs[i]),$"expected {inputs[i]}, OCR read '{raw}'");
            }
            Console.WriteLine("PASS Windows OCR on 0-100%, decimal percentages and health fraction");
            foreach(var (text,image) in bright)
            {
                var (raw,value)=await BossOcr.ReadHpAsync(ocr,image,default);
                Require(value==HpText.Parse(text),$"bright bar expected {text}, OCR read '{raw}'");
            }
            Console.WriteLine("PASS outlined HP in the 40s, 70s and teens");
            var pixels=new int[1920*1080];
            TextImage("51%").CopyPixels(pixels,1920*4,100*1920+925);
            TextImage("브론타나스").CopyPixels(pixels,1920*4,55*1920+905);
            var scene=BitmapSource.Create(1920,1080,96,96,PixelFormats.Bgr32,null,pixels,1920*4);
            scene.Freeze();
            var healthFinder=new BossAreaFinder();
            Int32Rect? lastBox=null;
            foreach(int hp in new[]{100,49,5,0})
            {
                var bar=BarScene(hp,hp==100 ? 150 : 990);
                foreach(var area in new Int32Rect?[]{null,new(368,548,544,57),new(365,512,550,96)})
                {
                    var first=(await healthFinder.FindAsync(bar,default,area)).FirstOrDefault();
                    Require(first is {FromBar:true} && HpText.Parse(first.Text)==hp,$"bar {hp}% in {area} gave {first}");
                    Require(first!.NameBox is {X:>=380,Y:>557} label && label.X+label.Width<first.Box.X &&
                        BossAreaFinder.Near([first],400,570)==first,"separate clickable name and HP");
                    Require(first.BossName==(hp==0 ? null : "고목의 페타크"),"bar name "+first);
                    var box=first!.Box;
                    Require(box.X>=780 && box.X+box.Width<=900 && box.Y>557 && box.Y+box.Height<=596 &&
                        (lastBox==null || lastBox==box),"keep a stable numeric crop inside the bar");
                    lastBox=box;
                }
                var frame=new byte[bar.PixelWidth*bar.PixelHeight*4];
                bar.CopyPixels(frame,bar.PixelWidth*4,0);
                var crop=lastBox!.Value;
                var capture=new BossCapture(new Target(0,0,"test","","",""),
                    new(crop.X,crop.Y,crop.Width,crop.Height),1280,720);
                var reading=await capture.ReadFrameAsync(ocr,frame,1280,new(0,0,1280,720),default);
                Require(reading.NameImage!=null && reading.Percent==hp &&
                    reading.BossName==(hp==0 ? null : "고목의 페타크"),"old HP-only profile and unknown boss fallback");
            }
            Require((await healthFinder.FindAsync(BarScene(-1,400),default,new(368,556,544,50))).Length==0,
                "do not accept a border without readable HP");
            Console.WriteLine("PASS auto, whole-bar drag and debuff-inclusive drag at 100, 49, 5 and 0 percent");
            var full=await healthFinder.FindAsync(scene,default);
            var refined=await healthFinder.FindAsync(scene,default,new(899,85,153,66));
            Console.WriteLine($"1080p: {full.FirstOrDefault()} / manual: {refined.FirstOrDefault()}");
            Require(full.FirstOrDefault()?.Text=="51%" && refined.FirstOrDefault()?.Text=="51%","full HD and local selection");
            Require((await healthFinder.FindAsync(TextImage("브론타나스"),default)).Length==0,"ignore non-HP text");
            var pair=new int[500*90];
            TextImage("51%").CopyPixels(pair,500*4,20*500+210);
            TextImage("75%").CopyPixels(pair,500*4,20*500+18);
            var two=BitmapSource.Create(500,90,96,96,PixelFormats.Bgr32,null,pair,500*4);
            two.Freeze();
            var prior=new BossAreaFinder(new(10,18,72,36));
            Require((await prior.FindAsync(two,default)).FirstOrDefault()?.Text=="75%","prefer previous HP position");
            foreach(var text in new[]{"51%","1,234/5,000"})
            {
                var image=TextImage(text);
                var choices=await healthFinder.FindAsync(image,default);
                Console.WriteLine($"Suggestions for {text}: "+string.Join(", ",choices.Select(c=>c.Text+" "+c.Box)));
                Require(choices.Length==1 && choices[0].Text==text,"missing automatic selection "+text);
            }
        }).GetAwaiter().GetResult();
    }

    private static void Require(bool ok,string why)
    {
        if(!ok) throw new Exception("Boss check failed: "+why);
    }

    public static void Fixture(Window w,Application app)
    {
        int frame=0;
        void Show(string label)
        {
            NativeMethods.GetClientRect(new WindowInteropHelper(w).Handle,out var bounds);
            var pixels=new int[bounds.Width*bounds.Height];
            var fields=label.Split('|');
            if(fields[0].Length>0) TextImage(fields[0]).CopyPixels(pixels,bounds.Width*4,20*bounds.Width+bounds.Width/2-25);
            TextImage(fields[1]).CopyPixels(pixels,bounds.Width*4,80*bounds.Width+18);
            TextImage("75%").CopyPixels(pixels,bounds.Width*4,20*bounds.Width+18);
            if(fields.Length>2) EffectChecks.Draw(pixels,bounds.Width,bounds.Height,fields[2]);
            pixels[^1]=(++frame%2==0 ? 0xFFFFFF : 0);
            w.Content=new Image { Source=BitmapSource.Create(bounds.Width,bounds.Height,96,96,PixelFormats.Bgr32,null,pixels,bounds.Width*4),Stretch=Stretch.Fill };
            w.UpdateLayout();
        }
        // Like the game, keep rendering even when the HP overlay is absent or stationary.
        string display="51%|브론타나스";
        Show(display);
        var render=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromMilliseconds(100)};
        render.Tick+=(_,_)=>Show(display);
        render.Start();
        _=Task.Run(async ()=>{
            while(Console.ReadLine() is string line) await app.Dispatcher.InvokeAsync(()=>{
                if(line=="freeze") render.Stop();
                else if(line=="animate") render.Start();
                else { display=line; Show(display); }
            });
            await app.Dispatcher.InvokeAsync(app.Shutdown);
        });
    }

    private static void CheckCaptureBorder(Target target, Action pump)
    {
        using var device=WindowSnapshot.CreateDevice();
        var item=WindowSnapshot.Item(target.Handle);
        using var pool=Windows.Graphics.Capture.Direct3D11CaptureFramePool.CreateFreeThreaded(device,
            Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized,1,item.Size);
        using var session=pool.CreateCaptureSession(item);
        var opening=Task.Run(()=>CaptureSession.StartAsync(session,default));
        var timer=Stopwatch.StartNew();
        while(!opening.IsCompleted && timer.ElapsedMilliseconds<15000) { pump();System.Threading.Thread.Sleep(15); }
        if(!opening.IsCompleted) throw new TimeoutException("Windows capture permission timed out");
        opening.GetAwaiter().GetResult();
        Require(!session.IsCursorCaptureEnabled,"WGC cursor off");
        if(OperatingSystem.IsWindowsVersionAtLeast(10,0,20348))
        {
            bool allowed=CaptureSession.BorderlessAllowed.GetAwaiter().GetResult();
            Console.WriteLine($"WGC borderless allowed={allowed}, required={session.IsBorderRequired}");
            Require(!allowed || !session.IsBorderRequired,"WGC honors border preference when allowed");
        }
    }

    public static void Live(string root,Func<string,Process> start,Action<Window,string> snapshot,Action pump)
    {
        string dir=Path.Combine(root,"boss");
        var svc=new ProfileService(dir,1);
        var lib=new Library();
        lib.Current.Alerts.Bri.Enabled=true;
        var folder=Directory.CreateDirectory(Path.Combine(dir,"Sounds"));
        using(var wav=new NAudio.Wave.WaveFileWriter(Path.Combine(folder.FullName,"silent.wav"),new NAudio.Wave.WaveFormat(44100,16,1)))
            wav.Write(new byte[44100],0,44100);
        lib.Current.Alerts.Bri.Sound="local/silent.wav";
        string title="BossFixture-"+Guid.NewGuid().ToString("N");
        using var p=start(title);
        var target=TargetWindowService.ListWindows().Single(t=>t.Title==title);
        lib.Current.GamePath=target.Path;
        lib.Current.Alerts.LegacyBoss=new(){Stage="b2"};
        svc.Save(lib);
        nint focus=target.Handle;
        var main=new MainWindow(dir,false,()=>focus){ShowInTaskbar=false,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-3000,Top=0};
        var panel=main.Alerts.Boss;
        void Click(Button b)
        {
            main.Dispatcher.InvokeAsync(()=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            pump();
        }
        void Wait(Func<bool> condition,string label)
        {
            var t=Stopwatch.StartNew();
            while(t.ElapsedMilliseconds<5500 && !condition()) {pump();System.Threading.Thread.Sleep(25);}
            Console.WriteLine(label+" · "+panel.State.Text+" · "+panel.Readout.Text+" · "+panel.Last.Text);
            if(!condition()) snapshot(main,"boss-failed");
            Require(condition(),label);
        }
        try
        {
            main.Show();
            CheckCaptureBorder(target,pump);
            Click(main.AlertTab);
            Require(main.Alerts.Dungeons.SelectedIndex==1 && panel.IsVisible &&
                panel.Stages.SelectedItem is BossStage { Id:"b2" },"restore selected dungeon");
            Require(panel.GameTarget?.Handle==target.Handle && !panel.SelectWindow.IsVisible,"linked game auto selection");
            Require(panel.FindName("PickName")==null && panel.FindName("ForgetName")==null,"HP-only settings");
            main.Dispatcher.InvokeAsync(async ()=>{
                var picker=Application.Current.Windows.OfType<RegionPickerWindow>().Single();
                var t=Stopwatch.StartNew();
                while(!picker.Ready && t.ElapsedMilliseconds<5500) await Task.Delay(40);
                if(!picker.Ready) { picker.Close(); return; }
                Console.WriteLine($"Picker recommendation {picker.Hint.Text} {picker.SizeLabel.Text}");
                snapshot(picker,"picker-auto");
                if(!picker.Confirm.IsEnabled || !picker.Compare.IsEnabled || !picker.Hint.Text.Contains("51%"))
                    { picker.Close(); return; }
                void Keypress(Key key) => picker.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(picker),0,key) { RoutedEvent=Keyboard.PreviewKeyDownEvent });
                picker.Surface.Focus();
                Keypress(Key.Tab);
                if(!picker.Hint.Text.Contains("75%")) { picker.Close();return; }
                Keypress(Key.Tab);
                Keypress(Key.Enter);
                if(picker.IsVisible) picker.Close();
            },System.Windows.Threading.DispatcherPriority.ContextIdle);
            Require(panel.Running && panel.FindName("HealthCoach")==null,"automatic search before manual HP selection");
            Program.PickArea(panel.PickHp);
            Require(main.Rows.Items.Count==0,"region selection created an overlay");
            Wait(()=>panel.Running && panel.Percent.Text=="51%" && panel.Count.Text.Contains("3 /"),"automatic live capture after area selection");
            var other=(ListBoxItem)main.Alerts.Dungeons.ItemContainerGenerator.ContainerFromIndex(0);
            Require(other.IsEnabled && panel.Stages.IsEnabled && panel.PickHp.IsEnabled && main.AlertTab.Content.Equals("전투 알람") && panel.Running,"live controls");
            Click(main.Alerts.SoundLibrary);
            Require(panel.Running && main.Alerts.Library.IsVisible,"monitor while browsing sounds");
            Click(main.Alerts.SoundLibrary);
            p.StandardInput.WriteLine("49%|페타크");
            Wait(()=>panel.Last.Text.Contains("전광석화"),"skipped 50% independently of displayed name");
            var toast=Application.Current.Windows.OfType<BossNotice>().Single(w=>w.IsVisible);
            long flags=NativeMethods.GetWindowLongPtr(new WindowInteropHelper(toast).Handle,-20).ToInt64();
            Require(toast.Hp.Text=="50%" && (flags&32)!=0 && (flags&NativeMethods.WS_EX_NOACTIVATE)!=0,"click-through warning");
            snapshot(main,"boss");
            snapshot(toast,"boss-warning");
            main.Width=940;main.Height=610;
            snapshot(main,"boss-small");
            main.Alerts.Dungeons.SelectedIndex=2;
            Require(panel.Running && !toast.IsVisible,"keep monitoring for enabled dungeons");
            Require(panel.ResetHp.Content as string=="자동 복원","shared HP area");
            Wait(()=>panel.Readout.Text.Contains("알람 꺼짐") && panel.Percent.Text=="49%","disabled Tala stays silent");
            Require(panel.Count.Text.Contains("0 /"),"disabled dungeon consumed rules");
            main.Alerts.Dungeons.SelectedIndex=1;
            Require(panel.Stages.SelectedItem is BossStage { Id:"b2" } && panel.Count.Text.Contains("4 /") &&
                panel.GameTarget!=null,"restore area, target and encounter");
            Wait(()=>panel.Running && panel.Percent.Text=="49%","auto resume");
            Require(!Application.Current.Windows.OfType<BossNotice>().Any(w=>w.IsVisible),"resume duplicate");
            Click(main.OverlayTab);
            main.Hide();
            p.StandardInput.WriteLine("100%|회복");
            Wait(()=>panel.Percent.Text=="100%","healing in background");
            Require(panel.Count.Text.Contains("4 /"),"healing must preserve progress");
            p.StandardInput.WriteLine("49%|전투");
            Wait(()=>panel.Percent.Text=="49%","resume after healing");
            p.StandardInput.WriteLine("|퇴장");
            Wait(()=>panel.State.Text=="체력 대기","missing boss");
            Wait(()=>panel.Readout.Text.Contains("재입장 대기"),"confirmed HP absence");
            p.StandardInput.WriteLine("100%|재입장");
            Wait(()=>panel.Percent.Text=="100%","return at full health");
            Require(panel.Count.Text.Contains("0 /"),"automatic reset on reentry");
            p.StandardInput.WriteLine("49%|두 번째 전투");
            Wait(()=>panel.Last.Text.Contains("전광석화") && panel.Count.Text.Contains("4 /"),"alarm in second encounter");
            p.StandardInput.WriteLine("freeze");
            p.StandardInput.WriteLine("|정지 화면");
            Wait(()=>panel.State.Text=="체력 대기","static exit");
            Wait(()=>panel.Readout.Text.Contains("재입장 대기"),"confirm absence on static screen");
            p.StandardInput.WriteLine("100%|정지 화면");
            Wait(()=>panel.Percent.Text=="100%" && panel.Count.Text.Contains("0 /"),"static reentry");
            p.StandardInput.WriteLine("animate");
            p.StandardInput.WriteLine("49%|세 번째 전투");
            Wait(()=>panel.Last.Text.Contains("전광석화"),"alarm after static reentry");
            main.Show();
            Click(main.AlertTab);
            Click(panel.Reset);
            Wait(()=>Application.Current.Windows.OfType<BossNotice>().Any(w=>w.IsVisible),"manual recovery");
            main.Alerts.DisableCurrent();
            Require(!panel.Running && !panel.AutoEnabled,"tray disables automatic monitoring");
            var active=(GameProfile)main.Profiles.SelectedItem;
            active.Alerts.Bri.Enabled=true;
            panel.RefreshRule();
            Wait(()=>panel.Running && panel.Percent.Text=="49%","switch on resumes without a start button");
            Require(!Application.Current.Windows.OfType<BossNotice>().Any(w=>w.IsVisible),"enabled duplicate");
            svc.Save(new Library{Profiles=[active]});
            ((GameProfile)main.Profiles.SelectedItem).Alerts.Bri.Enabled=false;
            panel.RefreshRule();
            Require(!panel.Running,"disabling dungeon did not stop session");
            var startup=new MainWindow(dir,false,()=>focus);
            panel=startup.Alerts.Boss;
            try
            {
                Wait(()=>startup.Alerts.Boss.Running && startup.Alerts.Boss.Percent.Text=="49%","saved profile starts without opening window");
            }
            finally { startup.Close(); }
            // Exercise the full name path from a saved profile while the
            // selected dungeon is disabled and a different one is enabled.
            active.Alerts.SelectedDungeon="탈라 가흐";
            active.Alerts.Bri.Enabled=true;
            active.Alerts.Health=active.Alerts.Health! with {NameArea=new(18,80,170,36)};
            active.Alerts.Volume=0;
            svc.Save(new Library{Profiles=[active]});
            active.Alerts.Bri.Enabled=false;
            p.StandardInput.WriteLine("85%|고목의 페타크");
            var follow=new MainWindow(dir,false,()=>focus);
            try
            {
                var tabs=follow.Alerts;
                var live=tabs.Boss;
                panel=live;
                Wait(()=>live.Running && tabs.Dungeons.SelectedIndex==1 && live.DetectedStage?.Id=="b1" &&
                    live.Last.Text.Contains("광물 타수 1"),"confirmed named frames route to enabled Bri 1");
                Require(live.Stages.SelectedIndex==0 && live.DetectedName.Text=="고목의 페타크" &&
                    tabs.SelectedDungeon.Text.Contains("브리 레흐"),"sync sidebar, name, gate and sound");
                p.StandardInput.WriteLine("50%|브론타나스");
                Wait(()=>live.DetectedStage?.Id=="b2" && live.Last.Text.Contains("전광석화"),"named gate change at threshold");
                p.StandardInput.WriteLine("20%|미등록 보스");
                Wait(()=>live.Readout.Text.Contains("알람 대기"),"hold alert on unknown name");
                Require(live.Count.Text.Contains("4 /") && live.DetectedStage?.Id=="b2","missing label does not spend thresholds");
                var marker=TextImage("50%");
                long sampleTime=Environment.TickCount64;
                void Feed(string name,decimal hp,bool once=false)=>live.Receive(
                    new(marker,hp+"%",hp,"",1,name,marker,sampleTime+=BossSampling.IntervalMs),once,target);
                Feed("엇갈린 운명의 포인셰",50,true);
                Require(live.DetectedStage?.Id=="b2","test does not switch live stage");
                Feed("엇갈린 운명의 포인셰",50);
                Require(live.DetectedStage?.Id=="t-n" && tabs.Dungeons.SelectedIndex==2 && live.Running &&
                    live.Count.Text.Contains("0 /") && live.Readout.Text.Contains("알람 꺼짐"),"disabled dungeon cannot fire");
                Feed("레넨의 미이르 회한",65);
                Require(live.DetectedStage?.Id=="b4" && live.Last.Text=="" && live.Count.Text.Contains("0 /"),
                    "route immediately but wait to alert");
                Feed("레넨의 미이르 회한",64);
                Require(live.DetectedStage?.Id=="b4" && live.Last.Text.Contains("분열의 충돌") &&
                    tabs.Dungeons.SelectedIndex==1 && live.Stages.SelectedIndex==3,"automatic return to enabled dungeon");
                tabs.Dungeons.SelectedIndex=0;
                Feed("레넨의 미이르 회한",49);
                Feed("레넨의 미이르 회한",48);
                Require(live.DetectedStage?.Id=="b4" && tabs.Dungeons.SelectedIndex==0 &&
                    live.Count.Text.Contains("0 /"),"browsing does not hijack actual encounter");
                tabs.Dungeons.SelectedIndex=1;
                Require(live.Count.Text.Contains("3 /"),"active stage kept tracking while browsing");
                Feed("고목의 페타크",85);
                Require(live.Last.Text=="" && live.Count.Text.Contains("1 /"),"switching back does not repeat");
                Feed("고목의 페타크",75);
                Feed("고목의 페타크",15);
                Require(live.Percent.Text=="75%" && live.Count.Text.Contains("1 /") && live.Last.Text=="" &&
                    live.Readout.Text.Contains("급감"),"one false 15 must not change HP, history or alerts");
                Feed("고목의 페타크",70.11m);
                Require(live.Last.Text=="","70.11 waits");
                Feed("고목의 페타크",70.02m);
                Require(live.Last.Text=="" && live.Count.Text.Contains("1 /"),"70.02 waits for confirmation");
                Feed("고목의 페타크",70.25m);
                Feed("고목의 페타크",70.10m);
                Require(live.Last.Text=="","rebound cancels a transient crossing");
                Feed("고목의 페타크",70.02m);
                Require(live.Last.Text.Contains("과도한 몰입 1") && live.Count.Text.Contains("2 /"),"confirmed 70.02 hits 70");
                Feed("고목의 페타크",15);
                Feed("고목의 페타크",14.95m);
                Require(live.Count.Text.Contains("2 /"),"sudden drop not yet confirmed for alert");
                Feed("고목의 페타크",14.80m);
                Require(live.Last.Text.Contains("피자 2") && live.Count.Text.Contains("7 /"),"confirmed real burst");
                var profile=((GameProfile)follow.Profiles.SelectedItem).Alerts;
                profile.Glenn.Enabled=true;
                profile.Tala.Enabled=true;
                profile.Tala.Boss.Stage="t-h";
                live.RefreshRule();
                Feed("엇갈린 운명의 포인셰",50);
                Feed("엇갈린 운명의 포인셰",49);
                Require(live.DetectedStage?.Id=="t-h" && live.Last.Text.Contains("최대 화력 전환") &&
                    tabs.Dungeons.SelectedIndex==2 && live.SingleBoss.Text.Contains("어려움"),"use saved difficulty's rules");
                var winter=BossPresets.Stages.Single(s=>s.Id=="g-w2");
                profile.SetPattern(winter,winter.Events[0],new(false));
                Feed("불완전한 공상",100);
                Feed("불완전한 공상",90);
                Feed("불완전한 공상",89);
                Require(live.DetectedStage?.Id=="g-w1" && live.Last.Text.Contains("칼리아흐 등장"),"Glenn middle alert");
                Feed("불완전한 공상",0);
                Feed("불완전한 공상",0);
                Feed("불완전한 공상",100);
                Feed("불완전한 공상",80);
                Feed("불완전한 공상",79);
                Require(live.DetectedStage==winter && live.Count.Text.Contains("1 /") && !live.Last.Text.Contains("타수") &&
                    !Application.Current.Windows.OfType<BossNotice>().Any(w=>w.IsVisible),"muted pattern consumes only history");
                profile.SetPattern(winter,winter.Events.Single(p=>p.Hp==30),new(true,PatternAlert.Silent,"왼쪽으로 이동"));
                Feed("겨울의 찬탈자",30);
                Feed("겨울의 찬탈자",29);
                Require(live.Last.Text.Contains("왼쪽으로 이동") && live.Count.Text.Contains("4 /") &&
                    Application.Current.Windows.OfType<BossNotice>().Any(w=>w.IsVisible && w.ActionText.Text=="왼쪽으로 이동"),
                    "custom visual-only pattern");
                live.Notices.DismissBoss();
                focus=0;
                Feed("겨울의 찬탈자",0);
                Feed("겨울의 찬탈자",0);
                focus=target.Handle;
                Feed("겨울의 찬탈자",0);
                Require(live.Count.Text.Contains("5 /") && !Application.Current.Windows.OfType<BossNotice>().Any(w=>w.IsVisible),
                    "background threshold is consumed without replay on focus return");
                Feed("불완전한 공상",100);
                Feed("불완전한 공상",90);
                Feed("불완전한 공상",89);
                Require(live.DetectedStage?.Id=="g-w1","next attempt starts on the middle bar");
                Feed("불완전한 공상",31);
                Feed("불완전한 공상",30);
                for(int i=0;i<18;i++)
                    live.Receive(new(marker,"",null,"",1,SampledAt:sampleTime+=BossSampling.IntervalMs),false,target);
                Feed("불완전한 공상",96);
                Require(live.DetectedStage==winter && live.Count.Text.Contains("0 /"),
                    "new bar after a cutscene clears old winter triggers without seeing 0 or 100");
                Feed("불완전한 공상",70);
                Feed("불완전한 공상",69);
                Require(live.Last.Text.Contains("칼·창 연계"),"winter threshold fires in the following attempt");
                Feed("겨울의 찬탈자",30);
                Feed("겨울의 찬탈자",29);
                Require(live.Last.Text.Contains("왼쪽으로 이동"),"winter custom alert rearmed after missed endpoints");
                tabs.Dungeons.SelectedIndex=1;
                tabs.DisableCurrent();
                Require(!profile.Glenn.Enabled && profile.Bri.Enabled && live.Running,"tray mutes detected dungeon only");
                profile.Tala.Enabled=false;
                Feed("브론타나스",100);
                tabs.DisableCurrent();
                Require(!live.Running,"last toggle stops common monitor");
                Feed("고목의 페타크",35,true);
                Require(live.Stages.SelectedIndex==0 && live.Count.Text.Contains("7 /") && !live.Running,
                    "one-shot preview switches without consuming a threshold");
            }
            finally { follow.Close(); }
            Console.WriteLine("PASS WGC to Windows OCR to live pattern notice and session controls");
        }
        finally { main.Close();p.StandardInput.Close();p.WaitForExit(4000); }
    }
}
