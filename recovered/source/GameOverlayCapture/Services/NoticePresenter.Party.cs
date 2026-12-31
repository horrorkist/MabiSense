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
    private const int PanelWidth=264, HeaderHeight=34, RowHeight=30;

    internal static string Signature(PartyNeed[] rows)=>string.Join(";",rows.Select(m=>$"{m.Row}/{m.IsSelf}/{m.Song}/{m.March}"));

    internal static StackPanel Music(PartyNeed member,Brush foreground,bool compact)
    {
        var stack=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        void Icon(int id)
        {
            var icon=new Image{Source=PartyScan.Icon(id),Width=compact?18:20,Height=compact?18:20,Margin=new(0,0,2,0)};
            RenderOptions.SetBitmapScalingMode(icon,BitmapScalingMode.NearestNeighbor);
            stack.Children.Add(icon);
        }
        void Name(string text)=>stack.Children.Add(new TextBlock
        {
            Text=text,Margin=new(3,0,compact?12:20,0),Foreground=foreground,VerticalAlignment=VerticalAlignment.Center,
            FontWeight=FontWeights.SemiBold,FontSize=compact?12:13
        });
        if(member.Song)
        {
            Icon(680);
            Icon(192);
            Name(compact?"서곡 / 비바체":"전장의 서곡 / 비바체");
        }
        if(member.March) { Icon(193);Name("행진곡"); }
        return stack;
    }

    internal static RectData Bounds(LayoutItem item,int count,RectData client,RectData target,double dpi)
    {
        int height=HeaderHeight+RowHeight*count+4;
        double scale=Math.Min(dpi*item.Style.Scale/100,Math.Min((double)client.Width/PanelWidth,(double)client.Height/height));
        return DisplayGeometry.Clamp(DisplayGeometry.Place(item.Place,target,
            Math.Max(1,CoordinateService.Pixels(PanelWidth,scale)),Math.Max(1,CoordinateService.Pixels(height,scale)),dpi),client);
    }

    internal static Border Panel(LayoutItem item,PartyNeed[] rows)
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
            foreach(int width in new[]{50,PanelWidth-50}) grid.ColumnDefinitions.Add(new(){Width=new(width)});
            body.Children.Add(grid);
            return grid;
        }
        static void Cell(Grid grid,int column,FrameworkElement element)
        {
            Grid.SetColumn(element,column);
            grid.Children.Add(element);
        }
        var heading=Row(true);
        Cell(heading,0,Label("파티",Brushes.Aquamarine));
        var title=Label("필요한 음악",Brushes.LightSteelBlue);
        title.HorizontalAlignment=HorizontalAlignment.Left;
        Cell(heading,1,title);
        for(int i=0;i<rows.Length;i++)
        {
            var member=rows[i];
            var grid=Row();
            if(i%2==0) grid.Background=new SolidColorBrush(Color.FromArgb(15,255,255,255));
            Cell(grid,0,Label(member.Row+(member.IsSelf?" 나":"번"),member.IsSelf?Brushes.Aquamarine:Brushes.White));
            Cell(grid,1,Music(member,Brushes.White,true));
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

    internal void UpdateParty(GameProfile game,nint hwnd,PartyNeed[] rows)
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
