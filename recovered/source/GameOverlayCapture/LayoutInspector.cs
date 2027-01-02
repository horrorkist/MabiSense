using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using GameOverlayCapture.Models;

namespace GameOverlayCapture;

// One property panel for the live editor and the per-rule dialog. Editors own
// immutable snapshots, so a property edit never touches the running profile.
internal sealed class LayoutInspector : StackPanel
{
    private LayoutItem value;
    private readonly Action<LayoutItem> changed;
    private readonly List<Action> readers=[];
    private bool updating;
    private StackPanel parent;
    private NoticeStyle StyleValue=>value.Style;
    private Placement Location=>value.Place;
    private static readonly string[] Pins=["왼쪽 위","상단 중앙","오른쪽 위","왼쪽 중앙","가운데","오른쪽 중앙","왼쪽 아래","하단 중앙","오른쪽 아래"];

    internal LayoutInspector(GameProfile profile,string key,LayoutItem item,Action<LayoutItem> changed,bool ruleOnly=false)
    {
        value=item;
        parent=this;
        this.changed=changed;
        var layer=profile.Layers.FirstOrDefault(l=>l.Id==key);
        if(!ruleOnly) Toggle("위치 잠금",()=>value.Locked,b=>Set(value with {Locked=b}));
        if(key=="missing")
        {
            Range("아이콘 크기",20,96,2,()=>value.CellSize,i=>Set(value with {CellSize=i}));
            Range("한 줄 개수",1,24,1,()=>value.Columns,i=>Set(value with {Columns=i}),"개");
            Range("간격",0,32,1,()=>value.Gap,i=>Set(value with {Gap=i}));
        }
        else if(key is "party" or "halo")
        {
            Range("크기",60,160,5,()=>StyleValue.Scale,i=>StyleEdit(StyleValue with {Scale=i}),"%");
            Range("배경 불투명도",0,100,5,()=>StyleValue.Opacity,i=>StyleEdit(StyleValue with {Opacity=i}),"%");
        }
        else if(layer==null) Appearance(key,ruleOnly);
        if(!ruleOnly)
        {
            if(key!="combat" && !DisplaySettings.Hud(key) && (layer==null || layer.IsGroup)) Group(layer);
            Connection(profile,layer,key=="halo");
        }
        Update(item);
    }

    internal void Update(LayoutItem item)
    {
        value=item;
        updating=true;
        try { foreach(var read in readers) read(); }
        finally { updating=false; }
    }

    private void Set(LayoutItem item)
    {
        if(updating || item==value) return;
        Update(item);
        changed(item);
    }
    private void StyleEdit(NoticeStyle s)=>Set(value with {Style=s.Normalized()});
    private void Move(Placement p)=>Set(value with {Place=p});

    private static TextBlock Caption(string text) => new()
    {
        Text=text,VerticalAlignment=VerticalAlignment.Center,FontSize=12.5,FontWeight=FontWeights.SemiBold,
        TextWrapping=TextWrapping.Wrap
    };

    private void Section(string text,bool expanded=false,string? help=null)
    {
        parent=new StackPanel{Margin=new(2,4,4,4)};
        var label=Caption(text);
        label.FontSize=14;
        var header=new StackPanel{Orientation=Orientation.Horizontal};
        header.Children.Add(label);
        if(help!=null)
        {
            var info=new TextBlock{ToolTip=help};
            info.SetResourceReference(StyleProperty,"HelpIcon");
            header.Children.Add(info);
        }
        var box=new Expander{Header=header,IsExpanded=expanded,Content=parent,
            HorizontalContentAlignment=HorizontalAlignment.Stretch,Margin=new(0,8,0,0)};
        var frame=new Border{BorderThickness=new(0,1,0,0),Child=box,Margin=new(0,9,0,0)};
        frame.SetResourceReference(Border.BorderBrushProperty,"Divider");
        Children.Add(frame);
    }

    private void Row(string title,FrameworkElement control,double width=91)
    {
        var line=new DockPanel{Margin=new(0,5,0,2)};
        var label=Caption(title);
        label.Width=width;
        AutomationProperties.SetName(control,title);
        line.Children.Add(label);
        line.Children.Add(control);
        parent.Children.Add(line);
    }

    private void Toggle(string title,Func<bool> read,Action<bool> write)
    {
        var toggle=new CheckBox{HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
        toggle.SetResourceReference(StyleProperty,"Toggle");
        toggle.Click+=(_,_)=>write(toggle.IsChecked==true);
        readers.Add(()=>toggle.IsChecked=read());
        Row(title,toggle,170);
    }

    private void Choice(string title,string[] choices,Func<int> read,Action<int> write)
    {
        var combo=new ComboBox{ItemsSource=choices,MinWidth=96,MaxDropDownHeight=260};
        combo.SelectionChanged+=(_,_)=>{if(!updating && combo.SelectedIndex>=0)write(combo.SelectedIndex);};
        readers.Add(()=>combo.SelectedIndex=read());
        Row(title,combo);
    }

    private void Range(string title,int min,int max,int step,Func<int> read,Action<int> write,string unit="")
    {
        var line=new DockPanel{Margin=new(0,8,0,1)};
        var output=Caption("");
        output.SetResourceReference(TextBlock.ForegroundProperty,"AccentText");
        DockPanel.SetDock(output,Dock.Right);
        line.Children.Add(output);
        line.Children.Add(Caption(title));
        var slider=new Slider{Minimum=min,Maximum=max,TickFrequency=step,SmallChange=step,LargeChange=step*2,
            IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,Height=23};
        AutomationProperties.SetName(slider,title);
        slider.ValueChanged+=(_,_)=>{if(!updating)write((int)Math.Round(slider.Value));};
        readers.Add(()=>
        {
            int number=read();
            slider.Value=number;
            output.Text=unit=="초" ? $"{number/1000d:0.##}초" : number+unit;
        });
        parent.Children.Add(line);
        parent.Children.Add(slider);
    }

    private void Number(string title,Func<double> read,Action<double> write,int min=-1000000,int max=1000000)
    {
        var input=new TextBox{MaxLength=12};
        void Refresh()=>input.Text=read().ToString("0.##");
        void Commit()
        {
            if(double.TryParse(input.Text,out double n) && double.IsFinite(n))write(Math.Clamp(n,min,max));
            Refresh();
        }
        input.LostKeyboardFocus+=(_,_)=>Commit();
        input.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){Commit();e.Handled=true;}};
        readers.Add(()=>{if(!input.IsKeyboardFocusWithin)Refresh();});
        Row(title,input);
    }

    private void Appearance(string key,bool single)
    {
        Toggle("화면 표시",()=>StyleValue.Visible,b=>StyleEdit(StyleValue with {Visible=b}));
        Choice("형태",["카드","한 줄","아이콘","텍스트"],()=>(int)StyleValue.Shape,i=>StyleEdit(StyleValue with {Shape=(NoticeShape)i}));
        Range("크기",60,160,5,()=>StyleValue.Scale,i=>StyleEdit(StyleValue with {Scale=i}),"%");
        Range("배경 불투명도",0,100,5,()=>StyleValue.Opacity,i=>StyleEdit(StyleValue with {Opacity=i}),"%");
        if(single) Choice("중요도",["낮음","보통","높음"],()=>StyleValue.Priority,i=>StyleEdit(StyleValue with {Priority=i}));
        Section("표시 시간과 효과",true);
        Range("전체 표시 시간",1000,8000,100,()=>StyleValue.Duration,i=>StyleEdit(StyleValue with {Duration=i}),"초");
        string[] motion=["즉시","페이드","짧은 이동","확대·축소"];
        Choice("등장",motion,()=>(int)StyleValue.Enter,i=>StyleEdit(StyleValue with
            {Enter=(NoticeMotion)i,FadeIn=i==0?0:StyleValue.FadeIn==0?150:StyleValue.FadeIn}));
        Range("등장 시간",0,500,50,()=>StyleValue.FadeIn,i=>StyleEdit(StyleValue with {FadeIn=i,
            Enter=i>0 && StyleValue.Enter==NoticeMotion.None?NoticeMotion.Fade:StyleValue.Enter})," ms");
        Choice("퇴장",motion,()=>(int)StyleValue.Exit,i=>StyleEdit(StyleValue with
            {Exit=(NoticeMotion)i,FadeOut=i==0?0:StyleValue.FadeOut==0?350:StyleValue.FadeOut}));
        Range("퇴장 시간",0,1000,50,()=>StyleValue.FadeOut,i=>StyleEdit(StyleValue with {FadeOut=i,
            Exit=i>0 && StyleValue.Exit==NoticeMotion.None?NoticeMotion.Fade:StyleValue.Exit})," ms");
        var hold=Caption("");
        hold.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        readers.Add(()=>hold.Text=$"등장과 퇴장 사이 {(StyleValue.Duration-StyleValue.FadeIn-StyleValue.FadeOut)/1000d:0.##}초 유지");
        parent.Children.Add(hold);

        Section("색상과 문구",help:"강조색을 비우면 대표 색상을 사용합니다.\n화면 문구를 비우면 기본 안내를 표시합니다.");
        ColorField("강조색",()=>StyleValue.Accent,s=>StyleEdit(StyleValue with {Accent=s}),true);
        ColorField("글자색",()=>StyleValue.Foreground,s=>StyleEdit(StyleValue with {Foreground=s}));
        ColorField("배경색",()=>StyleValue.Background,s=>StyleEdit(StyleValue with {Background=s}));
        var message=new TextBox{TextWrapping=TextWrapping.Wrap,MaxLength=120,MinHeight=50};
        AutomationProperties.SetName(message,"화면 문구 서식");
        message.TextChanged+=(_,_)=>{if(!updating)StyleEdit(StyleValue with {Template=message.Text});};
        readers.Add(()=>{if(message.Text!=StyleValue.Template)message.Text=StyleValue.Template;});
        parent.Children.Add(Caption("화면 문구 서식"));
        parent.Children.Add(message);
        var tokens=new WrapPanel();
        foreach(string token in key=="combat"?new[]{"던전","보스","체력","패턴","행동"}:key=="boost"?new[]{"이름","상태","게이지"}:new[]{"이름","상태","남은시간"})
        {
            var button=new Button{Content="{"+token+"}",FontSize=12,Margin=new(0,4,4,0),Padding=new(6,4,6,4)};
            button.Click+=(_,_)=>
            {
                if(message.Text.Length+token.Length+2>message.MaxLength)return;
                int pos=message.SelectionStart;
                message.SelectedText="{"+token+"}";
                message.Select(pos+token.Length+2,0);
                message.Focus();
            };
            tokens.Children.Add(button);
        }
        parent.Children.Add(tokens);

        Section("글꼴과 테두리");
        Range("글자 크기",12,40,1,()=>StyleValue.FontSize,i=>StyleEdit(StyleValue with {FontSize=i}));
        Range("아이콘 크기",16,96,2,()=>StyleValue.IconSize,i=>StyleEdit(StyleValue with {IconSize=i}));
        Range("최대 너비",200,900,10,()=>StyleValue.MaxWidth,i=>StyleEdit(StyleValue with {MaxWidth=i}));
        Range("안쪽 여백",0,32,1,()=>StyleValue.Padding,i=>StyleEdit(StyleValue with {Padding=i}));
        Range("모서리",0,40,1,()=>StyleValue.Radius,i=>StyleEdit(StyleValue with {Radius=i}));
        Range("외곽선",0,6,1,()=>StyleValue.Border,i=>StyleEdit(StyleValue with {Border=i}));
        Toggle("그림자",()=>StyleValue.Shadow,b=>StyleEdit(StyleValue with {Shadow=b}));
    }

    private void ColorField(string title,Func<string> read,Action<string> write,bool accent=false)
    {
        var row=new DockPanel();
        var picker=new Button{Padding=new(3),Width=35,Margin=new(4,0,0,0),ToolTip="대표 컬러 팔레트"};
        DockPanel.SetDock(picker,Dock.Right);
        var swatch=new Border{Width=22,Height=20,CornerRadius=new(3),BorderThickness=new(1),BorderBrush=Brushes.LightGray};
        picker.Content=swatch;
        var palette=new ContextMenu();
        void Add(string name,string color)
        {
            var option=new MenuItem{Header=name,Icon=new Border{Width=14,Height=14,Background=GetBrush(color)}};
            option.Click+=(_,_)=>write(color);
            palette.Items.Add(option);
        }
        Brush GetBrush(string code)=>NoticeStyle.ColorValid(code)?
            new SolidColorBrush((Color)ColorConverter.ConvertFromString(code)):TryFindResource("Glow") as Brush??Brushes.Wheat;
        if(accent)Add("대표 컬러 따르기","");
        Add("흰색","#FFFFFF");
        Add("검정","#000000");
        foreach(var c in InterfacePalette.All)Add(c.Name,accent?c.Glow:c.Hex);
        picker.Click+=(_,_)=>{palette.PlacementTarget=picker;palette.Placement=PlacementMode.Bottom;palette.IsOpen=true;};
        var input=new TextBox{MaxLength=7,ToolTip="#RRGGBB"};
        AutomationProperties.SetName(input,title+" 코드");
        void Commit()
        {
            string code=input.Text.Trim().ToUpperInvariant();
            if(code.Length==6) code="#"+code;
            if(NoticeStyle.ColorValid(code) || (accent && code.Length==0))write(code);
            input.Text=read();
        }
        input.LostKeyboardFocus+=(_,_)=>Commit();
        input.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){Commit();e.Handled=true;}};
        readers.Add(()=>{if(!input.IsKeyboardFocusWithin)input.Text=read();swatch.Background=GetBrush(read());});
        row.Children.Add(picker);
        row.Children.Add(input);
        Row(title,row);
    }

    private void Group(Layer? layer)
    {
        Section(layer==null?"동시 알림 배치":"그룹 배치",layer!=null,
            layer==null ? null : "빈칸 접기는 숨긴 항목만 제외하며 저장된 순서는 유지합니다.");
        if(layer!=null)
        {
            Choice("빈칸",["자리 유지","빈칸 접기"],()=>value.Compact?1:0,i=>Set(value with {Compact=i==1}));
            Number("한 줄 개수",()=>value.Columns,n=>Set(value with {Columns=(int)n}),1,256);
            Number("칸 크기 (px)",()=>value.CellSize,n=>Set(value with {CellSize=(int)n}),20,8192);
            Number("간격 (px)",()=>value.Gap,n=>Set(value with {Gap=(int)n}),0,4096);
        }
        else
        {
            Range("최대 표시 개수",1,8,1,()=>value.Limit,i=>Set(value with {Limit=i}),"개");
            Range("알림 간격",0,48,1,()=>value.Gap,i=>Set(value with {Gap=i}));
        }
        Choice("확장 방향",["아래","위","오른쪽","왼쪽"],()=>(int)value.Flow,i=>Set(value with {Flow=(Flow)i}));
    }

    private void Connection(GameProfile profile,Layer? layer,bool halo)
    {
        Section("위치와 연결",layer!=null,"게임 창을 따라 이동하려면 연결 대상을 게임 창으로 설정하세요.\nX는 오른쪽, Y는 아래로 갈수록 커집니다.");
        var targets=new List<(string Key,string Name)> {("client","게임 창"),("boss","보스 체력바")};
        if(halo) targets.Insert(0,("clock","전투 제한 시간"));
        if(layer!=null)targets.Insert(0,("absolute","화면 절대 위치"));
        targets.AddRange(profile.Layers.Where(l=>l!=layer).Select(l=>(l.Id,l.Label)));
        if(targets.All(t=>t.Key!=Location.Target))targets.Add((Location.Target,"삭제된 대상"));
        Choice("연결 대상",targets.Select(t=>t.Name).ToArray(),()=>targets.FindIndex(t=>t.Key==Location.Target),
            i=>Move(Location with {Target=targets[i].Key}));
        Choice("대상 기준점",Pins,()=>(int)Location.Anchor,i=>Move(Location with {Anchor=(Pin)i}));
        var anchor=parent.Children[^1];
        readers.Add(()=>anchor.Visibility=Location.Target=="absolute"?Visibility.Collapsed:Visibility.Visible);
        Choice("내 기준점",Pins,()=>(int)Location.Self,i=>Move(Location with {Self=(Pin)i}));
        Number("가로 X",()=>Location.X,x=>Move(Location with {X=x}));
        Number("세로 Y",()=>Location.Y,y=>Move(Location with {Y=y}));
        var reset=new Button{Content="기준점에 맞추기",Margin=new(0,8,0,0)};
        reset.Click+=(_,_)=>Move(Location with {X=0,Y=0});
        parent.Children.Add(reset);
        var tip=Caption("");
        tip.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        tip.FontWeight=FontWeights.Normal;
        tip.Margin=new(0,8,0,0);
        reset.ToolTip="가로와 세로 위치를 0으로 초기화합니다.";
        readers.Add(()=>tip.Visibility=Location.Target=="boss" && profile.Alerts.CurrentHealth?.NameArea==null
            ? Visibility.Visible : Visibility.Collapsed);
        tip.Text="보스 체력바를 찾을 때까지 임시 위치에 표시합니다.";
        parent.Children.Add(tip);
    }
}
