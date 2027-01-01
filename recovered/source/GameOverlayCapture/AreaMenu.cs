using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace GameOverlayCapture;

internal static class AreaMenu
{
    internal static void Attach(Button button,RoutedEventHandler pick)
    {
        var menu=new ContextMenu { PlacementTarget=button, Placement=PlacementMode.Bottom };
        var item=new MenuItem { Header="영역 직접 지정…" };
        item.Click+=(sender,e)=>
        {
            menu.IsOpen=false;
            pick(sender,e);
        };
        menu.Items.Add(item);
        button.ContextMenu=menu;
        button.Content="⋯";
        button.Width=36;
        button.Height=32;
        button.Padding=new Thickness(0);
        button.ToolTip="감지 영역 옵션";
        AutomationProperties.SetName(button,"감지 영역 옵션");
        button.Click+=(_,_)=>menu.IsOpen=true;
    }
}
