using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;

namespace GameOverlayCapture.Services;

internal abstract class HudWindow : Window
{
    private readonly Viewbox frame=new();
    private readonly nint handle;

    protected HudWindow()
    {
        WindowStyle=WindowStyle.None;
        AllowsTransparency=true;
        Background=Brushes.Transparent;
        ResizeMode=ResizeMode.NoResize;
        ShowInTaskbar=ShowActivated=Focusable=IsHitTestVisible=false;
        Topmost=true;
        Content=frame;
        handle=new WindowInteropHelper(this).EnsureHandle();
        long flags=NativeMethods.GetWindowLongPtr(handle,NativeMethods.GWL_EXSTYLE).ToInt64();
        NativeMethods.SetWindowLongPtr(handle,NativeMethods.GWL_EXSTYLE,(nint)(flags|
            NativeMethods.WS_EX_TRANSPARENT|NativeMethods.WS_EX_TOOLWINDOW|NativeMethods.WS_EX_NOACTIVATE));
    }

    internal void SetPanel(FrameworkElement panel)=>frame.Child=panel;
    internal void Place(RectData r)
    {
        CoordinateService.Place(handle,r);
        if(!IsVisible) { Show();CoordinateService.Place(handle,r); }
    }

}

internal sealed class MissingWindow : HudWindow
{
    internal static Canvas Icons(EffectRule[] rules,LayoutItem item)
    {
        int columns=Math.Min(item.Columns,rules.Length);
        int span=item.CellSize+item.Gap;
        var panel=new Canvas{Width=columns*span-item.Gap,Height=((rules.Length-1)/columns+1)*span-item.Gap};
        for(int i=0;i<rules.Length;i++)
        {
            var icon=new Image {Source=rules[i].Icon,Stretch=Stretch.Uniform};
            RenderOptions.SetBitmapScalingMode(icon,BitmapScalingMode.NearestNeighbor);
            var box=new Border {Width=item.CellSize,Height=item.CellSize,BorderBrush=Brushes.LightSalmon,
                BorderThickness=new(1.5),Background=Brushes.Black,CornerRadius=new(3),Padding=new(1),Child=icon};
            int row=i/columns;
            int used=Math.Min(columns,rules.Length-row*columns);
            Canvas.SetLeft(box,(i%columns+(columns-used)*.5)*span);
            Canvas.SetTop(box,row*span);
            panel.Children.Add(box);
        }
        return panel;
    }

    internal static RectData Bounds(LayoutItem item,int count,RectData client,RectData target,double dpi)
    {
        int columns=Math.Min(item.Columns,count);
        int span=item.CellSize+item.Gap;
        double w=columns*span-item.Gap,h=((count-1)/columns+1)*span-item.Gap;
        double scale=Math.Min(dpi,Math.Min(client.Width/w,client.Height/h));
        return DisplayGeometry.Clamp(DisplayGeometry.Place(item.Place,target,
            Math.Max(1,CoordinateService.Pixels(w,scale)),Math.Max(1,CoordinateService.Pixels(h,scale)),dpi),client);
    }
}

internal sealed partial class NoticePresenter
{
    internal Func<nint,bool> MissingVisible {get;set;}=_=>true;
    private MissingWindow? missingWindow;
    private EffectRule[] missingRules=[];
    private LayoutItem? missingLayout;

    internal void UpdateMissing(GameProfile game,nint hwnd,EffectRule[] rules)
    {
        if(rules.Length==0 || !game.Alerts.ShowMissingDebuffs || !game.Alerts.Debuffs.Active)
        {
            ClearMissing();
            return;
        }
        if(profile!=game || anchor!=hwnd)
        {
            Stop();
            profile=game;
            anchor=hwnd;
        }
        var item=(game.Display??new()).Get("missing");
        if(missingLayout==item && missingRules.SequenceEqual(rules)) return;
        missingRules=rules;
        missingLayout=item;
        missingWindow??=new();
        missingWindow.SetPanel(MissingWindow.Icons(rules,item));
        timer.Start();
        Refresh();
    }

    private RectData PlaceMissing(GameProfile game,RectData client,double dpi)
    {
        var item=missingLayout!;
        if(item.Place.Target=="boss" && DisplayGeometry.Boss(game,client)==null)
            item=item with {Place=NoticeLayout.Fallback};
        var bounds=MissingWindow.Bounds(item,missingRules.Length,client,
            DisplayGeometry.Target(item.Place.Target,game,client,dpi),dpi);
        if(MissingVisible(anchor)) missingWindow!.Place(bounds);
        else if(missingWindow!.IsVisible) missingWindow.Hide();
        return bounds;
    }

    internal void ClearMissing()
    {
        if(missingRules.Length==0) return;
        missingRules=[];
        missingLayout=null;
        missingWindow?.Hide();
        if(Idle) timer.Stop();
    }
}
