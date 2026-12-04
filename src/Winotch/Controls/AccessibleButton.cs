using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Winotch;

/// <summary>Gives a hand-painted <see cref="Border"/> the semantics of a button.
///
/// The settings sheet, the setup wizard and the dialogs are made of Borders
/// with mouse handlers: a segmented option, a font tile, an accent swatch, a
/// monitor on the display map. They look like buttons but are invisible to the
/// keyboard and to assistive technology — Tab skips them and a screen reader
/// has nothing to announce. Wrapping the painted surface in a real
/// <see cref="Button"/> fixes both without touching the look: the chrome keeps
/// painting its own hover, selected and press states, while the wrapper adds
/// the tab stop, Space / Enter activation, a Button control type and the accent
/// focus ring.
///
/// The wrapper takes over the chrome's margin, which is usually the gutter
/// that positions it (a WrapPanel's spacing, a canvas tile's offset). Moving it
/// to the wrapper keeps the pixels where they were and keeps the focus ring
/// around the painted surface rather than the empty gutter beside it.</summary>
internal static class AccessibleButton
{
    public static Button Wrap(FrameworkElement chrome, Action activate, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(chrome);
        ArgumentNullException.ThrowIfNull(activate);

        var button = new Button
        {
            Content = chrome,
            Margin = chrome.Margin,
            // A tile placed on a display map is positioned by its alignment as
            // well as its margin. If the wrapper kept the default Stretch it
            // would cover the whole map and swallow every other display's
            // clicks, so the placement moves to the wrapper with the margin.
            HorizontalAlignment = chrome.HorizontalAlignment,
            VerticalAlignment = chrome.VerticalAlignment,
            Style = (Style)Application.Current.FindResource("NotchBareButton"),
        };
        chrome.Margin = new Thickness(0);
        chrome.Cursor = System.Windows.Input.Cursors.Hand;

        if (!string.IsNullOrWhiteSpace(name))
        {
            AutomationProperties.SetName(button, name);
        }

        // Click is the one activation path: it is what the mouse, Space, Enter
        // and an automation Invoke all raise. Wiring the action here instead of
        // on the chrome's MouseLeftButtonUp means keyboard activation cannot
        // drift from the pointer's.
        button.Click += (_, _) => activate();
        return button;
    }

    /// <summary>Announce a chip's current state to assistive technology, e.g.
    /// "Selected" on the active option. Without this a screen reader reads the
    /// label but not whether it is the chosen one.</summary>
    public static void SetSelected(Button button, bool selected)
    {
        AutomationProperties.SetItemStatus(button, selected ? "Selected" : "");
    }

    /// <summary>Press feedback for a hand-painted surface: compress 3% on
    /// press, ease back on release or when the pointer leaves. WPF's own
    /// buttons get this from their template; painted chips and rows do not, so
    /// without it the settings sheet feels alive and the wizard feels inert.
    /// Honors the system's animation-effects switch by snapping instead.</summary>
    public static void PressScale(UIElement element)
    {
        var scale = new ScaleTransform(1, 1);
        element.RenderTransform = scale;
        element.RenderTransformOrigin = new Point(0.5, 0.5);

        void Press()
        {
            // Cancel any release still running, so a quick second press starts
            // from full size instead of inheriting the easing mid-flight.
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            var amount = SystemParameters.ClientAreaAnimation ? 0.97 : 1.0;
            scale.ScaleX = amount;
            scale.ScaleY = amount;
        }

        void Release()
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
        }

        element.PreviewMouseLeftButtonDown += (_, _) => Press();
        element.PreviewMouseLeftButtonUp += (_, _) => Release();
        element.MouseLeave += (_, _) => Release();
    }
}
