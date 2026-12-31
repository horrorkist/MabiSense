using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GameOverlayCapture;

internal static class PointerScroll
{
    // WPF lists scroll by item, while ordinary panels scroll by a text line.
    // Accumulate partial detents independently for each viewport.
    public static void AttachWheel(Window window, Models.Library settings)
    {
        ScrollViewer? last=null;
        int remainder=0;
        window.PreviewMouseWheel += (_,e)=>
        {
            for (var node=e.OriginalSource as Visual; node!=null; node=VisualTreeHelper.GetParent(node) as Visual)
            {
                if (node is not ScrollViewer viewer || viewer.ScrollableHeight<=0) continue;
                if (last!=viewer || Math.Sign(remainder)!=Math.Sign(e.Delta)) remainder=0;
                last=viewer;
                remainder+=e.Delta*settings.WheelLines;
                int count=remainder/Mouse.MouseWheelDeltaForOneLine;
                remainder%=Mouse.MouseWheelDeltaForOneLine;
                for (int i=0;i<Math.Abs(count);i++)
                {
                    if (count>0) viewer.LineUp();
                    else viewer.LineDown();
                }
                e.Handled=true;
                break;
            }
        };
    }

    // WPF requests a full reveal on focus, moving clipped rows under the pointer
    // between press and release. Intercept only requests from the pressed control.
    public static void KeepPosition(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not Visual hit) return;
        for (Visual? node = hit; node != null; node = VisualTreeHelper.GetParent(node) as Visual)
        {
            if (node is not ScrollContentPresenter viewport) continue;
            void OnReveal(object sender, RequestBringIntoViewEventArgs request)
            {
                if (request.TargetObject is Visual target && (target == hit || target.IsAncestorOf(hit)))
                    request.Handled = true;
            }

            viewport.RequestBringIntoView += OnReveal;
            viewport.Dispatcher.InvokeAsync(() => viewport.RequestBringIntoView -= OnReveal, DispatcherPriority.Input);
            break;
        }
    }
}
