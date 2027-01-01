using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace GameOverlayCapture;

// Inline so it follows the button through DPI changes, scrolling and tab switches.
internal partial class AreaCoach : UserControl
{
    private readonly ConditionalWeakTable<object,object> dismissed=new();
    private object? current;
    private bool reduceMotion;

    public AreaCoach()
    {
        InitializeComponent();
        IsVisibleChanged+=(_,_)=> UpdatePulse();
        MouseEnter+=(_,_)=>UpdatePulse();
        MouseLeave+=(_,_)=>UpdatePulse();
    }

    internal bool ReduceMotion
    {
        set { if(reduceMotion!=value) { reduceMotion=value; UpdatePulse(); } }
    }

    private void UpdatePulse()
    {
        // Keep text and hit targets still. Detach the clock when the tab is hidden.
        bool animate=IsVisible && !IsMouseOver && !reduceMotion;
        Pulse.BeginAnimation(OpacityProperty,animate ? new DoubleAnimation(0,.48,TimeSpan.FromMilliseconds(950))
        {
            EasingFunction=new SineEase { EasingMode=EasingMode.EaseInOut },
            AutoReverse=true, RepeatBehavior=RepeatBehavior.Forever
        } : null);
    }

    internal void Update(object context,string? instruction)
    {
        current=context;
        if(instruction==null || dismissed.TryGetValue(context,out _))
        {
            Visibility=Visibility.Collapsed;
            return;
        }
        if(HorizontalAlignment==HorizontalAlignment.Stretch)
        {
            DockPanel.SetDock(Next,Dock.Bottom);
            Next.HorizontalAlignment=HorizontalAlignment.Right;
            Next.Margin=new Thickness(0,5,0,0);
        }
        Message.Text=instruction;
        Visibility=Visibility.Visible;
    }

    internal void HideFor(object context)
    {
        if(!dismissed.TryGetValue(context,out _)) dismissed.Add(context,new object());
        if(current==context)
        {
            Visibility=Visibility.Collapsed;
        }
    }

    private void CloseHint(object sender,RoutedEventArgs e)
    {
        if(current!=null) HideFor(current);
    }
}
