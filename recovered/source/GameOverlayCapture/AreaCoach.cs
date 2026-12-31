using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace GameOverlayCapture;

// Inline so it follows the button through DPI changes, scrolling and tab switches.
internal partial class AreaCoach : UserControl
{
    // Per control and profile. The effect control uses separate buff/debuff groups.
    private readonly ConditionalWeakTable<object,object> dismissed=new();
    private object? current;
    private string? automatic;
    private const int Steps=6;
    private int step=-1;
    private bool replay;
    internal event Action<int>? Advance;
    private bool reduceMotion;

    public AreaCoach()
    {
        InitializeComponent();
        IsVisibleChanged+=(_,_)=> { if(!IsVisible) EndTour(); UpdatePulse(); };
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

    internal void Update(object context,int number,string? instruction)
    {
        if(current!=context) EndTour();
        current=context;
        automatic=instruction;
        if(replay) return;
        if(instruction!=null) SetStep(number);
        Refresh();
    }

    private void Refresh()
    {
        if(current==null || automatic==null || dismissed.TryGetValue(current,out _))
        {
            Visibility=Visibility.Collapsed;
            return;
        }
        if(Message.Text!=automatic) Message.Text=automatic;
        Visibility=Visibility.Visible;
    }

    // Manual replay also works on an already configured profile, without clearing regions.
    internal void Replay(int number,string message)
    {
        replay=true;
        Message.Text=message;
        SetStep(number);
        Visibility=Visibility.Visible;
        Dispatcher.InvokeAsync(()=> { if(IsVisible && replay) BringIntoView(); },
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void SetStep(int number)
    {
        if(step==number) return;
        step=number;
        bool narrow=step==1 && HorizontalAlignment==HorizontalAlignment.Stretch;
        DockPanel.SetDock(Next,narrow?Dock.Bottom:Dock.Right);
        Next.HorizontalAlignment=HorizontalAlignment.Right;
        Next.Margin=narrow?new Thickness(0,5,0,0):new Thickness(8,0,0,0);
        Next.Content=step==0?"확인":step==Steps?"완료":$"다음  {step}/{Steps}";
        Next.Visibility=Visibility.Visible;
    }

    private void EndTour()
    {
        if(!replay) return;
        replay=false;
        Refresh();
    }

    private void NextHint(object sender,RoutedEventArgs e)
    {
        int completed=step;
        CloseHint(sender,e);
        if(completed>0) Advance?.Invoke(completed+1);
    }

    internal void HideFor(object context)
    {
        if(!dismissed.TryGetValue(context,out _)) dismissed.Add(context,new object());
        if(current==context)
        {
            EndTour();
            Visibility=Visibility.Collapsed;
        }
    }

    private void CloseHint(object sender,RoutedEventArgs e)
    {
        if(current!=null) HideFor(current);
        EndTour();
    }
}
