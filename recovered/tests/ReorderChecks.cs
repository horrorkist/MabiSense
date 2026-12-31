using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using GameOverlayCapture;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;
using GameOverlayCapture.ViewModels;

static class ReorderChecks
{
    public static void Preview(MainWindow main, Action<Window,string> snapshot)
    {
        var rows = main.Rows;
        var group = ((LayerRow)rows.Items[0]).Item;
        var first = group.Members[0];
        var second = group.Members[1];
        Point TopOfFirst()
        {
            rows.ScrollIntoView(rows.Items[1]);
            main.UpdateLayout();
            var row = (ListBoxItem)rows.ItemContainerGenerator.ContainerFromIndex(1);
            return row.TranslatePoint(new Point(40,6),rows);
        }
        var point = TopOfFirst();
        if (!main.HandleDropAt(point,[second],false)) throw new Exception("Valid drag rejected");
        main.UpdateLayout();
        if (main.DropHint.Visibility != Visibility.Visible || main.DropHint.IsHitTestVisible ||
            main.DropMarker.ActualWidth <= 0 || main.DropContext.Text != group.Label ||
            !main.DropPosition.Text.Contains("1번째") || group.Members[0] != first ||
            Math.Abs(Canvas.GetTop(main.DropMarker)+4.5-Math.Max(5,point.Y-6)) > 1)
            throw new Exception("Drop hint does not match the first group slot");
        snapshot(main,"reorder");
        main.EndReorderPreview();
        if (main.DropHint.Visibility != Visibility.Collapsed || group.Members[0] != first)
            throw new Exception("Cancelled drag modified the list or kept the hint");
        if (main.HandleDropAt(point,[group,second],false) || main.DropMarker.Visibility == Visibility.Visible)
            throw new Exception("Invalid selection displayed an insertion line");
        main.EndReorderPreview();
        if (!main.HandleDropAt(point,[second],true) || group.Members[0] != second ||
            main.DropHint.Visibility != Visibility.Collapsed)
            throw new Exception("Drop did not match preview");
        if (!main.HandleDropAt(TopOfFirst(),[first],true) || group.Members[0] != first)
            throw new Exception("Could not restore the original order");
        Console.WriteLine("PASS WPF insertion line, cancellation, invalid drop and committed group order");
    }

    public static void Run()
    {
        var a = new Layer();
        var b = new Layer();
        var c = new Layer();
        var d = new Layer();
        var group = new Layer { IsGroup=true, Members=[b,c] };
        var profile = new GameProfile { Layers=[a,group,d] };
        void Check(Layer[] moving,Layer? target,double fraction,OverlayDrop expected)
        {
            var actual = OverlayDrop.Resolve(profile,moving,target,fraction);
            if (actual != expected) throw new Exception($"Drop preview mismatch: {actual} vs {expected}");
        }

        Check([d],a,.2,new(null,a,0,1,false));
        Check([a],d,.8,new(null,null,5,3,false));
        Check([a],null,0,new(null,null,5,3,false));
        Check([a],group,.1,new(null,group,1,1,true));
        Check([a],group,.6,new(group,null,4,3,false));
        Check([d],b,.3,new(group,b,2,1,false));
        Check([d],b,.8,new(group,c,3,2,false));
        Check([b],c,.7,new(group,null,4,2,false));
        Check([c],a,.7,new(null,group,1,2,false));
        Check([group],c,.7,new(null,d,4,2,true));
        Check([a,d],a,.8,new(null,group,1,1,false));
        Check([b,c],b,.7,new(group,null,3,1,true));
        if (!profile.All.SequenceEqual([a,group,b,c,d])) throw new Exception("Preview mutated the profile");
        try
        {
            OverlayDrop.Resolve(profile,[group,b],d,.5);
            throw new Exception("Mixed group and member drag accepted");
        }
        catch (InvalidOperationException) { }
        Console.WriteLine("PASS drop preview boundaries, group moves, multi-selection and no-op detection");
    }
}
