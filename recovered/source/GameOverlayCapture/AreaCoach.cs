using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace GameOverlayCapture;

// Inline so it follows the button through DPI changes, scrolling and tab switches.
internal partial class AreaCoach : UserControl
{
    // Per control and profile. The effect control uses separate buff/debuff groups.
    private readonly ConditionalWeakTable<object,object> dismissed=new();
    private object? current;

    public AreaCoach() => InitializeComponent();

    internal void Update(object context,string? instruction)
    {
        current=context;
        if(instruction==null || dismissed.TryGetValue(context,out _))
        {
            Visibility=Visibility.Collapsed;
            return;
        }
        if(Message.Text!=instruction) Message.Text=instruction;
        Visibility=Visibility.Visible;
    }

    internal void HideFor(object context)
    {
        if(!dismissed.TryGetValue(context,out _)) dismissed.Add(context,new object());
        if(current==context) Visibility=Visibility.Collapsed;
    }

    private void CloseHint(object sender,RoutedEventArgs e)
    {
        if(current!=null) HideFor(current);
    }
}
