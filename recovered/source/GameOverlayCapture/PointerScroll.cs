using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GameOverlayCapture;

internal static class PointerScroll
{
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
