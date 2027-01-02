using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

internal sealed class HaloWindow : HudWindow
{
    private const int PanelWidth=202,PanelHeight=36;

    // During offline editing estimate the digit baseline from the standard HUD.
    internal static RectData Clock(RectData client,int? bottom)=>
        new(client.X+(client.Width-100)/2,client.Y+(bottom??(client.Height/20+96))-26,100,26);

    internal static RectData Bounds(LayoutItem item,RectData client,RectData target,double dpi)
    {
        double scale=Math.Min(dpi*item.Style.Scale/100,Math.Min((double)client.Width/PanelWidth,(double)client.Height/PanelHeight));
        return DisplayGeometry.Clamp(DisplayGeometry.Place(item.Place,target,
            Math.Max(1,CoordinateService.Pixels(PanelWidth,scale)),Math.Max(1,CoordinateService.Pixels(PanelHeight,scale)),dpi),client);
    }

    internal static Border Panel(LayoutItem item,HaloPrediction next)
    {
        var accent=next.Remaining<=5 ? Brushes.Gold : Brushes.PaleTurquoise;
        var title=new TextBlock {Foreground=Brushes.White,FontSize=13,VerticalAlignment=VerticalAlignment.Center,
            Text=$"헤일로 예상  {next.Target/60:00}:{next.Target%60:00}"};
        var counter=new TextBlock {Foreground=accent,FontWeight=FontWeights.Bold,FontSize=18,
            VerticalAlignment=VerticalAlignment.Center,Text=next.Remaining==0 ? "지금" : $"{next.Remaining}초"};
        DockPanel.SetDock(counter,Dock.Right);
        return new Border
        {
            Width=PanelWidth,Height=PanelHeight,BorderBrush=accent,CornerRadius=new(7),BorderThickness=new(1),
            Background=new SolidColorBrush(Color.FromArgb((byte)(255*item.Style.Opacity/100),20,22,37)),
            Padding=new(11,0,11,0),Child=new DockPanel {Children={counter,title}}
        };
    }
}

internal sealed partial class NoticePresenter
{
    private HaloWindow? haloWindow;
    private LayoutItem? haloLayout;
    private HaloPrediction? haloPrediction;
    private long haloSample;

    internal void UpdateHalo(GameProfile game,nint hwnd,HaloPrediction next,long sampled)
    {
        if(profile!=game || anchor!=hwnd)
        {
            Stop();
            profile=game;
            anchor=hwnd;
        }
        haloSample=sampled;
        var item=(game.Display??new()).Get("halo");
        if(haloLayout==item && haloPrediction==next) return;
        haloLayout=item;
        haloPrediction=next;
        haloWindow??=new();
        haloWindow.SetPanel(HaloWindow.Panel(item,next));
        timer.Start();
        Refresh();
    }

    private RectData PlaceHalo(GameProfile game,RectData client,double dpi)
    {
        var item=haloLayout!;
        if(item.Place.Target=="boss" && DisplayGeometry.Boss(game,client)==null)
            item=item with {Place=NoticeLayout.Fallback};
        var target=item.Place.Target=="clock" ? HaloWindow.Clock(client,game.Alerts.ClockBottom)
            : DisplayGeometry.Target(item.Place.Target,game,client,dpi);
        var bounds=HaloWindow.Bounds(item,client,target,dpi);
        haloWindow!.Place(bounds);
        return bounds;
    }

    internal void ClearHalo()
    {
        haloPrediction=null;
        haloLayout=null;
        if(haloWindow?.IsVisible==true) haloWindow.Hide();
        if(Idle) timer.Stop();
    }
}
