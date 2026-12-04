using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Winotch;

/// <summary>Wheel scrolling that glides instead of stepping.
///
/// A WPF ScrollViewer moves a fixed number of lines per notch and stops dead, so
/// a long pane reads as a series of jumps rather than a scroll. Here the wheel
/// only moves a target offset and a per-frame callback eases the view onto it:
/// a fast sequence of notches blends into one motion, and the last notch still
/// lands exactly where the gesture asked.
///
/// The approach is derived from elapsed time instead of assuming a frame rate,
/// so the same gesture covers the same distance on a 60 Hz and a 144 Hz display.
/// Anything else that moves the pane — a thumb drag, a key, a section change —
/// cancels the glide rather than fighting it.</summary>
internal sealed class SmoothScroll
{
    /// <summary>Time constant of the approach: how long the view takes to cover
    /// roughly two-thirds of the remaining distance. Short enough to feel
    /// immediate, long enough that the motion is visible at all.</summary>
    private const double TauSeconds = 0.055;

    /// <summary>Pixels per wheel notch. The system default is three lines, which
    /// on this pane is around 48px — most of a row, gone in one step.</summary>
    private const double NotchPixels = 46;

    private readonly ScrollViewer _viewer;
    private double _target;
    private long _lastFrame;
    private bool _gliding;

    public SmoothScroll(ScrollViewer viewer)
    {
        _viewer = viewer;
        _viewer.PreviewMouseWheel += OnWheel;
        // A press takes over: it is either the scrollbar, a section link or a row,
        // and in every case the pane should stop where the user grabbed it.
        _viewer.PreviewMouseDown += (_, _) => Stop();
        _viewer.PreviewKeyDown += (_, _) => Stop();
        _viewer.ScrollChanged += OnScrollChanged;
        _viewer.Unloaded += (_, _) => Stop();
    }

    /// <summary>Cancel any glide and adopt wherever the pane is now — for callers
    /// about to move it themselves, such as a section change or a rebuild.</summary>
    public void Cancel()
    {
        Stop();
        _target = _viewer.VerticalOffset;
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0 || _viewer.ScrollableHeight <= 0) return;
        if (OwnsItsWheel(e.OriginalSource as DependencyObject))
        {
            Cancel();
            return;
        }

        // Start from where the pane actually is: a scroll that happened outside
        // this handler must not be undone by the next notch.
        if (!_gliding) _target = _viewer.VerticalOffset;
        _target = Math.Clamp(_target - e.Delta / 120.0 * NotchPixels, 0, _viewer.ScrollableHeight);

        e.Handled = true;

        // Windows' "Animation effects" switch is the user's standing answer to
        // travelling motion. A glide is exactly that, so with the switch off
        // the pane lands on the notch immediately — the scroll still works,
        // it just stops moving on its own.
        if (!SystemParameters.ClientAreaAnimation)
        {
            Stop();
            _viewer.ScrollToVerticalOffset(_target);
            return;
        }

        if (_gliding) return;

        _gliding = true;
        _lastFrame = 0;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = Environment.TickCount64;
        var delta = _lastFrame == 0 ? 1.0 / 60 : (now - _lastFrame) / 1000.0;
        _lastFrame = now;
        if (delta <= 0) return;

        var remaining = _target - _viewer.VerticalOffset;
        if (Math.Abs(remaining) < 0.5)
        {
            _viewer.ScrollToVerticalOffset(_target);
            Stop();
            return;
        }

        var eased = 1 - Math.Exp(-delta / TauSeconds);
        _viewer.ScrollToVerticalOffset(_viewer.VerticalOffset + remaining * eased);
    }

    private void Stop()
    {
        if (!_gliding) return;
        _gliding = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // Content that grew or shrank — a rebuilt pane, a resize — can strand the
        // target outside what is now scrollable. Any other movement is picked up
        // by the next notch, which starts from where the pane actually is.
        if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0)
        {
            _target = Math.Clamp(_target, 0, _viewer.ScrollableHeight);
        }
    }

    /// <summary>True when the pointer is over a control that handles the wheel
    /// itself. This handler is on the ancestor, and the wheel tunnels from the
    /// ancestor down, so those controls have to be recognised here — otherwise
    /// the pane would scroll instead of an open combo box's list.</summary>
    private bool OwnsItsWheel(DependencyObject? source)
    {
        for (var node = source; node is not null; node = Parent(node))
        {
            if (ReferenceEquals(node, _viewer)) return false;
            // Sliders are deliberately absent: a WPF Slider ignores the wheel, so
            // passing the gesture through to it would only scroll the pane
            // steppily. The wheel over a slider scrolls the pane like anywhere else.
            if (node is ComboBox or TextBoxBase or ScrollViewer) return true;
        }
        return false;
    }

    private static DependencyObject? Parent(DependencyObject node) =>
        node is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(node)
            : null;
}
