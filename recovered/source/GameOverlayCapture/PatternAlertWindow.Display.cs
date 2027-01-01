using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class PatternAlertWindow
{
    private GameProfile? displayProfile;
    private string lane="",ruleId="",placementKey="";
    private BossStage? previewStage;
    private NoticeStyle basis=new(),pending=new();

    internal void ConfigureDisplay(GameProfile profile,string kind,string key,BossStage? stage=null)
    {
        displayProfile=profile;
        lane=kind;
        ruleId=key;
        previewStage=stage;
        var settings=profile.Display??new();
        placementKey=settings.GroupKey(kind,key);
        basis=settings.Basis(placementKey);
        pending=settings.Resolve(kind,key);
        Describe();
    }

    private void Describe()
    {
        StyleButton.Content=!pending.Visible?"화면 꺼짐":pending==basis && placementKey==lane?"화면 스타일":"개별 스타일";
        StyleButton.ToolTip="이 항목에만 적용할 화면 표시, 모양, 시간과 중요도를 설정합니다.";
    }

    private void ResetDisplay()
    {
        placementKey=lane;
        basis=(displayProfile?.Display??new()).Basis(lane);
        pending=basis;
        Describe();
    }

    // Invoked only after the outer sound/rule dialog also commits.
    internal void CommitDisplay()
    {
        if(displayProfile==null) return;
        if(placementKey!=lane) (displayProfile.Display??=new()).Routes[ruleId]=placementKey;
        else displayProfile.Display?.Routes.Remove(ruleId);
        if(pending==basis)
        {
            displayProfile.Display?.Overrides.Remove(ruleId);
            if(displayProfile.Display is {Items.Count:0,Overrides.Count:0,Missing:null,Boost:null})displayProfile.Display=null;
            return;
        }
        (displayProfile.Display??=new()).Overrides[ruleId]=StylePatch.Between(basis,pending);
    }

    private void EditStyle(object sender,RoutedEventArgs e)
    {
        if(displayProfile==null || !ReadCustomPattern())return;
        StopPreview();
        var profile=displayProfile;
        var draft=pending;
        var currentBasis=basis;
        var currentGroup=placementKey;
        var window=new Window
        {
            Title="화면 스타일  ·  "+(CustomResult?.Pattern??pattern?.Pattern??EffectName.Text),Owner=this,ShowInTaskbar=false,
            Width=Math.Min(534,SystemParameters.WorkArea.Width),Height=Math.Min(764,SystemParameters.WorkArea.Height),
            WindowStartupLocation=WindowStartupLocation.CenterOwner,FontFamily=FontFamily,FontSize=13,
            Background=Background,Foreground=Foreground,UseLayoutRounding=true
        };
        window.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/MabiSense;component/Theme.xaml",UriKind.Relative)});
        if(Owner is MainWindow main)main.ConfigureScrolling(window);
        var host=new DockPanel{Margin=new(16)};
        window.Content=host;
        var controls=new DockPanel{Margin=new(0,12,0,0)};
        DockPanel.SetDock(controls,Dock.Bottom);
        host.Children.Add(controls);
        Button ButtonFor(string name,Dock edge)
        {
            var button=new Button{Content=name,Margin=new(3,0,0,0)};
            DockPanel.SetDock(button,edge);
            controls.Children.Add(button);
            return button;
        }
        var apply=ButtonFor("적용",Dock.Right);
        apply.SetResourceReference(StyleProperty,"Primary");
        apply.Click+=(_,_)=>window.DialogResult=true;
        ButtonFor("취소",Dock.Right).IsCancel=true;
        var reset=ButtonFor("공통 설정 따르기",Dock.Left);
        var play=ButtonFor("▶ 재생",Dock.Left);
        var frame=new Border{Height=140,Padding=new(12),CornerRadius=new(10),Background=new SolidColorBrush(Color.FromRgb(37,56,66))};
        DockPanel.SetDock(frame,Dock.Top);
        host.Children.Add(frame);
        var hint=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new(0,9,0,8)};
        hint.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        DockPanel.SetDock(hint,Dock.Top);
        host.Children.Add(hint);
        var view=new Viewbox{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly};
        frame.Child=view;
        var timer=new DispatcherTimer();
        NoticeVisual? visual=null;
        void Refresh()
        {
            timer.Stop();
            visual?.Stop();
            string message=Message.Text.Trim();
            if(pattern!=null && previewStage!=null)
                visual=NoticeVisual.ForBoss(draft,previewStage,(CustomResult??pattern) with {Action=message.Length==0?pattern.Action:message});
            else if(effect!=null)
            {
                var demo=effect with {Name=EffectName.Text,Timing=(EffectTiming)Condition.SelectedIndex,
                    Alert=effect.Alert with {Message=message}};
                visual=NoticeVisual.ForEffect(draft,demo,debuff,true,demo.When==EffectTiming.Expiry?"30초":null);
            }
            view.Child=visual;
            play.IsEnabled=draft.Visible;
            frame.Opacity=draft.Visible?1:.55;
            reset.IsEnabled=draft!=currentBasis;
            hint.Text=!draft.Visible?"화면 알림 꺼짐  ·  알람음 설정 유지":
                draft==currentBasis?"공통 설정 사용 중":"개별 설정 사용 중";
        }
        var inspector=new LayoutInspector(profile,lane,new(){Style=draft},item=>{draft=item.Style;Refresh();},true);
        if(profile.Display is {} settings && settings.Groups.Any(p=>p.Value.Kind==lane))
        {
            var keys=settings.Groups.Where(p=>p.Value.Kind==lane).Select(p=>p.Key).Prepend(lane).ToArray();
            var target=new ComboBox{ItemsSource=keys.Select(k=>k==lane?"기본 위치":settings.Groups[k].Name).ToArray(),
                SelectedIndex=Array.IndexOf(keys,currentGroup)};
            target.SelectionChanged+=(_,_)=>
            {
                if(target.SelectedIndex<0)return;
                var edits=StylePatch.Between(currentBasis,draft);
                currentGroup=keys[target.SelectedIndex];
                currentBasis=settings.Basis(currentGroup);
                draft=edits.Apply(currentBasis);
                inspector.Update(new(){Style=draft});
                Refresh();
            };
            var groupRow=new DockPanel{Margin=new(0,0,0,8)};
            groupRow.Children.Add(new TextBlock{Text="표시 그룹",Width=91,VerticalAlignment=VerticalAlignment.Center});
            groupRow.Children.Add(target);
            DockPanel.SetDock(groupRow,Dock.Top);
            host.Children.Add(groupRow);
        }
        else
        {
            var tip=new TextBlock{Text="다른 위치에 띄우려면 화면 배치 편집에서 별도 표시 그룹을 추가하세요.",
                TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new(0,0,0,9)};
            tip.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            DockPanel.SetDock(tip,Dock.Top);
            host.Children.Add(tip);
        }
        var panel=new ScrollViewer{Content=inspector,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Padding=new(10,6,12,10),Background=Brushes.White};
        host.Children.Add(panel);
        reset.Click+=(_,_)=>{draft=currentBasis;inspector.Update(new(){Style=draft});Refresh();};
        timer.Tick+=(_,_)=>Refresh();
        play.Click+=(_,_)=>
        {
            timer.Stop();
            visual?.Play(profile.Display?.ReduceMotion==true);
            timer.Interval=TimeSpan.FromMilliseconds(draft.Duration+400);
            timer.Start();
        };
        window.Closed+=(_,_)=>{timer.Stop();visual?.Stop();};
        Refresh();
        if(window.ShowDialog()==true){placementKey=currentGroup;basis=currentBasis;pending=draft;Describe();}
    }
}
