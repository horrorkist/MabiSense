using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Automation;
using System.Windows.Interop;
using GameOverlayCapture;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;

internal static class DisplayChecks
{
    private static void Check(bool condition,string name)
    {
        if(!condition) throw new Exception(name);
        Console.WriteLine("PASS "+name);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is T found)yield return found;
            foreach(var nested in Descendants<T>(child))yield return nested;
        }
    }

    private static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void WaitUntil(Func<bool> condition,Action pump,string label)
    {
        long deadline=Environment.TickCount64+2000;
        while(!condition() && Environment.TickCount64<deadline)
        {
            System.Threading.Thread.Sleep(15);
            pump();
        }
        Check(condition(),label);
    }
    private static void Open(Window window,Action pump)
    {
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.Left=-5000;
        window.Top=50;
        window.ShowActivated=false;
        window.ShowInTaskbar=false;
        window.Show();
        pump();
    }

    private static void LiveRegions(nint hwnd,Action<Window,string> snapshot,Action pump)
    {
        Check(DisplayGeometry.TryClient(hwnd,out var client),"live guide test client");
        var profile=new GameProfile{Display=DisplaySettings.Recommended(),Layers=GameProfile.Create().Layers};
        var hp=new RectData(650,500,102,31);
        var name=new RectData(235,500,260,31);
        var buffs=new RectData(33,130,200,170);
        profile.Alerts.Health=new(hp,client.Width,client.Height,name);
        profile.Alerts.Buffs.Area=new(buffs,client.Width,client.Height);
        var editor=new LayoutEditorWindow(profile,hwnd,"debuff",()=>hwnd);
        Open(editor,pump);
        try
        {
            var surface=Window.GetWindow(editor.Stage);
            bool Has(string tag)=>editor.Stage.Children.OfType<FrameworkElement>().Any(x=>Equals(x.Tag,tag));
            bool Matches(string tag,RectData r)=>editor.Stage.Children.OfType<FrameworkElement>().Any(x=>
                Equals(x.Tag,tag) && !x.IsHitTestVisible && Canvas.GetLeft(x)==r.X && Canvas.GetTop(x)==r.Y &&
                x.Width==r.Width && x.Height==r.Height);
            Check(surface!=editor && editor.LiveGuides.IsVisible && Has("nameplate"),"boss nameplate visible on game editing surface");
            Check(Matches("보스 이름",name) && Matches("보스 체력",hp) && Matches("내 버프",buffs) &&
                Matches("보스 디버프",profile.Alerts.DebuffArea!.Box),"all four guides use saved client pixels without hit testing");
            snapshot(surface,"live-regions");
            Check(editor.PlayAll.IsVisible && editor.PlayOne.IsVisible && editor.SampleCount.IsVisible &&
                editor.SampleCount.Text=="3개 연속","live editing defaults to staggered playback controls");
            snapshot(editor,"live-controls");
            Check(editor.TargetCoach.IsVisible && editor.TargetCoach.Message.Text.Contains("선택") &&
                editor.TargetCoach.Pulse.HasAnimatedProperties,"guide on first live target selection");
            var placeholder=editor.Stage.Children.OfType<Grid>().Single(x=>Equals(x.Tag,"empty-group"));
            Check(placeholder.Width==50 && placeholder.Height==50 && placeholder.IsHitTestVisible &&
                Math.Abs(Canvas.GetLeft(placeholder)+25-client.Width*.5)<=.5 && profile.Layers.Single().Members.Count==0,
                "unselected empty group shows clickable first cell at saved pivot");
            var label=editor.Stage.Children.OfType<Border>().Single(x=>Equals(x.Tag,"empty-label"));
            var caption=new Rect(Canvas.GetLeft(label),Canvas.GetTop(label),label.Width,label.Height);
            var band=profile.Alerts.DebuffArea!.Box;
            Check(!caption.IntersectsWith(new Rect(band.X,band.Y,band.Width,band.Height)) && !label.IsHitTestVisible,
                "empty caption clears debuff region without blocking mouse");
            editor.Targets.IsDropDownOpen=true;
            pump();
            Check(!editor.TargetCoach.IsVisible,"opening target picker dismisses guide");
            editor.Targets.IsDropDownOpen=false;
            Viewbox[] Cards()=>editor.Stage.Children.OfType<Viewbox>().Where(v=>v.Child is NoticeVisual).ToArray();
            // Exercise the actual timer once, then drive the expiry boundaries
            // with explicit elapsed times so CI load cannot skip a transition.
            Click(editor.PlayAll);
            var combat=Cards().Single();
            long end=Environment.TickCount64+5000;
            while(Cards().Length<3 && Environment.TickCount64<end)
            {
                System.Threading.Thread.Sleep(15);
                pump();
            }
            Check(Cards().Length>=3,"dispatcher delivers staggered samples");
            Check(Cards().Contains(combat) && Has("내 버프"),"staggered mixed previews preserve the first card and guides");
            Click(editor.PlayAll);
            var item=editor.Result.Get("debuff");
            editor.Result.Items["debuff"]=item with {Style=item.Style with {Duration=1600,FadeOut=300}};
            Click(editor.PlayOne);
            var first=Cards().Single();
            editor.AdvancePlayback(500);
            Check(Cards().Length==2,"second sample arrives separately");
            editor.AdvancePlayback(1000);
            editor.AdvancePlayback(1599);
            var stack=Cards();
            Check(stack[0]==first && stack.Select(Canvas.GetTop).Distinct().Count()==3,
                "three staggered cards share a stack without restarting earlier animations");
            editor.AdvancePlayback(1600);
            Check(Cards().SequenceEqual(stack.Skip(1)) && Canvas.GetTop(stack[1])==Canvas.GetTop(first),
                "only the first expired card is removed and the survivors reflow");
            editor.AdvancePlayback(2100);
            Check(Cards().Single()==stack[2],"last staggered card remains until its own deadline");
            editor.AdvancePlayback(2600);
            Check(Cards().Length==0,"show an empty stage after the final expiry");
            editor.AdvancePlayback(3200);
            Check(Cards().Length==3,"editable examples restored after the final expiry");
            editor.Result.Items["debuff"]=item;
            editor.SampleCount.SelectedIndex=4;
            Click(editor.PlayOne);
            var oldest=Cards().Single();
            editor.AdvancePlayback(550);
            editor.AdvancePlayback(1100);
            editor.AdvancePlayback(1650);
            Check(Cards().Length==3 && !Cards().Contains(oldest),"overflow playback replaces the oldest of three");
            Click(editor.PlayOne);
            editor.ShowNameplate.IsChecked=false;
            editor.ShowNameplate.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Check(!Has("nameplate") && Has("보스 체력"),"hide example without hiding guides");
            editor.ShowRegions.IsChecked=false;
            editor.ShowRegions.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Check(!Has("보스 체력") && !Has("내 버프"),"region guides can be hidden");
            var resized=new EffectArea(buffs,client.Width+100,client.Height+60);
            profile.Alerts.Buffs.Area=resized;
            editor.ShowRegions.IsChecked=true;
            editor.ShowRegions.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Check(editor.Stage.Children.OfType<System.Windows.Shapes.Rectangle>().Any(s=>Equals(s.Tag,"내 버프") &&
                s.StrokeDashArray.Count>0) && profile.Alerts.Buffs.Area==resized,"resized buff estimation preserves source");
            Click(editor.LiveButton);
            pump();
            Check(!surface.IsVisible && !Has("내 버프") && !editor.LiveGuides.IsVisible,"leaving live edit clears region outlines");
            Check(editor.PlayAll.IsVisible && editor.SampleCount.IsVisible,"window preview retains playback controls");
            Check(Has("empty-group"),"unselected placeholder in window preview");
            editor.Only.IsChecked=true;
            editor.Only.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Check(!Has("empty-group"),"explicit selection-only view hides other groups");
            Click(editor.LiveButton);
            pump();
            Check(editor.LiveGuides.IsVisible && editor.PlayAll.IsVisible,"can re-enter game editing");
            Check(!editor.TargetCoach.IsVisible && Has("empty-group"),"reentry keeps empty groups without repeating target guide");
            editor.Targets.SelectedIndex=3;
            pump();
            Check(Has("missing") && !editor.PlayOne.IsEnabled,"editable persistent missing-icon strip");
            snapshot(Window.GetWindow(editor.Stage),"missing-placement");
            editor.Targets.SelectedIndex=5;
            pump();
            Check(Has("party") && !editor.PlayOne.IsEnabled,"party HUD can be edited while disabled");
            snapshot(Window.GetWindow(editor.Stage),"party-placement");
            Viewbox PartyBox()=>editor.Stage.Children.OfType<Viewbox>().Single(v=>Equals(v.Tag,"party"));
            var before=PartyBox();
            var size=Descendants<Slider>(editor.InspectorView).Single(x=>AutomationProperties.GetName(x)=="크기");
            size.Value=120;
            pump();
            var after=PartyBox();
            Check(after.Width>before.Width && Math.Abs(Canvas.GetLeft(before)+before.Width-Canvas.GetLeft(after)-after.Width)<1 &&
                editor.Result.Get("party").Style.Scale==120 && editor.Result.Get("buff").Style.Scale!=120,
                "resizing party HUD keeps its right anchor and independent buff settings");
            editor.Targets.SelectedIndex=4;
            pump();
            Check(client.Y!=0 && !Has("투아림") && editor.RegionHint.Text.Contains("투아림 자동 탐색") &&
                editor.PlayOne.IsEnabled,"unconfigured gauge has no fabricated region, preview remains available");
            var custom=new RectData(390,300,80,32);
            profile.Alerts.TuairimArea=new(custom,client.Width+100,client.Height+60);
            editor.ShowRegions.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Check(Matches("투아림",custom with {X=340,Y=270}) && profile.Alerts.TuairimArea.Box==custom,
                "custom gauge guide uses resized crop without moving saved coordinates");
            snapshot(Window.GetWindow(editor.Stage),"live-tuairim");
            Click(editor.PlayOne);
            Check(Cards().Length==1 && ((NoticeVisual)Cards()[0].Child).Pattern.Text=="투아림 부스트",
                "selectable boost playback");
        }
        finally {editor.Close();}
    }

    internal static void Run(string folder,Action<Window,string> snapshot,Action pump)
    {
        InterfacePalette.Find(InterfacePalette.DefaultHex).Apply(Application.Current.Resources);
        var firstRun=new ProfileService(Path.Combine(folder,"first-run"),1);
        var startup=firstRun.Load();
        var initial=startup.Current;
        Check(initial.Layers.Single() is {Label:"메인",IsGroup:true,Locked:true,Columns:10,CellSize:50,Gap:0,
            Layout:{Columns:10,CellSize:50,Gap:0,Locked:true}} &&
            DisplaySettings.Kinds.All(k=>initial.Display?.Get(k)==DisplaySettings.Recommended().Get(k)) &&
            initial.Display?.Items.Count==3,"fresh install uses main and default alert layout");
        var recommended=initial.Display!;
        Check(recommended.Get("combat") is {Place:{Anchor:Pin.Top,Y:177},Style.Scale:100} &&
            recommended.Get("buff") is {Place:{Anchor:Pin.Center,X:-280,Y:107},Style.Scale:60} &&
            recommended.Get("debuff") is {Place:{Anchor:Pin.Bottom,X:416,Y:-142},Style.Scale:70} &&
            recommended.Get("boost") is {Place:{Anchor:Pin.Center,X:261,Y:129},Style:{Shape:NoticeShape.Icon,Scale:70}} &&
            recommended.Get("missing") is {Place:{Target:"boss",Y:-71},CellSize:40},"alert locations and sizes use the personalized preset");
        var old=DisplaySettings.Draft(new GameProfile());
        Check(old.Get("boost").Place.Y==-160 && old.Get("missing").CellSize==36,
            "legacy profiles retain implicit HUD defaults");
        firstRun.Save(startup);
        var reloaded=firstRun.Load().Current.Display!;
        Check(reloaded.Boost==recommended.Boost && reloaded.Missing==recommended.Missing,
            "recommended HUD anchors survive save and reload");
        var alerts=initial.Alerts;
        Check(alerts.Dungeons.All(d=>d.Enabled) && BossPresets.Stages.All(s=>s.Events.All(p=>alerts.Pattern(s,p).Enabled)),
            "all dungeon and pattern alerts on for new profiles");
        Check(alerts.Buffs.Active && alerts.Debuffs.Active && alerts.TuairimEnabled &&
            alerts.Buffs.Rules.Concat(alerts.Debuffs.Rules).All(r=>r.Alert==EffectCatalog.Lookup(r)!.Rule.Alert) &&
            alerts.Debuffs.Rules.Count(r=>!r.Alert.Enabled)==2,"master switches on, individual catalog defaults preserved");
        Check(new EffectScan(alerts,1920,1080).HasWork,"new profile auto-detects HUD without saved regions");
        int optional=alerts.Debuffs.Rules.FindIndex(r=>r.CatalogId==1176);
        alerts.Debuffs.Rules[optional]=alerts.Debuffs.Rules[optional] with {Alert=PatternAlert.Default};
        alerts.Bri.Enabled=alerts.Buffs.Enabled=alerts.Debuffs.Enabled=alerts.TuairimEnabled=false;
        var rule=alerts.Debuffs.Rules[0];
        alerts.Debuffs.Rules[0]=rule with {Alert=rule.Alert with {Enabled=false}};
        initial.Layers.Clear();
        initial.Display=null;
        firstRun.Save(startup);
        var restored=firstRun.Load().Current;
        Check(restored.Layers.Count==0 && restored.Display==null,"respect an intentionally empty classic profile");
        Check(!restored.Alerts.Bri.Enabled && restored.Alerts.Glenn.Enabled && !restored.Alerts.Buffs.Enabled &&
            !restored.Alerts.Debuffs.Enabled && !restored.Alerts.TuairimEnabled && !restored.Alerts.Debuffs.Rules[0].Alert.Enabled &&
            restored.Alerts.Debuffs.Rules.Single(r=>r.CatalogId==1176).Alert.Enabled,"saved alert switches survive reload");
        var sample=GameProfile.Create();
        var emptyView=new LayoutEditorWindow(sample,0,"combat");
        Open(emptyView,pump);
        snapshot(emptyView,"empty-group");
        Check(emptyView.Stage.Children.OfType<Grid>().Any(x=>Equals(x.Tag,"empty-group")) &&
            !emptyView.TargetCoach.IsVisible,"empty group visible before selection and no live hint in virtual editor");
        Click(emptyView.CancelButton);
        var mainGroup=sample.Layers.Single();
        mainGroup.Locked=false;
        var frame=new RectData(-1920,60,1920,1080);
        RectData MainBounds()=>CaptureLayout.Project(sample,frame,1.5,null)[mainGroup.Id];
        var empty=MainBounds();
        for(int i=1;i<=13;i++) mainGroup.Members.Add(new(){Label=$"캡처 {i}"});
        var expanded=MainBounds();
        Check(empty.X+empty.Width/2==expanded.X+expanded.Width/2 && empty.Y+empty.Height/2==expanded.Y+expanded.Height/2 &&
            expanded==new RectData(-1210,550,500,100) && CaptureLayout.Tile(mainGroup,10)==new RectData(175,50,50,50),
            "new main grows around client center from empty to ten plus three without gaps");
        var groupView=new LayoutEditorWindow(sample,0,mainGroup.Id);
        Open(groupView,pump);
        snapshot(groupView,"group-center");
        Click(groupView.Classic);
        Check(groupView.UseLegacy,"classic card preset");
        groupView.Result.Items["boost"]=old.Get("boost");
        groupView.Result.Items["missing"]=old.Get("missing");
        Click(groupView.Recommend);
        Check(groupView.Result.Get("boost")==recommended.Boost && groupView.Result.Get("missing")==recommended.Missing,
            "default button also restores boost and missing icons");
        Check(!groupView.UseLegacy && DisplaySettings.Kinds.All(k=>groupView.Result.Get(k)==sample.Display!.Get(k)) &&
            groupView.Result.Get(mainGroup.Id)==DisplaySettings.Capture(mainGroup),"default preset matches new profile and keeps capture layout");
        Click(groupView.UndoButton);
        Click(groupView.UndoButton);
        Check(!groupView.UndoButton.IsEnabled && !groupView.UseLegacy,"both preset switches can be undone");
        Click(groupView.CancelButton);
        var eight=new Layer{IsGroup=true,Columns=5,CellSize=48,Gap=4,
            Members=[new(),new(),new(),new(),new(),new(),new(),new()]};
        var cells=CaptureLayout.Tiles(eight);
        var centered=new GameProfile { Layers=[eight] };
        var edit=DisplaySettings.Draft(centered);
        var original=edit.Items[eight.Id];
        Check(original.Place is {AtPivot:true,Self:Pin.Center,X:228,Y:150},"absolute grid uses current center as edit point");
        edit.Items[eight.Id]=original with {CellSize=59,Gap=11,Columns=4};
        var gridPreview=CaptureLayout.Project(centered,new(),1,null,edit.Items)[eight.Id];
        Check(gridPreview==new RectData(94,86,269,129),"layout draft expands symmetrically in both axes");
        edit.ApplyTo(centered,true);
        var roundTrip=ProfileService.Copy(centered);
        Check(CaptureLayout.Project(roundTrip,new(),1,null)[eight.Id]==gridPreview,"group pivot survives saving and loading");
        edit.Items[eight.Id]=original;
        edit.ApplyTo(centered,true);
        Check(eight.WindowRect==new RectData(100,100,256,100),"restoring layout size keeps original position");
        Check(cells.Select(r=>r.X).SequenceEqual(new[]{0,52,104,156,208,52,104,156}) &&
            cells.Skip(5).All(r=>r.Y==52) && CoordinateService.Tile(eight,5)==cells[5],"5 + 3 grid centers the second row");
        eight.Members[0].Hidden=true;
        var reverse=DisplaySettings.Capture(eight) with {Flow=Flow.Up,Compact=true};
        Check(CaptureLayout.Tiles(eight,reverse).Skip(6).Select(r=>r.Y).SequenceEqual(new[]{130,78}),
            "compact and reverse grids center partial columns");
        var a=new Layer{Label="A"};
        var b=new Layer{Label="B",Hidden=true};
        var c=new Layer{Label="C"};
        var group=new Layer{Label="상태",IsGroup=true,CellSize=64,Columns=3,Gap=8,Members=[a,b,c],Locked=false};
        var profile=new GameProfile{Layers=[group]};
        var draft=DisplaySettings.Draft(profile);
        Check(profile.Display==null && group.Layout==null && CaptureLayout.Bounds(group).Width==208,"legacy profile retained on draft");
        var item=draft.Get(group.Id) with {Compact=true,Place=new("client",Pin.Bottom,Pin.Bottom,0,-16)};
        draft.Items[group.Id]=item;
        var client=new RectData(-1920,60,1920,1080);
        var projected=CaptureLayout.Project(profile,client,1.5,null,draft.Items)[group.Id];
        Check(projected==new RectData(-1028,1052,136,64) && group.Layout==null,"compact group with DPI and negative monitor origin");
        var copy=draft.Copy();
        copy.Items["combat"]=new();
        Check(copy.Get("combat")!=draft.Get("combat"),"undo draft isolated");
        draft.ApplyTo(profile,true);
        Check(profile.Display==null && group.Layout?.Compact==true && CaptureLayout.Tiles(group)[2].X==72 &&
            a.SourceRect==c.SourceRect && group.Members.SequenceEqual(new[]{a,b,c}),"capture-only apply preserves alerts, order and sources");
        b.Hidden=false;
        Check(CaptureLayout.Tiles(group)[2].X==144,"member returns to original position");
        profile.Alerts.Health=new(new(1120,985,90,34),1920,1080,new(720,985,166,34));
        var boss=DisplayGeometry.Boss(profile,client)!;
        Check(boss==new RectData(-1200,1045,490,34) &&
            DisplayGeometry.Place(draft.Get("debuff").Place,boss,120,50,1.5)==new RectData(-689,1037,120,50),"boss link uses name and HP extents");
        var layout=DisplaySettings.Recommended();
        var basis=layout.Get("combat").Style;
        var stage=BossPresets.Stages.First(s=>s.Id=="g-w2");
        var pattern=stage.Events.First(p=>p.Hp==70);
        string key=DisplaySettings.RuleKey(stage,pattern);
        layout.Overrides[key]=StylePatch.Between(basis,basis with {Scale=130,Template="{체력} · {행동}"});
        layout.Items["combat"]=layout.Get("combat") with {Style=basis with {FadeOut=650}};
        Check(layout.Resolve("combat",key) is {Scale:130,FadeOut:650} && layout.Get("combat").Style.Scale==100,"sparse rule style inherits revised group fade");
        var effect=profile.Alerts.Buffs.Rules.First();
        layout.Overrides[effect.Id]=new(){Visible=false};
        profile.Display=layout;
        string special="group:"+Guid.NewGuid().ToString("N");
        layout.Groups[special]=new("buff","유지 버프");
        layout.Items[special]=layout.Get("buff") with {Style=new(){Scale=145}};
        layout.Routes[effect.Id]=special;
        var path=Path.Combine(folder,"display.json");
        ProfileService.Export(profile,path);
        var saved=new ProfileService(folder,1).ReadProfile(path);
        Check(saved.Display!.Resolve("combat",key).Scale==130 && !saved.Display.Resolve("buff",saved.Alerts.Buffs.Rules.First().Id).Visible &&
            saved.Layers.Single().Layout==group.Layout,"round-trip rule keys, group link and screen-only suppression");
        Check(saved.Display.GroupKey("buff",effect.Id)==special &&
            saved.Display.Resolve("buff",effect.Id) is {Scale:145,Visible:false} &&
            saved.Display.GroupKey("debuff",effect.Id)=="debuff","additional group routing and style inheritance");
        var invalid=ProfileService.Copy(profile);
        invalid.Layers[0].Layout=item with {Place=new(group.Id)};
        bool refused=false;
        try {ProfileService.Validate(invalid);}catch(InvalidDataException){refused=true;}
        Check(refused,"reject cyclical link on import");
        var testStyle=new NoticeStyle{Duration=1000,FadeIn=500,FadeOut=1000};
        Check(testStyle.Normalized().FadeOut==500,"motion durations bounded");
        foreach(var shape in Enum.GetValues<NoticeShape>())
        {
            var visual=NoticeVisual.ForBoss(layout.Resolve("combat",key) with {Shape=shape},stage,pattern);
            visual.Measure(new(double.PositiveInfinity,double.PositiveInfinity));
            visual.Play();visual.Stop();
            Check(visual.DesiredSize.Width>0 && visual.DesiredSize.Height>0 && visual.ActionText.Text.Contains("70%"),"notice "+shape);
        }
        var window=new LayoutEditorWindow(profile,0,"combat");
        Open(window,pump);
        Check(!window.LiveGuides.IsVisible && window.PlayAll.IsVisible,"use virtual editor without a game");
        Click(window.Recommend);
        window.SampleCount.SelectedIndex=3;
        Click(window.PlayAll);
        pump();
        Check(window.Result.Get("combat").Style.FadeOut==350 && profile.Display.Get("combat").Style.FadeOut==650,
            "preview does not mutate active profile");
        Click(window.UndoButton);
        Check(window.Result.Get("combat").Style.FadeOut==650 && window.Result.Overrides.ContainsKey(key),"editor undo preserves per-rule overrides");
        window.SampleCount.SelectedIndex=1;
        window.Targets.SelectedIndex=window.Targets.Items.Count-1;
        Check(window.Targets.SelectedItem.ToString()!.Contains("유지 버프"),"extra group visible in editor");
        window.Targets.SelectedIndex=0;
        window.Inspect.IsChecked=true;
        window.Inspect.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        snapshot(window,"display-editor");
        Click(window.CancelButton);
        Check(profile.Display==layout && !window.IsVisible,"cancel discards draft");

        var dialog=new PatternAlertWindow(stage,pattern,profile.Alerts,[]);
        dialog.ConfigureDisplay(profile,"combat",key,stage);
        Open(dialog,pump);
        Exception? error=null;
        dialog.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>
        {
            var style=dialog.OwnedWindows.OfType<Window>().Single();
            try
            {
                var zoom=Descendants<Slider>(style).Single(x=>AutomationProperties.GetName(x)=="크기");
                zoom.Value=150;
                snapshot(style,"rule-style");
                Click(Descendants<Button>(style).First(x=>Equals(x.Content,"적용")));
            }
            catch(Exception ex) { error=ex;style.Close(); }
        }));
        Click(dialog.StyleButton);
        if(error!=null)throw error;
        Check(layout.Resolve("combat",key).Scale==130,"nested rule draft remains pending");
        dialog.CommitDisplay();
        Check(layout.Resolve("combat",key).Scale==150,"nested rule style committed");
        dialog.Close();

        // The same display group can route a rule without changing its sound or condition.
        var preview=new Window{Width=1050,Height=720};
        Open(preview,pump);
        var presenter=new NoticePresenter();
        try
        {
            var hwnd=new System.Windows.Interop.WindowInteropHelper(preview).Handle;
            nint gameFocus=hwnd;
            presenter.ReadForeground=()=>gameFocus;
            LiveRegions(hwnd,snapshot,pump);
            BossNotice[] Visible()=>Application.Current.Windows.OfType<BossNotice>().Where(w=>w.IsVisible).ToArray();
            presenter.PresentEffect(profile,hwnd,effect,false,false,sampledAt:1);
            Check(Visible().Length==0,"silent visual layer suppresses only opted-out rule");
            layout.Overrides.Remove(effect.Id);
            layout.Items["buff"]=layout.Get("buff") with {Limit=1};
            presenter.PresentEffect(profile,hwnd,effect,false,false,sampledAt:2);
            var second=profile.Alerts.Buffs.Rules[1];
            presenter.PresentEffect(profile,hwnd,second,false,false,sampledAt:3);
            Check(Visible().Length==2 && Visible().Single(w=>w.Pattern.Text==effect.Name).Visual.StyleSettings.Scale==145,
                "custom display group has independent alert slots");
            var third=profile.Alerts.Buffs.Rules[2];
            layout.Overrides[third.Id]=new(){Priority=0};
            presenter.PresentEffect(profile,hwnd,third,false,false,sampledAt:4);
            Check(Visible().Length==2 && Visible().All(n=>n.Pattern.Text!=third.Name),"overflow respects priority");
            presenter.Present(profile,hwnd,stage,pattern,false,100);
            presenter.Present(profile,hwnd,stage,stage.Events.First(),false,99);
            Check(Visible().Length==3 && Visible().Any(w=>w.Pattern.Text==pattern.Pattern),"separate combat slot rejects stale event");
            gameFocus=0;
            WaitUntil(()=>Visible().Length==0,pump,"focus loss discards active combat and buff notices");
            presenter.Present(profile,hwnd,stage,pattern,false,101);
            presenter.PresentEffect(profile,hwnd,second,true,false);
            presenter.PresentParty(profile,hwnd,192,"2번",false,102);
            presenter.PresentBoost(profile,hwnd,95,false);
            Check(Visible().Length==0,"all live notices blocked in background");
            presenter.PresentBoost(profile,hwnd,95,true);
            Check(Visible().Length==1,"manual preview available in settings");
            gameFocus=hwnd;
            presenter.DismissEffects();
            presenter.PresentBoost(profile,hwnd,96,false);
            Check(Visible().Length==1 && Visible()[0].Hp.Text=="96%","no replay of discarded notices on return");
        }
        finally { presenter.Stop();preview.Close(); }

        var hudProfile=new GameProfile();
        var hud=DisplaySettings.Draft(hudProfile);
        hud.Items["missing"]=hud.Get("missing") with {Columns=5,CellSize=44};
        hud.Items["boost"]=hud.Get("boost") with {Place=new(Y:105)};
        hud.Items["party"]=hud.Get("party") with {Place=new(X:155,Y:130),Style=new(){Scale=125,Opacity=75}};
        hud.ApplyTo(hudProfile,true);
        hudProfile.Alerts.TuairimEnabled=true;
        hudProfile.Alerts.TuairimThreshold=87;
        hudProfile.Alerts.TuairimArea=new(new(450,240,100,32),960,540);
        var hudFile=Path.Combine(folder,"hud.json");
        ProfileService.Export(hudProfile,hudFile);
        var savedHud=new ProfileService(folder,1).ReadProfile(hudFile);
        Check(savedHud.Display?.Party is {Place.X:155,Place.Y:130,Style.Scale:125,Style.Opacity:75},
            "independent party position and scale survive a profile round trip");
        Check(savedHud.Display is {Items.Count:0,Missing.Columns:5,Missing.CellSize:44,Boost.Place.Y:105} &&
            savedHud.Alerts.TuairimEnabled && savedHud.Alerts.TuairimThreshold==87 && savedHud.Alerts.TuairimArea==hudProfile.Alerts.TuairimArea,
            "HUD placements and gauge crop round trip without changing classic alerts");
        var folder2=Path.Combine(folder,"draft-profile");
        nint foreground=0;
        var main=new MainWindow(folder2,false,()=>foreground);
        Open(main,pump);
        main.Targets.SelectedIndex=-1;
        snapshot(main,"layout-guide");
        main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>
        {
            var editor=main.OwnedWindows.OfType<LayoutEditorWindow>().Single();
            try
            {
                Click(editor.Recommend);
                var inspector=(LayoutInspector)editor.InspectorView.Content;
                var groupEditor=inspector.Children.OfType<Expander>().Last();
                var box=(StackPanel)groupEditor.Content;
                box.Children.OfType<TextBox>().Single().Text="긴급 경고";
                Click(box.Children.OfType<DockPanel>().Single().Children.OfType<Button>().Last());
                Check(editor.Result.Groups.Values.Any(g=>g.Name=="긴급 경고"),"create secondary combat group in editor");
                Click(editor.UndoButton);
                Check(editor.Result.Groups.Count==0,"undo group creation");
                Click(editor.ApplyButton);
            }
            catch(Exception ex){error=ex;editor.DialogResult=true;}
        }));
        Click(main.EditDisplay);
        if(error!=null)throw error;
        Check(((GameProfile)main.Profiles.SelectedItem).Display?.Get("combat").Style.FadeOut==350,
            "apply from main header to active profile");
        var gameWindow=new Window{Width=1050,Height=720};
        Open(gameWindow,pump);
        var handle=new System.Windows.Interop.WindowInteropHelper(gameWindow).Handle;
        foreground=handle;
        main.Targets.ItemsSource=new[]{new Target(handle,(uint)Environment.ProcessId,"Game","","","")};
        main.Targets.SelectedIndex=0;
        main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>
        {
            var editor=main.OwnedWindows.OfType<LayoutEditorWindow>().Single();
            try
            {
                Check(!main.IsVisible && editor.IsVisible && editor.LiveGuides.IsVisible,
                    "opening from main defaults to game editing without covering the game");
                Check(editor.TargetCoach.IsVisible && !main.TakeTargetGuide(),"first live entry consumed once after virtual editor");
                var surface=Window.GetWindow(editor.Stage);
                var panel=new WindowInteropHelper(editor).Handle;
                var canvas=new WindowInteropHelper(surface).Handle;
                bool Visible()=>NativeMethods.IsWindowVisible(panel) && NativeMethods.IsWindowVisible(canvas);
                bool Hidden()=>!NativeMethods.IsWindowVisible(panel) && !NativeMethods.IsWindowVisible(canvas);
                editor.Targets.SelectedIndex=4;
                editor.ShowNameplate.IsChecked=false;
                foreground=new WindowInteropHelper(main).Handle;
                WaitUntil(Hidden,pump,"background hides live panel and guides together");
                foreground=handle;
                WaitUntil(Visible,pump,"returning to the game restores both HWNDs");
                Check(editor.Targets.SelectedIndex==4 && editor.ShowNameplate.IsChecked==false &&
                    !main.IsVisible && Window.GetWindow(editor.Stage)==surface,"foreground switch preserves modal edit session");
                foreground=panel;
                gameWindow.WindowState=WindowState.Minimized;
                WaitUntil(Hidden,pump,"minimized game suspends editing without a virtual window");
                gameWindow.WindowState=WindowState.Normal;
                WaitUntil(Visible,pump,"live controls can take focus while editing");
                foreground=0;
                WaitUntil(Hidden,pump,"second focus loss hides the session");
                gameWindow.Close();
                WaitUntil(()=>NativeMethods.IsWindowVisible(panel) && !editor.LiveGuides.IsVisible &&
                    !editor.Topmost && !surface.IsVisible,pump,"closing a suspended game recovers draft in normal editor");
            }
            catch(Exception ex){error=ex;}
            finally {editor.Close();}
        }));
        Click(main.EditDisplay);
        if(error!=null) throw error;
        Check(main.IsVisible,"return to main after game editing");
        if(gameWindow.IsLoaded) gameWindow.Close();
        main.Close();
        var secondMain=new MainWindow(folder2,false,()=>0);
        Open(secondMain,pump);
        Check(!secondMain.TakeTargetGuide(),"live entry guide stays completed after restart");
        Click(secondMain.Manage);
        Click(secondMain.ReplayTutorial);
        Check(secondMain.TakeTargetGuide(),"tutorial replay re-enables target guide");
        secondMain.Close();
        var follower=new Layer{Layout=new LayoutItem{Place=new(group.Id)}};
        profile.Layers.Add(follower);
        layout.Items["buff"]=layout.Get("buff") with {Place=new(group.Id)};
        using var manager=new OverlayManager(new Library{Profiles=[profile]},()=>0);
        layout.Boost=layout.Get("boost") with {Place=new(group.Id)};
        layout.Missing=layout.Get("missing") with {Place=new(group.Id)};
        layout.Party=layout.Get("party") with {Place=new(group.Id)};
        manager.Remove([group]);
        Check(layout.Boost.Place.Target=="client" && layout.Missing.Place.Target=="client","deleted group releases HUD links");
        Check(layout.Party.Place.Target=="client","deleted group releases party HUD link");
        Check(follower.Layout?.Place.Target=="absolute" && layout.Get("buff").Place.Target=="client","deleted group releases capture and alert links");
    }
}
