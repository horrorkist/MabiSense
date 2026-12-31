using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

internal partial class LayoutEditorWindow
{
    private sealed record DragStart(Point Start,RectData Origin,LayoutItem Item);
    private DragStart? drag;
    private bool dragging;
    private Point? lastClick;
    private static readonly Brush guide=new SolidColorBrush(Color.FromRgb(98,242,214));

    private void BeginDrag(object sender,MouseButtonEventArgs e)
    {
        if(playback!=null) Render();
        var point=e.GetPosition(Stage);
        var matches=hits.AsEnumerable().Reverse().Where(h=>point.X>=h.Box.X-client.X &&
            point.X<h.Box.X-client.X+h.Box.Width && point.Y>=h.Box.Y-client.Y && point.Y<h.Box.Y-client.Y+h.Box.Height)
            .Select(h=>h.Choice).Distinct().ToList();
        if(matches.Count==0) { lastClick=null;return; }
        int i=matches.IndexOf(current);
        if(lastClick is {} last && (point-last).Length<4*dpi) i=(i+1)%matches.Count;
        lastClick=point;
        var choice=matches[Math.Max(i,0)];
        Stage.Focus();
        if(current!=choice) Select(choice);
        e.Handled=true;
        if(Item.Locked || !rects.TryGetValue(Key,out var rect)) return;
        if(Stage.CaptureMouse()) drag=new(point,rect,Item);
    }

    private void Drag(object sender,MouseEventArgs e)
    {
        if(drag==null) return;
        if(e.LeftButton!=MouseButtonState.Pressed){EndDrag(false);return;}
        var delta=e.GetPosition(Stage)-drag.Start;
        if(!dragging)
        {
            if(delta.Length<2*dpi)return;
            dragging=true;
            lastClick=null;
            Remember();
        }
        var source=drag.Origin;
        int x=source.X+(int)Math.Round(delta.X), y=source.Y+(int)Math.Round(delta.Y);
        double? guideX=null,guideY=null;
        if(!Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            var others=hits.Where(h=>h.Choice!=current).Select(h=>h.Box).Append(client);
            if(bar!=null) others=others.Append(bar);
            (x,guideX)=Snap(x,source.Width,others.Select(r=>(r.X,r.Width)));
            (y,guideY)=Snap(y,source.Height,others.Select(r=>(r.Y,r.Height)));
        }
        Move(drag.Item,source,x,y);
        if(guideX is double gx) Line(gx,client.Y,gx,client.Y+client.Height);
        if(guideY is double gy) Line(client.X,gy,client.X+client.Width,gy);
    }

    private (int,double?) Snap(int origin,int length,System.Collections.Generic.IEnumerable<(int Start,int Width)> candidates)
    {
        double distance=6*dpi,offset=0;
        double? guideAt=null;
        foreach(var (start,width) in candidates)
        for(int i=0;i<=2;i++)
        for(int j=0;j<=2;j++)
        {
            double target=start+i*width*.5,delta=target-(origin+j*length*.5);
            if(Math.Abs(delta)>distance) continue;
            guideAt=target;
            offset=delta;
            distance=Math.Abs(delta);
        }
        return (origin+(int)Math.Round(offset),guideAt);
    }

    private void EndDrag(bool cancel)
    {
        if(drag==null)return;
        drag=null;
        if(Stage.IsMouseCaptured) Stage.ReleaseMouseCapture();
        if(!dragging)return;
        dragging=false;
        if(cancel)Undo();
        else Render();
    }

    private LayoutItem At(LayoutItem item,RectData origin,int x,int y)
    {
        var p=item.Place;
        if(p.Target=="absolute" && current.Layer!=null)
            return CaptureLayout.Move(current.Layer,item,origin,x,y,dpi);
        // Rebase both endpoints from their displayed positions, including edge clamping.
        var zero=DisplayGeometry.Place(p with {X=0,Y=0},TargetBox(p.Target),origin.Width,origin.Height,dpi);
        return item with {Place=p with {X=(x-zero.X)/dpi,Y=(y-zero.Y)/dpi}};
    }

    private void Move(LayoutItem item,RectData origin,int x,int y)
    {
        if(item.Place.Target=="boss" && bar==null)
            item=item with {Place=NoticeLayout.Fallback};
        var position=DisplayGeometry.Clamp(origin with {X=x,Y=y},client);
        Result.Items[Key]=At(item,origin,position.X,position.Y);
        if(current.Layer==null && !DisplaySettings.Hud(Key)) UseLegacy=false;
        ShowValues();
        Render();
    }

    private void Line(double x1,double y1,double x2,double y2)
    {
        var line=new Line {X1=x1-client.X,Y1=y1-client.Y,X2=x2-client.X,Y2=y2-client.Y,
            Stroke=guide,StrokeThickness=1.8*dpi,StrokeDashArray=new DoubleCollection{6,4},IsHitTestVisible=false};
        Panel.SetZIndex(line,2);
        Stage.Children.Add(line);
    }

    private void Decorate(RectData box)
    {
        int pad=(int)Math.Round(6*dpi);
        var outline=new Rectangle
        {
            Stroke=Light.IsChecked==true && live==null ? Brushes.Teal : guide,
            StrokeThickness=2.5*dpi,RadiusX=8*dpi,RadiusY=8*dpi
        };
        Panel.SetZIndex(outline,2);
        Put(outline,new(box.X-pad,box.Y-pad,box.Width+2*pad,box.Height+2*pad));
        var p=Item.Place;
        if(current.Layer?.IsGroup==true)
        {
            int radius=(int)Math.Round(5*dpi);
            var pivot=new Ellipse {Fill=guide,Stroke=Brushes.Black,StrokeThickness=dpi};
            Panel.SetZIndex(pivot,3);
            Put(pivot,new(box.X+(int)p.Self%3*box.Width/2-radius,
                box.Y+(int)p.Self/3*box.Height/2-radius,radius*2,radius*2));
        }
        if(p.Target is "client" or "absolute" || (p.Target=="boss" && bar==null))return;
        var t=TargetBox(p.Target);
        Line(t.X+(int)p.Anchor%3*t.Width*.5,t.Y+(int)p.Anchor/3*t.Height*.5,
             box.X+(int)p.Self%3*box.Width*.5,box.Y+(int)p.Self/3*box.Height*.5);
    }
}
