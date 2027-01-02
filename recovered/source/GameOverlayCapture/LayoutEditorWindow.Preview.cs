using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

internal partial class LayoutEditorWindow
{
    // Stage uses physical game pixels. The same Viewbox scales the preview in the
    // window and handles monitor DPI when the canvas is moved onto the actual game.
    private RectData client=new(0,0,1920,1080);
    private double dpi=1;
    private RectData? bar;
    private readonly Dictionary<string,RectData> rects=[];
    private readonly List<(Choice Choice,RectData Box)> hits=[];
    private readonly List<NoticeVisual> samples=[];
    private readonly List<RectData> occupied=[];
    private readonly List<RectData> groupLabels=[];
    private IReadOnlyDictionary<string,RectData> captures=new Dictionary<string,RectData>();
    private bool visibleGame;
    private static readonly Brush dark=Backdrop(false),bright=Backdrop(true);

    private static Brush Backdrop(bool bright)
    {
        static SolidColorBrush ColorOf(string value)=>new((Color)ColorConverter.ConvertFromString(value));
        var drawing=new DrawingGroup();
        using(var dc=drawing.Open())
        {
            dc.DrawRectangle(new RadialGradientBrush(ColorOf(bright ? "#FAEDCF" : "#405C61").Color,
                ColorOf(bright ? "#D0BB9E" : "#10202B").Color),null,new Rect(-480,-270,960,540));
            var line=new Pen(ColorOf(bright ? "#40674723" : "#29CCE1DE"),1);
            foreach(int r in new[]{23,99,105,170,178,232,240,280,288})
                dc.DrawEllipse(null,line,new Point(),r*1.4,r);
            for(int i=0;i<48;i++)
            {
                double t=i*Math.PI/24;
                Point Radial(int r)=>new(Math.Cos(t)*r*1.4,Math.Sin(t)*r);
                dc.DrawLine(line,Radial(i%4==0 ? 170 : 230),Radial(280));
                dc.DrawLine(line,Radial(95),Radial(105));
            }
            dc.DrawGeometry(ColorOf(bright ? "#455E5C" : "#C2F6E8"),null,Geometry.Parse("M0,-13L9,9 0,5 -9,9Z"));
        }
        var bg=new DrawingBrush(drawing);
        bg.Freeze();
        return bg;
    }

    private void ReadClient()
    {
        visibleGame=DisplayGeometry.TryClient(clientHandle,out var game);
        if(visibleGame)
        {
            client=game;
            dpi=CoordinateService.Scale(clientHandle);
        }
        else
        {
            var screen=System.Windows.Forms.Screen.PrimaryScreen?.Bounds;
            client=screen is {} r ? new(r.X,r.Y,r.Width,r.Height) : new(0,0,1920,1080);
            dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;
        }
    }

    private void Play(string key)
    {
        if(playback!=null) Render();
        else Render(key);
    }

    private RectData TargetBox(string target)=>target=="boss" && bar!=null ? bar :
        target=="clock" ? HaloWindow.Clock(client,profile.Alerts.ClockBottom) : captures.GetValueOrDefault(target,client);

    private void Put(FrameworkElement element,RectData r,Choice? choice=null)
    {
        SetBounds(element,r);
        if(choice!=null)
        {
            rects.TryAdd(choice.Key,r);
            hits.Add((choice,r));
            element.Cursor=Result.Get(choice.Key).Locked ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.SizeAll;
            element.ToolTip=choice.Label;
            if(choice==current) Panel.SetZIndex(element,1);
        }
        else element.IsHitTestVisible=false;
        Stage.Children.Add(element);
    }

    private void SetBounds(FrameworkElement element,RectData r)
    {
        Canvas.SetLeft(element,(double)r.X-client.X);
        Canvas.SetTop(element,(double)r.Y-client.Y);
        element.Width=Math.Max(1,r.Width);
        element.Height=Math.Max(1,r.Height);
    }

    private void Render(string? play=null)
    {
        renderedRegions=profile.Alerts.Live;
        StopPlayback();
        playback=play;
        foreach(var visual in samples) visual.Stop();
        samples.Clear();
        Stage.Children.Clear();
        Stage.Width=client.Width;
        Stage.Height=client.Height;
        Stage.Background=live!=null ? null : Light.IsChecked==true ? bright : dark;
        occupied.Clear();
        groupLabels.Clear();
        rects.Clear();
        hits.Clear();
        Dimensions.Text=$"{(visibleGame ? "게임 창" : "가상 화면")}  ·  {client.Width} × {client.Height}  ·  {dpi:P0}";
        bool testBar=RaiseBar.IsChecked==true && live==null;
        bar=DisplayGeometry.Boss(profile,client);
        if(testBar)
        {
            bar??=SampleBar();
            bar=DisplayGeometry.Clamp(bar with {Y=bar.Y-client.Height/6},client);
        }
        var hp=bar??SampleBar();
        if(live==null) Put(HealthBar(),hp);
        else if(ShowNameplate.IsChecked==true)
        {
            var plate=HealthBar();
            plate.Opacity=.72;
            plate.Tag="nameplate";
            Put(plate,hp);
        }
        if(bar!=null || live==null || ShowNameplate.IsChecked==true) occupied.Add(hp);
        void Reserve(EffectArea? area)
        {
            if(area!=null && area.Width==client.Width && area.Height==client.Height)
                occupied.Add(area.Box with {X=client.X+area.Box.X,Y=client.Y+area.Box.Y});
        }
        Reserve(profile.Alerts.DebuffArea);
        Reserve(profile.Alerts.CurrentBuffs);
        captures=CaptureLayout.Project(profile,client,dpi,bar,Result.Items);
        bool isolate=live==null && Only.IsChecked==true && play==null;
        foreach(var choice in choices.Where(c=>c.Layer!=null))
        {
            if(isolate && current!=choice) continue;
            var bounds=captures[choice.Key];
            DrawCapture(choice,DisplayGeometry.Clamp(bounds,client));
        }

        if(Key=="missing" || !isolate && profile.Alerts.ShowMissingDebuffs && profile.Alerts.Debuffs.Active)
            DrawMissing();
        if(Key=="party" || !isolate && profile.Alerts.Party is {Enabled:true,ShowOverlay:true})
            DrawParty();
        if(Key=="halo" || !isolate && profile.Alerts.Bri.Enabled && profile.Alerts.HaloPanelEnabled)
            DrawHalo();

        // Match the runtime collision priority, so the most urgent lane keeps its place.
        if(play==null)
        {
            foreach(string lane in PreviewLanes())
            {
                var choice=choices.First(c=>c.Key==lane);
                if(!isolate || current==choice) DrawNotices(choice);
            }
        }
        if(live!=null) DrawRegions();
        if(play==null && rects.TryGetValue(Key,out var selected)) Decorate(selected);
        DetailSample.Child=null;
        Detail.Visibility=Visibility.Collapsed;
        if(live==null && Inspect.IsChecked==true && current.Layer==null && (play==null || play==Key && Mode==PreviewMode.One) &&
            Mode!=PreviewMode.Empty && Item.Style.Visible)
        {
            var sample=Example(Result.Kind(Key),0,UseLegacy && Key!="boost"?null:Item.Style);
            samples.Add(sample);
            Detail.Visibility=Visibility.Visible;
            DetailSample.Child=sample;
            if(play!=null) sample.Play(Result.ReduceMotion);
        }
        UpdateStatus();
        PlayOne.Content=play==Key ? "■ 중지" : "▷ 선택 재생";
        PlayAll.Content=play=="*" ? "■ 중지" : "▷ 전체 재생";
        PlayOne.IsEnabled=current.Layer==null && !DisplaySettings.Persistent(Key) && play!="*" && Mode!=PreviewMode.Empty && Item.Style.Visible;
        PlayAll.IsEnabled=(play==null || play=="*") && Mode!=PreviewMode.Empty &&
            PreviewLanes().Any(group=>Result.Get(group).Style.Visible);
        if(play!=null) StartPlayback(play);
    }

    private RectData SampleBar()=>new(client.X+client.Width/3,client.Y+client.Height*9/10,
        Math.Max(1,client.Width/3),Math.Max(1,client.Height/22));

    private Viewbox HealthBar()=>new()
    {
        Stretch=Stretch.Fill,Child=new Border
        {
            Width=520,Height=42,Background=new LinearGradientBrush
            {
                GradientStops={new(Color.FromRgb(107,39,145),0),new(Color.FromRgb(161,58,175),.70),
                    new(Color.FromRgb(35,26,50),.70),new(Color.FromRgb(35,26,50),1)},
                StartPoint=new(0,0),EndPoint=new(1,0)
            },
            BorderThickness=new(1),BorderBrush=Brushes.Thistle,CornerRadius=new(3),Padding=new(11,0,11,0),
            Child=new DockPanel { Children={
                new TextBlock { Text=live==null?"불완전한 공상":"예시  ·  불완전한 공상",Foreground=Brushes.White,FontWeight=FontWeights.Bold,FontSize=18,VerticalAlignment=VerticalAlignment.Center },
                new TextBlock { Text="70.00 %",Foreground=Brushes.White,FontWeight=FontWeights.Bold,FontSize=18,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right }
            }}
        }
    };

    private void DrawCapture(Choice choice,RectData r)
    {
        var layer=choice.Layer!;
        if(layer.IsGroup && layer.Members.Count==0)
        {
            DrawEmptyGroup(choice,r);
            return;
        }
        var item=Result.Get(choice.Key);
        var cells=CaptureLayout.Tiles(layer,item);
        var panel=new Canvas{ClipToBounds=true,Background=Brushes.Transparent};
        int index=0;
        foreach(var tile in layer.Tiles)
        {
            var box=cells[index++];
            if(tile.Hidden && item.Compact) continue;
            if(box.X>=client.Width || box.Y>=client.Height) continue;
            var block=new Border
            {
                Width=box.Width, Height=box.Height,
                CornerRadius=new(5),Padding=new(3),BorderThickness=new(Math.Max(1,dpi)),
                BorderBrush=Brushes.LightSteelBlue,
                Background=tile.Hidden ? Brushes.Transparent : new SolidColorBrush(Color.FromArgb(219,39,66,91)),
                Child=new TextBlock
                {
                    Text=tile.Hidden ? "" : tile.Label,
                    TextTrimming=TextTrimming.CharacterEllipsis,
                    FontSize=Math.Clamp(Math.Min(box.Width,box.Height)*.21,8,27*dpi),
                    Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Center
                }
            };
            Canvas.SetLeft(block,box.X);
            Canvas.SetTop(block,box.Y);
            panel.Children.Add(block);
            if(tile.ReadyBorder && !tile.Hidden)
                SkillGlow.Add(panel,tile.HighlightStyle,box,Result.ReduceMotion,tile.Opacity*(layer.IsGroup ? layer.Opacity : 1));
        }
        if(panel.Children.Count==0) panel.Background=Brushes.SlateGray;
        if(layer.Hidden) panel.Opacity=.6;
        Put(panel,r,choice);
    }

    private void DrawEmptyGroup(Choice choice,RectData r)
    {
        // Use the projected first cell as the hit target, without creating a real member.
        var fill=new SolidColorBrush(Color.FromArgb(224,24,44,61));
        var cell=new Grid {Tag="empty-group",Children={
            new Rectangle {Fill=fill,Stroke=Brushes.PaleTurquoise,StrokeThickness=Math.Min(2*dpi,r.Width*.08),
                StrokeDashArray=new DoubleCollection{3,2},RadiusX=5,RadiusY=5},
            new Path {Data=Geometry.Parse("M0,0 H8 V8 H0 Z M11,0 H19 V8 H11 Z M0,11 H8 V19 H0 Z M11,11 H19 V19 H11 Z"),
                Stretch=Stretch.Uniform,Fill=Brushes.PaleTurquoise,Margin=new(r.Width*.28)}
        }};
        Put(cell,r,choice);
        // Keep labels legible when the preview shrinks a high-resolution desktop.
        double scale=live==null ? Math.Max(dpi,client.Width/960d) : dpi;
        var label=new Border {Tag="empty-label",Background=fill,CornerRadius=new(5*scale),Padding=new(7*scale,3*scale,7*scale,3*scale),
            Child=new TextBlock {Text=choice.Label+"  ·  빈 그룹",FontSize=13*scale,FontWeight=FontWeights.SemiBold,
                Foreground=Brushes.White,TextTrimming=TextTrimming.CharacterEllipsis}};
        label.Measure(new Size(Math.Min(230*scale,client.Width),double.PositiveInfinity));
        int width=(int)Math.Ceiling(label.DesiredSize.Width), height=(int)Math.Ceiling(label.DesiredSize.Height);
        int gap=(int)Math.Ceiling(10*dpi);
        int x=r.X+(r.Width-width)/2,y=r.Y+(r.Height-height)/2;
        RectData[] candidates=[
            new(x,r.Y-height-gap,width,height),new(r.X+r.Width+gap,y,width,height),
            new(x,r.Y+r.Height+gap,width,height),new(r.X-width-gap,y,width,height)
        ];
        var obstacles=occupied.Concat(captures.Values).Concat(groupLabels);
        var box=candidates.Select(b=>DisplayGeometry.Clamp(b,client)).MinBy(b=>obstacles.Count(o=>
            o.X<b.X+b.Width && o.X+o.Width>b.X && o.Y<b.Y+b.Height && o.Y+o.Height>b.Y))!;
        groupLabels.Add(box);
        Put(label,box);
    }

    private IEnumerable<string> PreviewLanes()
    {
        foreach(var group in Result.Lanes()) yield return group;
        if(Key=="boost" || profile.Alerts.TuairimEnabled) yield return "boost";
    }

    private void DrawHalo()
    {
        var item=Result.Get("halo");
        if(item.Place.Target=="boss" && bar==null) item=item with {Place=NoticeLayout.Fallback};
        var bounds=HaloWindow.Bounds(item,client,TargetBox(item.Place.Target),dpi);
        occupied.Add(bounds);
        Put(new Viewbox{Child=HaloWindow.Panel(item,new(12*60+47,57,false)),Tag="halo"},bounds,
            choices.First(c=>c.Key=="halo"));
    }

    private void DrawParty()
    {
        PartyNeed[] rows=[new(2,true,false),new(3,false,true),new(5,true,true)];
        var item=Result.Get("party");
        if(item.Place.Target=="boss" && bar==null) item=item with {Place=NoticeLayout.Fallback};
        var r=PartyWindow.Bounds(item,rows.Length,client,TargetBox(item.Place.Target),dpi);
        occupied.Add(r);
        Put(new Viewbox{Child=PartyWindow.Panel(item,rows),Stretch=Stretch.Fill,Tag="party"},r,
            choices.First(c=>c.Key=="party"));
    }

    private void DrawMissing()
    {
        var rules=profile.Alerts.Debuffs.SelectedRules.Where(r=>r.Alert.Enabled).ToArray();
        if(rules.Length==0) rules=EffectCatalog.All.Where(e=>e.Boss).Take(3).Select(e=>e.Rule).ToArray();
        var item=Result.Get("missing");
        if(item.Place.Target=="boss" && bar==null) item=item with {Place=NoticeLayout.Fallback};
        var r=MissingWindow.Bounds(item,rules.Length,client,TargetBox(item.Place.Target),dpi);
        occupied.Add(r);
        Put(new Viewbox{Child=MissingWindow.Icons(rules,item),Stretch=Stretch.Fill,Tag="missing"},r,
            choices.First(c=>c.Key=="missing"));
    }

    private NoticeVisual Example(string key,int i,NoticeStyle? style)
    {
        if(key=="boost") return NoticeVisual.ForBoost(style!,profile.Alerts.TuairimThreshold);
        if(key=="combat")
        {
            var stage=BossPresets.Stages.First(s=>s.Id=="g-w2");
            return NoticeVisual.ForBoss(style,stage,stage.Events.First(p=>p.Hp==70),bossName:"불완전한 공상");
        }
        bool debuff=key=="debuff";
        int[] ids=debuff ? [1164,1165,1166,392,912,211,1138,1026] : [192,193,680,511,177,63,406,645];
        var rule=EffectCatalog.All.First(c=>c.Boss==debuff && c.Id==ids[i%ids.Length]).Rule;
        return NoticeVisual.ForEffect(style,rule,debuff,remaining:"30초");
    }

    private void DrawNotices(Choice choice)
    {
        string key=choice.Key;
        var item=Result.Get(key);
        bool ghost=Mode==PreviewMode.Empty || !item.Style.Visible;
        // Editing shows one drag handle per group. Only playback creates a stack.
        var sample=Example(Result.Kind(key),0,UseLegacy && key!="boost" ? null : item.Style);
        sample.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        if(item.Place.Target=="boss" && bar==null) item=item with {Place=NoticeLayout.Fallback};
        var r=NoticeLayout.Stack(item,client,TargetBox(item.Place.Target),
            [sample.DesiredSize],dpi,UseLegacy ? null : occupied)[0];
        if(ghost)
        {
            Put(new Rectangle { Stroke=Brushes.LightSteelBlue,Fill=Brushes.Transparent,
                StrokeDashArray=new DoubleCollection{4,3},StrokeThickness=2*dpi },r,choice);
            return;
        }
        occupied.Add(r);
        samples.Add(sample);
        Put(new Viewbox {Child=sample,Stretch=Stretch.Fill},r,choice);
    }

    private void UpdateStatus()
    {
        bool cap=current.Layer!=null;
        string reason=Item.Place.Target=="boss" && bar==null ? "체력바를 지정하면 연결됩니다." :
            Item.Locked ? "위치 잠금 중" : cap && current.Layer!.Hidden ? "숨긴 항목" :
            !cap && !Item.Style.Visible ? "화면 표시 꺼짐" : UseLegacy && !cap && !DisplaySettings.Hud(Key) ? "클래식 카드" : "드래그로 이동";
        if(cap && captures.TryGetValue(Key,out var c) && DisplayGeometry.Clamp(c,client)!=c)
            reason="화면 밖 항목을 임시 표시 중";
        var p=Item.Place;
        Status.Text=$"{reason}   ·   X {p.X:0.#}   Y {p.Y:0.#}";
        HintText.Text=current.Label+"  ·  "+(Item.Place.Target switch
        {
            "boss"=>bar==null ? "체력바 탐색 중" : "체력바에 연결",
            "client"=>"게임 창 기준",
            "clock"=>"전투 제한 시간 기준",
            "absolute"=>"바탕 화면 기준",
            _=>choices.FirstOrDefault(c=>c.Key==Item.Place.Target)?.Label+"에 연결"
        });
        if(rects.TryGetValue(Key,out var a) && hits.Any(h=>h.Choice!=current &&
            h.Box.X<a.X+a.Width && a.X<h.Box.X+h.Box.Width && h.Box.Y<a.Y+a.Height && a.Y<h.Box.Y+h.Box.Height))
            HintText.Text+="  ·  다른 항목과 겹침";
        if(playback==null) PlaybackHint.Text=Mode switch
        {
            PreviewMode.Overflow=>"상한보다 1개 더 재생 · 무음",
            PreviewMode.Empty=>"빈 위치만 표시",
            PreviewMode.One=>"그룹별 1개 · 무음",
            _=>"버프·디버프 순차 재생 · 무음"
        };
    }
}
