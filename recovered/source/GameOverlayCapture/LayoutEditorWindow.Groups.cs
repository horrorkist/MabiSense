using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GameOverlayCapture.Models;

namespace GameOverlayCapture;

internal partial class LayoutEditorWindow
{
    private IEnumerable<Choice> CustomChoices()=>Result.Groups.Select(pair=>
        new Choice(pair.Key,choices.First(c=>c.Key==pair.Value.Kind).Label+" · "+pair.Value.Name));

    private void RefreshGroups()
    {
        choices.RemoveAll(c=>c.Layer==null && !DisplaySettings.Hud(c.Key) && !DisplaySettings.Kinds.Contains(c.Key));
        choices.AddRange(CustomChoices());
        SearchBox.Visibility=choices.Count>6?Visibility.Visible:Visibility.Collapsed;
    }

    private void GroupActions()
    {
        string kind=Result.Kind(Key);
        bool extra=Result.Groups.TryGetValue(Key,out var group);
        var box=new StackPanel{Margin=new(2,7,4,4)};
        var name=new TextBox{MaxLength=40,Text=group?.Name??"",ToolTip="표시 그룹 이름"};
        var help=new TextBlock{Text="같은 종류의 알림을 다른 위치에 띄웁니다. 패턴이나 효과의 화면 스타일에서 그룹을 선택하세요.",
            Margin=new(0,0,0,7),TextWrapping=TextWrapping.Wrap};
        help.SetResourceReference(TextBlock.StyleProperty,"Hint");
        box.Children.Add(help);
        box.Children.Add(name);
        var actions=new DockPanel{Margin=new(0,6,0,0)};
        if(extra)
        {
            var delete=new Button{Content="그룹 삭제",Margin=new(0,0,5,0)};
            DockPanel.SetDock(delete,Dock.Left);
            actions.Children.Add(delete);
            delete.Click+=(_,_)=>
            {
                Remember();
                foreach(string rule in Result.Routes.Where(r=>r.Value==Key).Select(r=>r.Key).ToArray())
                    Result.Routes.Remove(rule);
                Result.Groups.Remove(Key);
                Result.Items.Remove(Key);
                RefreshGroups();
                Select(choices.First(c=>c.Key==kind));
                Status.Text="삭제된 그룹의 알림은 기본 위치를 따릅니다.";
            };
        }
        var save=new Button{Content=extra?"이름 변경":"새 표시 그룹 추가"};
        save.Click+=(_,_)=>
        {
            string label=name.Text.Trim();
            if(label.Length==0 || Result.Groups.Any(g=>g.Key!=Key && g.Value.Kind==kind &&
                string.Equals(g.Value.Name,label,StringComparison.OrdinalIgnoreCase)))
            {
                help.Text="중복되지 않는 그룹 이름을 입력하세요.";
                name.Focus();
                return;
            }
            Remember();
            string id=extra?Key:"group:"+Guid.NewGuid().ToString("N");
            Result.Groups[id]=new(kind,label);
            if(!extra)
            {
                var p=Item.Place;
                Result.Items[id]=Item with {Locked=false,Place=p with {Y=p.Y+(Item.Flow==Flow.Up?-110:140)}};
            }
            UseLegacy=false;
            RefreshGroups();
            Select(choices.First(c=>c.Key==id));
        };
        actions.Children.Add(save);
        box.Children.Add(actions);
        inspector.Children.Add(new Expander{Header=extra?"표시 그룹 관리":"별도 표시 그룹 추가",
            HorizontalContentAlignment=HorizontalAlignment.Stretch,Margin=new(0,14,0,10),Content=box});
    }
}
