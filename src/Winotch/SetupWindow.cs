using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Winotch;

/// <summary>The two-page setup wizard (the legacy onboarding, restyled for the
/// rewrite): page 1 picks the look (theme, Notch vs Island, Glass vs Solid);
/// page 2 picks the display and arranges the widgets. Opens on first run and
/// from "Rerun setup…". Everything is applied live on Get started.</summary>
public sealed class SetupWindow : Window
{
    private readonly SettingsService _settings;
    private ThemeMode _theme;
    private NotchStyle _style;
    private bool _glass;
    private ExpandDirection _openDirection;
    private IdleMiniWidget _defaultMiniWidget;
    private WeatherTemperatureUnit _weatherTemperatureUnit;
    private DisplayMode _display;
    private string _displayDevice = "";
    private List<string> _widgets;
    private List<LauncherApp> _launcherApps;
    private Border? _launcherCard;
    private WrapPanel? _launcherChips;
    private TextBlock? _launcherEmpty;
    private bool _launcherScanStarted;
    private List<LauncherApp>? _launcherFound;

    private readonly StackPanel _pageHost = new();
    private Border _displayMapCard = null!;
    private Border _previewHost = null!;
    private Border _previewPill = null!;
    private TextBlock _previewCaption = null!;

    public SetupWindow(SettingsService settings)
    {
        _settings = settings;
        _theme = settings.Current.Appearance.Theme;
        _style = settings.Current.General.Style;
        _glass = settings.Current.Appearance.Glass;
        _openDirection = settings.Current.General.OpenDirection;
        _defaultMiniWidget = settings.Current.Appearance.ResolveDefaultMiniWidget(
            settings.Current.Features.ShowBatteryOnPill);
        _weatherTemperatureUnit = settings.Current.General.WeatherTemperatureUnit;
        _display = settings.Current.Appearance.Display;
        _displayDevice = settings.Current.Appearance.DisplayDeviceName;
        _widgets = new List<string>(settings.Current.Widgets.Enabled);
        _launcherApps = new List<LauncherApp>(settings.Current.Widgets.LauncherApps);

        DialogUi.ApplyFrame(this, "Welcome to Winotch");
        Title = settings.WasCreated ? "Welcome to Winotch" : "Winotch — Setup";
        Width = 500;
        Height = 560;
        SizeToContent = SizeToContent.Manual;
        ResizeMode = ResizeMode.NoResize;

        Content = new ScrollViewer
        {
            Content = _pageHost,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        ShowPage1();
    }

    private FrameworkElement Header(string title, string sub)
    {
        var stack = new StackPanel { Margin = new Thickness(4, 2, 4, 14) };
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 21,
            FontWeight = FontWeights.SemiBold,
            Foreground = DialogUi.Text,
        });
        stack.Children.Add(new TextBlock
        {
            Text = sub,
            FontSize = 12,
            Foreground = DialogUi.Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
        });
        return stack;
    }

    private void ShowPage1(bool moveFocus = false)
    {
        _pageHost.Children.Clear();
        _pageHost.Children.Add(Header(
            _settings.WasCreated ? "Welcome to Winotch" : "Rerun setup",
            "Pick how the island should look — you can change all of this later from Settings."));
        _pageHost.Children.Add(StepDots(0));
        _pageHost.Children.Add(BuildPreview());

        _pageHost.Children.Add(Card(LabeledChips("Theme", new[]
        {
            (ThemeMode.Dark, "Dark"), (ThemeMode.Light, "Light"), (ThemeMode.System, "System"),
            (ThemeMode.Color, "Colour"), (ThemeMode.Background, "Background"),
        }, _theme, value => { _theme = value; RefreshPreview(); })));
        _pageHost.Children.Add(Card(LabeledChips("Type", new[]
        {
            (NotchStyle.Notch, "Notch"), (NotchStyle.Island, "Island"),
        }, _style, value => { _style = value; RefreshPreview(); })));
        _pageHost.Children.Add(Card(LabeledChips("Surface", new[]
        {
            (true, "Glass"), (false, "Solid"),
        }, _glass, value => { _glass = value; RefreshPreview(); })));
        _pageHost.Children.Add(Card(LabeledChips("Open direction", new[]
        {
            (ExpandDirection.Vertical, "Vertical"), (ExpandDirection.Horizontal, "Horizontal"),
        }, _openDirection, value => { _openDirection = value; RefreshPreview(); })));

        var next = DialogUi.Button("Next", primary: true);
        next.Click += (_, _) => ShowPage2(moveFocus: true);
        var hint = new TextBlock
        {
            Text = "Live preview above — tap the chips to see it change",
            FontSize = 10.5,
            Foreground = DialogUi.Muted,
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _pageHost.Children.Add(FooterRow(null, next, hint));
        if (moveFocus) FocusFirstControl();
    }

    /// <summary>A live pill preview that re-skins as the Theme / Type /
    /// Surface chips change — the island look before you commit to it.</summary>
    private Border BuildPreview()
    {
        var led = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        var clock = new TextBlock
        {
            Text = DateTime.Now.ToString("h:mm"),
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _previewPill = new Border
        {
            Width = 220,
            Height = 45,
            CornerRadius = new CornerRadius(22),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children = { led, clock },
            },
        };
        _previewCaption = new TextBlock
        {
            FontSize = 10.5,
            Foreground = DialogUi.Muted,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0),
        };
        var stack = new StackPanel { Children = { _previewPill, _previewCaption } };
        _previewHost = new Border { Child = stack, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
        RefreshPreview();
        return _previewHost;
    }

    private void RefreshPreview()
    {
        if (_previewPill is null) return;
        var appearance = _settings.Current.Appearance with { Theme = _theme };
        var baseTheme = ShellTheme.ForAppearance(appearance);
        _previewPill.Background = new SolidColorBrush(_glass
            ? Color.FromArgb(230, baseTheme.PanelTop.R, baseTheme.PanelTop.G, baseTheme.PanelTop.B)
            : Color.FromRgb(baseTheme.PanelTop.R, baseTheme.PanelTop.G, baseTheme.PanelTop.B));
        _previewPill.BorderBrush = new SolidColorBrush(Color.FromRgb(
            baseTheme.Stroke.R, baseTheme.Stroke.G, baseTheme.Stroke.B));
        if (_previewPill.Child is StackPanel row && row.Children.Count == 2)
        {
            if (row.Children[0] is Ellipse led)
            {
                led.Fill = new SolidColorBrush(Color.FromRgb(baseTheme.Accent.R, baseTheme.Accent.G, baseTheme.Accent.B));
            }
            if (row.Children[1] is TextBlock clock)
            {
                clock.Foreground = new SolidColorBrush(Color.FromRgb(baseTheme.Text.R, baseTheme.Text.G, baseTheme.Text.B));
            }
        }
        _previewCaption.Text = _style == NotchStyle.Notch
            ? "Attaches to the top edge — the cap tucks under the screen"
            : "Floats below the top edge";
        _previewCaption.Text += _openDirection == ExpandDirection.Horizontal
            ? " · widgets in two columns"
            : " · opens downward";
    }

    /// <summary>After a page change, put the keyboard at the first control of
    /// the new page instead of letting the removed button drop focus to the
    /// window. Loaded priority waits for the card layouts to exist.</summary>
    private void FocusFirstControl()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (FindFirstButton(_pageHost) is { } first) first.Focus();
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static Button? FindFirstButton(DependencyObject root)
    {
        if (root is Button button) return button;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (FindFirstButton(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        }
        return null;
    }

    /// <summary>Two small step dots so the wizard reads as 1 of 2.</summary>
    private static FrameworkElement StepDots(int active)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 14),
        };
        for (var i = 0; i < 2; i++)
        {
            panel.Children.Add(new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = i == active ? DialogUi.Accent : DialogUi.CardHover,
                Margin = new Thickness(4),
            });
        }
        return panel;
    }

    /// <summary>A one-step hover for a painted chip or row. Selected surfaces
    /// keep their accent; leaving restores the resting fill. Separate from the
    /// selection paint so the two never fight over the same brush.</summary>
    private static void Hover(Border surface, Brush rest, Brush hover, Func<bool> selected)
    {
        surface.MouseEnter += (_, _) =>
        {
            if (!selected()) surface.Background = hover;
        };
        surface.MouseLeave += (_, _) =>
        {
            if (!selected()) surface.Background = rest;
        };
    }

    /// <summary>Rounded card wrapper so the wizard's sections read like the
    /// settings window instead of raw floating chips.</summary>
    private static Border Card(FrameworkElement inner)
    {
        return new Border
        {
            Background = DialogUi.Card,
            BorderBrush = DialogUi.Stroke,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 10, 12, 4),
            Margin = new Thickness(0, 0, 0, 12),
            Child = inner,
        };
    }

    private void ShowPage2(bool moveFocus = false)
    {
        _pageHost.Children.Clear();
        _pageHost.Children.Add(Header(
            "Where it lives & what it shows",
            "One island per screen is supported — pick a display, then arrange your widgets."));
        _pageHost.Children.Add(StepDots(1));

        Action<DisplayMode>? selectDisplay = null;
        _pageHost.Children.Add(Card(LabeledChips("Display", new[]
        {
            (DisplayMode.Main, "Main"), (DisplayMode.All, "All monitors"),
            (DisplayMode.FollowActive, "Follow active"),
            (DisplayMode.Named, "Specific…"),
        }, _display, value =>
        {
            _display = value;
            _displayMapCard.Visibility = value == DisplayMode.Named ? Visibility.Visible : Visibility.Collapsed;
        }, select => selectDisplay = select)));

        // A monitor click has to move the Display chips to “Specific…”, not
        // only the map's border; the selection has one owner, the chip group.
        _displayMapCard = BuildDisplayMap(() => selectDisplay?.Invoke(DisplayMode.Named));
        _displayMapCard.Visibility = _display == DisplayMode.Named ? Visibility.Visible : Visibility.Collapsed;
        _pageHost.Children.Add(_displayMapCard);

        _pageHost.Children.Add(Card(QuickPreferencesCard()));

        _launcherCard = BuildLauncherCard();
        _pageHost.Children.Add(BuildWidgetsCard());
        _pageHost.Children.Add(_launcherCard);
        // Back → Next rebuilds the card. The scan is not restarted, so the
        // results it already found have to be painted into the new one.
        if (_launcherFound is { } found) ShowLauncherFound(found);
        UpdateLauncherCardVisibility();

        var back = DialogUi.Button("Back");
        back.Click += (_, _) => ShowPage1(moveFocus: true);
        var done = DialogUi.Button("Get started", primary: true);
        done.Click += (_, _) => Apply();

        _pageHost.Children.Add(FooterRow(back, done));
        if (moveFocus) FocusFirstControl();
    }

    // ------------------------------------------------------- building blocks

    private FrameworkElement QuickPreferencesCard()
    {
        var heading = new TextBlock
        {
            Text = "Quick preferences",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = DialogUi.Muted,
            Margin = new Thickness(4, 0, 0, 6),
        };
        var hint = new TextBlock
        {
            Text = "Choose what the default pill shows and how weather is displayed.",
            FontSize = 11,
            Foreground = DialogUi.Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4, 0, 4, 8),
        };
        var miniWidget = LabeledChips("Default mini widget", new[]
        {
            (IdleMiniWidget.Battery, "Battery"),
            (IdleMiniWidget.Weather, "Weather"),
            (IdleMiniWidget.Cpu, "CPU"),
            (IdleMiniWidget.Memory, "Memory"),
            (IdleMiniWidget.None, "None"),
        }, _defaultMiniWidget, value => _defaultMiniWidget = value);
        var temperature = LabeledChips("Weather temperature", new[]
        {
            (WeatherTemperatureUnit.Auto, "Auto"),
            (WeatherTemperatureUnit.Celsius, "°C"),
            (WeatherTemperatureUnit.Fahrenheit, "°F"),
        }, _weatherTemperatureUnit, value => _weatherTemperatureUnit = value);
        return new StackPanel { Children = { heading, hint, miniWidget, temperature } };
    }

    private static Border FooterRow(Button? back, Button primary, FrameworkElement? hint = null)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0),
        };
        if (hint is not null)
        {
            row.Children.Add(hint);
        }
        if (back is not null)
        {
            back.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(back);
        }
        row.Children.Add(primary);
        return new Border
        {
            Child = row,
            Margin = new Thickness(4, 0, 4, 0),
        };
    }

    private static FrameworkElement LabeledChips<T>(string label, IReadOnlyList<(T Value, string Label)> options,
        T current, Action<T> onChanged, Action<Action<T>>? captureSelect = null)
    {
        var text = new TextBlock
        {
            Text = label,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = DialogUi.Muted,
            Margin = new Thickness(4, 0, 0, 6),
        };
        var wrap = new WrapPanel { Margin = new Thickness(4, 0, 4, 14) };
        var chips = new List<Border>();
        var labels = new List<TextBlock>();
        var buttons = new List<Button>();

        void Paint()
        {
            for (var i = 0; i < chips.Count; i++)
            {
                var selected = Equals(options[i].Value, current);
                chips[i].Background = selected ? DialogUi.Accent : DialogUi.CardHover;
                chips[i].BorderBrush = selected ? DialogUi.Accent : DialogUi.Stroke;
                chips[i].BorderThickness = new Thickness(1);
                labels[i].Foreground = selected ? DialogUi.OnAccent : DialogUi.Text;
                AccessibleButton.SetSelected(buttons[i], selected);
            }
        }

        // One selection path for a chip press and for a map tile that chooses
        // the same value, so the two can never disagree about the highlight.
        void Select(T value)
        {
            current = value;
            onChanged(value);
            Paint();
        }
        captureSelect?.Invoke(Select);

        for (var i = 0; i < options.Count; i++)
        {
            var option = options[i];
            var labelText = new TextBlock
            {
                Text = option.Label,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
            };
            var chip = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(13, 5, 13, 5),
                Margin = new Thickness(0, 0, 8, 8),
                Cursor = Cursors.Hand,
                Child = labelText,
            };
            Hover(chip, DialogUi.CardHover, DialogUi.Stroke,
                () => Equals(option.Value, current));
            AccessibleButton.PressScale(chip);
            chips.Add(chip);
            labels.Add(labelText);
            var chipButton = AccessibleButton.Wrap(chip, () => Select(option.Value), option.Label);
            buttons.Add(chipButton);
            wrap.Children.Add(chipButton);
        }
        Paint();

        var stack = new StackPanel { Children = { text, wrap } };
        return stack;
    }

    /// <summary>The launcher-app picker: when the App launcher widget is
    /// enabled, Windows' Start Menu is scanned for installed applications
    /// (once, on a background thread) and offered as toggle chips so the
    /// launcher is useful the moment setup finishes.</summary>
    private Border BuildLauncherCard()
    {
        var text = new TextBlock
        {
            Text = "Launcher apps",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = DialogUi.Muted,
            Margin = new Thickness(4, 0, 0, 6),
        };

        _launcherEmpty = new TextBlock
        {
            Text = "Scanning installed apps\u2026",
            FontSize = 11.5,
            Foreground = DialogUi.Muted,
            Margin = new Thickness(4, 0, 4, 8),
        };

        _launcherChips = new WrapPanel { Margin = new Thickness(4, 0, 4, 0) };

        var stack = new StackPanel { Children = { text, _launcherEmpty, _launcherChips } };
        return new Border
        {
            Child = stack,
            Background = DialogUi.Panel,
            BorderBrush = DialogUi.Stroke,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 10, 10, 10),
            Margin = new Thickness(4, 12, 4, 0),
        };
    }

    /// <summary>The picker only makes sense when the App launcher widget is
    /// part of this setup; show or hide the whole card accordingly.</summary>
    private void UpdateLauncherCardVisibility()
    {
        if (_launcherCard is { } card)
        {
            card.Visibility = _widgets.Contains("launcher")
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        if (_widgets.Contains("launcher") && !_launcherScanStarted)
        {
            _launcherScanStarted = true;
            StartLauncherScan();
        }
    }

    /// <summary>Resolve Start Menu shortcuts on a background thread (COM
    /// objects are created on that thread) and marshal the results back to
    /// the UI thread to fill the chip row.</summary>
    private void StartLauncherScan()
    {
        LauncherScanner.ScanAsync(Dispatcher, found =>
        {
            _launcherFound = found;
            ShowLauncherFound(found);
        });
    }

    /// <summary>Put an already-finished scan into the chips currently on
    /// screen. The same call serves the first result and a rebuilt page after
    /// Back, which is where the old code left a permanent “Scanning…” label.</summary>
    private void ShowLauncherFound(List<LauncherApp> found)
    {
        if (_launcherEmpty is { } empty)
        {
            empty.Text = found.Count == 0
                ? "No installed apps found \u2014 add shortcuts from the widget's \u2699 settings later."
                : "Tap to include or exclude:";
        }
        PaintLauncherChips(found);
    }

    private void PaintLauncherChips(List<LauncherApp> found)
    {
        if (_launcherChips is null) return;
        _launcherChips.Children.Clear();
        foreach (var app in found)
        {
            var selected = _launcherApps.Any(a =>
                string.Equals(a.Path, app.Path, StringComparison.OrdinalIgnoreCase));
            var chipLabel = new TextBlock
            {
                Text = (selected ? "\u2713 " : "+ ") + app.Label,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = selected ? DialogUi.OnAccent : DialogUi.Text,
            };
            var chip = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = selected ? DialogUi.Accent : DialogUi.CardHover,
                BorderBrush = selected ? DialogUi.Accent : DialogUi.Stroke,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = Cursors.Hand,
                Child = chipLabel,
            };
            Hover(chip, DialogUi.CardHover, DialogUi.Stroke,
                () => _launcherApps.Any(a => string.Equals(a.Path, app.Path, StringComparison.OrdinalIgnoreCase)));
            AccessibleButton.PressScale(chip);
            var appChip = AccessibleButton.Wrap(chip, () =>
            {
                var already = _launcherApps.Any(a =>
                    string.Equals(a.Path, app.Path, StringComparison.OrdinalIgnoreCase));
                if (already)
                {
                    _launcherApps.RemoveAll(a =>
                        string.Equals(a.Path, app.Path, StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    _launcherApps.Add(app);
                }
                chipLabel.Text = (already ? "+ " : "\u2713 ") + app.Label;
                chip.Background = already ? DialogUi.CardHover : DialogUi.Accent;
                chip.BorderBrush = already ? DialogUi.Stroke : DialogUi.Accent;
                chipLabel.Foreground = already ? DialogUi.Text : DialogUi.OnAccent;
                // Keep the announced state with the visible one; find the
                // wrapper by content rather than depending on the logical tree.
                var wrapper = _launcherChips.Children.OfType<Button>()
                    .FirstOrDefault(entry => ReferenceEquals(entry.Content, chip));
                if (wrapper is not null) AccessibleButton.SetSelected(wrapper, !already);
            }, app.Label);
            AccessibleButton.SetSelected(appChip, selected);
            _launcherChips.Children.Add(appChip);
        }
    }

    /// <summary>The visual display map: each monitor drawn as a button scaled
    /// onto the virtual desktop; clicking picks it (Display = Named).</summary>
    private Border BuildDisplayMap(Action? onPicked = null)
    {
        var monitors = MonitorTargeting.CaptureScreens();
        var map = new Grid
        {
            Background = DialogUi.Card,
            Margin = new Thickness(4, 0, 4, 14),
            Height = 150,
        };

        var label = new TextBlock
        {
            Text = "Pick a display on the map",
            FontSize = 11.5,
            Foreground = DialogUi.Muted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        map.Children.Add(label);

        if (monitors.Count > 0)
        {
            var minX = monitors.Min(m => m.Bounds.Left);
            var minY = monitors.Min(m => m.Bounds.Top);
            var maxRight = monitors.Max(m => m.Bounds.Right);
            var maxBottom = monitors.Max(m => m.Bounds.Bottom);
            var scale = Math.Min(380.0 / Math.Max(1, maxRight - minX), 110.0 / Math.Max(1, maxBottom - minY));

            foreach (var monitor in monitors)
            {
                var width = Math.Max(30, monitor.Bounds.Width * scale);
                var height = Math.Max(20, monitor.Bounds.Height * scale);
                var x = (monitor.Bounds.Left - minX) * scale;
                var y = (monitor.Bounds.Top - minY) * scale;

                var name = monitor.IsPrimary ? "Main" : monitor.DeviceName.TrimStart('\\').Replace("DISPLAY", "Screen ");
                var text = new TextBlock
                {
                    Text = $"{name}\n{monitor.Bounds.Width}×{monitor.Bounds.Height}",
                    FontSize = 9.5,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = DialogUi.Text,
                };
                var button = new Border
                {
                    Width = width,
                    Height = height,
                    Background = DialogUi.CardHover,
                    BorderBrush = DialogUi.Stroke,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Child = text,
                    Cursor = Cursors.Hand,
                    Margin = new Thickness(x, y, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                };
                var deviceName = monitor.DeviceName;
                Hover(button, DialogUi.CardHover, DialogUi.Stroke,
                    () => _display == DisplayMode.Named &&
                          string.Equals(_displayDevice, deviceName, StringComparison.OrdinalIgnoreCase));
                AccessibleButton.PressScale(button);
                if (string.Equals(_displayDevice, deviceName, StringComparison.OrdinalIgnoreCase))
                {
                    button.BorderBrush = DialogUi.Accent;
                    button.BorderThickness = new Thickness(2);
                }
                var wrapper = AccessibleButton.Wrap(button, () =>
                {
                    _display = DisplayMode.Named;
                    _displayDevice = deviceName;
                    foreach (var other in map.Children.OfType<Button>()
                                 .Select(entry => entry.Content).OfType<Border>())
                    {
                        other.BorderBrush = DialogUi.Stroke;
                        other.BorderThickness = new Thickness(1);
                    }
                    button.BorderBrush = DialogUi.Accent;
                    button.BorderThickness = new Thickness(2);
                    foreach (var entry in map.Children.OfType<Button>())
                    {
                        AccessibleButton.SetSelected(entry, ReferenceEquals(entry.Content, button));
                    }
                    onPicked?.Invoke();
                }, name);
                AccessibleButton.SetSelected(wrapper,
                    _display == DisplayMode.Named &&
                    string.Equals(_displayDevice, deviceName, StringComparison.OrdinalIgnoreCase));
                map.Children.Add(wrapper);
            }
        }

        return new Border
        {
            Child = map,
            Margin = new Thickness(0, 0, 0, 0),
        };
    }

    private FrameworkElement BuildWidgetsCard()
    {
        var text = new TextBlock
        {
            Text = "Widgets",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = DialogUi.Muted,
            Margin = new Thickness(4, 0, 0, 6),
        };
        var list = new StackPanel { Margin = new Thickness(4, 0, 4, 0) };
        var addWrap = new WrapPanel { Margin = new Thickness(4, 6, 4, 0) };

        void Paint()
        {
            // Clearing the lists destroys the button that had keyboard focus,
            // so an add or remove would drop the user at the window start.
            // Remember which widget's action was active and land on the
            // opposite action in the rebuilt card.
            string? focusId = null;
            var restoreFocus = false;
            foreach (var button in list.Children.OfType<Button>().Concat(addWrap.Children.OfType<Button>()))
            {
                if (!button.IsKeyboardFocusWithin) continue;
                restoreFocus = true;
                focusId = button.Tag as string;
            }

            list.Children.Clear();
            foreach (var id in _widgets)
            {
                var labelText = new TextBlock
                {
                    Text = WidgetSettings.Labels[id],
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = DialogUi.Text,
                };
                var remove = new TextBlock
                {
                    Text = "✕",
                    FontSize = 11,
                    Foreground = DialogUi.Muted,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 2, 0),
                };
                var row = new Border
                {
                    Background = DialogUi.Card,
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 6, 8, 6),
                    Margin = new Thickness(0, 0, 0, 6),
                    Child = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Children = { labelText, remove },
                    },
                    Cursor = Cursors.Hand,
                };
                Hover(row, DialogUi.Card, DialogUi.CardHover, () => false);
                AccessibleButton.PressScale(row);
                var widgetId = id;
                var removeButton = AccessibleButton.Wrap(row, () =>
                {
                    _widgets.Remove(widgetId);
                    Paint();
                }, $"Remove {WidgetSettings.Labels[widgetId]}");
                removeButton.Tag = widgetId;
                list.Children.Add(removeButton);
                UpdateLauncherCardVisibility();
            }

            addWrap.Children.Clear();
            foreach (var id in WidgetSettings.Known)
            {
                if (_widgets.Contains(id)) continue;
                var chip = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Background = DialogUi.CardHover,
                    BorderBrush = DialogUi.Stroke,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 4, 10, 4),
                    Margin = new Thickness(0, 0, 6, 6),
                    Child = new TextBlock
                    {
                        Text = "+ " + WidgetSettings.Labels[id],
                        FontSize = 11.5,
                        Foreground = DialogUi.Text,
                    },
                    Cursor = Cursors.Hand,
                };
                Hover(chip, DialogUi.CardHover, DialogUi.Stroke, () => false);
                AccessibleButton.PressScale(chip);
                var widgetId = id;
                var addButton = AccessibleButton.Wrap(chip, () =>
                {
                    _widgets.Add(widgetId);
                    Paint();
                }, $"Add {WidgetSettings.Labels[widgetId]}");
                addButton.Tag = widgetId;
                addWrap.Children.Add(addButton);
                UpdateLauncherCardVisibility();
            }

            if (restoreFocus)
            {
                var next = list.Children.OfType<Button>().Concat(addWrap.Children.OfType<Button>())
                    .FirstOrDefault(button => string.Equals(button.Tag as string, focusId,
                        StringComparison.OrdinalIgnoreCase))
                    ?? list.Children.OfType<Button>().FirstOrDefault()
                    ?? addWrap.Children.OfType<Button>().FirstOrDefault();
                next?.Focus();
            }
        }
        Paint();

        var scroll = new ScrollViewer
        {
            Content = list,
            MaxHeight = 170,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var stack = new StackPanel { Children = { text, scroll, addWrap } };
        return new Border
        {
            Child = stack,
            Background = DialogUi.Panel,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 10, 10, 8),
            Margin = new Thickness(4, 0, 4, 0),
        };
    }

    private void Apply()
    {
        if (_widgets.Count == 0) _widgets = new List<string>(WidgetSettings.DefaultEnabled);
        _settings.Update(s => s with
        {
            General = s.General with
            {
                Style = _style,
                OpenDirection = _openDirection,
                WeatherTemperatureUnit = _weatherTemperatureUnit,
            },
            Appearance = s.Appearance with
            {
                Theme = _theme,
                Glass = _glass,
                DefaultMiniWidget = _defaultMiniWidget,
                Display = _display,
                DisplayDeviceName = _displayDevice,
            },
            Widgets = s.Widgets with
            {
                Enabled = _widgets,
                LauncherApps = _launcherApps.Count > 0 ? _launcherApps : s.Widgets.LauncherApps,
            },
        });
        DialogResult = true;
    }
}