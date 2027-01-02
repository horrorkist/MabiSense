using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

// Shared by the native click-through window and the layout editor. All sizes are DIPs.
internal sealed class NoticeVisual : Border
{
    internal TextBlock Hp { get; }=new();
    internal TextBlock Caption { get; }=new();
    internal TextBlock Pattern { get; }=new();
    internal TextBlock ActionText { get; }=new();
    internal Image EffectImage { get; }=new();
    internal NoticeStyle StyleSettings { get; }
    private readonly Border body=new();
    private readonly ScaleTransform zoom=new();
    private readonly TranslateTransform slide=new();

    internal static NoticeVisual ForBoss(NoticeStyle? style,BossStage stage,BossPattern pattern,bool demo=true,string? bossName=null)
    {
        string hp=$"{pattern.Hp}%";
        string action=Format(style?.Template,pattern.Action,key=>key switch
        {
            "던전"=>stage.Dungeon,"보스"=>bossName??stage.Boss,"체력"=>hp,
            "패턴"=>pattern.Pattern,"행동"=>pattern.Action,"단계"=>stage.Stage,_=>null
        });
        return new(style,demo,$"{stage.Dungeon}  /  {stage.Stage}",pattern.Pattern,action,hp,null,"");
    }

    internal static NoticeVisual ForPetak(NoticeStyle? style) =>
        new(style==null ? null : style with {Template=""},false,"브리 레흐  /  1관",
            "광물 · 무적기 사용","페타크 도끼 동작 감지","!",null,"");

    internal static NoticeVisual ForGlennMessage(NoticeStyle? style) =>
        new(style==null ? null : style with {Template=""},false,"글렌 베르나  /  태고의 겨울 · 본전",
            "칼창 · 지금 회피","창 투척 임박","!",null,"");

    internal static NoticeVisual ForBoost(NoticeStyle style,int percent,bool demo=true)
    {
        string gauge=$"{percent}%";
        const string state="충전 중";
        return new(style,demo,"투아림  /  사전 알림","투아림 부스트",Format(style.Template,
            $"완충까지 {100-percent}% 남았습니다",key=>key switch
        {
            "이름"=>"투아림 부스트","상태"=>state,"게이지"=>gauge,_=>null
        }),gauge,null,state);
    }

    internal static NoticeVisual ForParty(NoticeStyle? style,int id,string members,bool demo)
    {
        const string state="만료 임박";
        string effect=PartyScan.Name(id);
        string title=$"{members} · {effect}";
        const string prompt="30초 미만 · 버프를 갱신하세요";
        string action=Format(style?.Template,prompt,key=>key switch
        {
            "이름"=>effect,"상태"=>state,"남은시간"=>"30초 미만","행동"=>prompt,_=>null
        });
        if(!string.IsNullOrWhiteSpace(style?.Template)) action=$"{members} · {action}";
        var icon=PartyScan.Icon(id);
        return new(style,demo,"파티원 버프  /  "+state,title,action,"",icon,$"{members} {state}",true);
    }

    internal static NoticeVisual ForEffect(NoticeStyle? style,EffectRule rule,bool debuff,bool demo=true,string? remaining=null)
    {
        string state=rule.When switch
        {
            EffectTiming.Gain=>"켜짐",EffectTiming.Loss=>"꺼짐",EffectTiming.Both=>"켜짐 / 꺼짐",_=>"만료 임박"
        };
        string action=Format(style?.Template,rule.Message,key=>key switch
        {
            "이름"=>rule.Name,"상태"=>state,"남은시간"=>remaining??"","행동"=>rule.Message,_=>null
        });
        string status=rule.When==EffectTiming.Expiry ? remaining??rule.Condition : state;
        string condition=debuff && rule.When==EffectTiming.Expiry && remaining!=null
            ? $"만료 {remaining} 전" : rule.Condition;
        return new(style,demo,(debuff?"보스 디버프":"내 버프")+"  /  "+condition,rule.Name,action,"",rule.Icon,status,
            !string.IsNullOrWhiteSpace(rule.Alert.Message));
    }

    // Single pass so that braces in a user-supplied name or message remain literal.
    internal static string Format(string? template,string fallback,Func<string,string?> value)
    {
        if(string.IsNullOrWhiteSpace(template)) return fallback;
        string result=Regex.Replace(template,@"\{([^{}]+)\}",m=>value(m.Groups[1].Value)??m.Value).Trim();
        return string.IsNullOrEmpty(result)?fallback:result;
    }

    private NoticeVisual(NoticeStyle? style,bool demo,string caption,string title,string action,string hp,ImageSource? image,
        string status,bool hasMessage=false)
    {
        bool legacy=style==null,boss=image==null;
        var s=StyleSettings=style??new() {Duration=boss?3800:3200,FontSize=22,IconSize=48,Shadow=false};
        Child=body;
        TextBlock.SetFontFamily(this,new("Malgun Gothic"));
        UseLayoutRounding=true;
        body.LayoutTransform=new ScaleTransform(s.Scale/100d,s.Scale/100d);
        body.RenderTransformOrigin=new(.5,.5);
        body.RenderTransform=new TransformGroup{Children={zoom,slide}};

        var accent=BrushFor(s.Accent,"Glow",Colors.Wheat);
        var foreground=BrushFor(s.Foreground,"OnDark",Colors.White);
        var detail=legacy ? BrushFor("","OnDark",Colors.White) : foreground;
        var shape=s.Shape;
        bool card=shape==NoticeShape.Card, icon=shape==NoticeShape.Icon, text=shape==NoticeShape.Text;
        if(legacy)
        {
            body.Width=460;
            body.Height=122;
            body.SetResourceReference(BackgroundProperty,"Notice");
            body.SetResourceReference(BorderBrushProperty,"Glow");
            body.BorderThickness=new(1.5);
            body.Padding=new(15,8,15,8);
            body.CornerRadius=new(15);
        }
        else
        {
            body.MaxWidth=s.MaxWidth;
            body.Padding=new(s.Padding);
            if(!text)
            {
                var fill=BrushFor(s.Background,"Notice",Colors.Black).Color;
                fill.A=(byte)Math.Round(s.Opacity*2.55);
                body.Background=new SolidColorBrush(fill);
                body.BorderBrush=accent;
                body.BorderThickness=new(s.Border);
                body.CornerRadius=new(s.Radius);
            }
            if(s.Shadow)
            {
                body.Effect=new DropShadowEffect{ShadowDepth=2,BlurRadius=text?3:6,Opacity=.85};
                body.Margin=new Thickness(5); // Reserve shadow space inside the transparent HWND.
            }
        }

        string prefix=demo?"시험  ·  ":"";
        void Label(TextBlock label,string content,Brush color,double size,FontWeight weight,int lines=1)
        {
            label.Text=content;
            label.Foreground=color;
            label.FontSize=size;
            label.FontWeight=weight;
            label.TextTrimming=TextTrimming.CharacterEllipsis;
            label.VerticalAlignment=VerticalAlignment.Center;
            if(lines>1)
            {
                label.TextWrapping=TextWrapping.Wrap;
                label.LineHeight=Math.Ceiling(size*1.32);
                label.MaxHeight=label.LineHeight*lines;
            }
        }
        bool custom=!string.IsNullOrWhiteSpace(s.Template);
        double inner=s.MaxWidth-2*(s.Padding+s.Border);
        // Keep the badge from swallowing the label at large icon sizes and narrow widths.
        double iconSize=icon ? s.IconSize : Math.Min(s.IconSize,inner*.31);
        Label(Hp,hp,accent,legacy?30:Math.Min(iconSize,s.FontSize*1.3),FontWeights.Bold);
        Hp.FontFamily=new("Segoe UI");
        Hp.HorizontalAlignment=HorizontalAlignment.Center;
        Label(Caption,prefix+caption,accent,Math.Max(11,Math.Round(s.FontSize*.55)),FontWeights.SemiBold);
        Label(Pattern,title,foreground,s.FontSize,FontWeights.Bold,card&&!legacy?2:1);
        Label(ActionText,action,detail,legacy?15:s.FontSize*.76,FontWeights.Normal,card?2:1);
        EffectImage.Source=image;
        EffectImage.Width=EffectImage.Height=iconSize;
        RenderOptions.SetBitmapScalingMode(EffectImage,BitmapScalingMode.NearestNeighbor);
        FrameworkElement badge=boss ? Hp : EffectImage;

        if(icon)
        {
            var stack=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center};
            stack.Children.Add(badge);
            var line=new TextBlock{TextAlignment=TextAlignment.Center};
            Label(line,prefix+(custom?action:boss?title:status),foreground,s.FontSize*.78,FontWeights.SemiBold,2);
            stack.Children.Add(line);
            body.Child=stack;
            return;
        }

        var row=new DockPanel();
        body.Child=row;
        if(!text)
        {
            var box=new Border{Child=badge,Margin=new(0,0,10,0)};
            if(legacy)
            {
                box.Width=90;
                box.CornerRadius=new(10);
                box.Margin=new(0,4,16,4);
                box.SetResourceReference(BackgroundProperty,"HeaderTab");
            }
            row.Children.Add(box);
        }
        if(card)
        {
            Pattern.Margin=new(0,1,0,2);
            if(legacy){ActionText.LineHeight=19;ActionText.MaxHeight=38;}
            row.Children.Add(new StackPanel{VerticalAlignment=VerticalAlignment.Center,Children={Caption,Pattern,ActionText}});
        }
        else
        {
            // Keep state readable even when a long title has to be trimmed.
            if(!boss && !s.Template.Contains("{상태}") && !s.Template.Contains("{남은시간}"))
            {
                var condition=new TextBlock {Margin=new(10,0,0,0),MaxWidth=inner*.4};
                Label(condition,status,accent,s.FontSize*.8,FontWeights.SemiBold);
                DockPanel.SetDock(condition,Dock.Right);
                row.Children.Add(condition);
            }
            var line=new TextBlock{TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
            line.Inlines.Add(new System.Windows.Documents.Run(prefix+(text&&boss&&!s.Template.Contains("{체력}")?hp+"  ":"")){Foreground=accent,FontWeight=FontWeights.SemiBold,FontSize=s.FontSize*.88});
            line.Inlines.Add(new System.Windows.Documents.Run(custom?action:title){Foreground=foreground,FontWeight=FontWeights.Bold,FontSize=s.FontSize});
            if(!custom&&(boss||hasMessage))
                line.Inlines.Add(new System.Windows.Documents.Run("  "+action){Foreground=accent,FontSize=s.FontSize*.8});
            row.Children.Add(line);
        }
    }

    private static SolidColorBrush BrushFor(string hex,string key,Color fallback)
    {
        if(!string.IsNullOrEmpty(hex) && hex.Length==7 && hex[0]=='#' &&
            uint.TryParse(hex.AsSpan(1),System.Globalization.NumberStyles.HexNumber,null,out uint rgb))
            return new(Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
        return Application.Current?.TryFindResource(key) as SolidColorBrush ?? new(fallback);
    }

    internal void Play(bool reduceMotion=false)
    {
        Stop();
        var s=StyleSettings;
        int duration=s.Duration;
        int enter=s.Enter==NoticeMotion.None?0:Math.Min(duration,s.FadeIn);
        int exit=s.Exit==NoticeMotion.None?0:Math.Min(duration-enter,s.FadeOut);
        DoubleAnimationUsingKeyFrames Frames(double from,double middle,double to)
        {
            var animation=new DoubleAnimationUsingKeyFrames{Duration=TimeSpan.FromMilliseconds(duration)};
            if(enter>0) animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from,TimeSpan.Zero));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(middle,TimeSpan.FromMilliseconds(enter)));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(middle,TimeSpan.FromMilliseconds(duration-exit)));
            animation.KeyFrames.Add(exit==0
                ? new DiscreteDoubleKeyFrame(to,TimeSpan.FromMilliseconds(duration))
                : new LinearDoubleKeyFrame(to,TimeSpan.FromMilliseconds(duration)));
            return animation;
        }
        body.BeginAnimation(OpacityProperty,Frames(0,1,0));
        if(reduceMotion) return;
        if(s.Enter==NoticeMotion.Zoom||s.Exit==NoticeMotion.Zoom)
        {
            var scale=Frames(s.Enter==NoticeMotion.Zoom?.82:1,1,s.Exit==NoticeMotion.Zoom?.82:1);
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty,scale);
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty,scale);
        }
        if(s.Enter==NoticeMotion.Slide||s.Exit==NoticeMotion.Slide)
            slide.BeginAnimation(TranslateTransform.YProperty,Frames(s.Enter==NoticeMotion.Slide?12:0,0,s.Exit==NoticeMotion.Slide?-12:0));
    }

    internal void Stop()
    {
        body.BeginAnimation(OpacityProperty,null);
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty,null);
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty,null);
        slide.BeginAnimation(TranslateTransform.YProperty,null);
    }
}
