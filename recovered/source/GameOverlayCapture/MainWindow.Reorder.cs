using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;
using GameOverlayCapture.ViewModels;

namespace GameOverlayCapture;

public partial class MainWindow
{
    private Point pressPoint;
    private Layer? pressedRow;
    private bool deferSelection;
    private Layer[]? moving;
    private Layer? checkedGroup;
    private string? groupError;

    private void DragStart(object sender,MouseButtonEventArgs e)
    {
        pressPoint = e.GetPosition(Rows);
        pressedRow = e.OriginalSource is DependencyObject d &&
            ItemsControl.ContainerFromElement(Rows,d) is ListBoxItem { DataContext: LayerRow row } ? row.Item : null;
        // A mouse-down on an existing multi-selection must not collapse it before the drag starts.
        deferSelection = pressedRow != null && Keyboard.Modifiers == ModifierKeys.None &&
            Rows.SelectedItems.Count > 1 && Selected.Contains(pressedRow);
        if (deferSelection) e.Handled = Rows.CaptureMouse();
    }

    private void DragEnd(object sender,MouseButtonEventArgs e)
    {
        if (deferSelection && pressedRow != null)
        {
            Rows.ReleaseMouseCapture();
            if (Active.All.Contains(pressedRow)) SelectItem(pressedRow,reveal:false);
            e.Handled = true;
        }
        pressedRow = null;
        deferSelection = false;
    }

    private void Drag(object sender,MouseEventArgs e)
    {
        if (pressedRow == null || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(Rows)-pressPoint;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var selection = Selected.ToHashSet();
        moving = selection.Contains(pressedRow) ? rows.Select(r=>r.Item).Where(selection.Contains).ToArray() : [pressedRow];
        pressedRow = null;
        deferSelection = false;
        Rows.ReleaseMouseCapture();
        e.Handled = true;
        try { DragDrop.DoDragDrop(Rows,moving,DragDropEffects.Move); }
        finally
        {
            EndReorderPreview();
            moving = null;
        }
    }

    internal void EndReorderPreview()
    {
        DropHint.Visibility = Visibility.Collapsed;
        checkedGroup = null;
        groupError = null;
    }

    private void DragLeftRows(object sender,DragEventArgs e) => DropHint.Visibility = Visibility.Collapsed;
    private void DragOverRows(object sender,DragEventArgs e) => HandleDrop(e,false);
    private void Dropped(object sender,DragEventArgs e) => HandleDrop(e,true);

    private void HandleDrop(DragEventArgs e,bool commit)
    {
        e.Handled = true;
        e.Effects = moving != null && HandleDropAt(e.GetPosition(Rows),moving,commit)
            ? DragDropEffects.Move : DragDropEffects.None;
    }

    internal bool HandleDropAt(Point point,Layer[] items,bool commit)
    {
        if (commit) EndReorderPreview();
        if (items.Length == 0 || items.Any(item => !Active.All.Contains(item)))
        {
            DropHint.Visibility = Visibility.Collapsed;
            return false;
        }
        // Hit the whole layout slot, including the transparent gap between the cards.
        Layer? target = null;
        int hitIndex = rows.Count;
        double fraction = 0;
        for (int i=0; i<rows.Count; i++)
        {
            if (Rows.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem row || row.ActualHeight <= 0) continue;
            var local = Rows.TranslatePoint(point,row);
            if (local.X > row.ActualWidth) { DropHint.Visibility = Visibility.Collapsed; return false; }
            if (local.Y >= row.ActualHeight) continue;
            target = rows[i].Item;
            hitIndex = i;
            fraction = local.Y / row.ActualHeight;
            break;
        }
        try
        {
            var drop = OverlayDrop.Resolve(Active,items,target,fraction);
            if (drop.Unchanged) { DropHint.Visibility = Visibility.Collapsed; return false; }
            if (commit)
            {
                manager.Move(items,drop.Group,drop.Before);
            }
            else
            {
                // Group validation copies a trial layout. Cache it while hovering the same group.
                if (drop.Group != checkedGroup)
                {
                    checkedGroup = drop.Group;
                    groupError = null;
                    if (checkedGroup != null)
                        try { manager.ValidateGroupMove(items,checkedGroup); }
                        catch (Exception ex) { groupError = ex.Message; }
                }
                if (groupError != null) { ShowDropHint(point.Y,groupError,null); return false; }
                ShowDropHint(BoundaryY(drop.Boundary,hitIndex),drop.Group?.Label ?? "목록",drop);
            }
            return true;
        }
        catch (Exception ex)
        {
            if (commit) Feedback.Text = ex.Message;
            else ShowDropHint(point.Y,ex.Message,null);
            return false;
        }
    }

    private double BoundaryY(int index,int hitIndex)
    {
        var containers = Rows.ItemContainerGenerator;
        if (index < rows.Count && containers.ContainerFromIndex(index) is ListBoxItem next)
            return next.TranslatePoint(new Point(),Rows).Y;
        if (index > 0 && containers.ContainerFromIndex(index-1) is ListBoxItem prev)
            return prev.TranslatePoint(new Point(0,prev.ActualHeight),Rows).Y;
        return index <= hitIndex ? 0 : Rows.ActualHeight;
    }

    private void ShowDropHint(double y,string label,OverlayDrop? drop)
    {
        double left = drop?.Group == null ? 6 : 32;
        y = Math.Clamp(y,5,Math.Max(5,Rows.ActualHeight-5));
        DropHint.Visibility = Visibility.Visible;
        DropMarker.Visibility = drop == null ? Visibility.Collapsed : Visibility.Visible;
        DropMarker.Width = Math.Max(0,Rows.ActualWidth-left-22);
        Canvas.SetLeft(DropMarker,left);
        Canvas.SetTop(DropMarker,y-4.5);
        DropBadge.Background = drop == null ? Brushes.Firebrick : DropStroke.Background;
        DropContext.MaxWidth = Math.Max(0,Rows.ActualWidth-left-110);
        DropContext.Text = label;
        DropPosition.Text = drop == null ? "" : $"  ·  {drop.Position}번째";
        Canvas.SetLeft(DropBadge,left+6);
        Canvas.SetTop(DropBadge,y>=36 ? y-33 : y+6);
    }
}
