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
            pixels[y*width+x]=x>=14 && x<238 && y>=130 && y<170 ? 0x282830:0xBBBCC4;
        if(state=="off") return;
        int start=state=="move"?176:23;
        for(int y=0;y<16;y++) for(int x=0;x<16;x++)
            pixels[(y+139)*width+start+x]= Math.Abs(x-8)+Math.Abs(y-8)<5?0xE9FAFF:
                Math.Abs(x-8)+Math.Abs(y-8)<8?0x159EEC:0x163658;
    }

    internal static void Logic()
    {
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
        var area=EffectArea.Above(new(new(2076,1971,102,30),3840,2160,new(1659,1971,261,30)));
        Check(area?.Box==new RectData(1657,1930,523,36),"derive debuff band from boss frame");
    }

    // Optional local reference frame, never copied into the repository.
    internal static void Reference(string path)
    {
        var image=new FormatConvertedBitmap(new BitmapImage(new Uri(path)),PixelFormats.Bgr32,null,0);
        int width=image.PixelWidth,height=image.PixelHeight;
        var pixels=new byte[width*height*4];
        image.CopyPixels(pixels,width*4,0);
        var settings=new AlertSettings();
        var bar=BossBarDetector.Find(image,new(1500,1880,840,140),default).First();
        RectData Box(Int32Rect r)=>new(r.X,r.Y,r.Width,r.Height);
        settings.Health=new(Box(bar.Hp),width,height,Box(bar.Label));
        Console.WriteLine("Debuffs "+settings.DebuffArea?.Box);
        var suggested=EffectRegion.Refine(image,new(435,768,320,284));
        Check(suggested==new Int32Rect(445,778,300,264),"snap 4K buff window "+suggested);
        settings.Buffs.Area=new(new(445,778,300,264),width,height);
        foreach(int y in new[]{862,886,910,934,958,982,1017})
        {
            var icon=new byte[16*16*4];
            image.CopyPixels(new(458,y,16,16),icon,64,0);
            settings.Buffs.Rules.Add(new("icon"+y,16,16,icon,new()));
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
        var main=new MainWindow(Path.Combine(work,"effects"),false)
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
            Click(button);
            if(error!=null) throw error;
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
            CompletePick(panel.Pick,new(14,130,224,40),false);
            Check(profile.Buffs.Area?.Box.Width==224 && panel.Add.IsEnabled,"select movable buff area");
            CompletePick(panel.Add,new(9,9,16,16),true);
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
            snapshot(main,"debuffs");
            Scene("off","브론타나스");
            Wait(()=>Status("없음"),"new boss re-baseline");
            Check(!ActiveNotice("방어 약화"),"no false debuff removal on target change");
            Scene("move","브론타나스");
            Wait(()=>Status("적용 중"),"reapplied debuff confirmed");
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
        }
        finally {main.Close();process.StandardInput.Close();process.WaitForExit(5000);}
    }
}
