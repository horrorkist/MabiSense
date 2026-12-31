using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Documents;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

internal sealed class PartyWindow : HudWindow
{
    private const int PanelWidth=332, HeaderHeight=34, RowHeight=30;

    internal static string Signature(PartySample[] rows)=>string.Join(";",rows.Select(m=>
        $"{m.Row}/{m.IsSelf}/{m.Life}/{m.MusicId}/{m.March}/{string.Join(',',m.SupportIds)}/{string.Join(',',m.ExpiringIds)}/{string.Join(',',m.MissingIds)}"));

    internal static RectData Bounds(LayoutItem item,int count,RectData client,RectData target,double dpi)
    {
        int height=HeaderHeight+RowHeight*count+4;
        double scale=Math.Min(dpi*item.Style.Scale/100,Math.Min((double)client.Width/PanelWidth,(double)client.Height/height));
        return DisplayGeometry.Clamp(DisplayGeometry.Place(item.Place,target,
            Math.Max(1,CoordinateService.Pixels(PanelWidth,scale)),Math.Max(1,CoordinateService.Pixels(height,scale)),dpi),client);
    }

    internal static Border Panel(LayoutItem item,PartySample[] rows)
    {
        var body=new StackPanel();
        var result=new Border
        {
            Width=PanelWidth,Height=HeaderHeight+RowHeight*rows.Length+4,CornerRadius=new(8),
            Background=new SolidColorBrush(Color.FromArgb((byte)(255*item.Style.Opacity/100),17,24,35)),Child=body
        };
        TextElement.SetFontFamily(result,new FontFamily("Malgun Gothic"));
        TextBlock Label(string text,Brush color)=>new()
        {
            Text=text,Foreground=color,FontWeight=FontWeights.SemiBold,FontSize=12,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=2,ShadowDepth=1}
        };
        Grid Row(bool header=false)
        {
            var grid=new Grid{Height=header?HeaderHeight:RowHeight};
            foreach(int width in new[]{48,86,62,136}) grid.ColumnDefinitions.Add(new(){Width=new(width)});
            body.Children.Add(grid);
            return grid;
        }
        static void Cell(Grid grid,int column,FrameworkElement element)
        {
            Grid.SetColumn(element,column);
            grid.Children.Add(element);
        }
        var heading=Row(true);
        string[] titles=["파티","서곡·비바체","행진곡","상태 지원"];
        for(int col=0;col<4;col++) Cell(heading,col,Label(titles[col],col==0?Brushes.Aquamarine:Brushes.LightSteelBlue));
        foreach(var member in rows)
        {
            var grid=Row();
            if(member.Row%2==1) grid.Background=new SolidColorBrush(Color.FromArgb(15,255,255,255));
            Cell(grid,0,Label(member.Row+(member.IsSelf?" 나":""),member.IsSelf?Brushes.Aquamarine:Brushes.White));
            if(member.Life!=PartyLife.Alive)
            {
                grid.Opacity=.45;
                for(int i=1;i<4;i++) Cell(grid,i,Label("—",Brushes.LightGray));
                continue;
            }
            Border Icon(int id,int size)
            {
                bool soon=member.ExpiringIds.Contains(id);
                var image=new Image{Source=PartyScan.Icon(id),Width=size,Height=size};
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.NearestNeighbor);
                return new Border{Child=image,BorderThickness=new(2),CornerRadius=new(2),
                    VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,
                    BorderBrush=soon?Brushes.Gold:Brushes.Transparent};
            }
            void Music(int col,int? id,int slot)
            {
                if(id is not int value)
                {
                    bool missing=member.MissingIds.Contains(slot);
                    Cell(grid,col,Label(missing?"미적용":"···",missing?Brushes.LightSalmon:Brushes.LightGray));
                    return;
                }
                var stack=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
                stack.Children.Add(Icon(value,20));
                if(member.ExpiringIds.Contains(value)) stack.Children.Add(Label(" 임박",Brushes.Gold));
                Cell(grid,col,stack);
            }
            Music(1,member.MusicId,680);
            Music(2,member.March?193:null,193);
            var support=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
            foreach(int id in member.SupportIds) support.Children.Add(Icon(id,18));
            if(member.SupportIds.Length==0) support.Children.Add(Label("—",Brushes.SlateGray));
            Cell(grid,3,support);
        }
        return result;
    }
}

internal sealed partial class NoticePresenter
{
    private PartyWindow? partyWindow;
    private LayoutItem? partyLayout;
    private string? partySignature;
    private int partyCount;
    private bool Idle=>active.Count==0 && missingRules.Length==0 && partyCount==0;

    internal void UpdateParty(GameProfile game,nint hwnd,PartySample[] rows)
    {
        if(rows.Length==0 || game.Alerts.Party is not {Enabled:true,ShowOverlay:true})
        {
            ClearParty();
            return;
        }
        if(profile!=game || anchor!=hwnd)
        {
            Stop();
            profile=game;
            anchor=hwnd;
        }
        var item=(game.Display??new()).Get("party");
        string key=PartyWindow.Signature(rows);
        if(partyLayout==item && partySignature==key) return;
        partySignature=key;
        partyLayout=item;
        partyCount=rows.Length;
        partyWindow??=new();
        partyWindow.SetPanel(PartyWindow.Panel(item,rows));
        timer.Start();
        Refresh();
    }

    private RectData PlaceParty(GameProfile game,RectData client,double dpi)
    {
        var item=partyLayout!;
        if(item.Place.Target=="boss" && DisplayGeometry.Boss(game,client)==null)
            item=item with {Place=NoticeLayout.Fallback};
        var bounds=PartyWindow.Bounds(item,partyCount,client,DisplayGeometry.Target(item.Place.Target,game,client,dpi),dpi);
        if(MissingVisible(anchor)) partyWindow!.Place(bounds);
        else if(partyWindow!.IsVisible) partyWindow.Hide();
        return bounds;
    }

    internal void ClearParty()
    {
        partyCount=0;
        partySignature=null;
        partyLayout=null;
        partyWindow?.Hide();
        if(Idle) timer.Stop();
    }
}
