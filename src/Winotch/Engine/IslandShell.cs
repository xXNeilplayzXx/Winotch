using SkiaSharp;

namespace Winotch.Engine;

/// <summary>The notch itself: a spring-driven capsule that morphs between a
/// collapsed pill and an expanded panel, plus the toast stack that hangs below
/// it. Rendering is clipped to the island silhouette, so nothing can paint
/// outside the rounded shape — no window resizing, no corner artifacts.</summary>
public sealed class IslandShell
{
    private const double MiniHeight = 44;
    private const double MiniWidthMin = 150;
    private const double HudWidth = 208;

    // The transport and glance chips: the same comfortable span as the slider,
    // so the pill never looks like it is stretching to fit a track name.
    private const double TransientWidth = 208;

    // The collapsed now-playing chip: 20px rounded art, two stacked text lines
    // and a progress hairline. A fixed width stops a long track title from
    // stretching the pill across the screen — the title scrolls instead.
    private const double MediaChipWidth = 150;
    private const double MediaChipTextWidth = 112;
    private const float MediaTitleSize = 11.5f;
    private const double ExpandedWidth = 398;
    private const double ExpandedWidthHorizontal = 620;
    private const double ColumnGap = 12;
    private const double NotchTopMini = -13;
    private const double NotchTopPanel = -6;
    private const double IslandTopMini = 10;
    private const double IslandTopPanel = 12;

    /// <summary>Gap between a bottom-docked island and the bottom of the usable
    /// area. The same inset a side capsule keeps from its edge, so a docked
    /// pill does not look glued to the screen.</summary>
    private const double BottomInset = 8;

    /// <summary>Bottom of the usable area in canvas DIP, reported by the host
    /// from the monitor's work area. Positive infinity until it does.</summary>
    private double _dockBottom = double.PositiveInfinity;

    private readonly SettingsService _settings;
    private readonly ThemeService _themeService;
    // The morph runs on the reference island spring (see IslandMotion): the
    // same curve as the collapse/expand in the Dynamic Island design, so the
    // pill and the panel share one settle time.
    private readonly SecondOrderVec2 _size = new(new Vec2(MiniWidthMin, MiniHeight),
        IslandMotion.Frequency, IslandMotion.DampingRatio, 0);
    private readonly List<Toast> _toasts = new();
    private readonly List<HitButton> _buttons = new();
    // While drawing the rotated vertical pill, registered button rects are in
    // the rotated local space and are mapped back to screen coordinates.
    private SKMatrix? _buttonMap;
    // While the card stack is drawn under its scroll clip, buttons and hover
    // are confined to the visible band: a card scrolled under the header must
    // not leave an invisible control there to catch the pointer.
    private SKRect? _contentClip;
    private readonly Dictionary<string, SKBitmap> _thumbs = new();
    private readonly Dictionary<string, SKBitmap> _artCache = new();

    // Data the host window feeds in.
    public MediaSnapshot? Media { get; private set; }
    public BatteryInfo Battery { get; private set; } = new(100, false);
    public IReadOnlyList<ClipboardEntry> ClipboardItems { get; private set; } = Array.Empty<ClipboardEntry>();
    public IReadOnlyList<InboxNotification> InboxItems { get; private set; } = Array.Empty<InboxNotification>();
    public FocusTimerState Focus { get; private set; } = FocusTimerState.Stopped;
    public FocusTimerSettings FocusPreset { get; private set; } =
        new(TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5), false);
    public WeatherSnapshot? Weather { get; private set; }
    public string RainStatus { get; private set; } = "";
    public DateTimeOffset? RainStartsAtUtc { get; private set; }
    public SystemStatsSnapshot SystemStats { get; private set; } = new(0, 0, 0, 0);
    public CallState? Call { get; private set; }
    public bool MicrophoneActive { get; private set; }
    public bool CameraActive { get; private set; }

    // Actions the host window wires up.
    public event Action? OpenSettingsRequested;
    public event Action? QuitRequested;
    public event Action? HideRequested;
    public event Action? RestartRequested;
    public event Action? MediaPrevRequested;
    public event Action? MediaPlayPauseRequested;
    public event Action? MediaNextRequested;
    public event Action<double>? MediaSeekRequested;
    public event Action? VolumeDragStarted;
    public event Action? VolumeDragEnded;
    public event Action<float>? VolumeChangedRequested;
    public event Action? VolumeMuteRequested;
    public event Action<long>? CopyClipboardEntryRequested;
    public event Action<long>? DeleteClipboardEntryRequested;
    public event Action? ClearClipboardRequested;
    public event Action<string>? MarkInboxReadRequested;
    public event Action? ClearInboxRequested;
    public event Action? NotesEditRequested;
    public event Action? CalendarEditRequested;
    public event Action? CalendarSourceEditRequested;
    public event Action<string>? QuickActionRequested;
    public event Action<FocusTimerState>? FocusStateChangedRequested;
    public event Action? WeatherEditRequested;
    public event Action? FocusCustomRequested;
    public event Action? LauncherEditRequested;
    public event Action? SystemMetricsEditRequested;
    // Clock, now playing and clipboard have no other settings, so their ⚙
    // opens the per-card size dialog for that widget.
    public event Action<string>? CardSizeEditRequested;
    public event Action<LauncherApp>? LaunchAppRequested;

    // Live geometry.
    public double CanvasWidth { get; private set; }
    public double CanvasHeight { get; private set; }

    /// <summary>True when the pill should hug the left or right edge as a
    /// rotated vertical capsule instead of hanging horizontally at the top.</summary>
    private string _monitorDeviceName = "";
    private ShellTheme _resolvedTheme = ShellTheme.Dark;
    private bool _quickQuietMode;

    // Monitor-profile resolution builds a new settings record, and CurrentSettings
    // is read dozens of times per frame. Cache the resolved record until the
    // settings store hands out a different source (settings records are
    // immutable, so reference equality is the revision) or the monitor changes.
    private WinotchSettings? _resolvedSettings;
    private WinotchSettings? _resolvedSettingsSource;
    private string? _resolvedSettingsDevice;
    private bool _disposed;
    private bool _viewGeometryDirty;

    public WinotchSettings CurrentSettings
    {
        get
        {
            var source = _settings.Current;
            if (_resolvedSettings is not null &&
                ReferenceEquals(_resolvedSettingsSource, source) &&
                string.Equals(_resolvedSettingsDevice, _monitorDeviceName, StringComparison.Ordinal))
            {
                return _resolvedSettings;
            }
            _resolvedSettingsSource = source;
            _resolvedSettingsDevice = _monitorDeviceName;
            _resolvedSettings = MonitorProfileStore.Resolve(source, _monitorDeviceName);
            return _resolvedSettings;
        }
    }

    public void SetMonitorDeviceName(string deviceName)
    {
        if (string.Equals(_monitorDeviceName, deviceName, StringComparison.OrdinalIgnoreCase)) return;
        _monitorDeviceName = deviceName;
        var appearance = CurrentSettings.Appearance;
        OffsetX = appearance.OffsetX;
        OffsetY = appearance.OffsetY;
        ApplyTheme();
    }

    public void RefreshSettings()
    {
        var appearance = CurrentSettings.Appearance;
        OffsetX = appearance.OffsetX;
        OffsetY = appearance.OffsetY;
        ApplyTheme();
    }

    private void UpdateSettings(Func<WinotchSettings, WinotchSettings> change)
    {
        if (!CurrentSettings.Appearance.UseMonitorProfiles || string.IsNullOrWhiteSpace(_monitorDeviceName))
        {
            _settings.Update(change);
            return;
        }

        _settings.Update(current =>
        {
            var effective = MonitorProfileStore.Resolve(current, _monitorDeviceName);
            var updated = change(effective);
            return MonitorProfileStore.Save(current, _monitorDeviceName, updated with
            {
                Appearance = updated.Appearance with { UseMonitorProfiles = true },
            });
        });
    }

    /// <summary>Side mode: the sliced edge that rotates the pill vertical and
    /// slides a panel out beside it. Top and Bottom are both horizontal.</summary>
    private bool Vertical => CurrentSettings.General.Edge is PillEdge.Left or PillEdge.Right;

    /// <summary>Docked to the bottom of the screen: the pill rests above the
    /// lower edge and the panel grows upward, so everything that hangs off the
    /// island has to mirror.</summary>
    private bool BottomEdge => CurrentSettings.General.Edge == PillEdge.Bottom;

    /// <summary>True when the notch wears the high-gloss glass skin — see
    /// <see cref="AppearanceSettings.UsesGlossySkin"/>.</summary>
    private bool GlossySkin => CurrentSettings.Appearance.UsesGlossySkin;

    /// <summary>The glass material for the palette and accent resolved this
    /// frame.</summary>
    private GlassPalette Glass =>
        GlassPalette.For(_resolvedTheme.IsLight).WithAccent(_resolvedTheme.Accent);
    private double _x, _y, _w, _h;
    private double _cursorX, _cursorY;
    private bool _wantExpanded;
    private double _blend;
    private bool _paused;
    private bool _addMenuOpen;
    private bool _contextMenuOpen;
    // Wheel scroll for the expanded card stack. The panel is capped to the
    // work area, so cards past that point live in this offset instead of being
    // clipped away; the paint, hit rects and indicator all read the same value.
    private double _panelScroll;
    private double _panelScrollTarget;
    // Where inside the thumb the grab started, so dragging it does not make the
    // stack jump on the press.
    private double _panelScrollGrab;
    // A scrollbar grab holds the panel open even when the pointer leaves the
    // hover pad: the channel sits right on the panel's edge.
    private bool _panelScrollDragging;

    /// <summary>Seconds since the island menu opened. The menu scales up from
    /// the pill (its trigger) rather than appearing as a finished rectangle.
    /// 130ms is short enough that a right-click still feels instant.</summary>
    private double _contextMenuAge;
    private const double MenuOpenSeconds = 0.13;

    /// <summary>The right-click menu's rows, built once. The height the clamp,
    /// the hit test and the paint all use is derived from this array, so a row
    /// cannot silently sit outside the clickable region.</summary>
    private readonly (string Label, Action Action, bool Danger)[] _contextMenuItems;

    /// <summary>The LED's tooltip waits before it shows, so brushing the dot on
    /// the way somewhere else does not flash a label. Once shown it stays for as
    /// long as the pointer does — the delay is only about accidental activation.</summary>
    private bool _ledHovered;
    private DateTime _ledHoverAt;
    private SKPoint? _ledCenter;
    // The dot is exempt from hover-to-expand (see UpdateGeometry), so a short
    // dwell is safe again: it cannot be covered by the panel while the pointer
    // stays on it. 180ms avoids a flash when the pointer merely crosses it.
    private const double LedTooltipDelay = 0.18;
    private const double LedTooltipFade = 0.12;
    private double _contextMenuX, _contextMenuY;

    /// <summary>The right-click menu's size. The clamp that keeps it on screen,
    /// the hit test that keeps it clickable and its own drawing all read these —
    /// three numbers that used to be three separate literals.</summary>
    private const double ContextMenuWidth = 168, ContextMenuRowHeight = 34;
    private double ContextMenuHeight => ContextMenuRowHeight * _contextMenuItems.Length + 10;
    private bool _dataDirty = true;
    private DateTimeOffset _mediaAt = DateTimeOffset.UtcNow;
    // Now-playing chip: the pause grace, plus the title marquee for a track
    // whose name is wider than the chip.
    private DateTimeOffset? _mediaPausedAt;
    private bool _mediaMarquee;
    private double _mediaMarqueeOffset;
    private string? _mediaMarqueeText;
    // Seek-drag state: a preview ratio while dragging, plus a short-lived
    // position override so the playhead stays put until SMTC's next poll.
    private float? _seekPreview;
    private double? _seekOverride;
    private DateTimeOffset _seekOverrideAt;
    private float? _volumePreview;
    private SKRect _mediaTimelineRect;
    private SKRect _mediaTimelineRectScreen;
    private SKRect _mediaVolumeRect;
    private SKRect _mediaVolumeRectScreen;
    private bool _mediaSeekEnabled;
    private float _mediaVolumeLevel = 1f;
    private bool _mediaVolumeMuted;
    private bool _mediaVolumeAvailable;

    // Everything that takes the collapsed pill over instead of letting it draw
    // its usual row: drag mode's Done / Reset chips, the volume / brightness
    // slider, and the transport and glance chips. One stack for all of them —
    // see PillFaceStack for which one wins.
    private readonly PillFaceStack _faces = new();

    // Marquee state for a custom idle text wider than the pill.
    private bool _idleMarquee;
    private double _marqueeOffset;
    private string? _marqueeText;

    // The collapsed row is asked for several times per frame (target size,
    // paint, hit testing). Its measurements are pure for a frame, so build it
    // once and invalidate on data changes; rebuilding it four times was pure
    // waste on every tick.
    private List<MiniItem>? _miniRow;
    private bool _miniRowFresh;

    // Reorder animation: card id -> (from top, to top, started at).
    private readonly Dictionary<string, (float From, float To, DateTime At)> _cardAnim = new();
    private string? _arrowFlashId;
    private int _arrowFlashDir;
    private DateTime _arrowFlashAt;

    // Per-card hover chrome. Each card's management controls live in the same
    // slot as its quiet status line, and only one card can be under the pointer,
    // so this is a single lit id plus a fade rather than a per-card map. A panel
    // of eleven cards would otherwise carry forty-four permanent grey glyphs,
    // all of them sitting where the eye goes first.
    private string? _cardChromeHover;
    private string? _cardChromeLit;
    private double _cardChromeAlpha;

    // Card sheen is the same top-to-bottom fade on every slip; only its colour
    // changes with the theme. Keep the gradient in unit space and scale the
    // canvas for the fill, instead of building eleven shaders and paints on
    // every repaint while the panel animates.
    private SKShader? _cardSheenShader;
    private SKPaint? _cardSheenPaint;
    private SKColor _cardSheenColor;
    private bool _cardSheenValid;

    // Card edge gradients run from a card's own top to its bottom, so a still
    // card can reuse one across frames. The cache is small and cleared with
    // the theme; the scroll and reorder paths simply miss and rebuild.
    private const int EdgeShaderCacheLimit = 32;
    private readonly Dictionary<(float Y, float H, SKColor Top, SKColor Bottom), SKShader> _edgeShaders = new();
    private SKPaint? _cardEdgePaint;

    /// <summary>How long a reorder arrow keeps its accent flash.</summary>
    private static readonly TimeSpan ArrowFlashLifetime = TimeSpan.FromSeconds(0.4);

    /// <summary>Exponential rates for the card-controls fade — roughly 130ms in
    /// and 105ms out. Leaving is quicker: a lingering ghost is worse than a
    /// brisk exit.</summary>
    private const double CardChromeInRate = 26;
    private const double CardChromeOutRate = 32;

    /// <summary>Drag-position offset (DIPs) from the monitor's top-center,
    /// applied to the collapsed pill and panel. Persisted by the host.</summary>
    public double OffsetX { get; private set; }
    public double OffsetY { get; private set; }

    /// <summary>True while the user is dragging the pill; suppresses hover
    /// expansion so the island does not pop open mid-drag.</summary>
    public bool Dragging { get; set; }

    /// <summary>True while drag mode is active (entered from Settings): the
    /// pill shows Done / Reset buttons and can be moved even with
    /// Drag-to-move off.</summary>
    public bool DragMode => _faces.Find<DragFace>() is not null;

    public void EnterDragMode()
    {
        _faces.Add(new DragFace(DragModeSpan()));
        MarkDataDirty();
    }

    public void ExitDragMode()
    {
        _faces.Remove(PillFaceKind.Drag);
        MarkDataDirty();
    }

    /// <summary>True while something other than the normal row owns the pill:
    /// the level slider, a transport or glance chip, or drag mode.</summary>
    public bool FaceActive => _faces.Live is not null;

    /// <summary>Show a level on the pill — every volume keypress, and every
    /// brightness change the mirror notices. A live slider is refreshed rather
    /// than restarted, so holding a key slides the bar instead of flickering
    /// it, and the fill eases from wherever the bar already was.</summary>
    public void ShowHud(HudSpec spec)
    {
        if (_paused) return;
        if (_faces.Find<LevelFace>() is { Expired: false } live)
        {
            live.Hud.Refresh(spec);
            _faces.Touch(live);
        }
        else
        {
            _faces.Add(new LevelFace(new Hud(spec), HudWidth));
        }
        MarkDataDirty();
    }

    /// <summary>Show a media keypress on the pill. Named for the key that was
    /// pressed, not for a playback state: the key is handled by whatever app
    /// owns the session and Winotch only learns the new state on the next poll,
    /// so the chip says what you did, never something it cannot know yet.</summary>
    public void ShowTransport(MediaKeyAction action)
    {
        if (_paused || Media is null) return;
        var playing = Media is { Playing: true };
        _faces.Add(new TransportFace(
            new TransportSpec(action, MediaKeys.Glyph(action, playing), MediaKeys.Label(action)),
            TransientWidth));
        MarkDataDirty();
    }

    /// <summary>Show a glance chip — the pill-sized version of a toast, for the
    /// status changes that want awareness rather than attention.</summary>
    public void ShowGlance(GlanceSpec spec)
    {
        if (_paused) return;
        _faces.Add(new GlanceFace(spec, TransientWidth));
        MarkDataDirty();
    }

    /// <summary>Width of the drag-mode Done / Reset chips, in the same math the
    /// drawing uses so the pill is exactly as wide as the pair needs.</summary>
    private static double DragModeSpan() =>
        14 + TextKit.Measure("Done", 11f, TextKit.Semibold) + 24
        + 10 + TextKit.Measure("Reset", 11f, TextKit.Semibold) + 24 + 14;

    /// <summary>Persist the current offset (Confirm, or after a plain drag).</summary>
    private void PersistOffset() =>
        UpdateSettings(s => s with
        {
            Appearance = s.Appearance with { OffsetX = OffsetX, OffsetY = OffsetY },
        });

    private void ResetDragPosition()
    {
        OffsetX = 0;
        OffsetY = 0;
        MarkDataDirty();
    }

    public IslandShell(SettingsService settings, ThemeService themeService)
    {
        _settings = settings;
        _themeService = themeService;
        OffsetX = settings.Current.Appearance.OffsetX;
        OffsetY = settings.Current.Appearance.OffsetY;
        _contextMenuItems =
        [
            ("Hide Winotch", () => { CloseContextMenu(); HideRequested?.Invoke(); }, false),
            ("Restart Winotch", () => { CloseContextMenu(); RestartRequested?.Invoke(); }, false),
            ("Close Winotch", () => { CloseContextMenu(); QuitRequested?.Invoke(); }, true),
        ];
    }

    public bool Paused
    {
        get => _paused;
        set
        {
            _paused = value;
            _wantExpanded = false;
            _blend = 0;
            _addMenuOpen = false;
            MarkDataDirty();
        }
    }

    public bool AnyHoverButton { get; private set; }

    /// <summary>True when the point is over the collapsed pill (plus a small
    /// margin) — the drag grab zone. Expanded panels are never draggable.</summary>
    public bool IsCollapsedPillAt(double xDip, double yDip)
    {
        if (_paused || _blend > 0.5) return false;
        const double m = 6;
        var rect = new SKRect((float)(_x - m), (float)(_y - m),
            (float)(_x + _w + m), (float)(_y + _h + m));
        return rect.Contains(new SKPoint((float)xDip, (float)yDip));
    }

    /// <summary>Move the island by an explicit offset (during drag, and as the
    /// persisted resting position).</summary>
    public void SetOffset(double x, double y)
    {
        // A vertical pill is pinned to its edge; only the along-edge offset
        // is free (dragging sideways is ignored so it can't leave the side).
        if (Vertical) x = 0;
        OffsetX = x;
        OffsetY = y;
        MarkDataDirty();
    }

    /// <summary>Open the right-click island menu (Hide / Restart / Close) at a
    /// point, clamped to stay on screen.</summary>
    public void OpenContextMenu(double xDip, double yDip)
    {
        _contextMenuX = Math.Clamp(xDip, 4, Math.Max(4, CanvasWidth - ContextMenuWidth - 4));
        _contextMenuY = Math.Clamp(yDip, 4, Math.Max(4, CanvasHeight - ContextMenuHeight - 4));
        _contextMenuOpen = true;
        _contextMenuAge = 0;
        _addMenuOpen = false;
        MarkDataDirty();
    }

    public bool ContextMenuOpen => _contextMenuOpen;

    private void CloseContextMenu()
    {
        _contextMenuOpen = false;
        _contextMenuAge = 0;
        MarkDataDirty();
    }

    /// <summary>Re-resolve the palette from the theme service and request a
    /// repaint (theme/accent/Windows-appearance changes).</summary>
    public void ApplyTheme()
    {
        if (_disposed) return;
        _resolvedTheme = _themeService.Resolve(CurrentSettings);
        ShellUi.Theme = _resolvedTheme;
        _clipboardHintLines = null;
        _clipboardHintLinesWidth = -1;
        // The cached gradients hold the previous palette's colours. Release
        // them now rather than leaving a palette's worth of shaders alive
        // until the cache happens to fill.
        ReleaseGradients();
        MarkDataDirty();
    }

    /// <summary>Release the cached card gradients. Called when the palette
    /// changes and when the shell closes; one owner keeps the two entry points
    /// from drifting.</summary>
    private void ReleaseGradients()
    {
        _cardSheenPaint?.Dispose();
        _cardSheenPaint = null;
        _cardSheenShader?.Dispose();
        _cardSheenShader = null;
        _cardSheenValid = false;
        _cardEdgePaint?.Dispose();
        _cardEdgePaint = null;
        foreach (var shader in _edgeShaders.Values) shader.Dispose();
        _edgeShaders.Clear();
    }

    /// <summary>Release the native paint state the shell caches between
    /// frames. The overlay window calls this on close; a discarded shell would
    /// otherwise leave its shaders to the finalizer.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseGradients();
    }

    // ------------------------------------------------- idle-paint state
    // The overlay only repaints when one of these is true; a collapsed idle
    // notch otherwise costs ~nothing instead of a full Skia redraw per frame.

    public bool IsExpanded => _blend > 0.5;
    private bool _sizeAnimating;

    public bool Animating =>
        _blend is > 0.001 and < 0.999 ||
        _sizeAnimating ||
        _idleMarquee ||
        // The menu scales in from its trigger and the LED tooltip waits out its
        // dwell; both need frames while they settle, then stop.
        (_contextMenuOpen && _contextMenuAge < MenuOpenSeconds) ||
        (_ledHovered && _ledCenter is not null &&
            (DateTime.UtcNow - _ledHoverAt).TotalSeconds <
                LedTooltipDelay + LedTooltipFade + 0.06) ||
        // A live face (slider, transport chip, glance) fades and slides, so it
        // needs frames until the pill falls back to the row.
        _faces.NeedsLiveUpdates ||
        // Only while collapsed: an expanded panel isn't drawing the chip.
        (_mediaMarquee && _blend < 0.5) ||
        _cardAnim.Count > 0 ||
        // Bounded by the flash's own lifetime: a stale id here pinned the
        // overlay at 60fps for the rest of the session.
        (_arrowFlashId is not null && DateTime.UtcNow - _arrowFlashAt < ArrowFlashLifetime) ||
        // The card controls fade in under the pointer; that fade needs frames.
        (_cardChromeLit is not null && _cardChromeAlpha is > 0.001 and < 0.999) ||
        // The card stack is still easing toward its wheel target.
        Math.Abs(_panelScrollTarget - _panelScroll) > 0.25;
    public bool ToastsActive => _toasts.Count > 0;

    /// <summary>True when something on screen changes every second with no
    /// hover — lets the host skip per-second repaints of an idle expanded
    /// panel (its clock only needs per-minute updates).</summary>
    public bool NeedsLiveUpdates => Media is { Playing: true } || Focus.IsActive;

    /// <summary>True when the cursor sits over (or within hover range of) the
    /// island, so hover expansion reacts immediately.</summary>
    public bool NearCursor(double x, double y)
    {
        var margin = IsExpanded ? 8 : 12;
        return x >= _x - margin && x <= _x + _w + margin &&
               y >= _y - margin && y <= _y + _h + margin;
    }

    public bool ConsumeDataDirty()
    {
        var dirty = _dataDirty;
        _dataDirty = false;
        return dirty;
    }

    /// <summary>Request a repaint without claiming any data changed — for
    /// animation steps (scrolling, crossfades) that move pixels but cannot
    /// change the mini row's measurements.</summary>
    private void MarkPaintDirty() => _dataDirty = true;

    private void MarkDataDirty()
    {
        MarkPaintDirty();
        // A data change can change the row's chips or width. Invalidate here
        // as well as at the top of Tick so a repaint between ticks cannot
        // reuse a row that no longer matches the pill.
        _miniRowFresh = false;
    }

    // -------------------------------------------------------------- data set

    public void SetCanvas(double widthDip, double heightDip)
    {
        CanvasWidth = widthDip;
        CanvasHeight = heightDip;
        // The row's clamped width and marquee decision depend on the canvas;
        // a resize repaint before the next Tick must not reuse the old one.
        // Geometry also has to re-seat under the stationary pointer.
        _miniRowFresh = false;
        _viewGeometryDirty = true;
    }

    /// <summary>Tell the shell where the usable screen ends vertically, so a
    /// bottom-docked island rests above the taskbar instead of behind it. Falls
    /// back to the screen bottom when the host has nothing to report or the
    /// value belongs to a monitor this canvas no longer covers.</summary>
    public void SetDockBottom(double dip)
    {
        _dockBottom = dip;
    }

    private double DockBottom =>
        _dockBottom > 1 && _dockBottom <= CanvasHeight ? _dockBottom : CanvasHeight;

    /// <summary>Where the island's top edge hangs from: the notch style tucks its
    /// cap above the screen edge, the island style floats just below it, and a
    /// bottom-docked pill mirrors that inset around the work-area edge. Shared by
    /// the morph target and the hover trigger so the two cannot drift apart.</summary>
    private double DockedTop(bool expanded, double height, WinotchSettings settings)
    {
        if (BottomEdge) return DockBottom - height - BottomInset;
        var notch = settings.General.Style == NotchStyle.Notch;
        return expanded
            ? (notch ? NotchTopPanel : IslandTopPanel)
            : (notch ? NotchTopMini : IslandTopMini);
    }

    public void SetCursor(double xDip, double yDip)
    {
        // The pointer in window space, kept apart from the drawing cursor: a
        // control block is drawn inside its own transform and remaps _cursorX for
        // its own hover, but the pointer itself has to stay where the mouse is.
        _pointerX = xDip;
        _pointerY = yDip;
        _cursorX = xDip;
        _cursorY = yDip;

        // The LED is the one control with a dwell-delayed tooltip. Track the
        // entry time here (the pointer is authoritative) and let the frame loop
        // repaint until it has faded in — never on the move itself.
        var overLed = OverLed(xDip, yDip);
        if (overLed && !_ledHovered)
        {
            _ledHovered = true;
            _ledHoverAt = DateTime.UtcNow;
            MarkPaintDirty();
        }
        else if (!overLed && _ledHovered)
        {
            // Leaving has to repaint too: the tooltip is part of the frame, so
            // without this it would stay on screen until something else drew.
            _ledHovered = false;
            MarkPaintDirty();
        }

        UpdateCardChrome(xDip, yDip);
    }

    /// <summary>Notice which widget card the pointer is on. The card repaints
    /// from its new state on the next frame (the fade is driven by Tick), and
    /// entering a card resets the fade so the cluster grows out of that card
    /// instead of sliding over from the last one.</summary>
    private void UpdateCardChrome(double x, double y)
    {
        var hovered = WidgetCardAt(x, y);
        if (string.Equals(hovered, _cardChromeHover, StringComparison.Ordinal)) return;
        _cardChromeHover = hovered;
        if (hovered is not null)
        {
            _cardChromeLit = hovered;
            _cardChromeAlpha = 0;
        }
        // Hover is paint state only; the mini row's measurements cannot change.
        MarkPaintDirty();
    }

    /// <summary>Ease the lit card's controls in or out. Leaving keeps the lit id
    /// until the fade finishes, so the cluster dissolves instead of blinking
    /// off the moment the pointer crosses the card's edge.</summary>
    private void TickCardChrome(double deltaTime)
    {
        // Retire the reorder flash here so nothing downstream keeps reading a
        // flash that is no longer on screen.
        if (_arrowFlashId is not null && DateTime.UtcNow - _arrowFlashAt >= ArrowFlashLifetime)
        {
            _arrowFlashId = null;
        }
        if (_cardChromeLit is null) return;
        var target = string.Equals(_cardChromeHover, _cardChromeLit, StringComparison.Ordinal) ? 1.0 : 0.0;
        // Leaving is quicker than arriving: the panel is answering the pointer
        // moving on, and a lingering ghost is worse than a brisk exit.
        var rate = target > _cardChromeAlpha ? CardChromeInRate : CardChromeOutRate;
        _cardChromeAlpha += (target - _cardChromeAlpha) * Math.Min(1, deltaTime * rate);
        if (Math.Abs(target - _cardChromeAlpha) < 0.01) _cardChromeAlpha = target;
        if (_cardChromeAlpha <= 0.001 && target == 0)
        {
            _cardChromeAlpha = 0;
            _cardChromeLit = null;
        }
    }

    /// <summary>Where the pointer went down, while it is still down. Controls
    /// paint their pressed state from this: feedback belongs on the press, and
    /// waiting for the release is the difference between a control and a picture
    /// of one.</summary>
    private Vec2? _pressOrigin;

    /// <summary>The pointer in window space, whatever frame is being drawn.</summary>
    private double _pointerX, _pointerY;

    /// <summary>The pressed tint, laid over whatever a control already paints.
    /// A plain black veil rather than a palette token, so "pressed" means the
    /// same thing on an accent fill, a card and a chip in either theme.</summary>
    private static readonly Col PressVeil = new(0, 0, 0, 30);

    /// <summary>Begin a press at a point (pointer-down, before the click is known).</summary>
    public void PointerDown(double xDip, double yDip)
    {
        _pressOrigin = new Vec2(xDip, yDip);
        MarkDataDirty();
    }

    /// <summary>End a press — whether it committed or was cancelled.</summary>
    public void PointerUp()
    {
        if (_pressOrigin is null) return;
        _pressOrigin = null;
        MarkDataDirty();
    }

    /// <summary>True when the press began inside this control and the pointer is
    /// still on it. Requiring both means a press that started elsewhere never
    /// lights a control it happens to pass over, and slipping off cancels it the
    /// way a button would. Bounds arrive in the drawing frame's coordinates, so
    /// they are mapped out through the same matrix the hit tests use — otherwise
    /// the state is wrong on scaled cards and the rotated side pill.</summary>
    private bool IsPressed(SKRect bounds)
    {
        if (_pressOrigin is not { } origin) return false;
        var screen = ScreenRect(bounds);
        return screen.Contains(new SKPoint((float)origin.X, (float)origin.Y)) &&
               screen.Contains(new SKPoint((float)_pointerX, (float)_pointerY));
    }

    public void SetMedia(MediaSnapshot? media)
    {
        // Note when playback stops: the chip lingers briefly afterwards so the
        // paused state is actually visible, then the pill goes back to the clock.
        if (Media is { Playing: true } && media is { Playing: false })
        {
            _mediaPausedAt = DateTimeOffset.UtcNow;
        }
        else if (media is null || media.Playing)
        {
            _mediaPausedAt = null;
        }

        Media = media;
        _mediaAt = DateTimeOffset.UtcNow;
        UpdateMediaMarquee();
        MarkDataDirty();
    }

    /// <summary>Decide whether the chip's title scrolls. Only a *playing*
    /// track scrolls — a paused one sits still so the pill can stop
    /// repainting — and the decision is made per track, not per frame.</summary>
    private void UpdateMediaMarquee()
    {
        var title = Media is { Playing: true } media ? media.Title : "";
        if (title.Length == 0)
        {
            _mediaMarquee = false;
            _mediaMarqueeText = null;
            _mediaMarqueeOffset = 0;
            return;
        }
        if (string.Equals(_mediaMarqueeText, title, StringComparison.Ordinal)) return;

        _mediaMarqueeText = title;
        _mediaMarqueeOffset = 0;
        _mediaMarquee = MediaChip.ShouldScroll(playing: true,
            TextKit.Measure(title, MediaTitleSize, TextKit.Semibold), MediaChipTextWidth);
    }

    /// <summary>A live call takes the strip over, so the media chip yields.</summary>
    private bool CallTakesStrip(WinotchSettings settings) =>
        Call is { OnCall: true } && settings.Features.ShowCallsOnPill;

    /// <summary>True while the now-playing chip occupies the collapsed pill —
    /// a live call takes the strip over, and the chip can be switched off.</summary>
    public bool MediaChipActive
    {
        get
        {
            var settings = CurrentSettings;
            return !CallTakesStrip(settings) && MediaChip.Visible(
                settings.Features.ShowMediaOnPill,
                hasTrack: Media is not null,
                playing: Media is { Playing: true },
                _mediaPausedAt,
                DateTimeOffset.UtcNow);
        }
    }

    /// <summary>True when the chip is showing a *playing* track, so the
    /// progress hairline needs a per-second repaint (the same cadence the
    /// expanded card already uses).</summary>
    public bool MediaProgressLive => Media is { Playing: true } && MediaChipActive;

    public void SetBattery(BatteryInfo battery)
    {
        Battery = battery;
        MarkDataDirty();
    }

    public void SetVolume(float level01, bool muted, bool available)
    {
        _mediaVolumeLevel = level01;
        _mediaVolumeMuted = muted;
        _mediaVolumeAvailable = available;
        MarkDataDirty();
    }

    public void SetFocus(FocusTimerState focus)
    {
        Focus = focus;
        MarkDataDirty();
    }

    public void SetWeather(WeatherSnapshot? weather)
    {
        Weather = weather;
        RainStatus = weather?.RainStatus ?? "";
        RainStartsAtUtc = weather?.RainStartsAtUtc;
        MarkDataDirty();
    }

    public void SetSystemStats(SystemStatsSnapshot stats)
    {
        SystemStats = stats;
        MarkDataDirty();
    }

    public void SetCall(CallState? call)
    {
        Call = call;
        MarkDataDirty();
    }

    public void SetPrivacy(bool microphoneActive, bool cameraActive)
    {
        MicrophoneActive = microphoneActive;
        CameraActive = cameraActive;
        MarkDataDirty();
    }

    public void SetClipboard(IReadOnlyList<ClipboardEntry> items)
    {
        ClipboardItems = items;
        _thumbs.Clear();
        MarkDataDirty();
    }

    public void SetInbox(IReadOnlyList<InboxNotification> items)
    {
        InboxItems = items;
        MarkDataDirty();
    }

    public void SetQuietMode(bool enabled)
    {
        _quickQuietMode = enabled;
        MarkDataDirty();
    }

    public void ToggleQuickQuietMode()
    {
        _quickQuietMode = !_quickQuietMode;
        QuickActionRequested?.Invoke("quiet");
        MarkDataDirty();
    }

    public void ExecuteQuickAction(string actionId)
    {
        if (actionId == "inbox")
        {
            UpdateSettings(s => s.Widgets.Enabled.Contains("inbox") ? s : s with
            {
                Widgets = s.Widgets with { Enabled = s.Widgets.Enabled.Append("inbox").ToList() },
            });
            _wantExpanded = true;
            MarkDataDirty();
            return;
        }
        QuickActionRequested?.Invoke(actionId);
    }

    public void ShowToast(ToastSpec spec)
    {
        _toasts.Add(new Toast(spec));
        if (_toasts.Count > 4) _toasts.RemoveAt(0);
        MarkDataDirty();
    }

    public void ShowStatusToast(PriorityStatusAlert alert) =>
        ShowToast(new ToastSpec(alert.Icon, alert.Title, alert.Body,
            alert.ShowsChargingFlourish ? 4.2 : 4.8,
            alert.BatteryPercent, alert.ShowsChargingFlourish));

    // ---------------------------------------------------------------- tick

    public void Tick(double deltaTime)
    {
        _miniRowFresh = false;
        // Geometry can slide a card under a stationary pointer. Refresh the
        // lit card on every frame the view moves, including the frame the
        // spring settles, then stop so an idle panel does no layout work.
        var lastX = _x;
        var lastY = _y;
        var wasViewMoving = _viewGeometryDirty ||
                            _sizeAnimating ||
                            _blend is > 0.001 and < 0.999 ||
                            _cardAnim.Count > 0 ||
                            _panelScroll != _panelScrollTarget;
        if (_paused)
        {
            _toasts.Clear();
            _faces.Clear();
            return;
        }


        for (var i = _toasts.Count - 1; i >= 0; i--)
        {
            _toasts[i].Tick(deltaTime);
            if (_toasts[i].Expired) _toasts.RemoveAt(i);
        }

        // Faces tick themselves and drop out when their fade is done; repaint
        // through the fade, and once more on the frame the last one leaves, so
        // the pill settles back into its normal content.
        var hadFaces = _faces.Any;
        _faces.Tick(deltaTime);
        if (hadFaces || _faces.Any) MarkDataDirty();

        if (_idleMarquee)
        {
            _marqueeOffset += deltaTime * 42;
        }

        if (_mediaMarquee)
        {
            _mediaMarqueeOffset += deltaTime * 30;
        }

        // A stopped track keeps its chip for a moment, then the pill reverts.
        if (_mediaPausedAt is { } pausedAt && Media is { Playing: false } &&
            !MediaChip.WithinPauseGrace(pausedAt, DateTimeOffset.UtcNow))
        {
            _mediaPausedAt = null;
            MarkDataDirty();
        }

        // Opening is the entrance and gets the softer constant; closing is the
        // system answering the pointer leaving, so it settles faster. Asymmetric
        // rates are what keep a hover in-and-out from feeling glued.
        var targetBlend = _wantExpanded ? 1.0 : 0.0;
        var blendRate = targetBlend > _blend ? 18 : 26;
        _blend += (targetBlend - _blend) * Math.Min(1, deltaTime * blendRate);
        if (_contextMenuOpen) _contextMenuAge += deltaTime;
        if (_blend < 0.002) _blend = 0;
        if (_blend > 0.998) _blend = 1;

        TickCardChrome(deltaTime);
        UpdateGeometry(deltaTime);

        // Scroll eases to its target so the stack glides instead of jumping a
        // whole card, and hover follows the pixels while it moves.
        if (Math.Abs(_panelScrollTarget - _panelScroll) > 0.25)
        {
            _panelScroll += (_panelScrollTarget - _panelScroll) * Math.Min(1, deltaTime * 20);
            MarkPaintDirty();
        }
        else if (_panelScroll != _panelScrollTarget)
        {
            _panelScroll = _panelScrollTarget;
            MarkPaintDirty();
        }
        // Fully closed: the next open starts at the top of the stack.
        if (_blend < 0.05 && (_panelScroll != 0 || _panelScrollTarget != 0 || _panelScrollDragging))
        {
            _panelScroll = 0;
            _panelScrollTarget = 0;
            _panelScrollDragging = false;
        }

        var viewMoving = _viewGeometryDirty ||
                         Math.Abs(_x - lastX) > 0.01 ||
                         Math.Abs(_y - lastY) > 0.01 ||
                         _sizeAnimating ||
                         _blend is > 0.001 and < 0.999 ||
                         _cardAnim.Count > 0 ||
                         _panelScroll != _panelScrollTarget;
        if (wasViewMoving || viewMoving) UpdateCardChrome(_pointerX, _pointerY);
        _viewGeometryDirty = false;
    }

    private void OnPhaseComplete(FocusTimerCompletion completion)
    {
        if (completion.Kind == FocusTimerCompletionKind.FocusComplete)
        {
            ShowToast(new ToastSpec("", "Focus complete", $"Nice — take a {MinutesText(completion.NextPhaseDuration)} break.", 5.5));
        }
        else if (completion.Kind == FocusTimerCompletionKind.BreakComplete)
        {
            var text = Focus.AutoCycle ? "Break over — back to focus." : "Break over — timer stopped.";
            ShowToast(new ToastSpec("", "Break over", text, 5.5));
        }
    }

    private static string MinutesText(TimeSpan duration) =>
        duration.TotalMinutes >= 60 ? $"{duration.TotalHours:0.#} h" : $"{(int)duration.TotalMinutes} min";

    /// <summary>Where a position is allowed to rest. Normally a plain clamp;
    /// while the pointer is dragging, an edge resists instead of stopping — the
    /// further out, the less it follows. A hard stop reads as frozen, resistance
    /// reads as “responsive, but there is nothing more this way”.
    /// <paramref name="dimension"/> is the size of the dragged thing along that
    /// axis, so a wide panel resists less than a narrow pill for the same
    /// overshoot.</summary>
    private double Settle(double value, double min, double max, double dimension)
    {
        if (!Dragging) return Math.Clamp(value, min, max);
        if (value < min) return min - Rubberband(min - value, dimension);
        if (value > max) return max + Rubberband(value - max, dimension);
        return value;
    }

    private static double Rubberband(double overshoot, double dimension) =>
        (overshoot * dimension * 0.55) / (Math.Max(1, dimension) + 0.55 * Math.Abs(overshoot));

    // ------------------------------------------------------------- geometry

    private void UpdateGeometry(double deltaTime)
    {
        var settings = CurrentSettings;
        var expanded = _blend > 0.5;

        var miniTarget = MiniTarget();
        var vertical = Vertical;

        // Open direction shapes both the unfold and the resting panel:
        // Vertical keeps the classic 398px single-column downward grow;
        // Horizontal blooms wide to a ~620px two-column panel from the
        // pill's center, with the height trailing so it "unfolds" outward.
        var openDirection = settings.General.OpenDirection;
        var horizontalOpen = !vertical && openDirection == ExpandDirection.Horizontal;
        var expandedW = SettledExpandedWidth(settings);
        var expandedH = ExpandedHeight(settings);
        var wTarget = expanded ? expandedW : miniTarget.Width;
        var hTarget = expanded ? expandedH : miniTarget.Height;
        if (expanded && horizontalOpen && _blend < 1)
        {
            // Width leads: give the spring the full width now and interpolate
            // the height from the mini pill up as the crossfade completes.
            hTarget = miniTarget.Height + (expandedH - miniTarget.Height) * _blend;
        }
        var target = new Vec2(wTarget, hTarget);
        var size = _size.Step(deltaTime, target);
        _w = size.X;
        _h = size.Y;
        // The spring keeps easing after _blend reaches its ends; while it is
        // still moving, the backdrop must not re-capture every frame either.
        var sizeMotion = Math.Abs(target.X - _w) + Math.Abs(target.Y - _h);
        _sizeAnimating = sizeMotion > 0.75;

        if (vertical)
        {
            // The capsule hugs the chosen side, vertically centered by default,
            // sliding along the edge (OffsetY) but never leaving the screen.
            const double inset = 8;
            var edge = settings.General.Edge;
            var capX = edge == PillEdge.Left ? inset : CanvasWidth - miniTarget.Width - inset;
            var capY = Settle((CanvasHeight - miniTarget.Height) / 2 + OffsetY,
                6, Math.Max(6, CanvasHeight - miniTarget.Height - 6),
                Math.Max(1, miniTarget.Height));
            double tx, ty;
            if (expanded)
            {
                // Slide the horizontal panel out beside the capsule — a small
                // way inward of the edge — growing downward when there's room,
                // or upward when the capsule sits too low for the panel height.
                const double gap = 10;
                if (edge == PillEdge.Left)
                {
                    tx = Math.Clamp(capX + miniTarget.Width + gap, 6, Math.Max(6, CanvasWidth - expandedW - 6));
                }
                else
                {
                    tx = Math.Clamp(capX - gap - expandedW, 6, Math.Max(6, CanvasWidth - expandedW - 6));
                }
                ty = capY + expandedH <= CanvasHeight - 6
                    ? capY
                    : Math.Max(6, capY + miniTarget.Height - expandedH);
            }
            else
            {
                tx = capX;
                ty = capY;
            }
            var k = Dragging ? 1 : Math.Min(1, deltaTime * 16);
            _x += (tx - _x) * k;
            _y += (ty - _y) * k;
        }
        else
        {
            var notch = settings.General.Style == NotchStyle.Notch;
            // The vertical anchor: a bottom-docked island is pinned by its lower
            // edge, so its top follows the animated height and the panel grows
            // upward out of the pill instead of dropping off the screen.
            var baseTop = DockedTop(expanded, _h, settings);

            // Fold the drag offset into the spring target once, instead of
            // adding it to the eased position every frame. Adding it after
            // the ease re-applied the offset on top of the previous frame's
            // value, so the pill overshot the cursor and bounced up and down
            // while dragged. With the offset in the target the ease settles
            // exactly on base + offset, and — like the vertical edge — snaps
            // 1:1 while dragging. Clamped so the island can never be pushed
            // off screen: the notch keeps its designed top-cap clip and the
            // island stays fully visible.
            var yMin = notch && !BottomEdge ? NotchTopMini : 0;
            // A docked pill is clamped to the usable area: dragging it down
            // should not park it behind the taskbar.
            var yMax = Math.Max(yMin, (BottomEdge ? DockBottom : CanvasHeight) - _h);
            var xMin = 6;
            var xMax = Math.Max(xMin, CanvasWidth - _w - 6);
            var targetY = Settle(baseTop + OffsetY, yMin, yMax, Math.Max(1, _h));
            var targetX = Settle((CanvasWidth - _w) / 2 + OffsetX, xMin, xMax, Math.Max(1, _w));
            var k = Dragging ? 1 : Math.Min(1, deltaTime * 16);
            _y += (targetY - _y) * k;
            // X is set, not eased: the width spring already animates the panel,
            // and easing the centring on top of it makes the island drift
            // sideways for a moment every time it grows.
            _x = targetX;
        }

        // Hover toggles expansion with hysteresis (suppressed while dragging
        // or while drag mode is positioning the pill).
        if (Dragging || DragMode)
        {
            _wantExpanded = false;
        }
        else
        {
            var rect = new SKRect((float)_x, (float)_y, (float)(_x + _w), (float)(_y + _h));
            var pad = expanded ? 8 : 12;
            var hoverRect = new SKRect(rect.Left - pad, rect.Top - pad, rect.Right + pad, rect.Bottom + pad);
            var cursor = new SKPoint((float)_cursorX, (float)_cursorY);
            // The pill's resting hover rect — where the collapsed pill settles
            // (from MiniTarget, live so custom sizes and drag mode apply).
            // Both the trigger and the collapse-hold key off it: gating the
            // trigger on the resting rect stops a cursor parked in a band the
            // animating pill sweeps across from re-triggering expansion
            // mid-flight (side pills' capsules slide away from the panel and
            // back, which used to loop forever), and the same geometry holds
            // the panel open over the pill's own footprint on collapse.
            var mini = miniTarget;
            double restX, restY;
            if (Vertical)
            {
                const double inset = 8;
                restX = settings.General.Edge == PillEdge.Left
                    ? inset
                    : CanvasWidth - mini.Width - inset;
                restY = Math.Clamp((CanvasHeight - mini.Height) / 2 + OffsetY,
                    6, Math.Max(6, CanvasHeight - mini.Height - 6));
            }
            else
            {
                var notch = settings.General.Style == NotchStyle.Notch;
                restX = Math.Clamp((CanvasWidth - mini.Width) / 2 + OffsetX,
                    6, Math.Max(6, CanvasWidth - mini.Width - 6));
                var yMin = notch && !BottomEdge ? NotchTopMini : 0;
                var yMax = Math.Max(yMin, (BottomEdge ? DockBottom : CanvasHeight) - mini.Height);
                restY = Math.Clamp(DockedTop(expanded: false, mini.Height, settings) + OffsetY,
                    yMin, yMax);
            }
            var restRect = new SKRect((float)(restX - 12), (float)(restY - 12),
                (float)(restX + mini.Width + 12), (float)(restY + mini.Height + 12));
            // The add menu floats below the island and can extend past its
            // bounds — keep the panel up while the cursor is over it so its
            // rows stay visible and clickable.
            var overAddMenu = _addMenuOpen && AddMenuRect().Contains(cursor);
            // The status dot is the one control whose job is to explain itself,
            // and an expanding panel would cover its tooltip before it could be
            // read. So it opts out of hover-to-expand; moving onto the pill
            // proper still opens the panel as usual.
            if (!_wantExpanded && !OverLed(cursor.X, cursor.Y) && hoverRect.Contains(cursor) &&
                restRect.Contains(cursor) && _blend < 0.5)
            {
                _wantExpanded = true;
            }
            else if (_wantExpanded && !hoverRect.Contains(cursor) && !overAddMenu && !_panelScrollDragging)
            {
                // Same reasoning as the trigger gate: the cursor may sit in
                // the gap between the resting footprint and the panel's hover
                // rect (e.g. just above the notch, or beside a side pill) —
                // hold there instead of collapsing and instantly re-expanding.
                if (!restRect.Contains(cursor))
                {
                    _wantExpanded = false;
                    _addMenuOpen = false;
                    _contextMenuOpen = false;
                }
            }
        }
    }

    private (double Width, double Height) MiniTarget()
    {
        var appearance = CurrentSettings.Appearance;
        if (_faces.Live is { } face)
        {
            // A face replaces the row outright, so the pill is exactly the span
            // it asks for — a fixed, comfortable one for a slider or a chip,
            // the Done / Reset pair for drag mode — clamped to the canvas.
            var span = Math.Min(face.Span, Vertical
                ? Math.Max(MiniHeight, CanvasHeight - 16)
                : Math.Max(MiniWidthMin, CanvasWidth - 16));
            return Vertical ? (MiniHeight, span) : (span, MiniHeight);
        }
        if (Vertical)
        {
            // Slim capsule along the edge: thickness is the pill height, the
            // length follows the row.
            double length;
            if (appearance.VerticalText)
            {
                // Upright letters: the capsule's length follows the stacked
                // characters, not the rotated row width.
                length = VerticalTextLength();
            }
            else
            {
                length = RowSpan(BuildMiniRow());
            }
            length = Math.Clamp(length, MiniHeight, Math.Max(MiniHeight, CanvasHeight - 16));
            return (MiniHeight, length);
        }
        if (appearance.CustomSize)
        {
            var h = Math.Min(appearance.Height, Math.Max(30, CanvasHeight - 8));
            // The chosen width is a floor, not a cap: a live call/media/focus
            // chip ("Discord · 12:34") must never be clipped by a size the
            // user picked before that chip existed. The pill grows only as
            // far as the row actually needs.
            var needed = RowSpan(BuildMiniRow());
            var maxW = Math.Max(150, CanvasWidth - 16);
            var w = Math.Min(Math.Max(appearance.Width, needed), maxW);
            return (w, h);
        }
        var width = Math.Clamp(RowSpan(BuildMiniRow()), MiniWidthMin, Math.Max(MiniWidthMin, CanvasWidth - 16));
        return (width, MiniHeight);
    }

    private double ExpandedHeight(WinotchSettings settings)
    {
        const double header = 16 + 46.0; // top pad + header row
        var h = header;
        if (UseColumns(settings))
        {
            // Two columns: the panel only needs to be as tall as the taller
            // one, so Horizontal mode is wider *and* shorter than stacked.
            foreach (var column in ColumnSplit(settings))
            {
                var ch = column.Sum(id => 12 + WidgetCardHeight(id, settings));
                h = Math.Max(h, header + ch);
            }
        }
        else
        {
            foreach (var id in settings.Widgets.Enabled)
            {
                h += 12 + WidgetCardHeight(id, settings);
            }
        }
        h += 12; // bottom pad
        // A docked pill has the taskbar under it: the panel has to fit between
        // the work-area edge and the top of the screen, or its top is clipped.
        var available = BottomEdge ? DockBottom - BottomInset : CanvasHeight;
        return Math.Min(h, Math.Max(120, available - 24));
    }

    /// <summary>Wheel scrolling for the expanded card stack. The panel is
    /// capped to the work area, so anything taller lives in this offset — the
    /// last cards are reachable instead of being clipped. Returns true when the
    /// panel consumed the gesture.</summary>
    public bool ScrollPanel(double deltaDip)
    {
        if (!IsExpanded || !_wantExpanded || _sizeAnimating) return false;
        // The overlay window covers the whole monitor, so only a wheel over the
        // panel itself scrolls it.
        if (_pointerX < _x || _pointerX > _x + _w ||
            _pointerY < _y || _pointerY > _y + _h) return false;
        var range = PanelScrollRange(CurrentSettings);
        if (range <= 0.5)
        {
            _panelScrollTarget = 0;
            return false;
        }
        _panelScrollTarget = Math.Clamp(_panelScrollTarget - deltaDip, 0, range);
        // A reorder slide is measured against the old offset; drop it rather
        // than let a wheel turn the animation into a jump.
        _cardAnim.Clear();
        MarkDataDirty();
        return true;
    }

    private double PanelScrollRange(WinotchSettings settings) =>
        Math.Max(0, PanelContentExtent(settings) -
            (ExpandedHeight(settings) - PanelBottomPad - PanelScrollBreathing));

    /// <summary>Whether the pointer is on the panel's scrollbar channel. The
    /// channel is wider than the hairline it paints, so it is a real target
    /// without making the indicator loud.</summary>
    public bool PanelScrollbarHit(double xDip, double yDip)
    {
        if (!IsExpanded || !_wantExpanded || _sizeAnimating) return false;
        if (PanelScrollRange(CurrentSettings) <= 0.5) return false;
        var metrics = PanelScrollMetrics(PanelContentExtent(CurrentSettings), ExpandedHeight(CurrentSettings));
        return xDip >= _x + _w - PanelScrollbarWidth && xDip <= _x + _w &&
               yDip >= metrics.Top && yDip <= metrics.Top + metrics.Height;
    }

    /// <summary>Start a scrollbar grab, remembering where on the thumb the
    /// pointer landed so the first drag frame continues from that point instead
    /// of snapping the thumb's top to the pointer.</summary>
    public void BeginPanelScrollDrag(double yDip)
    {
        if (!IsExpanded || !_wantExpanded) return;
        var range = PanelScrollRange(CurrentSettings);
        if (range <= 0.5) return;
        var metrics = PanelScrollMetrics(PanelContentExtent(CurrentSettings), ExpandedHeight(CurrentSettings));
        var thumbTop = metrics.Top + (metrics.Height - metrics.Thumb) * (_panelScroll / range);
        _panelScrollGrab = Math.Clamp(yDip - thumbTop, 0, metrics.Thumb);
        _panelScrollDragging = true;
        ScrollPanelTo(yDip);
    }

    /// <summary>Release the scrollbar grab; the hover rules resume.</summary>
    public void EndPanelScrollDrag() => _panelScrollDragging = false;

    /// <summary>Drag the scrollbar: map the pointer's Y, less its grab offset,
    /// through the thumb's travel to the stack offset. The paint, the hit
    /// channel and this mapping all read the same metrics.</summary>
    public void ScrollPanelTo(double yDip)
    {
        if (!IsExpanded || !_wantExpanded) return;
        var range = PanelScrollRange(CurrentSettings);
        if (range <= 0.5) return;
        var metrics = PanelScrollMetrics(PanelContentExtent(CurrentSettings), ExpandedHeight(CurrentSettings));
        var travel = Math.Max(1, metrics.Height - metrics.Thumb);
        _panelScrollTarget = range * Math.Clamp(
            (yDip - _panelScrollGrab - metrics.Top) / travel, 0, 1);
        // Direct manipulation: the thumb stays under the pointer while dragged
        // instead of easing behind it. The wheel keeps its glide.
        _panelScroll = _panelScrollTarget;
        _cardAnim.Clear();
        MarkDataDirty();
    }

    /// <summary>The scrollbar's track and thumb, derived from the same content
    /// and panel heights as the range. Kept in one place so the paint, the hit
    /// channel and the drag mapping cannot disagree.</summary>
    private (double Top, double Height, double Thumb) PanelScrollMetrics(
        double contentExtent, double panelHeight)
    {
        var top = _y + PanelScrollTrackTop;
        var bottom = _y + panelHeight - PanelScrollTrackInset;
        var height = Math.Max(1, bottom - top);
        var content = Math.Max(1, contentExtent - PanelFirstCardTop);
        var viewport = Math.Max(1, panelHeight - PanelContentTop - PanelBottomPad);
        // A panel caught mid-spring can be shorter than the thumb's minimum;
        // letting the thumb fill the track is the only safe clamp.
        var thumb = TrackThumbHeight(height, viewport, content);
        return (top, height, thumb);
    }

    private static double TrackThumbHeight(double trackH, double viewport, double content) =>
        trackH <= PanelScrollThumbMin
            ? trackH
            : Math.Clamp(trackH * viewport / content, PanelScrollThumbMin, trackH);

    /// <summary>How far the card stack reaches from the panel's top edge:
    /// +66 for the first card, each card's height and the 12px gaps, with no
    /// trailing gap. Mirrors PanelCards so the range cannot disagree with the
    /// paint.</summary>
    private double PanelContentExtent(WinotchSettings settings) =>
        PanelContentExtent(PanelColumns(settings));

    private static double PanelContentExtent(List<List<(string Id, float Height)>> columns)
    {
        var extent = 0.0;
        foreach (var column in columns)
        {
            if (column.Count == 0) continue;
            var bottom = (double)PanelFirstCardTop;
            for (var i = 0; i < column.Count; i++)
            {
                if (i > 0) bottom += 12;
                bottom += column[i].Height;
            }
            extent = Math.Max(extent, bottom);
        }
        return extent;
    }

    /// <summary>The stack split into its drawn columns, zero-height cards
    /// dropped. PanelCards and the scroll range both read this, so the cards
    /// that are painted are exactly the cards the range measures.</summary>
    private List<List<(string Id, float Height)>> PanelColumns(WinotchSettings settings)
    {
        if (!UseColumns(settings))
        {
            return new List<List<(string, float)>>
            {
                settings.Widgets.Enabled
                    .Where(CardVisible)
                    .Select(id => (id, (float)WidgetCardHeight(id, settings)))
                    .Where(card => card.Item2 > 0)
                    .ToList(),
            };
        }
        return ColumnSplit(settings)
            .Select(column => column
                .Select(id => (id, (float)WidgetCardHeight(id, settings)))
                .Where(card => card.Item2 > 0)
                .ToList())
            .ToList();
    }

    /// <summary>Horizontal open direction lays the cards out in two columns
    /// once at least two cards are visible — top pills (island/notch) only;
    /// side pills keep their slide-out full-width panel.</summary>
    private bool UseColumns(WinotchSettings settings) =>
        !Vertical &&
        settings.General.OpenDirection == ExpandDirection.Horizontal &&
        settings.Widgets.Enabled.Count(CardVisible) >= 2;

    /// <summary>Visibility without WidgetCardHeight — the launcher's height
    /// depends on column count, so column math must not call it back.</summary>
    private bool CardVisible(string id) => id switch
    {
        "media" => Media is not null,
        "focus" => CurrentSettings.Features.FocusTimerEnabled,
        "clipboard" => CurrentSettings.Features.ClipboardHistoryEnabled,
        "clock" or "system" or "notes" or "weather" or "launcher" or "calendar" or "actions" or "inbox" => true,
        _ => false,
    };

    /// <summary>The visible cards in drawn order, split into two columns
    /// balanced by height (order preserved; left column fills first).</summary>
    private List<List<string>> ColumnSplit(WinotchSettings settings)
    {
        var cards = settings.Widgets.Enabled
            .Where(CardVisible)
            .Select(id => new PanelLayout.PanelCard(id, WidgetCardHeight(id, settings)))
            .ToList();
        return PanelLayout.SplitColumns(cards)
            .Select(c => c.Select(card => card.Id).ToList())
            .ToList();
    }

    /// <summary>Column geometry inside the expanded panel: (left, width) per
    /// column, or a single full-width column when not using columns.</summary>
    private (float Left, float Width)[] ColumnRects(float panelLeft, float panelWidth)
    {
        const float pad = 14f;
        // Two columns only when each card can hold the focus card's ring and
        // its widest chip: an 800x600 desktop at 175% zoom keeps one.
        if (UseColumns(CurrentSettings) &&
            panelWidth >= pad * 2 + ColumnGap + (float)FocusWidgetLayout.MinimumCardWidth)
        {
            var colW = (panelWidth - pad * 2 - (float)ColumnGap) / 2;
            return new[] { (panelLeft + pad, colW), (panelLeft + pad + colW + (float)ColumnGap, colW) };
        }
        return new[] { (panelLeft + pad, panelWidth - pad * 2) };
    }

    /// <summary>The resting expanded panel width — the same math as
    /// UpdateGeometry's width target, callable from layout/height code
    /// without depending on the live animated size.</summary>
    private double SettledExpandedWidth(WinotchSettings settings) =>
        Math.Min(
            !Vertical && settings.General.OpenDirection == ExpandDirection.Horizontal
                ? ExpandedWidthHorizontal
                : ExpandedWidth,
            Math.Max(120, CanvasWidth - 16));

    /// <summary>Width a card lays out at once the panel has settled — a
    /// column half in two-column mode, else the full inner width (same math
    /// as ColumnRects). Text wrapping uses this instead of the live animated
    /// width so wrap-derived heights don't chase the unfold animation; the
    /// two agree exactly once the spring settles.</summary>
    private float CardLayoutWidth(WinotchSettings settings) =>
        ColumnRects(0, (float)SettledExpandedWidth(settings))[0].Width;

    private double WidgetCardHeight(string id, WinotchSettings settings)
    {
        var height = id switch
        {
            "clock" => 88,
            "system" => 38 + Math.Max(1, settings.Widgets.SystemMetrics.Count) * 24,
            "media" => Media is null ? 0
                : settings.General.Style == NotchStyle.Notch && settings.General.Edge == PillEdge.Top
                    ? 194
                    : 112,
            "notes" => 104,
            "weather" => 124,
            // With no apps the card only holds the hint line and the "add
            // apps" chip — reserving a full 58px tile row for them left ~46px
            // of dead space in a card that is enabled by default.
            "launcher" => settings.Widgets.LauncherApps.Count == 0
                ? 72 // hint line + the "add apps" chip (spans top+36..top+64)
                : 40 + LauncherRows(settings) * 58,
            "focus" => settings.Features.FocusTimerEnabled ? FocusWidgetLayout.CardHeight : 0,
            "clipboard" => settings.Features.ClipboardHistoryEnabled
                ? ClipboardItems.Count == 0
                    ? ClipboardEmptyHeight(settings)
                    : 68 + Math.Clamp(ClipboardItems.Count, 1, 5) * 36
                : 0,
            "calendar" => 82,
            "actions" => 38 + Math.Max(1, (int)Math.Ceiling(settings.Widgets.QuickActions.Count /
                (double)Math.Clamp((int)((CardLayoutWidth(settings) - 20) / 108), 1, 3))) * 38,
            "inbox" => InboxItems.Count == 0 ? 78 : 72 + Math.Min(4, InboxItems.Count) * 42,
            _ => 0,

        };
        return height * settings.Widgets.SizeFor(id).Factor();
    }

    private int LauncherRows(WinotchSettings settings) =>
        PanelLayout.LauncherRows(settings.Widgets.LauncherApps.Count,
            UseColumns(settings) ? 3 : 4);

    public bool IsInteractiveAt(double xDip, double yDip)
    {
        if (_paused) return false;
        var expanded = _blend > 0.5;
        var m = expanded ? 6 : 10;
        var rect = new SKRect((float)(_x - m), (float)(_y - m),
            (float)(_x + _w + m), (float)(_y + _h + m));
        if (rect.Contains(new SKPoint((float)xDip, (float)yDip))) return true;

        if (_toasts.Count > 0)
        {
            var (tx, ty, tw) = ToastAnchor();
            // The stack hangs below a top-edge island and above a docked one, so
            // the band mirrors with it. It is measured from the cards that are
            // actually there (and their arrival travel), never padded to the
            // tallest possible stack — the screen outside them has to stay
            // clickable.
            var reach = ToastStackReach();
            var near = BottomEdge ? (float)_y - 6 : ty + 6;
            var far = BottomEdge ? near - reach : near + reach;
            if (xDip >= tx - 8 && xDip <= tx + tw + 8 &&
                yDip >= Math.Min(near, far) && yDip <= Math.Max(near, far))
            {
                return true;
            }
        }
        if (_contextMenuOpen)
        {
            if (xDip >= _contextMenuX && xDip <= _contextMenuX + ContextMenuWidth &&
                yDip >= _contextMenuY && yDip <= _contextMenuY + ContextMenuHeight)
            {
                return true;
            }
        }
        // The add-widget menu floats below the island when there are few cards,
        // so its lower rows sit outside the panel rect. Without this the window
        // reports them as click-through and half the menu is dead.
        if (_addMenuOpen && AddMenuRect().Contains(new SKPoint((float)xDip, (float)yDip)))
        {
            return true;
        }
        return false;
    }

    public void Click(double xDip, double yDip)
    {
        var point = new Vec2(xDip, yDip);
        for (var i = _buttons.Count - 1; i >= 0; i--)
        {
            if (_buttons[i].Contains(point))
            {
                _buttons[i].OnClick();
                return;
            }
        }
        // Clicked a blank spot with a menu open — dismiss it.
        _addMenuOpen = false;
        _contextMenuOpen = false;
    }

    // -------------------------------------------------------------- drawing

    /// <summary>Physical-pixel origin of the overlay window plus its DPI
    /// scale, used to translate the island's DIP rect to screen pixels for
    /// the backdrop blur capture.</summary>
    private int _originXPx, _originYPx;
    private double _dpiScale = 1;

    public void SetScreenContext(int originXPx, int originYPx, double dpiScale)
    {
        _originXPx = originXPx;
        _originYPx = originYPx;
        _dpiScale = dpiScale;
    }

    public void Draw(SKCanvas canvas)
    {
        if (_paused) return;
        _buttons.Clear();
        AnyHoverButton = false;

        var expanded = _blend > 0.5;
        var radius = expanded ? IslandDesign.PanelRadius : _h / 2;
        var rect = new SKRect((float)_x, (float)_y, (float)(_x + _w), (float)(_y + _h));

        // Resolve the palette for this frame so theme/accent changes apply live.
        ShellUi.Theme = _resolvedTheme;
        var appearance = CurrentSettings.Appearance;
        var glossy = GlossySkin;
        var palette = Glass;

        // Shadow pass (fill translucent dark + drop-shadow filter spread).
        using (var shadowFilter = SKImageFilter.CreateDropShadow(
            expanded ? 4 : 1, expanded ? 8 : 3,
            expanded ? 26 : 15, expanded ? 26 : 15, SKColors.Black))
        using (var shadow = new SKPaint
        {
            Color = new SKColor(0, 0, 0, (byte)(expanded ? 200 : 130)),
            IsAntialias = true,
        })
        {
            shadow.ImageFilter = shadowFilter;
            canvas.DrawRoundRect(rect, (float)radius, (float)radius, shadow);
        }

        if (glossy && !expanded)
        {
            // The contact shadow is a collapsed-pill detail. On the tall panel
            // it reads as an oversized pool under the expanded card stack, so
            // keep it with the capsule and let the panel's own glass edge
            // define its silhouette.
            GlossyGlass.DrawCapsuleHalo(canvas, rect, (float)radius, palette);
        }

        // Island body: clip to silhouette, fill, crossfade content layers.
        canvas.Save();
        canvas.ClipRoundRect(new SKRoundRect(rect, (float)radius), SKClipOperation.Intersect, true);
        {
            var surface = appearance.Surface;
            var glass = surface != SurfaceMode.Solid;
            // Glass is more see-through than its slider suggests (the 0.9
            // factor) so switching Solid -> Glass is unmistakable; acrylic
            // forces the blur on and adds an accent-tinted frost.
            var bodyAlpha = glass ? Math.Clamp(appearance.Opacity / 100.0, 0.1, 1.0) * 0.9 : 1.0;
            var blurEnabled = surface == SurfaceMode.Acrylic || appearance.BlurEnabled;
            var blurRadius = surface == SurfaceMode.Acrylic ? Math.Max(appearance.Blur, 22) : appearance.Blur;

            if (glass && blurEnabled && blurRadius > 0 && rect.Width > 0 && rect.Height > 0)
            {
                // While the expand/collapse animation moves the island, the
                // backdrop would be re-captured every frame; reuse the last
                // capture until the motion settles (a blurred backdrop cannot
                // be told apart from its stale self mid-transition).
                var animating = _blend is > 0.001 and < 0.999 ||
                                _sizeAnimating;
                BackdropBlur.Draw(canvas, rect, _originXPx, _originYPx, _dpiScale,
                    blurRadius, (byte)Math.Clamp(Math.Round(255 * bodyAlpha), 0, 255),
                    allowStale: animating);
            }

            if (glossy)
            {
                // The material replaces the flat body: the ink gradient, the
                // specular pooled low, the inner reflection. The backdrop blur
                // above still runs, so glass over glass keeps its depth.
                GlossyGlass.DrawCapsuleBody(canvas, rect, (float)radius, palette, bodyAlpha);
                ShellUi.DrawGradientSkin(canvas, rect, appearance.Gradient, bodyAlpha);
            }
            else
            {
                // Classic ink: one opaque near-black fill, edge to edge. The
                // Classic surface has no border, rim or top highlight, so the
                // body is a single flat colour rather than a vertical gradient.
                // Light theme keeps the palette gradient — its content is drawn
                // dark, so black ink would swallow the text.
                using (var body = _resolvedTheme.IsLight
                    ? ShellUi.Gradient(rect.Top, rect.Bottom, bodyAlpha)
                    : new SKPaint
                    {
                        Color = IslandDesign.Ink.WithAlpha(
                            (byte)Math.Clamp(Math.Round(255 * bodyAlpha), 0, 255)),
                        IsAntialias = true,
                    })
                {
                    canvas.DrawRect(rect, body);
                }

                ShellUi.DrawGradientSkin(canvas, rect, appearance.Gradient, bodyAlpha);

                if (surface == SurfaceMode.Acrylic)
                {
                    // Soft accent wash so acrylic reads as tinted glass.
                    ShellUi.FillRound(canvas, rect.Left, rect.Top, rect.Width, rect.Height,
                        (float)radius, ShellUi.Fade(ShellUi.Accent, 0.10));
                }
                else if (glass)
                {
                    // Frost lifts the translucent fill off the solid look even
                    // when the backdrop capture fails (locked session, etc.).
                    ShellUi.FillRound(canvas, rect.Left, rect.Top, rect.Width, rect.Height,
                        (float)radius, ShellUi.Fade(ShellUi.Text, 0.05));
                }
            }

            // The two halves share one crossfade, so the collapsed row leaves
            // as the panel arrives: the row sinks, shrinks a touch and blurs
            // out while the panel springs up from 90% scale. Driving both from
            // _blend means the motion is exactly as long as the morph and
            // reverses cleanly if the pointer leaves mid-animation.
            if (_blend < 0.996)
            {
                DrawContentLayer(canvas, rect, ContentFrame.Exiting(_blend),
                    (1 - _blend) * 255, () => DrawMini(canvas, rect));
            }
            if (_blend > 0.004)
            {
                DrawContentLayer(canvas, rect, ContentFrame.Entering(_blend),
                    _blend * 255, () => DrawPanel(canvas, rect));
            }

            // No lit top edge: Classic's ink meets the desktop cleanly, so the
            // one-pixel highlight is gone.
        }
        canvas.Restore();

        if (glossy)
        {
            // Milled edge: crisp outer stroke, softer inner one, and the lit
            // paper rim along the bottom where the specular spills over.
            GlossyGlass.DrawCapsuleEdge(canvas, rect, (float)radius, palette);
        }
        // Borderless by design: the reference capsule carries no outline, so
        // the drop shadow above is the only thing separating ink from desktop.

        if (_contextMenuOpen)
        {
            DrawContextMenu(canvas);
        }

        // The add menu can extend below the island (few or no widget cards),
        // so it draws after the body clip — floating over the desktop like
        // the context menu instead of being cut off at the panel's edge.
        if (_addMenuOpen)
        {
            DrawAddMenu(canvas);
        }

        // LED hover tooltip (collapsed pill only — the state readout). The dot
        // is recorded even when the pointer is elsewhere so SetCursor can test
        // the dwell against the same geometry that was drawn.
        // Horizontal puts only: the vertical capsule's dot is rotated with the
        // row, and a tooltip anchored to it would sit on top of the capsule.
        if (!expanded && !Vertical && !FaceActive && _blend < 0.5)
        {
            var (ledX, ledY) = LedCenter(rect);
            _ledCenter = new SKPoint(ledX, ledY);
            if (_ledHovered)
            {
                // The dot is exempt from hover-to-expand, so the tooltip can
                // wait out its dwell and then stay put for as long as the
                // pointer does. It grows out of the dot rather than appearing
                // as a finished rectangle.
                var dwell = (DateTime.UtcNow - _ledHoverAt).TotalSeconds;
                if (dwell >= LedTooltipDelay)
                {
                    DrawLedTooltip(canvas, rect, ledX, ledY,
                        Easings.EaseOutCubic((dwell - LedTooltipDelay) / LedTooltipFade));
                }
            }
        }
        else
        {
            _ledCenter = null;
            _ledHovered = false;
        }

        DrawToasts(canvas);
    }

    // -------------------------------------------------------------- pill

    private enum MiniKind { Led, Brand, Text, Clock, Date, Battery, Weather, Cpu, Memory, Media, Focus, Call }

    private readonly record struct MiniItem(MiniKind Kind, double Width);

    /// <summary>The collapsed pill's row. The idle content setting decides the
    /// base strip (LED + text/battery); live media, call and focus states add
    /// their chips on top in every mode — the same priority the old app used
    /// (playing/call always take over the strip).</summary>
    private List<MiniItem> BuildMiniRow()
    {
        if (_miniRowFresh && _miniRow is { } cachedRow) return cachedRow;

        var settings = CurrentSettings;
        var items = new List<MiniItem> { new(MiniKind.Led, 10) };
        var idle = settings.Appearance.IdleContent;
        var clock = ClockText(settings);

        switch (idle)
        {
            case IdleContentMode.DotOnly:
                break;
            case IdleContentMode.ClockOnly:
                items.Add(new MiniItem(MiniKind.Clock, TextKit.Measure(clock, 15, TextKit.Semibold)));
                break;
            case IdleContentMode.Custom:
                items.Add(new MiniItem(MiniKind.Text,
                    TextKit.Measure(IdleText(settings), 11.5f, TextKit.Semibold)));
                break;
            case IdleContentMode.BrandClock:
                items.Add(new MiniItem(MiniKind.Brand, TextKit.Measure("Winotch", 11.5f, TextKit.Semibold)));
                items.Add(new MiniItem(MiniKind.Clock, TextKit.Measure(clock, 15, TextKit.Semibold)));
                break;
            default: // Auto — default layout: LED + clock + selected mini widget
                items.Add(new MiniItem(MiniKind.Clock, TextKit.Measure(clock, 15, TextKit.Semibold)));
                var miniWidget = settings.Appearance.ResolveDefaultMiniWidget(settings.Features.ShowBatteryOnPill);
                (MiniKind? Kind, string? Text) mini = miniWidget switch
                {
                    IdleMiniWidget.Weather => (MiniKind.Weather, MiniWeatherText()),
                    IdleMiniWidget.Cpu => (MiniKind.Cpu, $"{SystemStats.CpuPercent:0}%"),
                    IdleMiniWidget.Memory => (MiniKind.Memory, $"{SystemStats.MemoryPercent:0}%"),
                    IdleMiniWidget.None => (null, null),
                    _ => (MiniKind.Battery, BatteryText()),
                };
                if (mini.Kind == MiniKind.Battery && mini.Text!.Length == 0) mini = (null, null);
                if (mini.Kind is { } kind && mini.Text is { } text)
                {
                    // Keep the selected readout compact and self-sizing, just like
                    // the old battery chip. The battery draws its icon at x+8 and
                    // starts the label at x+24, so it needs 32px of lead — 20px
                    // let the percentage run 4px into the next chip's gap.
                    var lead = kind == MiniKind.Battery ? 32 : 20;
                    items.Add(new MiniItem(kind, lead + TextKit.Measure(text, 10.5f, TextKit.Monospace)));
                }
                break;
        }

        // Optional date chip right after the LED (the Show-date-on-pill option).
        if (settings.General.ShowDateOnPill && settings.General.ShowDate)
        {
            items.Insert(1, new MiniItem(MiniKind.Date,
                TextKit.Measure(ShortDate(settings), 10f, TextKit.Monospace)));
        }

        if (CallTakesStrip(settings))
        {
            // A call takes over the strip (the legacy pill priority); media
            // yields so the green pill is never crowded out.
            // 40 = left pad (icon starts ~x+12) + right pad, so the green
            // bubble has room to wrap the icon *and* the "Discord · 12:34"
            // label instead of sitting centred over the left edge.
            items.Add(new MiniItem(MiniKind.Call, 40 + TextKit.Measure(CallLabel(), 11.5f, TextKit.Semibold)));
        }
        else if (MediaChip.Visible(settings.Features.ShowMediaOnPill, Media is not null,
                     Media is { Playing: true }, _mediaPausedAt, DateTimeOffset.UtcNow))
        {
            // Fixed width, so a long title scrolls inside the chip instead of
            // stretching the pill to fit the whole name.
            items.Add(new MiniItem(MiniKind.Media, MediaChipWidth));
        }
        if (Focus.IsActive && settings.Features.ShowFocusOnPill)
        {
            items.Add(new MiniItem(MiniKind.Focus, TextKit.Measure(FocusLabel(), 11.5f, TextKit.Semibold) + 20));
        }

        // A custom idle text wider than the screen would stretch the pill off
        // the display; clamp the chip and let the text marquee instead.
        _idleMarquee = false;
        var maxWidth = Vertical
            ? Math.Max(MiniHeight, CanvasHeight - 16)
            : Math.Max(MiniWidthMin, CanvasWidth - 16);
        var total = RowSpan(items);
        if (total > maxWidth)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].Kind != MiniKind.Text) continue;
                var clamped = Math.Max(40, items[i].Width - (total - maxWidth));
                items[i] = items[i] with { Width = clamped };
                var text = IdleText(settings);
                _idleMarquee = TextKit.Measure(text, 11.5f, TextKit.Semibold) > clamped;
                if (_idleMarquee && !string.Equals(_marqueeText, text, StringComparison.Ordinal))
                {
                    _marqueeText = text;
                    _marqueeOffset = clamped; // start showing the beginning
                }
                break;
            }
        }
        _miniRow = items;
        _miniRowFresh = true;
        return items;
    }

    /// <summary>Width the collapsed row needs, side margins included — what the
    /// pill sizes itself to (see PillRow).</summary>
    private static double RowSpan(IEnumerable<MiniItem> items) =>
        PillRow.Span(items.Select(item => item.Width));

    /// <summary>Just the chips' own width, gaps between them included. The row is
    /// centred on this, so the difference from the pill's width is the margin.
    /// </summary>
    private static double RowContent(IEnumerable<MiniItem> items) =>
        PillRow.ContentSpan(items.Select(item => item.Width));

    private string IdleText(WinotchSettings settings)
    {
        var custom = settings.Appearance.CustomIdleText;
        return string.IsNullOrWhiteSpace(custom) ? ClockText(settings) : custom;
    }

    /// <summary>Draw one layer of island content with the design's enter/exit
    /// treatment: a scale and lift about the island's own center plus a blur
    /// that only exists mid-transition. The layer alpha is folded into the same
    /// paint, so opacity, geometry and blur always agree. A frame that is
    /// already at rest draws straight through without a layer.</summary>
    private static void DrawContentLayer(SKCanvas canvas, SKRect rect, ContentFrame frame,
        double alpha, Action draw)
    {
        var a = (byte)Math.Clamp(Math.Round(alpha), 0, 255);
        if (a == 0) return;

        // At rest and fully opaque there is nothing to composite: draw straight
        // through. The alpha test matters — a resting frame mid-crossfade still
        // has to be faded, or the layer would pop in at full opacity.
        if (frame.IsResting && a == 255)
        {
            draw();
            return;
        }

        using var paint = new SKPaint { Color = new SKColor(255, 255, 255, a) };
        using SKImageFilter? blur = frame.BlurSigma > 0.01
            ? SKImageFilter.CreateBlur((float)frame.BlurSigma, (float)frame.BlurSigma)
            : null;
        if (blur is not null) paint.ImageFilter = blur;

        canvas.Save();
        if (Math.Abs(frame.Scale - 1) > 0.0005 || Math.Abs(frame.OffsetY) > 0.01)
        {
            var cx = rect.MidX;
            var cy = rect.MidY;
            canvas.Translate(cx, cy + (float)frame.OffsetY);
            canvas.Scale((float)frame.Scale);
            canvas.Translate(-cx, -cy);
        }
        canvas.SaveLayer(paint);
        draw();
        canvas.Restore();
        canvas.Restore();
    }

    private void DrawMini(SKCanvas canvas, SKRect rect)
    {
        if (Vertical)
        {
            DrawMiniVertical(canvas, rect);
            return;
        }
        DrawMiniContent(canvas, rect);
    }

    /// <summary>The collapsed pill's contents. Horizontal pills draw straight
    /// into screen space; the vertical edge pill rotates the canvas 90° and
    /// reuses this same row layout in local space (its long axis is the
    /// screen's vertical), mapping registered buttons back to screen rects.</summary>
    private void DrawMiniContent(SKCanvas canvas, SKRect rect)
    {
        // Whichever face owns the pill draws the whole thing instead of the row.
        switch (_faces.Live)
        {
            case DragFace _:
                DrawDragModePill(canvas, rect);
                return;
            case LevelFace level:
                DrawHudPill(canvas, rect, level.Hud);
                return;
            case TransportFace transport:
                DrawTransientPill(canvas, rect, transport.Opacity, transport.Spec.Glyph,
                    TransportTitle(), transport.Spec.Label, null, emoji: false);
                return;
            case GlanceFace glance:
                DrawTransientPill(canvas, rect, glance.Opacity, glance.Spec.Glyph,
                    glance.Spec.Label, glance.Spec.Detail,
                    glance.HasFill ? glance.Fill : null, glance.Spec.Emoji);
                return;
        }
        var cy = rect.Top + rect.Height / 2;
        var items = BuildMiniRow();
        var x = (float)PillRow.Start(rect.Left, rect.Width, RowContent(items));
        var clock = ClockText(CurrentSettings);

        foreach (var item in items)
        {
            switch (item.Kind)
            {
                case MiniKind.Led:
                    ShellUi.FillCircle(canvas, x + 5, cy, 3.4f, LedColor());
                    break;
                case MiniKind.Brand:
                    TextKit.Draw(canvas, "Winotch", x, cy - 9, 11.5f, ShellUi.Text, TextKit.Semibold);
                    break;
                case MiniKind.Text:
                    if (_idleMarquee && _marqueeText is not null)
                    {
                        var marquee = _marqueeText;
                        var textWidth = TextKit.Measure(marquee, 11.5f, TextKit.Semibold);
                        var drawX = (float)(x + item.Width - (_marqueeOffset % (textWidth + 24)));
                        canvas.Save();
                        canvas.ClipRect(new SKRect(x, rect.Top, x + (float)item.Width, rect.Bottom));
                        TextKit.Draw(canvas, marquee, drawX, cy - 9, 11.5f, ShellUi.Text, TextKit.Semibold);
                        canvas.Restore();
                    }
                    else
                    {
                        TextKit.Draw(canvas, IdleText(CurrentSettings), x, cy - 9, 11.5f, ShellUi.Text, TextKit.Semibold);
                    }
                    break;
                case MiniKind.Clock:
                    TextKit.Draw(canvas, clock, x, cy - 11, 15, ShellUi.Text, TextKit.Semibold);
                    break;
                case MiniKind.Date:
                    TextKit.Draw(canvas, ShortDate(CurrentSettings), x, cy - 8, 10f,
                        ShellUi.Fade(ShellUi.Muted, 0.95), TextKit.Monospace);
                    break;
                case MiniKind.Battery:
                    DrawBattery(canvas, x + 8, (float)cy, BatteryText());
                    break;
                case MiniKind.Weather:
                case MiniKind.Cpu:
                case MiniKind.Memory:
                    DrawMiniReadout(canvas, item.Kind, x, (float)cy);
                    break;
                case MiniKind.Media:
                    DrawMediaChip(canvas, x, cy);
                    break;
                case MiniKind.Call:
                    // Bubble wraps the whole chip, icon through the timer. The
                    // label gets the chip's own width, clamped to the pill's
                    // right edge so a screen-clamped or mid-animation pill
                    // still ellipsizes cleanly instead of running off it.
                    var callW = (float)item.Width - 12;
                    FillRound(canvas, x + 6, cy - 11, callW, 22, 11, ShellUi.Fade(ShellUi.Ok, 0.16));
                    ShellUi.DrawGlyph(canvas, "\uE717", x + 18, cy, 11, ShellUi.Ok);
                    var callBudget = Math.Min(item.Width - 40, rect.Right - x - 8);
                    TextKit.DrawLeftCentered(canvas,
                        ShellUi.Ellipsize(CallLabel(), (float)Math.Max(40, callBudget), 11.5f, TextKit.Semibold),
                        x + 32, (float)cy, 11.5f, ShellUi.Ok, TextKit.Semibold);
                    break;
                case MiniKind.Focus:
                    // Centred on the chip's own box. The bubble used to be drawn a
                    // fixed 10px from the item's left edge while the item is the
                    // label plus 20 wide, so it hung half its width outside the
                    // pill, got clipped by the silhouette, and left dead space on
                    // the right — the auto-resize looked wrong from both ends.
                    var chipW = (float)item.Width - 20;
                    var chipCx = (float)PillRow.Start(x, item.Width, chipW);
                    var isBreak = Focus.Phase == FocusTimerPhase.Break;
                    var color = isBreak ? ShellUi.Ok : ShellUi.Accent;
                    FillRound(canvas, chipCx - chipW / 2, cy - 11, chipW, 22, 11, ShellUi.Fade(color, 0.16));
                    TextKit.DrawCentered(canvas, FocusLabel(), chipCx, cy, 11.5f, color, TextKit.Semibold);
                    break;
            }
            x += (float)(item.Width + PillRow.Gap);
        }
    }

    /// <summary>The pill as a level slider: glyph, track, eased fill and a
    /// percentage readout ("Muted" when the endpoint is muted — a muted
    /// endpoint still reports the level it had before). Vertical pills draw
    /// this through the same rotated path as the normal row.</summary>
    private void DrawHudPill(SKCanvas canvas, SKRect rect, Hud hud)
    {
        var opacity = hud.Opacity;
        var cy = rect.Top + rect.Height / 2;
        var color = hud.Muted ? ShellUi.Muted : ShellUi.Text;

        var glyph = hud.Spec.Kind == HudKind.Brightness
            ? "\uE706"
            : VolumeGlyph.For(hud.Muted);
        ShellUi.DrawGlyph(canvas, glyph, rect.Left + 20, cy, 13, color, (float)opacity);

        // One continuous bar, poured from the left. A level control is never
        // segmented and its groove is a whisper rather than a boxed track: the
        // reading comes from the length of the bar, and the fill is the
        // material's own ink instead of the app's accent, so the level reads as
        // a system value rather than as something the app is advertising.
        var trackLeft = rect.Left + 38;
        var trackRight = Math.Max(trackLeft + 24, rect.Right - 54);
        const float trackHeight = 10f;
        Material.DrawLevelBar(canvas, trackLeft, cy - trackHeight / 2, trackRight - trackLeft,
            trackHeight, hud.Fill,
            track: ShellUi.Text, trackAlpha: 0.15 * opacity,
            fill: hud.Muted ? ShellUi.Muted : ShellUi.Text,
            fillAlpha: opacity * (hud.Muted ? 0.45 : 0.92));

        // Not a monospace clock face: the readout is the island's own family,
        // just heavier, which is how a system HUD sets a number.
        TextKit.DrawCentered(canvas, HudKeys.Label(hud.Spec.Kind, hud.Level01, hud.Muted),
            rect.Right - 27, cy, 11.5f, ShellUi.Fade(color, opacity), TextKit.Semibold);
    }

    /// <summary>The track a transport chip names. Falls back to a generic label
    /// so a keypress on a session with no title still says something.</summary>
    private string TransportTitle() =>
        Media is { } media && !string.IsNullOrWhiteSpace(media.Title) ? media.Title : "Media";

    /// <summary>The transport and glance chip: glyph on the left, a label and a
    /// detail line, and an optional hairline fill for anything with a level
    /// behind it (the charging chip keeps the toast's flourish that way).
    /// Vertical pills draw this through the same rotated path as the row.</summary>
    private void DrawTransientPill(SKCanvas canvas, SKRect rect, double opacity, string glyph,
        string label, string? detail, double? fill01, bool emoji)
    {
        if (opacity <= 0.01) return;
        // A chip arrives the way the panel does — from 90% scale and five DIPs
        // low — so a keypress or a glance lands with the same weight as the
        // island itself. The level slider is deliberately left alone: it scales
        // with a live value and must not swim under the thumb.
        DrawContentLayer(canvas, rect, ContentFrame.Entering(opacity), 255,
            () => DrawTransientPillContent(canvas, rect, opacity, glyph, label, detail, fill01, emoji));
    }

    private void DrawTransientPillContent(SKCanvas canvas, SKRect rect, double opacity, string glyph,
        string label, string? detail, double? fill01, bool emoji)
    {
        var cy = rect.Top + rect.Height / 2;
        if (emoji)
        {
            TextKit.DrawCentered(canvas, glyph, rect.Left + 21, cy, 16,
                ShellUi.Fade(ShellUi.Text, opacity), TextKit.Emoji);
        }
        else
        {
            ShellUi.DrawGlyph(canvas, glyph, rect.Left + 21, cy, 15, ShellUi.Accent, (float)opacity);
        }

        var textLeft = rect.Left + 40;
        var textWidth = (float)Math.Max(24, rect.Right - 12 - textLeft);
        if (!string.IsNullOrWhiteSpace(detail))
        {
            TextKit.DrawLeftCentered(canvas,
                ShellUi.Ellipsize(label, textWidth, 11.5f, TextKit.Semibold),
                textLeft, cy - 5.5f, 11.5f, ShellUi.Fade(ShellUi.Text, opacity), TextKit.Semibold);
            TextKit.DrawLeftCentered(canvas,
                ShellUi.Ellipsize(detail!, textWidth, 10f, TextKit.Regular),
                textLeft, cy + 7f, 10f, ShellUi.Fade(ShellUi.Muted, opacity * 0.95), TextKit.Regular);
        }
        else
        {
            TextKit.DrawLeftCentered(canvas,
                ShellUi.Ellipsize(label, textWidth, 11.5f, TextKit.Semibold),
                textLeft, cy, 11.5f, ShellUi.Fade(ShellUi.Text, opacity), TextKit.Semibold);
        }

        if (fill01 is not { } fill) return;
        var trackLeft = textLeft;
        var trackWidth = textWidth;
        FillRound(canvas, trackLeft, rect.Bottom - 6.5f, trackWidth, 2.5f, 1.2f,
            ShellUi.Fade(ShellUi.Text, 0.16 * opacity));
        var filled = trackWidth * (float)Math.Clamp(fill, 0, 1);
        if (filled > 0.5f)
        {
            FillRound(canvas, trackLeft, rect.Bottom - 6.5f, filled, 2.5f, 1.2f,                ShellUi.Fade(ShellUi.Accent, opacity));
        }
    }

    /// <summary>Done / Reset buttons inside the pill while drag mode is on.
    /// Done commits the new position; Reset snaps back to top-center. The
    /// pill stays draggable the whole time.</summary>
    private void DrawDragModePill(SKCanvas canvas, SKRect rect)
    {
        var cy = rect.Top + rect.Height / 2;
        var wDone = TextKit.Measure("Done", 11f, TextKit.Semibold) + 24;
        var wReset = TextKit.Measure("Reset", 11f, TextKit.Semibold) + 24;
        var total = wDone + 10 + wReset;
        var left = rect.Left + (float)((rect.Width - total) / 2);
        DrawChip(canvas, "Done", left, cy, wDone, true);
        RegisterButton(new SKRect(left, cy - 14, left + wDone, cy + 14),
            () => { PersistOffset(); ExitDragMode(); });
        var resetLeft = left + wDone + 10;
        DrawChip(canvas, "Reset", resetLeft, cy, wReset, false);
        RegisterButton(new SKRect(resetLeft, cy - 14, resetLeft + wReset, cy + 14), ResetDragPosition);
    }

    private void DrawBattery(SKCanvas canvas, float cx, float cy, string text)
    {
        const float w = 12f;
        const float h = 6.5f;
        var left = cx - w / 2;
        var top = cy - h / 2;
        ShellUi.StrokeRound(canvas, left, top, w, h, 1.5f, 1f, ShellUi.Fade(ShellUi.Muted, 0.95));
        using (var tip = ShellUi.Fill(ShellUi.Fade(ShellUi.Muted, 0.95)))
        {
            canvas.DrawRect(left + w + 0.8f, top + h / 2 - 1, 1.3f, 2, tip);
        }
        var fill = Math.Clamp(Battery.Percent, 0, 100) / 100f;
        if (fill > 0.02)
        {
            var color = Battery.IsCharging ? ShellUi.Ok : fill <= 0.2 ? ShellUi.Danger : ShellUi.Text;
            FillRound(canvas, left + 1.7f, top + 1.7f, Math.Max(0.8f, (w - 3.4f) * fill), h - 3.4f, 0.7f, color);
        }
        if (Battery.IsCharging)
        {
            ShellUi.DrawGlyph(canvas, "\uE945", cx, cy, 8.5f, ShellUi.Ok);
        }
        TextKit.Draw(canvas, text, cx + 16, cy - 8, 10.5f, ShellUi.Fade(ShellUi.Muted, 0.95), TextKit.Monospace);
    }

    // ------------------------------------------------------------- panel

    private void DrawPanel(SKCanvas canvas, SKRect rect)
    {
        if (!_wantExpanded) _addMenuOpen = false;

        var pad = 14f;
        var left = rect.Left + pad;
        var right = rect.Right - pad;
        var y = rect.Top + 14f;
        var settings = CurrentSettings;

        // Header: date left, clock center, actions right. The Stacked layout
        // centers the date under the clock instead (item: date/time layout).
        var clock = ClockText(settings);
        if (settings.General.Layout == ClockLayout.Stacked)
        {
            TextKit.DrawCentered(canvas, clock, rect.Left + rect.Width / 2, y + 18, 20, ShellUi.Text, TextKit.Semibold);
            var stackedDate = DateText(settings);
            if (stackedDate.Length > 0)
            {
                TextKit.DrawCentered(canvas, stackedDate, rect.Left + rect.Width / 2, y + 33, 9f,
                    ShellUi.Fade(ShellUi.Muted, 1), TextKit.Monospace);
            }
        }
        else
        {
            TextKit.Draw(canvas, DateText(settings), left, y + 8, 10.5f, ShellUi.Fade(ShellUi.Muted, 1), TextKit.Monospace);
            TextKit.DrawCentered(canvas, clock, rect.Left + rect.Width / 2, y + 21, 21, ShellUi.Text, TextKit.Semibold);
        }

        var headerCy = y + 21;
        DrawIconButton(canvas, right - 26, headerCy, "\uE711", QuitRequested);
        DrawIconButton(canvas, right - 56, headerCy, "\uE713", OpenSettingsRequested);
        DrawIconButton(canvas, right - 86, headerCy, "\uE710", () => _addMenuOpen = !_addMenuOpen);

        // One column pass feeds the extent and the cards; the panel height
        // still has its own split because hidden widgets keep their gap there.
        var columns = PanelColumns(settings);
        var panelHeight = ExpandedHeight(settings);
        var contentExtent = PanelContentExtent(columns);
        var scrollRange = Math.Max(0, contentExtent -
            (panelHeight - PanelBottomPad - PanelScrollBreathing));
        if (_panelScroll > scrollRange) _panelScroll = scrollRange;
        if (_panelScrollTarget > scrollRange) _panelScrollTarget = scrollRange;

        // The cards scroll under the header band; clip them to it so a card
        // moving up disappears at the header instead of painting over it.
        var contentTop = rect.Top + PanelContentTop;
        var contentBottom = rect.Bottom - PanelBottomPad;
        var contentClip = new SKRect(rect.Left, contentTop, rect.Right, contentBottom);
        _contentClip = contentClip;
        canvas.Save();
        canvas.ClipRect(contentClip, SKClipOperation.Intersect, antialias: true);
        var mediaPainted = false;
        try
        {
            // Widget cards in persisted order. The add menu floats above them.
            foreach (var (id, cardLeft, top, cardWidth, cardH) in PanelCards(columns))
            {
                if (cardH <= 0) continue;
                var ftop = CardTop(id, top);
                // A card entirely outside the band has nothing to paint and no
                // control to offer; skipping it keeps its buttons out of the
                // list the header will later sit on top of.
                if (ftop + cardH <= contentTop || ftop >= contentBottom) continue;
                if (id == "media") mediaPainted = true;
                var scale = settings.Widgets.SizeFor(id);
                // Notes and the calendar open an editor from anywhere on the card
                // body, so their whole body answers the pointer; the rest only
                // answer on their own controls.
                DrawCard(canvas, cardLeft, ftop, cardWidth, (float)cardH,
                    scale.BorderRadius(13f), scale.BorderWidth(1f),
                    liftOnHover: id is "notes" or "calendar" or "weather");
                // Body first, header last: Click walks the buttons in reverse, so a
                // lit ✕ must beat the body target that extends underneath it.
                DrawWidgetBody(canvas, cardLeft, ftop, cardWidth, id, settings);
                DrawCardHeader(canvas, cardLeft, ftop, cardWidth, id, settings);
            }
        }
        finally
        {
            canvas.Restore();
            _contentClip = null;
        }
        // The media card owns cached seek/volume strips outside the button
        // list. When it is scrolled out (or has no session), those strips must
        // go with it or a click over another card would seek or change volume.
        if (!mediaPainted) ClearMediaDragRects();

        // A quiet scrollbar only when the stack actually overflows: a hairline
        // track in the right margin and a thumb that tracks the offset. It is
        // the one thing that tells a reader the cards keep going.
        if (scrollRange > 1)
        {
            var trackTop = rect.Top + PanelScrollTrackTop;
            var trackBottom = rect.Bottom - PanelScrollTrackInset;
            var trackH = trackBottom - trackTop;
            // The clamp's minimum must never exceed its maximum: a panel caught
            // mid-spring can be only a few pixels taller than the header.
            if (trackH >= PanelScrollThumbMin)
            {
                var thumbH = TrackThumbHeight(trackH,
                    panelHeight - PanelContentTop - PanelBottomPad,
                    Math.Max(1, contentExtent - PanelFirstCardTop));
                var thumbY = trackTop + (float)((trackH - thumbH) * (_panelScroll / scrollRange));
                // The channel is a target, not just a readout: dragging it is
                // the scroll path that does not depend on the OS forwarding a
                // wheel to a window that never takes focus. Widen the thumb
                // under the pointer so that path is visible.
                var overScrollbar = _pointerX >= rect.Right - PanelScrollbarWidth &&
                                    _pointerX <= rect.Right &&
                                    _pointerY >= trackTop && _pointerY <= trackBottom;
                var thumbWidth = overScrollbar || _panelScrollDragging
                    ? PanelScrollThumbHoverWidth
                    : PanelScrollThumbWidth;
                var thumbLeft = rect.Right - PanelScrollbarCenterInset -
                                (thumbWidth - PanelScrollThumbWidth) / 2;
                FillRound(canvas, rect.Right - PanelScrollbarCenterInset, trackTop,
                    PanelScrollThumbWidth, trackH, PanelScrollThumbRadius,
                    ShellUi.Fade(ShellUi.Text, 0.06f));
                // While the thumb is held it turns to paper, the same cue the
                // settings scrollbar gives: grabbing it is a state, not just a
                // bigger target under the pointer.
                FillRound(canvas, thumbLeft, thumbY, thumbWidth, (float)thumbH,
                    PanelScrollThumbRadius,
                    _panelScrollDragging
                        ? ShellUi.Accent
                        : ShellUi.Fade(ShellUi.Text, overScrollbar ? 0.4 : 0.28));
                if (overScrollbar) AnyHoverButton = true;
            }
        }
    }

    /// <summary>Rotated drawing for the vertical edge pill: translate to the
    /// capsule center, rotate 90°, and lay the row out along the (now screen-
    /// vertical) local X axis. Text reads top-to-bottom down the edge. With
    /// the Vertical text option on, the letters stay upright instead.</summary>
    private void DrawMiniVertical(SKCanvas canvas, SKRect rect)
    {
        if (!FaceActive && CurrentSettings.Appearance.VerticalText)
        {
            DrawMiniVerticalText(canvas, rect);
            return;
        }
        DrawMiniRotated(canvas, rect);
    }

    /// <summary>The 90°-rotated row layout used by the side pill by default
    /// (and always for the drag-mode Done / Reset chips).</summary>
    private void DrawMiniRotated(SKCanvas canvas, SKRect rect)
    {
        canvas.Save();
        canvas.Translate(rect.MidX, rect.MidY);
        canvas.RotateDegrees(CurrentSettings.General.Edge == PillEdge.Left ? 90 : -90);
        var local = new SKRect(-(float)_h / 2, -(float)_w / 2, (float)_h / 2, (float)_w / 2);
        InControlFrame(canvas, () => DrawMiniContent(canvas, local));
        canvas.Restore();
    }

    /// <summary>Upright letters for the side pill (Settings → Pill → Vertical
    /// text): instead of rotating the row 90°, each character of the pill's
    /// text is drawn on its own line, reading top-to-bottom down the edge.</summary>
    private void DrawMiniVerticalText(SKCanvas canvas, SKRect rect)
    {
        // A face (drag mode, the level slider, a transport or glance chip)
        // replaces the row outright, so there are no characters to stack —
        // rotate the capsule and reuse the row layout instead.
        if (FaceActive)
        {
            DrawMiniRotated(canvas, rect);
            return;
        }
        var length = VerticalTextLength();
        var y = -length / 2 + 8;
        canvas.Save();
        canvas.Translate(rect.MidX, rect.MidY);
        InControlFrame(canvas, () =>
        {
            foreach (var item in BuildMiniRow())
            {
                if (item.Kind == MiniKind.Led)
                {
                    ShellUi.FillCircle(canvas, 0, (float)y, 3.4f, LedColor());
                    y += 16;
                    continue;
                }
                var (size, face, color) = MiniTextStyle(item);
                var step = size + 3;
                foreach (var ch in MiniItemText(item))
                {
                    if (Math.Abs(y) > _h / 2 - 8) break;
                    TextKit.DrawCentered(canvas, ch.ToString(), 0, (float)y, size, color, face);
                    y += step;
                }
                y += 8;
            }
        });
        canvas.Restore();
    }

    /// <summary>The text a mini-row item shows — shared by the upright side
    /// rendering and the capsule's length calculation so they always agree.</summary>
    private string MiniItemText(MiniItem item)
    {
        var settings = CurrentSettings;
        return item.Kind switch
        {
            MiniKind.Brand => "Winotch",
            MiniKind.Text => _idleMarquee && _marqueeText is not null ? _marqueeText : IdleText(settings),
            MiniKind.Clock => ClockText(settings),
            MiniKind.Date => ShortDate(settings),
            MiniKind.Battery => BatteryText(),
            MiniKind.Weather or MiniKind.Cpu or MiniKind.Memory => MiniReadoutText(item.Kind),
            MiniKind.Media => MiniTrackLabel(),
            MiniKind.Focus => FocusLabel(),
            MiniKind.Call => CallLabel(),
            _ => "",
        };
    }

    /// <summary>Per-kind upright text style (size, face, color), mirroring the
    /// horizontal pill's chips.</summary>
    private (float Size, SKTypeface Face, Col Color) MiniTextStyle(MiniItem item) => item.Kind switch
    {
        MiniKind.Clock => (15, TextKit.Semibold, ShellUi.Text),
        MiniKind.Date => (10, TextKit.Monospace, ShellUi.Muted),
        MiniKind.Battery or MiniKind.Weather or MiniKind.Cpu or MiniKind.Memory =>
            (10.5f, TextKit.Monospace, ShellUi.Muted),
        MiniKind.Call => (11.5f, TextKit.Semibold, ShellUi.Ok),
        MiniKind.Focus => (11.5f, TextKit.Semibold,
            Focus.Phase == FocusTimerPhase.Break ? ShellUi.Ok : ShellUi.Accent),
        _ => (11.5f, TextKit.Semibold, ShellUi.Text),
    };

    /// <summary>How much vertical room one mini-row item needs in upright mode:
    /// one line per character, plus the inter-chip gap.</summary>
    private double VerticalItemStep(MiniItem item)
    {
        if (item.Kind == MiniKind.Led) return 16;
        var size = MiniTextStyle(item).Size;
        return Math.Max(1, MiniItemText(item).Length) * (size + 3) + 8;
    }

    /// <summary>The upright capsule's target length for the current row.</summary>
    private double VerticalTextLength()
    {
        var length = 10.0;
        foreach (var item in BuildMiniRow()) length += VerticalItemStep(item);
        return length;
    }

    // ------------------------------------------------------ context menu

    private void DrawContextMenu(SKCanvas canvas)
    {
        const double menuW = ContextMenuWidth, itemH = ContextMenuRowHeight;
        var items = _contextMenuItems;
        // The same height the clamp and the hit test use; the array is the one
        // place the row count is written down.
        var menuH = ContextMenuHeight;
        var x = (float)_contextMenuX;
        var y = (float)_contextMenuY;

        // Popovers grow from their trigger, not from their own centre: the menu
        // hangs off the pill, so it scales out of the edge nearest the click.
        // The whole block draws (and hit-tests) inside one frame so the scaled
        // menu and its buttons can never disagree about where a row is.
        var appear = IslandMotion.ReducedMotion
            ? 1.0
            : Easings.EaseOutCubic(Math.Min(1, _contextMenuAge / MenuOpenSeconds));
        var anchorX = x + (float)menuW / 2;
        canvas.Save();
        canvas.Translate(anchorX, y);
        canvas.Scale((float)(0.96 + 0.04 * appear));
        canvas.Translate(-anchorX, -y);

        InControlFrame(canvas, () =>
        {
            Material.DrawFloatingSurface(canvas,
                new SKRect(x, y, x + (float)menuW, y + (float)menuH), Material.MenuRadius,
                alpha: appear);

            var rowY = y + 5f;
            foreach (var (label, action, danger) in items)
            {
                var hovering = _cursorX >= x && _cursorX <= x + menuW && _cursorY >= rowY && _cursorY <= rowY + itemH;
                var rowBounds = new SKRect(x, (float)rowY, (float)(x + menuW), (float)(rowY + itemH));
                var pressed = IsPressed(rowBounds);
                if (hovering)
                {
                    FillRound(canvas, x + 4, rowY + 2, (float)menuW - 8, (float)itemH - 4, 8,
                        ShellUi.Fade(ShellUi.CardHover, appear));
                }
                if (pressed)
                {
                    FillRound(canvas, x + 4, rowY + 2, (float)menuW - 8, (float)itemH - 4, 8,
                        ShellUi.Fade(PressVeil, appear));
                }
                var ink = danger ? ShellUi.Danger : (hovering ? ShellUi.Text : ShellUi.Fade(ShellUi.Text, 0.9f));
                TextKit.Draw(canvas, label, x + 14, rowY + 10, 12, ShellUi.Fade(ink, appear), TextKit.Semibold);
                RegisterButton(rowBounds, action);
                rowY += (float)itemH;
            }
        });
        canvas.Restore();
    }

    // ------------------------------------------------------ widget dispatch

    /// <summary>Draw a widget's body. Cards can be Compact/Standard/Large:
    /// the card box's height is already scaled by the widget's size factor,
    /// so the body content is drawn through that same scale — anchored to the
    /// card's top-left with the virtual width widened to compensate, so the
    /// horizontal layout lands on the same pixels. Text, icons and rows grow
    /// and shrink with the box instead of overflowing a short card or leaving
    /// a large one mostly empty. Registered buttons and cursor-based hover are
    /// mapped into the scaled local frame (like the rotated pill does).</summary>
    private void DrawWidgetBody(SKCanvas canvas, float left, float top, float width, string id, WinotchSettings settings)
    {
        using var font = TextKit.UseFontFamily(FontChoice.FamilyOf(settings.Appearance.Font),
            FontChoice.CustomFile(settings.Appearance.Font));
        var f = (float)settings.Widgets.SizeFor(id).Factor();
        DrawWidgetBodyCoreScaled(canvas, left, top, width, id, settings, f);
    }

    private void DrawWidgetBodyCoreScaled(SKCanvas canvas, float left, float top, float width,
        string id, WinotchSettings settings, float f)
    {
        if (f == 1f)
        {
            DrawWidgetBodyCore(canvas, left, top, width, id, settings);
            return;
        }
        canvas.Save();
        canvas.Translate(left, top);
        canvas.Scale(f, f);
        InControlFrame(canvas, () => DrawWidgetBodyCore(canvas, 0, 0, width / f, id, settings));
        canvas.Restore();
    }

    private void DrawWidgetBodyCore(SKCanvas canvas, float left, float top, float width, string id, WinotchSettings settings)
    {
        switch (id)
        {
            case "clock": DrawClockWidget(canvas, left, top, width); break;
            case "system": DrawSystemWidget(canvas, left, top, width, settings); break;
            case "media": DrawMediaWidget(canvas, left, top, width); break;
            case "notes": DrawNotesWidget(canvas, left, top, width, settings); break;
            case "weather": DrawWeatherWidget(canvas, left, top, width, settings); break;
            case "launcher": DrawLauncherWidget(canvas, left, top, width, settings); break;
            case "focus": DrawFocusWidget(canvas, left, top, width); break;
            case "clipboard": DrawClipboardWidget(canvas, left, top, width); break;
            case "calendar": DrawCalendarWidget(canvas, left, top, width, settings); break;
            case "actions": DrawQuickActionsWidget(canvas, left, top, width, settings); break;
            case "inbox": DrawInboxWidget(canvas, left, top, width, settings); break;
        }
    }

    /// <summary>One card's header. The left is its kicker; the right is a single
    /// slot that carries the card's quiet status while the pointer is elsewhere
    /// and the management controls once it arrives. Sharing one slot is what
    /// lets eleven cards sit in a panel without a permanent band of grey glyphs
    /// over every one of them — and it means the controls never move, so the
    /// place you learn is the place they appear.
    /// </summary>
    private void DrawCardHeader(SKCanvas canvas, float left, float top, float width, string id,
        WinotchSettings settings)
    {
        var right = left + width;
        var enabled = settings.Widgets.Enabled;
        var index = enabled.IndexOf(id);
        var cy = top + 18;
        var lit = string.Equals(_cardChromeLit, id, StringComparison.Ordinal);

        var headerColor = GlossySkin
            ? _resolvedTheme.IsLight ? Col.Rgba(0x39, 0x48, 0x5C) : Col.Rgba(0xDC, 0xE6, 0xF4)
            : ShellUi.Muted;

        // Kicker: small caps on the card's grid. Half a pixel of tracking is what
        // keeps 8.5px mono from reading as a smudge, and the width reserved on
        // the right stops a long name running into the status slot.
        var headerLabel = ShellUi.Ellipsize(WidgetSettings.CardTitle(id).ToUpperInvariant(),
            Math.Max(40, width - 150), 8.5f, TextKit.Monospace);
        TextKit.Draw(canvas, headerLabel, left + 16, top + 10, 8.5f,
            headerColor, TextKit.Monospace, tracking: 0.55f);

        if (lit)
        {
            var alpha = _cardChromeAlpha;
            if (alpha <= 0.01) return;
            // Grows out of the cluster's own corner rather than its centre: the
            // controls belong to this card and appear where they will stay.
            var anchorX = right - 22;
            var appear = 0.94f + 0.06f * (float)alpha;
            canvas.Save();
            canvas.Translate(anchorX, cy);
            canvas.Scale(appear);
            canvas.Translate(-anchorX, -cy);
            // Run the cluster through the same control-frame bookkeeping as the
            // bodies: its buttons are drawn under a scale, so their hit rects
            // must be mapped out of that frame as the cluster grows in.
            InControlFrame(canvas,
                () => DrawCardControls(canvas, id, enabled, index, right, cy, alpha));
            canvas.Restore();
            DrawArrowFlash(canvas, id, right, cy, alpha, index, enabled.Count);
            return;
        }

        // The status has the 104px between the label's reserve and the card's
        // right margin. No card can push it under the kicker.
        var meta = ShellUi.Ellipsize(CardMeta(id, settings), 104f, 8.5f, TextKit.Monospace);
        if (meta.Length > 0)
        {
            var metaWidth = TextKit.MeasureTracked(meta, 8.5f, TextKit.Monospace, 0.35f);
            // Full strength: at 8.5px a translucent grey falls under 4.5:1 on the
            // light card. The status reads as quiet because of its size and its place,
            // not because it has been faded below legibility.
            TextKit.Draw(canvas, meta, right - 16 - metaWidth, top + 10, 8.5f,
                headerColor, TextKit.Monospace, tracking: 0.35f);
        }
        DrawArrowFlash(canvas, id, right, cy, 0.95, index, enabled.Count);
    }

    /// <summary>The quiet status a card shows at rest — the one number or name
    /// worth reading without opening anything.</summary>
    private string CardMeta(string id, WinotchSettings settings) => id switch
    {
        "notes" => settings.Widgets.Notes.Length == 0 ? "" : $"{settings.Widgets.Notes.Length} CHARS",
        "weather" => (Weather?.City ?? settings.Widgets.Weather.City ?? "").ToUpperInvariant(),
        "launcher" => settings.Widgets.LauncherApps.Count == 0 ? "" : $"{settings.Widgets.LauncherApps.Count} APPS",
        "focus" => Focus.IsActive
            ? Focus.CompletedFocusCycles > 0
                ? $"SESSION {Focus.CompletedFocusCycles + 1}"
                : Focus.PhaseLabel.ToUpperInvariant()
            : $"{settings.Widgets.FocusMinutes} / {settings.Widgets.BreakMinutes}",
        "clipboard" => ClipboardItems.Count == 0 ? "" : $"{ClipboardItems.Count} ITEMS",
        _ => "",
    };

    /// <summary>The management cluster: remove, configure, and the two moves.
    /// Only live controls are painted — an arrow with nowhere to go is left out
    /// rather than greyed, because a disabled control still reads as a target.
    /// The rows keep their slots either way, so the cluster does not shuffle as
    /// a card moves through the stack.</summary>
    private void DrawCardControls(SKCanvas canvas, string id, IReadOnlyList<string> enabled,
        int index, float right, float cy, double alpha)
    {
        DrawCardIconButton(canvas, right - 22, cy, "\uE711", () => RemoveWidget(id), alpha);
        var cx = right - 22;

        var edit = CardEditorAction(id);
        if (edit is not null)
        {
            DrawCardIconButton(canvas, cx - 30, cy, "\uE713", edit, alpha);
        }

        var downX = cx - (edit is not null ? 60 : 30);
        if (index >= 0 && index < enabled.Count - 1)
        {
            DrawCardIconButton(canvas, downX, cy, "\uE70D", () => MoveWidget(id, 1), alpha);
        }

        var upX = downX - 30;
        if (index > 0)
        {
            DrawCardIconButton(canvas, upX, cy, "\uE70E", () => MoveWidget(id, -1), alpha);
        }
    }

    /// <summary>The confirmation flash for a move, drawn from the card's own
    /// state rather than the hover cluster. After a reorder the pointer usually
    /// lands on the neighbour that took the clicked card's slot, so the card
    /// that moved is no longer the lit one. The cluster slots are fixed for a
    /// given card, so the flash can find its arrow without the buttons being
    /// painted — but the slots shift left by one when there is no ⚙.</summary>
    private void DrawArrowFlash(SKCanvas canvas, string id, float right, float cy, double alpha,
        int index, int count)
    {
        if (_arrowFlashId != id || DateTime.UtcNow - _arrowFlashAt >= ArrowFlashLifetime) return;
        // Only flash an arrow the cluster still offers in the new slot: a card
        // that moved to the top has no ↑, and a flash there would promise a
        // control that was deliberately left out.
        if (_arrowFlashDir > 0 ? index >= count - 1 : index <= 0) return;
        var hasEdit = CardEditorAction(id) is not null;
        var flashX = _arrowFlashDir > 0
            ? right - (hasEdit ? 82 : 52)
            : right - (hasEdit ? 112 : 82);
        ShellUi.FillCircle(canvas, flashX, cy, 15, ShellUi.Fade(ShellUi.Accent, alpha));
        ShellUi.DrawGlyph(canvas, _arrowFlashDir > 0 ? "\uE70D" : "\uE70E",
            flashX, cy, 12.5f, ShellUi.Fade(ShellUi.OnAccent, alpha));
    }

    /// <summary>The gear action for a card, or null for a card that has no
    /// editor. Shared by the cluster and the move-flash so the two cannot drift
    /// apart when the gear is absent (Focus has no editor).</summary>
    private Action? CardEditorAction(string id) => id switch
    {
        "notes" => () => NotesEditRequested?.Invoke(),
        "weather" => () => WeatherEditRequested?.Invoke(),
        "launcher" => () => LauncherEditRequested?.Invoke(),
        "system" => () => SystemMetricsEditRequested?.Invoke(),
        "calendar" => () => CalendarSourceEditRequested?.Invoke(),
        // Cards with nothing else to configure just pick their size.
        "clock" or "media" or "clipboard" or "actions" or "inbox" =>
            () => CardSizeEditRequested?.Invoke(id),
        _ => null,
    };

    private const float AddMenuWidth = 172f;
    private const float AddMenuCaptionHeight = 26f;
    private const float AddMenuRowHeight = 30f;
    private const float AddMenuFooter = 8f;

    // The card band under the header. The stack's first card starts 4px below
    // the band (the header's own breathing space), and a scrolled stack keeps
    // 4px above the bottom edge so the last card's antialiased border is never
    // shaved by the clip.
    private const float PanelContentTop = 62f;
    private const float PanelFirstCardTop = 66f;
    private const float PanelBottomPad = 12f;
    private const float PanelScrollBreathing = 4f;
    private const float PanelScrollTrackTop = 72f;
    private const float PanelScrollTrackInset = 14f;
    private const float PanelScrollbarWidth = 12f;
    private const float PanelScrollbarCenterInset = 6.5f;
    private const float PanelScrollThumbWidth = 2.5f;
    private const float PanelScrollThumbHoverWidth = 4.5f;
    private const float PanelScrollThumbRadius = 1.25f;
    private const float PanelScrollThumbMin = 24f;

    /// <summary>The floating add-widget menu's bounds, right-aligned to the
    /// expanded panel. Both the hover keep-alive and the drawing read it, so the
    /// clickable rows and the region that keeps them open cannot disagree.</summary>
    private SKRect AddMenuRect()
    {
        var rows = Math.Max(AvailableWidgets().Count, 1);
        // A caption line, then the rows. The menu is where cards are added, so
        // it is also where a reader can find out how the cards are managed —
        // otherwise the ✕ and ⚙ only exist for whoever happens to hover.
        var height = AddMenuCaptionHeight + rows * AddMenuRowHeight + AddMenuFooter;
        var right = (float)(_x + _w - 14);
        var left = Math.Max(8, right - AddMenuWidth);
        // A bottom-docked panel grows upward from the work-area edge, so the
        // menu mirrors above it. Every dock mode is then clamped to the screen:
        // the last rows can never land under the taskbar or off the monitor.
        var limit = BottomEdge ? DockBottom : CanvasHeight;
        var top = BottomEdge ? (float)_y - height - 6 : (float)_y + 62;
        top = Math.Clamp(top, 8, Math.Max(8, (float)limit - height - 8));
        return new SKRect(left, top, left + AddMenuWidth, top + height);
    }

    private void DrawAddMenu(SKCanvas canvas)
    {
        var available = AvailableWidgets();
        var rowH = AddMenuRowHeight;
        var menu = AddMenuRect();
        var x = menu.Left;
        var top = menu.Top;
        var width = menu.Width;
        var height = menu.Height;

        Material.DrawFloatingSurface(canvas, new SKRect(x, top, x + width, top + height),
            Material.MenuRadius);

        TextKit.Draw(canvas, "HOVER A CARD TO MANAGE", x + 14, top + 9, 8.5f,
            ShellUi.Muted, TextKit.Monospace, tracking: 0.4f);

        if (available.Count == 0)
        {
            TextKit.Draw(canvas, "All widgets added", x + 14, top + 26, 11, ShellUi.Fade(ShellUi.Muted, 1));
            return;
        }

        var rowY = top + AddMenuCaptionHeight;
        foreach (var id in available)
        {
            var rowRect = new SKRect(x, rowY, x + width, rowY + rowH);
            var hovering = _cursorX >= x && _cursorX <= x + width && _cursorY >= rowY && _cursorY <= rowY + rowH;
            if (hovering) AnyHoverButton = true;
            var pressed = IsPressed(rowRect);
            if (hovering || pressed)
            {
                FillRound(canvas, x + 4, rowY + 2, width - 8, rowH - 4, 7, ShellUi.CardHover);
                if (pressed) FillRound(canvas, x + 4, rowY + 2, width - 8, rowH - 4, 7, PressVeil);
            }
            TextKit.Draw(canvas, WidgetSettings.Labels[id], x + 14, rowY + 9, 12,
                hovering || pressed ? ShellUi.Text : ShellUi.Fade(ShellUi.Text, 0.85f));
            var type = id;
            RegisterButton(new SKRect(x, rowY, x + width, rowY + rowH), () => { AddWidget(type); _addMenuOpen = false; });
            rowY += rowH;
        }
    }

    private List<string> AvailableWidgets()
    {
        var settings = CurrentSettings;
        return WidgetSettings.Known
            .Where(id => !settings.Widgets.Enabled.Contains(id))
            .Where(id => id != "focus" || settings.Features.FocusTimerEnabled)
            .Where(id => id != "clipboard" || settings.Features.ClipboardHistoryEnabled)
            .ToList();
    }

    // ------------------------------------------------------ widget bodies

    private void DrawCalendarWidget(SKCanvas canvas, float left, float top, float width, WinotchSettings settings)
    {
        var meeting = CalendarService.From(settings.Widgets.Calendar, DateTimeOffset.Now);
        // The target shares the body's local space, so it starts on the status
        // line at every size; the header registers after the body and wins the
        // sliver where the two overlap.
        var bodyTop = top + 30f;
        var x = left + 28;
        if (meeting is null)
        {
            var source = settings.Widgets.Calendar.UseWindowsCalendars
                ? "No upcoming Windows calendar events."
                : string.IsNullOrWhiteSpace(settings.Widgets.Calendar.FilePath)
                    ? "Import a local .ics calendar to see meetings."
                    : "No upcoming meetings found.";
            TextKit.Draw(canvas, source, left + 16, top + 44, 11f, ShellUi.Fade(ShellUi.Muted, 0.95f));
            RegisterButton(new SKRect(left + 8, bodyTop, left + width - 8, top + 76), CalendarEditRequested);
            return;
        }

        var now = DateTimeOffset.Now;
        var startsIn = meeting.Start - now;
        var status = startsIn <= TimeSpan.Zero
            ? "IN PROGRESS"
            : startsIn < TimeSpan.FromMinutes(1) ? "STARTING NOW"
            : startsIn < TimeSpan.FromHours(1) ? $"IN {(int)Math.Ceiling(startsIn.TotalMinutes)} MIN"
            : meeting.Start.ToLocalTime().ToString(settings.General.Use24HourClock ? "ddd H:mm" : "ddd h:mm tt");
        // A rule down the left is the event's block on a day grid; it ties the
        // three lines together and gives the card a spine to read against.
        FillRound(canvas, left + 16, top + 32, 2.5f, 42, 1.25f, ShellUi.Fade(ShellUi.Accent, 0.8f));
        TextKit.Draw(canvas, status.ToUpperInvariant(), x, top + 30, 9f, ShellUi.Accent,
            TextKit.Monospace, tracking: 0.5f);
        // The whole card under the header opens the source picker, matching the
        // wash-and-lift the card shows on hover: a card that lights up as a
        // target must be one wherever the pointer lands on it.
        RegisterButton(new SKRect(left + 6, bodyTop, left + width - 6, top + 80), CalendarSourceEditRequested);
        TextKit.Draw(canvas, ShellUi.Ellipsize(meeting.Title, width - 46, 12.5f, TextKit.Semibold),
            x, top + 45, 12.5f, ShellUi.Text, TextKit.Semibold);
        var detail = meeting.Location is { Length: > 0 } location
            ? $"{meeting.Start.ToLocalTime():t}–{meeting.End.ToLocalTime():t}  ·  {location}"
            : $"{meeting.Start.ToLocalTime():t}–{meeting.End.ToLocalTime():t}";
        TextKit.Draw(canvas, ShellUi.Ellipsize(detail, width - 46, 10f, TextKit.Regular),
            x, top + 63, 10f, ShellUi.Fade(ShellUi.Muted, 1));
    }

    private void DrawQuickActionsWidget(SKCanvas canvas, float left, float top, float width, WinotchSettings settings)
    {
        var actions = settings.Widgets.QuickActions;
        if (actions.Count == 0)
        {
            TextKit.Draw(canvas, "Choose actions in Settings.", left + 14, top + 44, 11f, ShellUi.Fade(ShellUi.Muted, 0.95f));
            return;
        }

        var cols = Math.Clamp((int)((width - 20) / 108), 1, 3);
        var buttonWidth = (width - 20 - (cols - 1) * 6) / cols;
        const float rowHeight = 34f;
        for (var i = 0; i < actions.Count; i++)
        {
            var id = actions[i];
            if (!QuickActionCatalog.Labels.TryGetValue(id, out var label)) continue;
            var col = i % cols;
            var row = i / cols;
            var x = left + 10 + col * (buttonWidth + 6);
            var y = top + 34 + row * (rowHeight + 4);
            var rect = new SKRect(x, y, x + buttonWidth, y + rowHeight);
            var hovering = rect.Contains(new SKPoint((float)_cursorX, (float)_cursorY));
            if (hovering) AnyHoverButton = true;
            var pressed = IsPressed(rect);
            var selected = id == "quiet" && _quickQuietMode;
            canvas.Save();
            if (pressed)
            {
                canvas.Translate(rect.MidX, rect.MidY);
                canvas.Scale(0.98f);
                canvas.Translate(-rect.MidX, -rect.MidY);
            }
            // Outlined at rest, filled on hover, solid when on: one accent shape
            // per card, and the rest is type on the paper.
            if (selected)
            {
                FillRound(canvas, rect.Left, rect.Top, rect.Width, rect.Height, 9, ShellUi.Accent);
            }
            else
            {
                if (hovering) FillRound(canvas, rect.Left, rect.Top, rect.Width, rect.Height, 9, ShellUi.CardHover);
                // The same outline as a chip: on the card's paper a 60%-Stroke
                // edge is invisible, so the button read as text with air around
                // it. Text at 24% is the faintest line that still closes a shape.
                ShellUi.StrokeRound(canvas, rect.Left, rect.Top, rect.Width, rect.Height, 9, 1f,
                    ShellUi.Fade(ShellUi.Text, hovering ? 0.34f : 0.24f));
            }
            if (pressed)
            {
                FillRound(canvas, rect.Left, rect.Top, rect.Width, rect.Height, 9, PressVeil);
            }
            var buttonText = ShellUi.Ellipsize(id == "quiet" && _quickQuietMode ? "Quiet on" : label,
                buttonWidth - 12, 10.5f, TextKit.Semibold);
            TextKit.DrawCentered(canvas, buttonText, rect.MidX, rect.MidY, 10.5f,
                selected ? ShellUi.OnAccent : hovering ? ShellUi.Text : ShellUi.Fade(ShellUi.Text, 0.88f),
                TextKit.Semibold);
            canvas.Restore();
            RegisterButton(rect, id == "quiet" ? ToggleQuickQuietMode : () => QuickActionRequested?.Invoke(id));
        }
    }

    private void DrawInboxWidget(SKCanvas canvas, float left, float top, float width, WinotchSettings settings)
    {
        if (InboxItems.Count == 0)
        {
            TextKit.Draw(canvas, "Notification history is empty.", left + 16, top + 48, 11f, ShellUi.Fade(ShellUi.Muted, 0.95f));
            TextKit.Draw(canvas, "Windows alerts: Settings → Widgets & features", left + 16, top + 66, 9.5f,
                ShellUi.Fade(ShellUi.Muted, 0.85f));
            return;
        }

        var unread = InboxItems.Count(item => !item.Read);
        // "0 NEW" reads like a count that failed; the state has a name.
        var count = unread == 0 ? "ALL READ" : unread == 1 ? "1 NEW" : $"{unread} NEW";
        TextKit.Draw(canvas, count, left + 16, top + 34, 9f,
            ShellUi.Fade(unread > 0 ? ShellUi.Accent : ShellUi.Muted, 0.95f),
            TextKit.Monospace, tracking: 0.5f);

        RegisterButton(ChipRight(canvas, "Clear", left + width - 16, top + 48, false), ClearInboxRequested);
        if (!settings.WindowsNotificationInboxEnabled && !InboxItems.Any(item => item.Id.StartsWith("windows:", StringComparison.Ordinal)))
        {
            TextKit.Draw(canvas, "Windows alerts are off · Settings → Widgets", left + 16, top + 60, 9.5f,
                ShellUi.Fade(ShellUi.Muted, 0.85f));
        }
        var rows = Math.Min(4, InboxItems.Count);
        for (var i = 0; i < rows; i++)
        {
            var item = InboxItems[i];
            var rowY = top + 68 + i * 42;
            var row = new SKRect(left + 8, rowY, left + width - 8, rowY + 36);
            var hovering = row.Contains(new SKPoint((float)_cursorX, (float)_cursorY));
            var pressed = IsPressed(row);
            if (hovering || pressed)
            {
                AnyHoverButton = true;
                FillRound(canvas, row.Left, row.Top, row.Width, row.Height, 8, ShellUi.Fade(ShellUi.CardHover, 0.6f));
                if (pressed) FillRound(canvas, row.Left, row.Top, row.Width, row.Height, 8, PressVeil);
            }
            // An unread row is marked by a dot, not only by its title being
            // brighter: colour alone is not a reliable reading of "new".
            ShellUi.FillCircle(canvas, left + 17, rowY + 11, 2.6f,
                item.Read ? ShellUi.Fade(ShellUi.Hairline, 1) : ShellUi.Accent);
            var title = ShellUi.Ellipsize(item.Title, width - 64, 11.5f, TextKit.Semibold);
            TextKit.Draw(canvas, title, left + 31, rowY + 3, 11.5f,
                item.Read ? ShellUi.Fade(ShellUi.Muted, 1) : ShellUi.Text, TextKit.Semibold);
            var body = string.IsNullOrWhiteSpace(item.Body) ? item.CreatedAt.ToLocalTime().ToString("t") : item.Body;
            TextKit.Draw(canvas, ShellUi.Ellipsize(body, width - 64, 9.5f, TextKit.Regular), left + 31, rowY + 19, 9.5f,
                ShellUi.Fade(ShellUi.Muted, item.Read ? 0.8 : 1));
            if (i < rows - 1)
            {
                FillRound(canvas, left + 16, rowY + 38, width - 32, 1, 0.5f, ShellUi.Fade(ShellUi.Hairline, 0.7f));
            }
            var id = item.Id;
            RegisterButton(row, () => MarkInboxReadRequested?.Invoke(id));
        }
    }

    private void DrawClockWidget(SKCanvas canvas, float left, float top, float width)
    {
        // The card's one gesture: the time as display type, hung from the card's
        // own margin instead of centred, with the date set under it as a tracked
        // kicker. -0.03em is what 34px wants: the font's natural advances read
        // loose at display sizes.
        TextKit.Draw(canvas, ClockText(CurrentSettings), left + 16, top + 28, 34,
            ShellUi.Text, TextKit.Semibold, tracking: -1.0f);
        var date = DateText(CurrentSettings);
        if (date.Length > 0)
        {
            TextKit.Draw(canvas, date.ToUpperInvariant(), left + 18, top + 70, 9.5f,
                ShellUi.Fade(ShellUi.Muted, 0.95f), TextKit.Monospace, tracking: 0.5f);
        }
    }

    private void DrawSystemWidget(SKCanvas canvas, float left, float top, float width, WinotchSettings settings)
    {
        var metrics = settings.Widgets.SystemMetrics;
        // A metric is a label, a value and — where the value is a proportion — a
        // hairline poured to that proportion. The numbers are the point, but the
        // bar is what makes "busy or idle?" answerable without reading digits.
        var rows = new List<(string Label, string Value, SKTypeface? Face, string? Icon, double? Level, Col? LevelColor)>();
        if (metrics.Cpu) rows.Add(("CPU", $"{SystemStats.CpuPercent:0}%", null, null, SystemStats.CpuPercent / 100.0, null));
        if (metrics.Memory) rows.Add(("MEM", $"{SystemStats.MemoryPercent:0}%", null, null, SystemStats.MemoryPercent / 100.0, null));
        if (metrics.Battery)
        {
            rows.Add(("BAT", $"{Battery.Percent}%", null, Battery.IsCharging ? "\uE945" : null,
                Battery.Percent / 100.0,
                Battery.IsCharging ? ShellUi.Ok : Battery.Percent <= 20 ? ShellUi.Danger : null));
        }
        if (metrics.Network)
        {
            // The arrows come from the emoji face: the mono faces on Windows do
            // not all carry U+2191/2193, and a missing arrow is a blank gap.
            rows.Add(("NET", $"{SystemStats.NetDownKbps:0} \u2193  {SystemStats.NetUpKbps:0} \u2191 KB/s",
                TextKit.Emoji, null, null, null));
        }
        if (rows.Count == 0) rows.Add(("—", "No metrics enabled", null, null, null, null));

        var contentLeft = left + 16;
        var contentRight = left + width - 16;
        var rowY = top + 32f;
        foreach (var (label, value, face, icon, level, levelColor) in rows)
        {
            TextKit.Draw(canvas, label, contentLeft, rowY + 2, 9f,
                ShellUi.Fade(ShellUi.Muted, 1), TextKit.Monospace, tracking: 0.5f);
            var valueFace = face ?? TextKit.Monospace;
            // A narrow column can make the widest value (the network pair, or
            // "No metrics enabled") wider than the row; clip it there so it can
            // never run back over its own label.
            var shownValue = ShellUi.Ellipsize(value,
                contentRight - contentLeft - (icon is null ? 0 : 22), 10.5f, valueFace);
            var valueWidth = TextKit.Measure(shownValue, 10.5f, valueFace);
            // The charging bolt sits 8px beyond the number's right edge. At
            // 1px it read as a stray mark touching the percentage; at 8 it is
            // a separate badge.
            TextKit.Draw(canvas, shownValue, contentRight - valueWidth - (icon is null ? 0 : 22),
                rowY, 10.5f, ShellUi.Text, valueFace);
            if (icon is not null)
            {
                ShellUi.DrawGlyph(canvas, icon, contentRight - 8, rowY + 7, 11.5f, ShellUi.Ok);
            }
            if (level is { } fill)
            {
                // A gauge, not an underline: 3px ticks 4px apart, poured from
                // the left. The desk widget reads a proportion as a count of
                // ticks, which answers "busy or idle?" without comparing two
                // line lengths — and two dashed strokes draw it, not fifty.
                ShellUi.DrawTickMeter(canvas, contentLeft, contentRight, rowY + 16, 4,
                    fill, ShellUi.Fade(levelColor ?? ShellUi.Accent, 0.7f),
                    ShellUi.Fade(ShellUi.Text, 0.12f));
            }
            rowY += 24;
        }
    }

    private void DrawMediaWidget(SKCanvas canvas, float left, float top, float width)
    {
        if (Media is not { } media)
        {
            // The card is gone — drop the drag-strip hit rects so a click at
            // the old location cannot grab a control that is not there.
            ClearMediaDragRects();
            return;
        }
        var settings = CurrentSettings;
        if (settings.General.Style == NotchStyle.Notch && settings.General.Edge == PillEdge.Top)
        {
            DrawNotchMediaWidget(canvas, left, top, width, media);
            return;
        }
        var right = left + width;

        // Sleeve, then the text block, then the transport on the far right: the
        // card reads left to right like a record beside its controls. The play
        // button is the only solid shape on it — the other two are quiet, so
        // there is one obvious thing to press.
        const float artSize = 42f;
        var artRect = new SKRect(left + 16, top + 27, left + 16 + artSize, top + 27 + artSize);
        FillRound(canvas, artRect.Left, artRect.Top, artRect.Width, artRect.Height, 8,
            ShellUi.Fade(ShellUi.Text, 0.08));
        if (media.ArtBase64 is { Length: > 0 } artB64 && TryGetArt(artB64, (int)artSize, out var art))
        {
            canvas.Save();
            canvas.ClipRoundRect(new SKRoundRect(artRect, 8), SKClipOperation.Intersect, true);
            canvas.DrawBitmap(art!, artRect);
            canvas.Restore();
        }
        else
        {
            ShellUi.DrawGlyph(canvas, "\uE189", artRect.MidX, artRect.MidY, 17, ShellUi.Accent);
        }

        var textLeft = artRect.Right + 14;
        // The transport reserve is the text block's right edge: a long title
        // ellipsizes before it reaches the buttons instead of under them.
        var transportLeft = right - 94;
        var textWidth = Math.Max(40, transportLeft - textLeft - 8);
        TextKit.DrawLeftCentered(canvas,
            ShellUi.Ellipsize(media.Title.Length > 0 ? media.Title : "Untitled", textWidth, 12.5f, TextKit.Semibold),
            textLeft, top + 39, 12.5f, ShellUi.Text, TextKit.Semibold);
        TextKit.DrawLeftCentered(canvas,
            ShellUi.Ellipsize(media.Artist.Length > 0 ? media.Artist : "Unknown artist", textWidth, 10f, TextKit.Regular),
            textLeft, top + 55, 10f, ShellUi.Fade(ShellUi.Muted, 1), TextKit.Regular);

        // Centred on the artwork, and low enough that the cells clear the
        // header's control band: the transport used to sit under the ✕, so a
        // click aimed at the close button could skip the track instead. The
        // three cells tile exactly, so no button steals its neighbour's click.
        var transportCy = top + 48;
        const float cellWidth = 28f;
        var nextCell = new SKRect(right - 2 - cellWidth, transportCy - 14, right - 2, transportCy + 14);
        var playCell = new SKRect(nextCell.Left - cellWidth, nextCell.Top, nextCell.Left, nextCell.Bottom);
        var prevCell = new SKRect(playCell.Left - cellWidth, playCell.Top, playCell.Left, playCell.Bottom);
        DrawTransportButton(canvas, prevCell, "\uE892", MediaPrevRequested);
        DrawTransportButton(canvas, nextCell, "\uE893", MediaNextRequested);
        var playHovering = playCell.Contains(new SKPoint((float)_cursorX, (float)_cursorY));
        if (playHovering) AnyHoverButton = true;
        var pressed = IsPressed(playCell);
        // The primary action grows a touch under the pointer; it was the one
        // control on this card that gave no hover answer at all.
        ShellUi.FillCircle(canvas, playCell.MidX, transportCy,
            pressed ? 13f : playHovering ? 15f : 14f,
            ShellUi.Fade(ShellUi.Accent, playHovering || pressed ? 1 : 0.95));
        if (pressed) ShellUi.FillCircle(canvas, playCell.MidX, transportCy, 13f, PressVeil);
        ShellUi.DrawGlyph(canvas, media.Playing ? "\uE769" : "\uE768", playCell.MidX, transportCy,
            pressed ? 12f : 12.5f, ShellUi.OnAccent);
        RegisterButton(playCell, MediaPlayPauseRequested);

        DrawSeekBar(canvas, left, top, right, media);
        DrawVolumeRow(canvas, left, top, right);
    }

    /// <summary>The notch's expanded now-playing card: artwork and track details,
    /// a seekable timeline with time labels, centered transport controls, and
    /// the system-volume row.</summary>
    /// <summary>Drop the cached seek and volume strips. They are not buttons,
    /// so the content clip cannot retire them; the caller must clear them when
    /// the media card stops being painted.</summary>
    private void ClearMediaDragRects()
    {
        _mediaSeekEnabled = false;
        _mediaTimelineRect = SKRect.Empty;
        _mediaTimelineRectScreen = SKRect.Empty;
        _mediaVolumeRect = SKRect.Empty;
        _mediaVolumeRectScreen = SKRect.Empty;
    }

    private void DrawNotchMediaWidget(SKCanvas canvas, float left, float top, float width,
        MediaSnapshot media)
    {
        var right = left + width;
        var artRect = new SKRect(left + 14, top + 40, left + 68, top + 94);
        FillRound(canvas, artRect.Left, artRect.Top, artRect.Width, artRect.Height, 9,
            ShellUi.Fade(ShellUi.Text, 0.08));
        if (media.ArtBase64 is { Length: > 0 } artB64 && TryGetArt(artB64, 54, out var art))
        {
            canvas.Save();
            canvas.ClipRoundRect(new SKRoundRect(artRect, 9), SKClipOperation.Intersect, true);
            canvas.DrawBitmap(art!, artRect);
            canvas.Restore();
        }
        else
        {
            ShellUi.DrawGlyph(canvas, "\uE189", artRect.MidX, artRect.MidY, 22, ShellUi.Accent);
        }

        var textLeft = left + 82;
        var textWidth = Math.Max(50, right - textLeft - 18);
        TextKit.DrawLeftCentered(canvas,
            ShellUi.Ellipsize(media.Title.Length > 0 ? media.Title : "Untitled", textWidth, 14f, TextKit.Semibold),
            textLeft, top + 59, 14f, ShellUi.Text, TextKit.Semibold);
        TextKit.DrawLeftCentered(canvas,
            ShellUi.Ellipsize(media.Artist.Length > 0 ? media.Artist : "Unknown artist", textWidth, 11.5f, TextKit.Regular),
            textLeft, top + 79, 11.5f, ShellUi.Fade(ShellUi.Muted, 1), TextKit.Regular);

        DrawNotchSeekBar(canvas, left + 14, top + 112, right - 14, media);

        var controlsY = top + 145;
        var center = left + width / 2;
        DrawIconButton(canvas, center - 42, controlsY, "\uE892", MediaPrevRequested);
        var playIn = Math.Abs(_cursorX - center) <= 20 && Math.Abs(_cursorY - controlsY) <= 20;
        var playDown = IsPressed(new SKRect(center - 20, controlsY - 20, center + 20, controlsY + 20));
        if (playIn) AnyHoverButton = true;
        ShellUi.FillCircle(canvas, center, controlsY, playDown ? 16f : playIn ? 18f : 17f,
            ShellUi.Fade(ShellUi.Accent, playIn || playDown ? 1 : 0.92));
        ShellUi.DrawGlyph(canvas, media.Playing ? "\uE769" : "\uE768", center, controlsY, 15, ShellUi.OnAccent);
        RegisterButton(new SKRect(center - 20, controlsY - 20, center + 20, controlsY + 20),
            MediaPlayPauseRequested);
        DrawIconButton(canvas, center + 42, controlsY, "\uE893", MediaNextRequested);

        var volumeCy = top + 177;
        DrawIconButton(canvas, left + 24, volumeCy, VolumeGlyph.For(_mediaVolumeMuted),
            _mediaVolumeAvailable ? VolumeMuteRequested : null);
        var volumeLevel = Math.Clamp(_volumePreview ?? _mediaVolumeLevel, 0f, 1f);
        var volumeLabel = _mediaVolumeMuted ? "Muted" : $"{Math.Round(volumeLevel * 100)}%";
        var volumeLabelWidth = TextKit.Measure(volumeLabel, 9f, TextKit.Semibold);
        TextKit.Draw(canvas, volumeLabel, right - 16 - volumeLabelWidth, volumeCy - 6, 9f,
            _mediaVolumeMuted ? ShellUi.Ok : ShellUi.Fade(ShellUi.Muted, 1), TextKit.Semibold);
        var volumeLeft = left + 50;
        var volumeRight = right - 16 - volumeLabelWidth - 10;
        var volumeStrip = new SKRect(volumeLeft, volumeCy - 10, volumeRight, volumeCy + 10);
        _mediaVolumeRect = volumeStrip;
        _mediaVolumeRectScreen = ScreenRect(volumeStrip);
        FillRound(canvas, volumeLeft, volumeCy - 2, volumeRight - volumeLeft, 4, 2,
            _mediaVolumeAvailable ? ShellUi.Hairline : ShellUi.Fade(ShellUi.Hairline, 0.45));
        var volumeFill = _mediaVolumeMuted ? 0 : volumeLevel;
        if (volumeFill > 0.01f && _mediaVolumeAvailable)
        {
            FillRound(canvas, volumeLeft, volumeCy - 2, (volumeRight - volumeLeft) * volumeFill, 4, 2,
                ShellUi.Fade(ShellUi.Accent, 0.9));
        }
        if (_mediaVolumeAvailable && (volumeStrip.Contains(new SKPoint((float)_cursorX, (float)_cursorY)) || _volumePreview is not null))
        {
            ShellUi.FillCircle(canvas, volumeLeft + (volumeRight - volumeLeft) * volumeFill, volumeCy,
                5, ShellUi.Text);
        }
    }

    /// <summary>Seek track sized for the notch player, with elapsed and remaining
    /// time labels above it and the same drag/click behavior as the compact card.</summary>
    private void DrawNotchSeekBar(SKCanvas canvas, float left, float top, float right, MediaSnapshot media)
    {
        _mediaSeekEnabled = media.CanSeek && media.DurationSeconds > 0;
        var ratio = _seekPreview is { } preview
            ? preview
            : (float)Math.Clamp(MediaPosition(media) / Math.Max(1, media.DurationSeconds), 0, 1);
        var elapsed = FormatClock(ratio * media.DurationSeconds);
        TextKit.Draw(canvas, elapsed, left, top - 5,
            9.5f, ShellUi.Fade(ShellUi.Muted, 0.95), TextKit.Monospace);
        var remaining = media.DurationSeconds > 0
            ? "−" + FormatClock(Math.Max(0, media.DurationSeconds - ratio * media.DurationSeconds))
            : "−0:00";
        var elapsedWidth = TextKit.Measure(elapsed, 9.5f, TextKit.Monospace);
        var labelWidth = TextKit.Measure(remaining, 9.5f, TextKit.Monospace);
        TextKit.Draw(canvas, remaining, right - labelWidth, top - 5,
            9.5f, ShellUi.Fade(ShellUi.Muted, 0.95), TextKit.Monospace);
        var trackLeft = left + elapsedWidth + 8;
        var trackRight = right - labelWidth - 8;
        var strip = new SKRect(trackLeft, top, trackRight, top + 16);
        _mediaTimelineRect = strip;
        _mediaTimelineRectScreen = ScreenRect(strip);
        var trackY = top + 7;
        FillRound(canvas, trackLeft, trackY, trackRight - trackLeft, 2, 1, ShellUi.Hairline);
        if (ratio > 0.01f)
            FillRound(canvas, trackLeft, trackY, (trackRight - trackLeft) * ratio, 2, 1, ShellUi.Fade(ShellUi.Text, 0.94));
        if (!_mediaSeekEnabled) return;
        var hovering = strip.Contains((float)_cursorX, (float)_cursorY);
        if (hovering) AnyHoverButton = true;
        if (hovering || _seekPreview is not null)
            ShellUi.FillCircle(canvas, trackLeft + (trackRight - trackLeft) * ratio, trackY + 1, 4, ShellUi.Text);
    }

    /// <summary>The collapsed pill's now-playing chip: rounded album art, the
    /// track and artist stacked, and a hairline progress bar underneath. A
    /// paused track dims and gets a play mark, and a title too long for the
    /// chip scrolls rather than being cut off.</summary>
    private void DrawMediaChip(SKCanvas canvas, float x, float cy)
    {
        if (Media is not { } media) return;
        var playing = media.Playing;
        var opacity = playing ? 1.0 : 0.62;

        var art = new SKRect(x + 1, cy - 10, x + 21, cy + 10);
        if (media.ArtBase64 is { Length: > 0 } artB64 && TryGetArt(artB64, 20, out var artThumb))
        {
            canvas.Save();
            canvas.ClipRoundRect(new SKRoundRect(art, 5), SKClipOperation.Intersect, true);
            using (var dim = ShellUi.Fill(ShellUi.Fade(Col.White, opacity)))
            {
                canvas.DrawBitmap(artThumb!, art, dim);
            }
            canvas.Restore();
            if (!playing)
            {
                ShellUi.DrawGlyph(canvas, "\uE768", art.MidX, art.MidY, 11, Col.White, (float)opacity);
            }
        }
        else
        {
            // No artwork: a plain play / pause mark stands in for it.
            ShellUi.DrawGlyph(canvas, playing ? "\uE769" : "\uE768", art.MidX, art.MidY, 12,
                ShellUi.Fade(ShellUi.Accent, opacity));
        }

        var textLeft = x + 31;
        var title = media.Title.Length > 0 ? media.Title : "Now playing";
        var hasArtist = media.Artist.Length > 0;
        var titleY = hasArtist ? cy - 5 : cy - 2;

        if (_mediaMarquee && _mediaMarqueeText is not null)
        {
            DrawScrollingText(canvas, _mediaMarqueeText, textLeft, titleY, (float)MediaChipTextWidth,
                MediaTitleSize, ShellUi.Fade(ShellUi.Text, opacity), TextKit.Semibold, _mediaMarqueeOffset);
        }
        else
        {
            TextKit.DrawLeftCentered(canvas,
                ShellUi.Ellipsize(title, (float)MediaChipTextWidth, MediaTitleSize, TextKit.Semibold),
                textLeft, titleY, MediaTitleSize, ShellUi.Fade(ShellUi.Text, opacity), TextKit.Semibold);
        }
        if (hasArtist)
        {
            TextKit.DrawLeftCentered(canvas,
                ShellUi.Ellipsize(media.Artist, (float)MediaChipTextWidth, 9.5f, TextKit.Regular),
                textLeft, cy + 6.5f, 9.5f, ShellUi.Fade(ShellUi.Muted, opacity), TextKit.Regular);
        }

        // The progress hairline, matched to the card's own bar.
        var trackLeft = textLeft;
        var trackWidth = Math.Max(20f, x + (float)MediaChipWidth - 6 - trackLeft);
        FillRound(canvas, trackLeft, cy + 13, trackWidth, 2, 1, ShellUi.Fade(ShellUi.Hairline, opacity));
        if (media.DurationSeconds > 0)
        {
            var ratio = (float)Math.Clamp(MediaPosition(media) / media.DurationSeconds, 0, 1);
            if (ratio > 0.01f)
            {
                FillRound(canvas, trackLeft, cy + 13, trackWidth * ratio, 2, 1,
                    ShellUi.Fade(ShellUi.Accent, 0.85 * opacity));
            }
        }
    }

    /// <summary>Text that scrolls right-to-left inside a fixed width when it
    /// can't fit. Two copies are drawn so the wrap is seamless.</summary>
    private static void DrawScrollingText(SKCanvas canvas, string text, float left, float centerY,
        float width, float size, Col color, SKTypeface face, double offset)
    {
        const double gap = 28;
        var textWidth = TextKit.Measure(text, size, face);
        var period = Math.Max(1, textWidth + gap);
        var shift = (float)(offset % period);

        using var paint = TextKit.NewPaint(size, face, color);
        var metrics = paint.FontMetrics;
        var baseline = centerY - (metrics.Ascent + metrics.Descent) / 2;

        canvas.Save();
        canvas.ClipRect(new SKRect(left, centerY - size, left + width, centerY + size));
        // Two copies, so the wrap-around is seamless.
        canvas.DrawText(text, left + width - shift, baseline, paint);
        canvas.DrawText(text, left + width - shift + (float)period, baseline, paint);
        canvas.Restore();
    }

    private void DrawNotesWidget(SKCanvas canvas, float left, float top, float width, WinotchSettings settings)
    {
        var text = settings.Widgets.Notes;
        var x = left + 16;
        if (string.IsNullOrWhiteSpace(text))
        {
            // Empty is an invitation, not an error. The hint takes the text
            // column and a faint pencil holds the right margin, so the card
            // reads as a place to write; the whole surface opens the editor.
            TextKit.DrawWrapped(canvas, "Jot something down — tap this card to open the editor.",
                x, top + 34, width - 104, 10.5f, ShellUi.Fade(ShellUi.Muted, 0.9f), lineHeight: 14f);
            ShellUi.DrawGlyph(canvas, "\uE70F", left + width - 36, top + 52, 18,
                ShellUi.Fade(ShellUi.Muted, 0.45f));
        }
        else
        {
            var lines = text.Replace("\r", "").Split('\n');
            var shown = Math.Min(3, lines.Length);
            for (var i = 0; i < shown; i++)
            {
                // The last line fades when it is not the last one there is:
                // a quiet cut says "there is more" without an ellipsis sentence.
                // 0.62 is the lightest step that still clears 4.5:1 on the light
                // card; lower reads as disabled rather than as a continuation.
                var last = i == shown - 1 && lines.Length > shown;
                TextKit.Draw(canvas, ShellUi.Ellipsize(lines[i], width - 32, 11.5f, TextKit.Regular),
                    x, top + 32 + i * 16, 11.5f,
                    last ? ShellUi.Fade(ShellUi.Text, 0.62f) : ShellUi.Text);
            }
            if (lines.Length > shown)
            {
                var more = $"+{lines.Length - shown} more";
                TextKit.Draw(canvas, more, left + width - 16 - TextKit.Measure(more, 9f, TextKit.Monospace),
                    top + 86, 9f, ShellUi.Fade(ShellUi.Muted, 0.9f), TextKit.Monospace);
            }
        }
        // The body is drawn through the card's size scale, so the target uses
        // the same local coordinate as the first drawn line and lands on it at
        // every size. The header registers after the body, so its controls win
        // the sliver where the two overlap.
        var bodyTop = top + 32f;
        RegisterButton(new SKRect(left + 10, bodyTop, left + width - 10, top + 102), NotesEditRequested);
    }

    private void DrawWeatherWidget(SKCanvas canvas, float left, float top, float width, WinotchSettings settings)
    {
        var config = settings.Widgets.Weather;
        var x = left + 16;
        var right = left + width;
        var snapshot = Weather;
        var fahrenheit = TemperatureFormatter.UsesFahrenheit(settings.General.WeatherTemperatureUnit);
        // The whole card opens the location editor, like Notes and the
        // calendar: a card that lifts under the pointer has to be a target
        // wherever the pointer lands on it. Registered before the chip so the
        // chip keeps its own, narrower action.
        void RegisterBodyTarget() =>
            RegisterButton(new SKRect(left + 6, top + 30, left + width - 6, top + 102),
                WeatherEditRequested);

        if (snapshot is null && !config.HasLocation)
        {
            TextKit.Draw(canvas, "No location set yet.", x, top + 38, 11.5f, ShellUi.Fade(ShellUi.Muted, 0.95f));
            RegisterBodyTarget();
            var chip = ChipRight(canvas, "set location", right - 16, top + 88, false);
            RegisterButton(chip, WeatherEditRequested);
            return;
        }
        if (snapshot is null)
        {
            TextKit.Draw(canvas, ShellUi.Ellipsize($"Loading weather for {config.City}\u2026", width - 40, 11.5f, TextKit.Regular),
                x, top + 44, 11.5f, ShellUi.Fade(ShellUi.Muted, 1));
            RegisterBodyTarget();
            return;
        }

        // Temperature as the card's figure, the sky on the right, and the four
        // numbers you actually dress for along the bottom. The city moved up
        // into the header, where it stops being repeated underneath the sky.
        var temperature = TemperatureFormatter.Format(snapshot.Temp, fahrenheit);
        var high = TemperatureFormatter.Format(snapshot.Max, fahrenheit);
        var low = TemperatureFormatter.Format(snapshot.Min, fahrenheit);
        var feels = TemperatureFormatter.Format(snapshot.Feels, fahrenheit);

        TextKit.Draw(canvas, temperature, x, top + 30, 30, ShellUi.Text, TextKit.Semibold, tracking: -0.8f);
        TextKit.DrawCentered(canvas, snapshot.Emoji, right - 46, top + 50, 26, ShellUi.Text, TextKit.Emoji);
        TextKit.Draw(canvas, ShellUi.Ellipsize(snapshot.Label, width - 108, 11f, TextKit.Regular),
            x + 2, top + 70, 11f, ShellUi.Fade(ShellUi.Muted, 1));

        var range = $"H {high}   L {low}";
        var rangeWidth = TextKit.MeasureTracked(range, 9f, TextKit.Monospace, 0.3f);
        TextKit.Draw(canvas, range, right - 16 - rangeWidth, top + 74, 9f,
            ShellUi.Fade(ShellUi.Muted, 0.9f), TextKit.Monospace, tracking: 0.3f);

        var rainStatus = string.IsNullOrWhiteSpace(snapshot.RainStatus) ? RainStatus : snapshot.RainStatus;
        var footer = string.IsNullOrWhiteSpace(rainStatus) ? $"FEELS {feels}" : rainStatus.ToUpperInvariant();
        TextKit.Draw(canvas, ShellUi.Ellipsize(footer, width - 32, 9f, TextKit.Monospace),
            x, top + 96, 9f,
            ShellUi.Fade(rainStatus.Length > 0 ? ShellUi.Accent : ShellUi.Muted, 0.95f),
            TextKit.Monospace, tracking: 0.4f);
        RegisterBodyTarget();
    }

    private void DrawLauncherWidget(SKCanvas canvas, float left, float top, float width, WinotchSettings settings)
    {
        var apps = settings.Widgets.LauncherApps.Take(PanelLayout.LauncherMaxApps).ToList();
        var extra = settings.Widgets.LauncherApps.Count - apps.Count;
        if (apps.Count == 0)
        {
            // Keep the hint clear of the "add apps" chip that shares its
            // row — it used to run under the chip and off the card edge in
            // two-column mode (the hint is ~277px, a column card ~290px).
            var chipW = TextKit.Measure("add apps", 11f, TextKit.Semibold) + 24;
            var hint = ShellUi.Ellipsize("No apps yet — hover this card for its \u2699.",
                width - 48 - chipW, 11.5f, TextKit.Regular);
            TextKit.Draw(canvas, hint, left + 16, top + 42, 11.5f, ShellUi.Fade(ShellUi.Muted, 0.9f));
            var chip = ChipRight(canvas, "add apps", left + width - 16, top + 50, false);
            RegisterButton(chip, LauncherEditRequested);
            return;
        }

        // 4 tiles across on the full-width card, 3 in a two-column panel —
        // matching LauncherRows so the card height always fits the grid.
        var columns = UseColumns(settings) ? 3 : 4;
        var tileWidth = (width - 28) / columns;
        const float tileHeight = 48f;
        var gridY = top + 38f;
        for (var i = 0; i < apps.Count; i++)
        {
            var col = i % columns;
            var row = i / columns;
            var centerX = left + 14 + col * tileWidth + tileWidth / 2;
            var centerY = gridY + row * 58 + tileHeight / 2;
            var tile = new SKRect(centerX - tileWidth / 2 + 2, centerY - tileHeight / 2,
                centerX + tileWidth / 2 - 2, centerY + tileHeight / 2);
            var hovering = tile.Contains(new SKPoint((float)_cursorX, (float)_cursorY));
            if (hovering) AnyHoverButton = true;
            var pressed = IsPressed(tile);
            if (hovering || pressed)
            {
                FillRound(canvas, tile.Left, tile.Top, tile.Width, tile.Height, 11,
                    hovering ? ShellUi.CardHover : ShellUi.Fade(ShellUi.CardHover, 0.65f));
                if (pressed) FillRound(canvas, tile.Left, tile.Top, tile.Width, tile.Height, 11, PressVeil);
            }
            var app = apps[i];
            var iconCy = centerY - 12;
            // Press compresses the icon and not the tile, so the grid holds
            // still while the thing under the finger answers.
            var iconScale = pressed ? 0.92f : 1f;
            var iconHalf = 14f * iconScale;
            var icon = AppIcons.GetBitmap(app);
            if (icon is not null)
            {
                canvas.DrawBitmap(icon, new SKRect(centerX - iconHalf, iconCy - iconHalf,
                    centerX + iconHalf, iconCy + iconHalf));
            }
            else
            {
                // No readable icon — keep the letter bubble as the fallback.
                ShellUi.FillCircle(canvas, centerX, iconCy, 14 * iconScale,
                    ShellUi.Fade(ShellUi.Accent, hovering ? 0.5 : 0.22));
                var name = app.Label.Trim();
                var initial = name.Length > 0 ? char.ToUpperInvariant(name[0]).ToString() : "\u2022";
                TextKit.DrawCentered(canvas, initial, centerX, iconCy, 12.5f * iconScale,
                    hovering ? ShellUi.Text : ShellUi.Fade(ShellUi.Text, 0.9f), TextKit.Semibold);
            }
            TextKit.DrawCentered(canvas, ShellUi.Ellipsize(app.Label, tileWidth - 6, 9.5f, TextKit.Regular),
                centerX, centerY + 15, 9.5f,
                hovering ? ShellUi.Text : ShellUi.Fade(ShellUi.Muted, 1));
            RegisterButton(tile, () => LaunchAppRequested?.Invoke(app));
        }

        // The grid holds twelve; a thirteenth app used to vanish with no hint.
        // A quiet +N tile in the next slot opens the editor where the rest of
        // the list actually lives.
        if (extra > 0)
        {
            var slot = apps.Count;
            var centerX = left + 14 + slot % columns * tileWidth + tileWidth / 2;
            var centerY = gridY + slot / columns * 58 + tileHeight / 2;
            var tile = new SKRect(centerX - tileWidth / 2 + 2, centerY - tileHeight / 2,
                centerX + tileWidth / 2 - 2, centerY + tileHeight / 2);
            var hovering = tile.Contains(new SKPoint((float)_cursorX, (float)_cursorY));
            var pressed = IsPressed(tile);
            if (hovering || pressed)
            {
                AnyHoverButton = true;
                FillRound(canvas, tile.Left, tile.Top, tile.Width, tile.Height, 11,
                    hovering ? ShellUi.CardHover : ShellUi.Fade(ShellUi.CardHover, 0.65f));
                if (pressed) FillRound(canvas, tile.Left, tile.Top, tile.Width, tile.Height, 11, PressVeil);
            }
            TextKit.DrawCentered(canvas, $"+{extra}", centerX, centerY - 8, 13f,
                hovering ? ShellUi.Text : ShellUi.Fade(ShellUi.Text, 0.9f), TextKit.Semibold);
            TextKit.DrawCentered(canvas, "more", centerX, centerY + 12, 9f,
                hovering ? ShellUi.Text : ShellUi.Fade(ShellUi.Muted, 1), TextKit.Regular);
            RegisterButton(tile, LauncherEditRequested);
        }
    }

    private void DrawFocusWidget(SKCanvas canvas, float left, float top, float width)
    {
        var isBreak = Focus.Phase == FocusTimerPhase.Break;
        var accent = isBreak ? ShellUi.Ok : ShellUi.Accent;
        // Everything on this card starts below the header band: a 20px countdown
        // set from the card's top edge ran straight under the management cluster
        // that appears on hover.
        const float bodyTop = 26f;

        if (Focus.IsActive)
        {
            // A running session is the desk widget's card, at this card's size:
            // the ring is the figure and the controls keep the column beside it.
            DrawFocusRing(canvas, left, top, width, accent, isBreak);
            return;
        }

        // Idle: a kicker instead of a centred sentence — the presets below are
        // the instruction, and a line of prose explaining a row of buttons is
        // one line too many.
        TextKit.Draw(canvas, "CHOOSE A SESSION", left + 16, top + bodyTop, 9f,
            ShellUi.Fade(accent, 0.9f), TextKit.Monospace, tracking: 0.5f);
        DrawFocusPresets(canvas, left, top, width);
    }

    /// <summary>The running focus card, ported from the desk widget: the elapsed
    /// part of the block poured over a quiet ring, with the countdown and its
    /// phase set inside it, the block's end time beneath, and pause / resume and
    /// skip as two quiet transport discs beside it. The study's card is taller;
    /// this one is 172px, so the ring takes the left and the rest the column.
    /// Stop, auto-break and quiet stay as chips in that column — a control you
    /// reach for mid-session must not be behind a hover.</summary>
    private void DrawFocusRing(SKCanvas canvas, float left, float top, float width,
        Col accent, bool isBreak)
    {
        var radius = (float)(FocusWidgetLayout.RingDiameter / 2);
        var ringCx = left + (float)FocusWidgetLayout.RingLeft + radius;
        var ringCy = top + (float)FocusWidgetLayout.RingTop + radius;

        ShellUi.DrawRing(canvas, ringCx, ringCy,
            radius - (float)(FocusWidgetLayout.RingStroke / 2),
            (float)FocusWidgetLayout.RingStroke, Focus.ProgressAt(DateTimeOffset.UtcNow),
            ShellUi.Hairline, ShellUi.Fade(accent, 0.9));

        // Inside the ring: the countdown is the figure, the phase a tracked
        // kicker under it. They are one group, centred on the ring's centre.
        TextKit.DrawCentered(canvas, FocusLabel(), ringCx, ringCy - 6, 15,
            isBreak ? ShellUi.Ok : ShellUi.Text, TextKit.Semibold, tracking: -0.2f);
        var phase = Focus.PhaseLabel.ToUpperInvariant();
        var phaseWidth = TextKit.MeasureTracked(phase, 7.5f, TextKit.Monospace, 0.4f);
        TextKit.Draw(canvas, phase, ringCx - phaseWidth / 2, ringCy + 4, 7.5f,
            ShellUi.Fade(accent, 0.9f), TextKit.Monospace, tracking: 0.4f);

        // The block's end time, under the ring: a running session's one
        // absolute number, and the answer to "how much longer?" without
        // arithmetic. A pause freezes the remaining time, so it moves with it.
        var end = DateTimeOffset.Now + Focus.RemainingAt(DateTimeOffset.UtcNow);
        // One caption for both phases: the ring already says BREAK, and
        // "BREAK ENDS 10:51 AM" measured 109px against the 96px this line
        // gets, so it was the only caption that ellipsized.
        var ends = "ENDS AT " + end.ToString(
            CurrentSettings.General.Use24HourClock ? "H:mm" : "h:mm tt").ToUpperInvariant();
        // Left-aligned on the card's 16px grid rather than centred under the
        // ring: the caption is wider than the ring, and centring it set the
        // line 6px left of that grid on every card.
        TextKit.Draw(canvas, ShellUi.Ellipsize(ends, 96f, 9f, TextKit.Monospace), left + 16,
            top + (float)FocusWidgetLayout.EndsAtY, 9f, ShellUi.Fade(ShellUi.Muted, 0.95f),
            TextKit.Monospace, tracking: 0.35f);

        // Transport beside the ring: pause / resume and skip are the two things
        // you reach for mid-block, so they are discs with the same glyphs the
        // media card uses rather than chips with words.
        var columnLeft = left + (float)(FocusWidgetLayout.RingLeft +
            FocusWidgetLayout.RingDiameter + FocusWidgetLayout.RingGutter);
        var discRadius = (float)(FocusWidgetLayout.DiscDiameter / 2);
        var discCy = top + (float)FocusWidgetLayout.DiscRowY;
        var paused = Focus.Status == FocusTimerStatus.Paused;
        DrawFocusDisc(canvas, columnLeft + discRadius, discCy,
            paused ? "\uE768" : "\uE769", paused ? ResumeFocus : PauseFocus);
        DrawFocusDisc(canvas, columnLeft + discRadius * 3 + 8, discCy, "\uE893", SkipFocus);

        DrawFocusRunChips(canvas, columnLeft, top,
            (float)FocusWidgetLayout.RingColumnWidth(width));
    }

    /// <summary>One round transport control on the focus card: a quiet disc that
    /// brightens under the pointer, with the glyph the media card uses for the
    /// same action.</summary>
    private void DrawFocusDisc(SKCanvas canvas, float cx, float cy, string glyph, Action onClick)
    {
        var radius = (float)(FocusWidgetLayout.DiscDiameter / 2);
        var bounds = new SKRect(cx - radius, cy - radius, cx + radius, cy + radius);
        // The card body can be drawn through the widget's size scale, so the
        // hover uses the same pointer frame as the press rather than the raw
        // cursor against local coordinates.
        var hovering = IsPointerOver(bounds);
        var pressed = IsPressed(bounds);
        if (hovering || pressed) AnyHoverButton = true;
        ShellUi.FillCircle(canvas, cx, cy, radius,
            hovering || pressed ? ShellUi.CardHover : ShellUi.Fade(ShellUi.Text, 0.05f));
        if (pressed) ShellUi.FillCircle(canvas, cx, cy, radius, PressVeil);
        ShellUi.DrawGlyph(canvas, glyph, cx, cy, 11.5f,
            hovering || pressed ? ShellUi.Text : ShellUi.Fade(ShellUi.Text, 0.82f));
        RegisterButton(bounds, onClick);
    }

    private const string ClipboardHint = "Nothing copied yet — text, files and images you copy will appear here.";

    private List<string>? _clipboardHintLines;
    private float _clipboardHintLinesWidth = -1;

    /// <summary>The empty-state hint wrapped to a card's layout width, cached
    /// per width so the per-frame draw + height path doesn't re-measure the
    /// string every frame. Shared by the drawer and ClipboardEmptyHeight so
    /// the two can never drift apart.</summary>
    private List<string> ClipboardHintLines(float layoutWidth)
    {
        if (_clipboardHintLines is null || Math.Abs(_clipboardHintLinesWidth - layoutWidth) >= 0.5)
        {
            _clipboardHintLines = TextLayout.Wrap(ClipboardHint, layoutWidth - 24,
                s => TextKit.Measure(s, 10.5f));
            _clipboardHintLinesWidth = layoutWidth;
        }
        return _clipboardHintLines;
    }

    /// <summary>Empty clipboard card height: text offset + wrapped hint lines
    /// + bottom pad, in the same unscaled frame the card draws in (the whole
    /// card then scales by the widget's size factor).</summary>
    private double ClipboardEmptyHeight(WinotchSettings settings)
    {
        // Unscaled: WidgetCardHeight multiplies by the size factor once.
        var layoutWidth = (float)(CardLayoutWidth(settings) / settings.Widgets.SizeFor("clipboard").Factor());
        return PanelLayout.ClipboardEmptyCardHeight(ClipboardHintLines(layoutWidth).Count);
    }

    private void DrawClipboardWidget(SKCanvas canvas, float left, float top, float width)
    {
        var right = left + width;
        if (ClipboardItems.Count == 0)
        {
            // The hint is wider than a column card, so it word-wraps inside
            // the card and the card height grows with it (shared line list).
            var hintColor = ShellUi.Fade(ShellUi.Muted, 0.85f);
            var hintY = top + 44;
            foreach (var line in ClipboardHintLines(width))
            {
                TextKit.Draw(canvas, line, left + 12, hintY, 10.5f, hintColor);
                hintY += 15;
            }
            return;
        }

        var rows = Math.Min(5, ClipboardItems.Count);
        // Clear sits on its own line below the card header, clear of the ✕ /
        // arrow buttons that live in the top+16 row (it used to overlap them).
        var clearRect = ChipRight(canvas, "Clear", right - 14, top + 48, false);
        RegisterButton(clearRect, ClearClipboardRequested);

        var rowY = top + 64f;
        for (var i = 0; i < rows; i++)
        {
            DrawClipboardRow(canvas, left, right, rowY, ClipboardItems[i]);
            // Rows are separated by a hairline rather than by whitespace alone:
            // clipped previews of different lengths otherwise run together.
            if (i < rows - 1)
            {
                FillRound(canvas, left + 16, rowY + 34, right - left - 32, 1, 0.5f,
                    ShellUi.Fade(ShellUi.Hairline, 0.7f));
            }
            rowY += 36;
        }
    }

    // -------------------------------------------------- widget management

    private void MoveWidget(string id, int direction)
    {
        var before = PanelCards().ToDictionary(c => c.Id, c => c.Top);
        var enabled = CurrentSettings.Widgets.Enabled.ToList();
        var from = enabled.IndexOf(id);
        var to = from + direction;
        if (from < 0 || to < 0 || to >= enabled.Count) return;
        (enabled[from], enabled[to]) = (enabled[to], enabled[from]);
        UpdateSettings(s => s with { Widgets = s.Widgets with { Enabled = enabled } });

        // Animate every card whose top moved, and flash the clicked arrow.
        var after = PanelCards().ToDictionary(c => c.Id, c => c.Top);
        var now = DateTime.UtcNow;
        foreach (var (cardId, beforeTop) in before)
        {
            if (after.TryGetValue(cardId, out var afterTop) && Math.Abs(afterTop - beforeTop) > 0.5)
            {
                _cardAnim[cardId] = (beforeTop, afterTop, now);
            }
        }
        _arrowFlashId = id;
        _arrowFlashDir = direction;
        _arrowFlashAt = now;
        MarkDataDirty();
    }

    /// <summary>Card top eased from its previous slot after a reorder, so the
    /// move arrows visibly slide the cards instead of snapping them.</summary>
    private float CardTop(string id, float top)
    {
        if (_cardAnim.TryGetValue(id, out var anim))
        {
            // A card sliding between slots is exactly the travelling motion
            // Windows' "Animation effects" switch asks us not to draw. The new
            // order still appears instantly.
            if (IslandMotion.ReducedMotion)
            {
                _cardAnim.Remove(id);
                return top;
            }
            var t = Math.Clamp((DateTime.UtcNow - anim.At).TotalSeconds / 0.28, 0, 1);
            if (t >= 1)
            {
                _cardAnim.Remove(id);
                return top;
            }
            var eased = t * t * (3 - 2 * t);
            return (float)(anim.From + (anim.To - anim.From) * eased);
        }
        return top;
    }

    /// <summary>Reorder a widget to an absolute index (drag-to-reorder).</summary>
    public void MoveWidgetTo(string id, int targetIndex)
    {
        var enabled = CurrentSettings.Widgets.Enabled.ToList();
        var from = enabled.IndexOf(id);
        if (from < 0 || targetIndex < 0 || targetIndex >= enabled.Count || targetIndex == from) return;
        enabled.RemoveAt(from);
        enabled.Insert(targetIndex, id);
        UpdateSettings(s => s with { Widgets = s.Widgets with { Enabled = enabled } });
    }

    /// <summary>The expanded panel's card layout: one rect per visible card
    /// in draw order (left column top-to-bottom, then right). Shared by the
    /// renderer and hit-testing so they can never disagree; the top offset
    /// (panel top + 66 = pad 14 + header 48 + gap 4) and the 12px inter-card
    /// gap mirror DrawPanel and ExpandedHeight exactly.</summary>
    private IEnumerable<(string Id, float Left, float Top, float Width, float Height)> PanelCards() =>
        PanelCards(PanelColumns(CurrentSettings));

    private IEnumerable<(string Id, float Left, float Top, float Width, float Height)> PanelCards(
        List<List<(string Id, float Height)>> columns)
    {
        var top0 = (float)(_y + PanelFirstCardTop - _panelScroll);
        var rects = ColumnRects((float)_x, (float)_w);
        for (var c = 0; c < columns.Count && c < rects.Length; c++)
        {
            var yCursor = top0;
            foreach (var (id, cardH) in columns[c])
            {
                yield return (id, rects[c].Left, yCursor, rects[c].Width, cardH);
                yCursor += cardH + 12;
            }
        }
    }

    /// <summary>The widget card under the point, or null (expanded panel only).
    /// Rect-based so it is correct in both single-column and two-column layouts.</summary>
    public string? WidgetCardAt(double xDip, double yDip)
    {
        if (_blend <= 0.5) return null;
        // The stack is clipped to the band under the header; a card scrolled
        // above it is no longer something the pointer can be over.
        if (yDip < _y + PanelContentTop || yDip > _y + _h - PanelBottomPad) return null;
        foreach (var (id, left, top, width, height) in PanelCards())
        {
            // Hit the top the card is actually drawn at: during the 280ms reorder
            // slide it is between slots, and the cluster should follow the pixels.
            var drawnTop = CardTop(id, top);
            if (xDip >= left && xDip <= left + width && yDip >= drawnTop && yDip <= drawnTop + height) return id;
        }
        return null;
    }

    /// <summary>The card slot nearest to a point (drag target) — nearest card
    /// center in 2D, so reorder works across both columns in Horizontal mode.</summary>
    public int WidgetIndexAt(double xDip, double yDip)
    {
        var cards = PanelCards().ToList();
        if (cards.Count == 0) return -1;
        var best = 0;
        var bestDistance = double.MaxValue;
        for (var i = 0; i < cards.Count; i++)
        {
            var cx = cards[i].Left + cards[i].Width / 2;
            var cy = cards[i].Top + cards[i].Height / 2;
            var dx = xDip - cx;
            var dy = yDip - cy;
            var distance = dx * dx + dy * dy;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }
        return best;
    }

    private void RemoveWidget(string id)
    {
        UpdateSettings(s => s with
        {
            Widgets = s.Widgets with { Enabled = s.Widgets.Enabled.Where(w => w != id).ToList() },
        });
    }

    private void AddWidget(string id)
    {
        UpdateSettings(s => s.Widgets.Enabled.Contains(id)
            ? s
            : s with { Widgets = s.Widgets with { Enabled = s.Widgets.Enabled.Append(id).ToList() } });
    }

    /// <summary>The idle focus card's presets: four blocks in two rows, so
    /// every preset is one click away and the selected one carries the accent.</summary>
    private void DrawFocusPresets(SKCanvas canvas, float left, float top, float width)
    {
        // Presets are laid out as two balanced rows, leaving comfortable
        // breathing room inside the card at every scale.
        var rowY = top + (float)FocusWidgetLayout.ChipRowOneY;
        var presetLabels = new[] { "15 / 5", "25 / 5", "50 / 10", "90 / 20" };
                    var presetWidths = presetLabels
                .Select(label => TextKit.Measure(label, 11f, TextKit.Semibold) + ShellUi.ChipPadding)
                .ToArray();
        var firstCenters = FocusWidgetLayout.CenteredChipCenters(width,
            presetWidths.Take(2).Select(value => (double)value).ToArray(), gap: 8);
        var secondCenters = FocusWidgetLayout.CenteredChipCenters(width,
            new[]
            {
                                    (double)(TextKit.Measure("custom…", 11f, TextKit.Semibold) + ShellUi.ChipPadding),
                    (double)(TextKit.Measure("auto-break", 11f, TextKit.Semibold) + ShellUi.ChipPadding),
            }, gap: 8);
        for (var i = 0; i < 2; i++)
        {
            var minutes = i == 0 ? 15 : 25;
            var rest = 5;
            RegisterButton(ChipCentered(canvas, presetLabels[i], left + (float)firstCenters[i], rowY,
                PresetMatches(minutes, rest)), () => StartFocus(minutes, rest));
        }
        for (var i = 0; i < 2; i++)
        {
            var minutes = i == 0 ? 50 : 90;
            var rest = i == 0 ? 10 : 20;
            RegisterButton(ChipCentered(canvas, presetLabels[i + 2], left + (float)secondCenters[i], top + (float)FocusWidgetLayout.ChipRowTwoY,
                PresetMatches(minutes, rest)), () => StartFocus(minutes, rest));
        }
        RegisterButton(ChipCentered(canvas, "custom…", left + (float)secondCenters[0], top + (float)FocusWidgetLayout.ChipRowThreeY, false),
            () => FocusCustomRequested?.Invoke());
        RegisterButton(ChipCentered(canvas, "auto-break", left + (float)secondCenters[1], top + (float)FocusWidgetLayout.ChipRowThreeY, LoopEnabled),
            ToggleLoop);
    }

    /// <summary>The running focus card's chips: stop and auto-break in the
    /// ring's column, quiet under them. Pause / resume and skip are the discs
    /// beside the ring, so a session's controls never hide behind a hover.</summary>
    private void DrawFocusRunChips(SKCanvas canvas, float left, float top, float width)
    {
        var chipLabels = new[] { "stop", "auto-break" };
        // A chip never leaves the column: each label is fitted to it first, so
        // a card narrower than one label (a 400%-scaled desktop) ellipsizes
        // instead of painting over the ring.
        var labelBudget = Math.Max(8f, width - ShellUi.ChipPadding);
        var fitted = chipLabels
            .Select(label => ShellUi.Ellipsize(label, labelBudget, 11f, TextKit.Semibold))
            .ToArray();
        var chipWidths = fitted
            .Select(label => TextKit.Measure(label, 11f, TextKit.Semibold) + ShellUi.ChipPadding)
            .ToArray();
        var widths = chipWidths.Select(value => (double)value).ToArray();
        // A two-column card laid out at the Large widget scale leaves 120px in
        // the column while the pair measures 132 at the chip size, and a wider
        // installed family needs more still. One chip per row fits both, so the
        // pair stacks instead of shrinking type or pressing out of the card.
        var oneRow = FocusWidgetLayout.ChipsFitOneRow(width, widths[0], widths[1]);
        var firstCenter = FocusWidgetLayout.CenteredChipCenters(width, [widths[0]])[0];
        var secondCenter = FocusWidgetLayout.CenteredChipCenters(width, [widths[1]])[0];
        var firstY = top + (float)FocusWidgetLayout.StackedChipOneY;
        var secondY = top + (float)FocusWidgetLayout.StackedChipTwoY;
        if (oneRow)
        {
            var centers = FocusWidgetLayout.CenteredChipCenters(width, widths,
                gap: FocusWidgetLayout.ChipGap);
            firstCenter = centers[0];
            secondCenter = centers[1];
            firstY = top + (float)FocusWidgetLayout.ActionRowY;
            secondY = firstY;
        }
        var quietY = top + (float)(oneRow
            ? FocusWidgetLayout.QuietRowY
            : FocusWidgetLayout.StackedQuietY);
        RegisterButton(ChipCentered(canvas, fitted[0], left + (float)firstCenter, firstY, false), StopFocus);
        RegisterButton(ChipCentered(canvas, fitted[1], left + (float)secondCenter, secondY, LoopEnabled), ToggleLoop);
        var quietWidth = TextKit.Measure("quiet", 11f, TextKit.Semibold) + ShellUi.ChipPadding;
        var quietCenter = FocusWidgetLayout.CenteredChipCenters(width, [quietWidth])[0];
        RegisterButton(ChipCentered(canvas, "quiet", left + (float)quietCenter, quietY, FocusQuietEnabled), ToggleFocusQuiet);
    }

    /// <summary>Whether the persisted preset matches the given minutes — the
    /// selected chip in the idle preset grid.</summary>
    private bool PresetMatches(int focusMin, int breakMin)
    {
        var widgets = CurrentSettings.Widgets;
        return widgets.FocusMinutes == focusMin && widgets.BreakMinutes == breakMin;
    }

    private bool LoopEnabled => CurrentSettings.Widgets.FocusAutoCycle;
    private bool FocusQuietEnabled => CurrentSettings.Features.QuietDuringFocus;

    private void ToggleFocusQuiet()
    {
        var enabled = !FocusQuietEnabled;
        UpdateSettings(s => s with { Features = s.Features with { QuietDuringFocus = enabled } });
        MarkDataDirty();
    }

    private void ToggleLoop()
    {
        var enabled = !CurrentSettings.Widgets.FocusAutoCycle;
        UpdateSettings(s => s with { Widgets = s.Widgets with { FocusAutoCycle = enabled } });
        // Keep a running timer on the new loop behavior immediately.
        if (Focus.IsActive)
        {
            Focus = Focus with { AutoCycle = enabled };
        }
        MarkDataDirty();
    }

    private void DrawClipboardRow(SKCanvas canvas, float left, float right, float rowY, ClipboardEntry entry)
    {
        var row = new SKRect(left + 6, rowY, right - 6, rowY + 32);
        var hovering = row.Contains(new SKPoint((float)_cursorX, (float)_cursorY));
        var pressed = IsPressed(row);
        if (hovering || pressed)
        {
            AnyHoverButton = true;
            FillRound(canvas, row.Left, row.Top, row.Width, row.Height, 8, ShellUi.Fade(ShellUi.CardHover, 0.65f));
            if (pressed) FillRound(canvas, row.Left, row.Top, row.Width, row.Height, 8, PressVeil);
        }

        var chipX = left + 10;
        var chipY = rowY + 4;
        if (entry.Kind == "image" && entry.ThumbBase64 is { } b64 && TryGetThumb(b64, out var thumb))
        {
            canvas.DrawBitmap(thumb, new SKRect(chipX, chipY, chipX + 24, chipY + 24));
        }
        else
        {
            FillRound(canvas, chipX, chipY, 24, 24, 7, ShellUi.Fade(ShellUi.CardHover, 1));
            var letter = entry.Kind == "text" ? "T" : "F";
            TextKit.DrawCentered(canvas, letter, chipX + 12, chipY + 12, 11,
                ShellUi.Fade(ShellUi.Muted, 1), TextKit.Semibold);
        }

        var textX = chipX + 34;
        var copyX = right - 43;
        var delX = right - 13;
        var text = ShellUi.Ellipsize(entry.Preview(60), copyX - textX - 14, 11f, TextKit.Regular);
        TextKit.Draw(canvas, text, textX, chipY + 7, 11f,
            hovering ? ShellUi.Text : ShellUi.Fade(ShellUi.Text, 0.94f));

        // The text column is the copy target. Without this the row painted a
        // hover wash and did nothing when you clicked the text you were
        // pointing at; the glyphs are registered after, so they still win.
        RegisterButton(new SKRect(left + 6, rowY + 2, right - 50, rowY + 34),
            () => CopyClipboardEntryRequested?.Invoke(entry.Id));

        // The row's two actions stay quiet until the row is under the pointer:
        // a column of copy / delete glyphs down the card competes with the text
        // it is describing.
        if (hovering)
        {
            ShellUi.FillCircle(canvas, copyX, chipY + 12, 10, ShellUi.Fade(ShellUi.PanelBottom, 0.55f));
            ShellUi.FillCircle(canvas, delX, chipY + 12, 10, ShellUi.Fade(ShellUi.PanelBottom, 0.55f));
        }
        ShellUi.DrawGlyph(canvas, "\uE8C8", copyX, chipY + 12, 11.5f,
            ShellUi.Fade(ShellUi.Text, hovering ? 0.9 : 0.5));
        ShellUi.DrawGlyph(canvas, "\uE74D", delX, chipY + 12, 11.5f,
            ShellUi.Fade(ShellUi.Text, hovering ? 0.9 : 0.5));
        RegisterButton(new SKRect(copyX - 11, chipY - 2, copyX + 11, chipY + 26),
            () => CopyClipboardEntryRequested?.Invoke(entry.Id));
        RegisterButton(new SKRect(delX - 11, chipY - 2, delX + 11, chipY + 26),
            () => DeleteClipboardEntryRequested?.Invoke(entry.Id));
    }

    /// <summary>One widget card's skin: a slip of paper laid on the ink sheet.
    /// The fill is the card; the light is a soft sheen across the top and an
    /// edge that is brightest where that light lands, fading to the bottom. A
    /// stroke of even weight all the way round is what turns a stack of cards
    /// into a grid of boxes, and it was the last wireframe left in the design.
    /// A card whose whole surface is clickable also lifts under the pointer.
    /// </summary>
    private void DrawCard(SKCanvas canvas, float x, float y, float w, float h,
        float radius, float borderWidth, bool liftOnHover = false)
    {
        if (!GlossySkin)
        {
            FillRound(canvas, x, y, w, h, radius, ShellUi.Card);

            var face = new SKRect(x, y, x + w, y + h);
            var sheenHeight = Math.Min(h * 0.45f, 44f);
            canvas.Save();
            canvas.ClipRoundRect(new SKRoundRect(face, radius), SKClipOperation.Intersect, true);
            if (sheenHeight > 0)
            {
                // Unit-space shader stretched over the card: no per-frame
                // gradient objects, and the clip stays in screen space.
                var sheen = CardSheen();
                canvas.Translate(0, y);
                canvas.Scale(1, sheenHeight);
                canvas.DrawRect(new SKRect(x, 0, x + w, 1), sheen);
            }
            canvas.Restore();

            if (liftOnHover && IsPointerOver(face))
            {
                // The whole surface opens the editor, so the whole surface
                // offers the hand that says so.
                AnyHoverButton = true;
                FillRound(canvas, x, y, w, h, radius, ShellUi.Fade(ShellUi.CardHover, 0.75));
                if (IsPressed(face)) FillRound(canvas, x, y, w, h, radius, PressVeil);
            }

            // The edge is the same gradient for a still card; keep both the
            // shader and the stroke paint rather than rebuilding eleven of
            // each on every repaint.
            var edge = _cardEdgePaint ??= new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                IsAntialias = true,
            };
            edge.StrokeWidth = borderWidth;
            edge.Shader = CardEdgeShader(y, h);
            canvas.DrawRoundRect(x, y, w, h, radius, radius, edge);
            return;
        }
        // Every glass card is framed with a translucent graphite body and a
        // paper edge; both radius and edge weight track this card's scale.
        GlossyGlass.DrawCard(canvas, new SKRect(x, y, x + w, y + h), radius, Glass,
            strokeWidth: borderWidth);
    }

    /// <summary>The card's top sheen, cached per palette. The gradient runs
    /// from the card's top edge to its sheen height in unit space; callers
    /// translate and scale the canvas before filling so one shader serves
    /// every card and every frame.</summary>
    private SKShader CardEdgeShader(float y, float h)
    {
        var top = ShellUi.Fade(ShellUi.Text, 0.13).ToSk();
        var bottom = ShellUi.Fade(ShellUi.Stroke, 0.34).ToSk();
        var key = (y, h, top, bottom);
        if (_edgeShaders.TryGetValue(key, out var cached)) return cached;

        if (_edgeShaders.Count >= EdgeShaderCacheLimit)
        {
            foreach (var old in _edgeShaders.Values) old.Dispose();
            _edgeShaders.Clear();
        }

        var shader = SKShader.CreateLinearGradient(
            new SKPoint(0, y), new SKPoint(0, y + h),
            new[] { top, bottom }, new[] { 0f, 1f }, SKShaderTileMode.Clamp);
        _edgeShaders[key] = shader;
        return shader;
    }

    private SKPaint CardSheen()
    {
        var color = ShellUi.Text.ToSk();
        if (!_cardSheenValid || _cardSheenColor != color)
        {
            _cardSheenPaint?.Dispose();
            _cardSheenShader?.Dispose();
            _cardSheenShader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0), new SKPoint(0, 1),
                new[] { ShellUi.Fade(ShellUi.Text, 0.035).ToSk(), ShellUi.Fade(ShellUi.Text, 0).ToSk() },
                new[] { 0f, 1f }, SKShaderTileMode.Clamp);
            _cardSheenPaint = new SKPaint { Shader = _cardSheenShader, IsAntialias = true };
            _cardSheenColor = color;
            _cardSheenValid = true;
        }
        return _cardSheenPaint!;
    }

    /// <summary>Whether the pointer is inside a rect in the frame currently
    /// being drawn. DrawCard runs outside any control frame, so this is window
    /// space; taking the rect keeps the call honest if that ever changes.</summary>
    private bool IsPointerOver(SKRect rect)
    {
        var point = new SKPoint((float)_pointerX, (float)_pointerY);
        if (_contentClip is { } clip && !clip.Contains(point)) return false;
        return rect.Contains(point);
    }

    private void DrawCardIconButton(SKCanvas canvas, float cx, float cy, string glyph, Action? action,
        double alpha = 1)
    {
        if (alpha <= 0.01) return;
        var color = GlossySkin && _resolvedTheme.IsLight ? Col.Rgba(0x2B, 0x25, 0x1E) : ShellUi.Text;
        var hover = GlossySkin && _resolvedTheme.IsLight ? Col.Rgba(0xE7, 0xDF, 0xD1) : ShellUi.CardHover;
        // 14.5px, not 16: the cluster's centres are 30px apart, so a 16px
        // hover radius lit two discs at once in the gap between them.
        var hovering = alpha > 0.5 && Math.Abs(_cursorX - cx) <= 14.5 && Math.Abs(_cursorY - cy) <= 14.5;
        var bounds = new SKRect(cx - 15, cy - 15, cx + 15, cy + 15);
        var pressed = action is not null && IsPressed(bounds);
        var pressScale = pressed ? 0.94f : 1f;
        // A 15px hover disc at this inset grazed the card stroke. The hit area
        // stays 30px; the visible disc is 13 so it always keeps 5px of air.
        if (hovering || pressed) ShellUi.FillCircle(canvas, cx, cy, 13 * pressScale,
            ShellUi.Fade(hover, alpha));
        if (pressed) ShellUi.FillCircle(canvas, cx, cy, 13 * pressScale,
            ShellUi.Fade(PressVeil, alpha));
        var ink = hovering ? color : ShellUi.Fade(color, 0.82);
        ShellUi.DrawGlyph(canvas, glyph, cx, cy, 12.5f * pressScale, ShellUi.Fade(ink, alpha));
        // Only live once the cluster is mostly there. The fade is ~130ms, and a
        // control at 4% opacity is invisible but would still take a click — a
        // ghost that can remove a widget. Halfway is the point where the eye has
        // something to aim at.
        if (action is not null && alpha > 0.5)
        {
            if (bounds.Contains(new SKPoint((float)_cursorX, (float)_cursorY))) AnyHoverButton = true;
            RegisterButton(bounds, action);
        }
    }

    /// <summary>A quiet transport button that fills a whole cell. The three
    /// cells tile edge to edge, so a press near a boundary still belongs to one
    /// button and never to the one beside it.</summary>
    private void DrawTransportButton(SKCanvas canvas, SKRect cell, string glyph, Action? action)
    {
        var hovering = cell.Contains(new SKPoint((float)_cursorX, (float)_cursorY));
        var pressed = IsPressed(cell);
        if (hovering || pressed)
        {
            ShellUi.FillCircle(canvas, cell.MidX, cell.MidY, 13, ShellUi.CardHover);
            if (pressed) ShellUi.FillCircle(canvas, cell.MidX, cell.MidY, 13, PressVeil);
        }
        ShellUi.DrawGlyph(canvas, glyph, cell.MidX, cell.MidY, pressed ? 12f : 12.5f,
            hovering || pressed ? ShellUi.Text : ShellUi.Fade(ShellUi.Text, 0.78f));
        if (action is not null)
        {
            if (hovering) AnyHoverButton = true;
            RegisterButton(cell, action);
        }
    }

    private void DrawIconButton(SKCanvas canvas, float cx, float cy, string glyph, Action? action)
    {
        var hovering = Math.Abs(_cursorX - cx) <= 14.5 && Math.Abs(_cursorY - cy) <= 14.5;
        var bounds = new SKRect(cx - 15, cy - 15, cx + 15, cy + 15);
        var pressed = IsPressed(bounds);
        // Compression, not a colour change. The hit area stays put, so nothing
        // around the button moves while it is held.
        var pressScale = pressed ? 0.94f : 1f;
        if (hovering || pressed)
        {
            ShellUi.FillCircle(canvas, cx, cy, 15 * pressScale, ShellUi.CardHover);
            if (pressed) ShellUi.FillCircle(canvas, cx, cy, 15 * pressScale, PressVeil);
        }
        ShellUi.DrawGlyph(canvas, glyph, cx, cy, 12.5f * pressScale,
            hovering || pressed ? ShellUi.Text : ShellUi.Fade(ShellUi.Text, 0.78f));

        if (action is not null)
        {
            // Every live control turns the pointer into a hand. Chips and
            // sliders already did; the icon buttons did not, so the panel's own
            // + / gear / close and the transport read as pictures of buttons.
            // The exact hit box, not the slightly larger hover radius: a hand
            // that appears where a click does nothing is a lie.
            if (bounds.Contains(new SKPoint((float)_cursorX, (float)_cursorY))) AnyHoverButton = true;
            RegisterButton(bounds, action);
        }
    }

    private SKRect ChipCentered(SKCanvas canvas, string text, float centerX, float cy, bool selected)
    {
        var w = TextKit.Measure(text, 11f, TextKit.Semibold) + ShellUi.ChipPadding;
        var left = centerX - w / 2;
        DrawChip(canvas, text, left, cy, w, selected);
        return new SKRect(left, cy - 14, left + w, cy + 14);
    }

    private SKRect ChipRight(SKCanvas canvas, string text, float right, float cy, bool selected)
    {
        var w = TextKit.Measure(text, 11f, TextKit.Semibold) + ShellUi.ChipPadding;
        var left = right - w;
        DrawChip(canvas, text, left, cy, w, selected);
        return new SKRect(left, cy - 14, right, cy + 14);
    }

    private void DrawChip(SKCanvas canvas, string text, float left, float cy, float w, bool selected)
    {
        var bounds = new SKRect(left, cy - 14, left + w, cy + 14);
        // The card body can be drawn through the widget's size scale, so hover
        // maps through the same frame as the press; the raw cursor is offset
        // at Compact and Large.
        var hovering = IsPointerOver(bounds);
        var pressed = IsPressed(bounds);
        if (hovering) AnyHoverButton = true;
        // A chip is a button, not a lozenge. At rest it is an outline on the
        // card's paper, so a row of actions stops reading as a stack of grey
        // pills; hover fills it, and a selected chip is the one solid accent.
        // Glass keeps its filled treatment, where an outline would fight the
        // material's own rim.
        var glass = GlossySkin;
        var solid = selected || glass || hovering;
        // The hover fill has to be a step you can actually see on paper: the
        // 4%-ink CardHover wash measured under 1.2:1 in both themes, which made
        // the label the only cue that the chip had been picked up. Glass keeps a
        // resting fill, so there the two steps are 9% and 16% — hover still moves.
        var bg = selected ? ShellUi.Accent : ShellUi.Fade(ShellUi.Text, hovering ? 0.16 : 0.09);
        var fg = selected ? ShellUi.OnAccent : hovering ? ShellUi.Text : ShellUi.Fade(ShellUi.Text, 0.86f);
        // A scale transform, not a resize: the chip compresses under the press
        // while the row keeps its layout, so neighbours never shift.
        canvas.Save();
        if (pressed)
        {
            const float pressScale = 0.97f;
            canvas.Translate(left + w / 2, cy);
            canvas.Scale(pressScale);
            canvas.Translate(-(left + w / 2), -cy);
        }
        if (solid) FillRound(canvas, left, cy - 14, w, 28, 14, bg);
        else
        {
            // Drawn from the text ink, not the card's stroke: the stroke at full
            // strength measures about 1.35:1 on the dark card and 1.55:1 on the
            // light one, which is a boundary you cannot see at 1px. Text at 24%
            // measures 2.07:1 on dark and 1.68:1 on light — still quieter than
            // the label, but the pill exists as a shape rather than a rumour.
            ShellUi.StrokeRound(canvas, left, cy - 14, w, 28, 14, 1f,
                ShellUi.Fade(ShellUi.Text, 0.24f));
        }
        if (pressed) FillRound(canvas, left, cy - 14, w, 28, 14, PressVeil);
        TextKit.DrawCentered(canvas, text, left + w / 2, cy, 11f, fg, TextKit.Semibold);
        canvas.Restore();
    }

    /// <summary>The compact card's timeline: elapsed and total at the ends of the
    /// bar, always readable, with the bar itself draggable. The times sit inline
    /// rather than in a hover bubble, so seeking never covers the track you are
    /// looking at — and the card never has to explain itself twice.</summary>
    private void DrawSeekBar(SKCanvas canvas, float left, float top, float right, MediaSnapshot media)
    {
        var canSeek = media.CanSeek && media.DurationSeconds > 0;
        _mediaSeekEnabled = canSeek;
        var ratio = _seekPreview is { } preview
            ? preview
            : (float)Math.Clamp(MediaPosition(media) / Math.Max(1, media.DurationSeconds), 0, 1);

        var elapsed = FormatClock(ratio * media.DurationSeconds);
        var total = FormatClock(media.DurationSeconds);
        var elapsedWidth = TextKit.Measure(elapsed, 8.5f, TextKit.Monospace);
        var totalWidth = TextKit.Measure(total, 8.5f, TextKit.Monospace);
        TextKit.Draw(canvas, elapsed, left + 16, top + 74, 8.5f,
            ShellUi.Fade(ShellUi.Muted, 0.9f), TextKit.Monospace);
        TextKit.Draw(canvas, total, right - 16 - totalWidth, top + 74, 8.5f,
            ShellUi.Fade(ShellUi.Muted, 0.9f), TextKit.Monospace);

        var trackLeft = left + 16 + elapsedWidth + 7;
        var trackRight = right - 16 - totalWidth - 7;
        // The strip starts where the track does. It used to start at the card's
        // text margin, which put 9px of it under the mute button's hit box — a
        // press there began a seek instead of muting.
        var strip = new SKRect(trackLeft, top + 69, right - 16, top + 91);
        _mediaTimelineRect = strip;
        // Capture the screen-space rect while the scale/rotation matrix is
        // live — the mouse handlers run between frames, when it is gone.
        _mediaTimelineRectScreen = ScreenRect(strip);

        var trackY = top + 82;
        FillRound(canvas, trackLeft, trackY, trackRight - trackLeft, 2, 1, ShellUi.Hairline);
        if (ratio > 0.01f)
        {
            FillRound(canvas, trackLeft, trackY, (trackRight - trackLeft) * ratio, 2, 1,
                ShellUi.Fade(ShellUi.Text, 0.94));
        }
        if (!canSeek) return;

        var hovering = strip.Contains(new SKPoint((float)_cursorX, (float)_cursorY));
        if (hovering) AnyHoverButton = true;
        if (!hovering && _seekPreview is null) return;

        ShellUi.FillCircle(canvas, trackLeft + (trackRight - trackLeft) * ratio, trackY + 1, 4,
            ShellUi.Text);
    }

    /// <summary>System-volume row: a mute toggle, a slider, and the level printed
    /// at the row's end. SMTC exposes no volume, so this is the system master —
    /// the same device the keyboard volume keys drive. The number is always
    /// there: a slider whose value only appears while you hold it makes you hold
    /// it to find out what it says.</summary>
    private void DrawVolumeRow(SKCanvas canvas, float left, float top, float right)
    {
        var cy = top + 97;
        var muted = _mediaVolumeMuted;
        var available = _mediaVolumeAvailable;
        var level = Math.Clamp(_volumePreview ?? _mediaVolumeLevel, 0f, 1f);

        DrawIconButton(canvas, left + 16, cy, VolumeGlyph.For(muted),
            available ? VolumeMuteRequested : null);

        var label = muted ? "Muted" : $"{Math.Round(level * 100)}%";
        var labelWidth = TextKit.Measure(label, 9f, TextKit.Semibold);
        TextKit.Draw(canvas, label, right - 16 - labelWidth, cy - 6, 9f,
            muted ? ShellUi.Ok : ShellUi.Fade(ShellUi.Muted, 1), TextKit.Semibold);

        var trackLeft = left + 34;
        var trackRight = right - 16 - labelWidth - 10;
        var trackW = Math.Max(8, trackRight - trackLeft);
        var strip = new SKRect(trackLeft, top + 92, trackRight, top + 104);
        _mediaVolumeRect = strip;
        _mediaVolumeRectScreen = ScreenRect(strip);

        FillRound(canvas, trackLeft, cy - 1.5f, trackW, 3, 1.5f,
            available ? ShellUi.Hairline : ShellUi.Fade(ShellUi.Hairline, 0.45f));
        var fill = muted ? 0 : level;
        if (fill > 0.01 && available)
        {
            FillRound(canvas, trackLeft, cy - 1.5f, trackW * fill, 3, 1.5f,
                ShellUi.Fade(ShellUi.Accent, 0.9));
        }
        if (!available) return;

        var hovering = strip.Contains(new SKPoint((float)_cursorX, (float)_cursorY));
        if (hovering) AnyHoverButton = true;
        if (hovering || _volumePreview is not null)
        {
            ShellUi.FillCircle(canvas, trackLeft + trackW * fill, cy, 4.5f, ShellUi.Text);
        }
    }

    private static string FormatClock(double seconds)
    {
        var total = (int)Math.Max(0, Math.Round(seconds));
        var h = total / 3600;
        var m = total % 3600 / 60;
        var s = total % 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
    }

    // ------------------------------------------------- media drag controls

    /// <summary>Whether the point is over the Now playing card's seek strip
    /// (only while the panel is expanded and the session actually supports
    /// seeking — otherwise the bar is display-only).</summary>
        public bool MediaSeekHit(double xDip, double yDip) =>
        _blend > 0.5 && _mediaSeekEnabled && InPanelContentBand(yDip) &&
        _mediaTimelineRectScreen.Contains((float)xDip, (float)yDip);

    public void BeginSeek(double xDip, double yDip)
    {
        _seekPreview = RatioIn(_mediaTimelineRectScreen, xDip);
        MarkDataDirty();
    }

    public void UpdateSeek(double xDip, double yDip)
    {
        if (_seekPreview is null) return;
        _seekPreview = RatioIn(_mediaTimelineRectScreen, xDip);
        MarkDataDirty();
    }

    public void EndSeek()
    {
        var ratio = _seekPreview;
        _seekPreview = null;
        if (ratio is not { } r || Media is not { } media || media.DurationSeconds <= 0) return;
        var seconds = Math.Clamp(r, 0f, 1f) * media.DurationSeconds;
        // Hold the playhead at the target until SMTC's next poll confirms it.
        _seekOverride = seconds;
        _seekOverrideAt = DateTimeOffset.UtcNow;
        MediaSeekRequested?.Invoke(seconds);
        MarkDataDirty();
    }

    /// <summary>Whether the point is over the Now playing card's volume
    /// slider (only when the system-volume endpoint is available).</summary>
    public bool MediaVolumeHit(double xDip, double yDip) =>
        _blend > 0.5 && _mediaVolumeAvailable && InPanelContentBand(yDip) &&
        _mediaVolumeRectScreen.Contains((float)xDip, (float)yDip);

    /// <summary>True while a point is inside the visible card band. The media
    /// drag strips are cached screen rects (they are not buttons), so a card
    /// scrolled under the header must be rejected here or its old strip would
    /// seek from over another card.</summary>
    private bool InPanelContentBand(double yDip) =>
        yDip >= _y + PanelContentTop && yDip <= _y + _h - PanelBottomPad;

    public void BeginVolumeDrag(double xDip, double yDip)
    {
        _volumePreview = RatioIn(_mediaVolumeRectScreen, xDip);
        // One refresh per gesture, before the first value is applied: the
        // endpoint may have changed since the card was drawn, but reacquiring
        // it on every mouse-move event would be wasteful.
        VolumeDragStarted?.Invoke();
        if (_volumePreview is { } level) VolumeChangedRequested?.Invoke(level);
        MarkDataDirty();
    }

    public void UpdateVolumeDrag(double xDip, double yDip)
    {
        if (_volumePreview is null) return;
        _volumePreview = RatioIn(_mediaVolumeRectScreen, xDip);
        if (_volumePreview is { } level) VolumeChangedRequested?.Invoke(level);
        MarkDataDirty();
    }

    public void EndVolumeDrag()
    {
        _volumePreview = null;
        // Push the endpoint's committed level once, on release. Doing it on
        // every mouse-move would read COM for each pixel of the drag; the
        // preview already draws the target while the gesture is live.
        VolumeDragEnded?.Invoke();
        MarkDataDirty();
    }

    private static float RatioIn(SKRect strip, double xDip)
    {
        if (strip.Width <= 0) return 0;
        return (float)Math.Clamp((xDip - strip.Left) / strip.Width, 0, 1);
    }

    /// <summary>Control rects are stored in the card's local space (the scale
    /// wrapper remaps the cursor to match, so hover works); this maps a local
    /// rect into the window's DIP space for the mouse handlers. Must be called
    /// while the transform matrix is live, i.e. during drawing.
    ///
    /// The canvas is scaled to physical pixels before anything is drawn (WPF's
    /// SKElement renders at device resolution), so the base DPI factor has to
    /// come back out. Without this, a control inside any transform — the pill,
    /// or a Compact/Large card — is hit-tested at its pixel position and misses
    /// the pointer by the display scale. At 100% this is multiplication by one.
    /// </summary>
    private SKRect ScreenRect(SKRect local)
    {
        if (_buttonMap is not { } map) return local;
        var mapped = map.MapRect(local);
        if (_dpiScale <= 0.001 || Math.Abs(_dpiScale - 1) < 0.001) return mapped;
        var k = (float)(1 / _dpiScale);
        return new SKRect(mapped.Left * k, mapped.Top * k, mapped.Right * k, mapped.Bottom * k);
    }

    /// <summary>Draw one block of controls in its own frame. Everything painted
    /// inside is in that frame's coordinates, so the cursor is remapped into it
    /// (hover) and the matrix is kept so registered buttons can be mapped back to
    /// window space (hit-testing). Both are restored on the way out, including
    /// when the drawing throws — one place to get this right instead of each
    /// caller doing its own bookkeeping.</summary>
    private void InControlFrame(SKCanvas canvas, Action draw)
    {
        var previousMap = _buttonMap;
        var previousX = _cursorX;
        var previousY = _cursorY;
        _buttonMap = canvas.TotalMatrix;
        if (canvas.TotalMatrix.TryInvert(out var inverse))
        {
            // Always from the window-space pointer, never from _cursorX: a nested
            // frame would otherwise invert a value that is already local. The
            // matrix maps local → pixels, and the pointer is in DIPs, so scale
            // it up first; otherwise hover is off by the display scale too.
            var scale = (float)(_dpiScale > 0.001 ? _dpiScale : 1);
            var local = inverse.MapPoint(new SKPoint((float)_pointerX * scale, (float)_pointerY * scale));
            _cursorX = local.X;
            _cursorY = local.Y;
            // A control scrolled under the header is not under the pointer,
            // even when its unclipped local rect says otherwise.
            if (_contentClip is { } content &&
                ((float)_pointerY < content.Top || (float)_pointerY > content.Bottom))
            {
                _cursorX = -1e6f;
                _cursorY = -1e6f;
            }
        }
        try
        {
            draw();
        }
        finally
        {
            _buttonMap = previousMap;
            _cursorX = previousX;
            _cursorY = previousY;
        }
    }

    /// <summary>SMTC raises track-level events only on identity/play-state
    /// change, so extrapolate the position from when the snapshot arrived
    /// while the track keeps playing.</summary>
    private double MediaPosition(MediaSnapshot media)
    {
        // Right after a seek the extrapolation would snap back to the old
        // snapshot position; keep advancing from the seek target until
        // SMTC's next poll lands the real position.
        if (_seekOverride is { } seekPos && (DateTimeOffset.UtcNow - _seekOverrideAt).TotalSeconds < 2.5)
        {
            if (!media.Playing) return seekPos;
            var sinceSeek = (DateTimeOffset.UtcNow - _seekOverrideAt).TotalSeconds;
            return media.DurationSeconds > 0
                ? Math.Min(seekPos + sinceSeek, media.DurationSeconds)
                : seekPos + sinceSeek;
        }
        if (!media.Playing) return media.PositionSeconds;
        var elapsed = (DateTimeOffset.UtcNow - _mediaAt).TotalSeconds;
        if (media.DurationSeconds > 0)
        {
            return Math.Min(media.PositionSeconds + elapsed, media.DurationSeconds);
        }
        return media.PositionSeconds + elapsed;
    }

    /// <summary>A drawn bolt for the charger toast. The emoji at 16px sat
    /// unevenly inside the 30px tile, so the one toast icon that is part of the
    /// chrome is geometry rather than a colour font glyph.</summary>
    private static void DrawChargingBolt(SKCanvas canvas, SKRect tile, Col color)
    {
        var cx = tile.MidX;
        var cy = tile.MidY;
        using var path = new SKPath();
        path.MoveTo(cx + 1.8f, cy - 7.8f);
        path.LineTo(cx - 4.6f, cy + 0.9f);
        path.LineTo(cx - 0.7f, cy + 0.9f);
        path.LineTo(cx - 1.8f, cy + 7.8f);
        path.LineTo(cx + 4.6f, cy - 1.3f);
        path.LineTo(cx + 0.7f, cy - 1.3f);
        path.Close();
        using var paint = new SKPaint
        {
            Color = new SKColor(color.R, color.G, color.B, color.A),
            IsAntialias = true,
            Style = SKPaintStyle.Fill,
        };
        canvas.DrawPath(path, paint);
    }

    private void DrawToasts(SKCanvas canvas)
    {
        if (_toasts.Count == 0) return;
        var (tx, _, tw) = ToastAnchor();
        // Notifications hang below a top-edge island and above a docked one: a
        // bottom-edge pill has the screen edge under it, not canvas, so the
        // stack mirrors and grows upward from the pill instead.
        var below = !BottomEdge;
        var y = below ? (float)(_y + _h) + 14 : (float)_y - 14;
        foreach (var toast in _toasts.Take(3))
        {
            var opacity = toast.Opacity;
            if (opacity <= 0.02) continue;
            var alpha = Math.Min(1.0, opacity * 1.35);
            var cardH = ToastCardHeight(toast);

            // A notification materialises rather than fades: it arrives a
            // fraction small and a few DIPs high, then settles. Fading in place
            // reads as a picture appearing — which is exactly what the old
            // cards did — and loses the sense of a surface arriving.
            // Reduced motion keeps the arrival on the same clock but drops the
            // travel and the scale: a cross-fade rather than a materialise.
            var eased = IslandMotion.ReducedMotion ? 1.0 : Easings.EaseOutCubic(Math.Min(1, opacity));
            var scale = 0.965f + 0.035f * (float)eased;
            var rise = (float)((1 - eased) * 8);
            // The arrival travels toward the island: downward when the card sits
            // under it, upward when it sits over one.
            var top = below ? y - rise : y - cardH + rise;
            var card = new SKRect(tx, top, tx + tw, top + cardH);

            canvas.Save();
            canvas.Translate(card.MidX, card.MidY);
            canvas.Scale(scale);
            canvas.Translate(-card.MidX, -card.MidY);

            Material.DrawFloatingSurface(canvas, card, Material.ToastRadius, alpha);

            // The icon gets its own rounded tile the way a notification holds
            // an app icon; a bare emoji floating on the card reads as a bullet.
            var hasIcon = toast.Spec.Icon.Length > 0;
            var tile = new SKRect(card.Left + 13, card.MidY - 15, card.Left + 43, card.MidY + 15);
            if (hasIcon)
            {
                // Clip the tile as well as fitting the icon: a colour emoji's
                // visual bounds are wider than its 16px em, and the tile is the
                // container it must never paint outside of.
                canvas.Save();
                canvas.ClipRoundRect(new SKRoundRect(tile, 9), SKClipOperation.Intersect, true);
                FillRound(canvas, tile.Left, tile.Top, tile.Width, tile.Height, 9,
                    ShellUi.Fade(ShellUi.Text, 0.07 * alpha));
                if (toast.Spec.Icon == "⚡")
                {
                    DrawChargingBolt(canvas, tile, ShellUi.Fade(Col.White, alpha));
                }
                else
                {
                    TextKit.DrawCentered(canvas, toast.Spec.Icon, tile.MidX, tile.MidY, 16,
                        ShellUi.Fade(Col.White, alpha), TextKit.Emoji);
                }
                canvas.Restore();
            }

            var textX = hasIcon ? tile.Right + 12 : card.Left + 16;
            var textW = card.Right - textX - 14;
            // Two centred lines beside the icon: title above body, the pair
            // optically level with the tile rather than pinned to the top edge.
            // A toast without a body centres its title on the whole card.
            var hasBody = !string.IsNullOrWhiteSpace(toast.Spec.Body);
            TextKit.Draw(canvas, ShellUi.Ellipsize(toast.Spec.Title, textW, 12.5f, TextKit.Semibold),
                textX, card.Top + (hasBody ? 14 : 21), 12.5f, ShellUi.Fade(ShellUi.Text, alpha), TextKit.Semibold);
            // Vibrant body copy: a translucent surface is no place for flat grey,
            // so the second line is the same ink at reduced opacity instead.
            TextKit.Draw(canvas, ShellUi.Ellipsize(toast.Spec.Body, textW, 10.5f, TextKit.Regular),
                textX, card.Top + 32, 10.5f, ShellUi.Fade(ShellUi.Text, alpha * 0.66));

            if (toast.Spec.Flourish)
            {
                const float barH = 3.5f;
                var barY = card.Bottom - 15;
                FillRound(canvas, card.Left + 16, barY, card.Width - 32, barH, barH / 2,
                    ShellUi.Fade(ShellUi.Text, 0.12 * alpha));
                var fill = toast.FlourishFill;
                if (fill > 0.01)
                {
                    FillRound(canvas, card.Left + 16, barY, (float)((card.Width - 32) * fill), barH, barH / 2,
                        ShellUi.Fade(ShellUi.Ok, alpha));
                }
            }

            canvas.Restore();
            y += below ? cardH + 10 : -(cardH + 10);
        }
    }

    private (float X, float Y, float W) ToastAnchor()
    {
        var w = 300f;
        var x = (float)(_x + (_w - w) / 2);
        return (x, (float)(_y + _h), w);
    }

    /// <summary>How far the visible toast cards reach from the island: each card
    /// DrawToasts will paint plus the gap between them. The drawing and the hover
    /// keep-alive both read it, so the clickable band can never be bigger than
    /// the cards in it (which would swallow desktop clicks) or smaller (which
    /// would drop the panel while the pointer is on a card).</summary>
    /// <summary>The height at which a toast card paints. Shared by the drawing
    /// and the hover band so the clickable region cannot drift from the cards.</summary>
    private static float ToastCardHeight(Toast toast) => toast.Spec.Flourish ? 70f : 58f;

    private float ToastStackReach()
    {
        var reach = 0f;
        foreach (var toast in _toasts.Take(3))
        {
            if (toast.Opacity <= 0.02) continue;
            // The gap sits between cards, never after the last one: a trailing
            // gap would be a strip of desktop that no card covers but that still
            // swallows the click.
            if (reach > 0) reach += 10f;
            reach += ToastCardHeight(toast);
        }
        return reach;
    }

    // ---------------------------------------------------------- text helpers

    private string FocusLabel()
    {
        if (!Focus.IsActive) return "";
        var remaining = Focus.RemainingAt(DateTimeOffset.UtcNow);
        var total = Math.Max(0, remaining.TotalSeconds);
        return $"{(int)(total / 60)}:{total % 60:00}";
    }

    /// <summary>The call pill label: app name + elapsed call timer.</summary>
    private string CallLabel()
    {
        if (Call is not { OnCall: true } call) return "";
        var elapsed = DateTimeOffset.UtcNow - call.StartedAtUtc;
        var total = Math.Max(0, (int)elapsed.TotalSeconds);
        var time = $"{(int)(total / 60)}:{total % 60:00}";
        return CallChipLayout.Text(CurrentSettings.Features.CallChipPriority, call.AppName, time);
    }

    /// <summary>Track name shown in the collapsed pill while media plays
    /// (title, else artist, else a placeholder) — the same inline now-playing
    /// the original webview app showed in the pill.</summary>
    private string MiniTrackLabel()
    {
        if (Media is not { } media) return "";
        if (media.Title.Length > 0) return media.Title;
        if (media.Artist.Length > 0) return media.Artist;
        return "Now playing";
    }

    private string ClockText(WinotchSettings settings) =>
        DateTime.Now.ToString(settings.General.Use24HourClock ? "H:mm" : "h:mm");

    private string DateText(WinotchSettings settings) =>
        settings.General.ShowDate ? DateTime.Now.ToString("ddd, MMM d") : "";

    /// <summary>Short day-month form for the collapsed-pill date chip.</summary>
    private string ShortDate(WinotchSettings settings) =>
        settings.General.ShowDate ? DateTime.Now.ToString("MMM d") : "";

    private string BatteryText()
    {
        if (Battery.Percent >= 100 && !Battery.IsCharging) return "";
        return $"{Battery.Percent}%";
    }

    private string MiniWeatherText() => Weather is { } weather
        ? TemperatureFormatter.Format(weather.Temp,
            TemperatureFormatter.UsesFahrenheit(CurrentSettings.General.WeatherTemperatureUnit))
        : "—°";

    private string MiniReadoutText(MiniKind kind) => kind switch
    {
        MiniKind.Weather => MiniWeatherText(),
        MiniKind.Cpu => $"{SystemStats.CpuPercent:0}%",
        MiniKind.Memory => $"{SystemStats.MemoryPercent:0}%",
        _ => "",
    };

    private void DrawMiniReadout(SKCanvas canvas, MiniKind kind, float x, float cy)
    {
        var text = MiniReadoutText(kind);
        if (text.Length == 0) return;
        // Full muted, not 95% of it: at 10.5px over a tinted body the extra
        // 5% was enough to push the warmest skin under 4.5:1.
        TextKit.Draw(canvas, text, x + 11, cy - 8, 10.5f, ShellUi.Muted, TextKit.Monospace);
    }

    /// <summary>The status dot answers one question at a time: a call owns the
    /// light (its chip is already green), otherwise what is watching or
    /// listening, and failing that charging, low battery, and finally the idle
    /// paper accent.</summary>
    private Col LedColor()
    {
        // A call owns the light outright — its chip is already green, and a
        // mic is by definition hot, so mixing the two produced a colour that
        // meant nothing. Outside a call the dot answers one question: what is
        // watching or listening?
        if (Call is { OnCall: true }) return ShellUi.Ok;
        if (MicrophoneActive && CameraActive) return Col.Rgba(0xA3, 0x92, 0xB0);
        if (MicrophoneActive) return ShellUi.Danger;
        if (CameraActive) return ShellUi.Warn;
        if (Battery.IsCharging) return ShellUi.Ok;
        if (Battery.Percent <= 20) return ShellUi.Danger;
        return ShellUi.Accent;
    }

    private string LedStateText()
    {
        if (Call is { OnCall: true } call)
        {
            if (MicrophoneActive) return "On a call \u00B7 mic active";
            if (!string.IsNullOrEmpty(call.AppName)) return $"In a call \u00B7 {call.AppName}";
            return "In a call";
        }
        if (MicrophoneActive && CameraActive) return "Mic + camera in use";
        if (MicrophoneActive) return "Microphone in use";
        if (CameraActive) return "Camera in use";
        if (Battery.IsCharging) return "Charging";
        if (Battery.Percent <= 20) return "Low battery";
        return "Idle";
    }

    /// <summary>True when a point is on the status dot. The dot sits inside the
    /// pill's hover rect, so the tooltip, its dwell and the expand gate all
    /// need the same test.</summary>
    private bool OverLed(double x, double y) =>
        _ledCenter is { } led && Math.Abs(x - led.X) <= 12 && Math.Abs(y - led.Y) <= 12;

    /// <summary>The LED dot's center, mirroring the pill layout math so the
    /// hover tooltip can anchor to it.</summary>
    private (float X, float Y) LedCenter(SKRect rect)
    {
        // Mirrors the row layout exactly, so the tooltip anchors to the dot.
        var x = (float)PillRow.Start(rect.Left, rect.Width, RowContent(BuildMiniRow()));
        return (x + 5, (float)(rect.Top + rect.Height / 2));
    }

    private void DrawLedTooltip(SKCanvas canvas, SKRect pill, float ledX, float ledY, double appear)
    {
        appear = Math.Clamp(appear, 0, 1);
        if (appear <= 0.01) return;

        var text = LedStateText();
        var w = TextKit.Measure(text, 10.5f, TextKit.Semibold) + 22;
        var h = 24f;
        // Beside the capsule is the first choice: the tooltip stays for the
        // whole hover, so it must not cover the row it describes — and the
        // space under a top-docked pill belongs to notifications.
        var x = pill.Left - w - 8;
        var y = ledY - h / 2;
        var maxX = (float)Math.Max(4, CanvasWidth - w - 4);
        var maxY = (float)Math.Max(4, CanvasHeight - h - 4);
        if (x < 4)
        {
            // No room on the left (a pill dragged to the edge, or a very narrow
            // screen): hang it under the capsule — over it on a bottom dock —
            // and flip above if the pill itself is near the bottom.
            x = Math.Clamp(ledX - w / 2, 4, maxX);
            y = BottomEdge ? pill.Top - h - 8 : pill.Bottom + 8;
            if (y + h > CanvasHeight - 4) y = pill.Top - h - 8;
        }
        x = Math.Clamp(x, 4, maxX);
        y = Math.Clamp(y, 4, maxY);

        // It grows out of the dot it describes, not out of its own centre — a
        // tooltip that appears from nowhere reads as a system notification.
        // Reduced motion keeps the fade but drops the scaling.
        var scale = IslandMotion.ReducedMotion ? 1.0 : 0.96 + 0.04 * appear;
        canvas.Save();
        canvas.Translate(ledX, ledY);
        canvas.Scale((float)scale);
        canvas.Translate(-ledX, -ledY);
        Material.DrawFloatingSurface(canvas, new SKRect(x, y, x + w, y + h),
            Material.TooltipRadius, alpha: appear, lift: 0.8f);
        TextKit.DrawCentered(canvas, text, x + w / 2, y + h / 2, 10.5f,
            ShellUi.Fade(ShellUi.Text, appear), TextKit.Semibold);
        canvas.Restore();
    }

    private Vec2 CursorPoint => new(_cursorX, _cursorY);

    private void RegisterButton(SKRect bounds, Action? action)
    {
        if (action is null) return;
        var mapped = ScreenRect(bounds);
        if (_contentClip is { } clip)
        {
            mapped = new SKRect(
                Math.Max(mapped.Left, clip.Left), Math.Max(mapped.Top, clip.Top),
                Math.Min(mapped.Right, clip.Right), Math.Min(mapped.Bottom, clip.Bottom));
            if (mapped.Width <= 0 || mapped.Height <= 0) return;
        }
        _buttons.Add(new HitButton(mapped, action));
    }

    private static void FillRound(SKCanvas canvas, float x, float y, float w, float h, float r, Col color) =>
        ShellUi.FillRound(canvas, x, y, w, h, r, color);

    // --------------------------------------------------------- focus actions

    private void StartFocus(int focusMin, int breakMin)
    {
        var widgets = CurrentSettings.Widgets;
        var preset = new FocusTimerSettings(
            TimeSpan.FromMinutes(focusMin), TimeSpan.FromMinutes(breakMin), widgets.FocusAutoCycle);
        FocusPreset = preset;
        Focus = FocusTimerState.Start(preset, DateTimeOffset.UtcNow);
        FocusStateChangedRequested?.Invoke(Focus);
        // Remember the picked preset so the idle grid highlights it next time.
        UpdateSettings(s => s with
        {
            Widgets = s.Widgets with { FocusMinutes = focusMin, BreakMinutes = breakMin },
        });
    }

    private void PauseFocus()
    {
        if (Focus.Status != FocusTimerStatus.Running) return;
        Focus = Focus.Pause(DateTimeOffset.UtcNow);
        FocusStateChangedRequested?.Invoke(Focus);
    }

    private void ResumeFocus()
    {
        if (Focus.Status != FocusTimerStatus.Paused) return;
        Focus = Focus.Resume(DateTimeOffset.UtcNow);
        FocusStateChangedRequested?.Invoke(Focus);
    }

    private void SkipFocus()
    {
        if (!Focus.IsActive) return;
        Focus = Focus.Skip(DateTimeOffset.UtcNow, OnPhaseComplete);
        FocusStateChangedRequested?.Invoke(Focus);
    }

    private void StopFocus()
    {
        if (!Focus.IsActive) return;
        Focus = Focus.Stop();
        FocusStateChangedRequested?.Invoke(Focus);
    }

    public void CommitPosition() => PersistOffset();

    // ------------------------------------------------------ media artwork

    /// <summary>Decode + cache a media-artwork base64 (downscaled to the given
    /// diameter); used by the card and the mini pill.</summary>
    private bool TryGetArt(string base64, int size, out SKBitmap? bitmap)
    {
        bitmap = null;
        if (_artCache.TryGetValue(base64, out var cached))
        {
            bitmap = cached;
            return true;
        }
        try
        {
            using var data = SKData.CreateCopy(Convert.FromBase64String(base64));
            using var decoded = SKBitmap.Decode(data);
            if (decoded is null) return false;
            var info = new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
            var resized = decoded.Resize(info, SKFilterQuality.Medium);
            if (resized is null) return false;
            CacheBitmap(_artCache, base64, resized);
            bitmap = resized;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Store a decoded bitmap in a cache map, evicting (and
    /// disposing) the oldest entry so the map stays bounded after hundreds of
    /// tracks or clipboard items rather than growing without limit.</summary>
    private static void CacheBitmap(Dictionary<string, SKBitmap> cache, string key, SKBitmap bitmap)
    {
        const int max = 12;
        if (cache.Count >= max && !cache.ContainsKey(key))
        {
            var oldest = cache.Keys.First();
            cache[oldest].Dispose();
            cache.Remove(oldest);
        }
        cache[key] = bitmap;
    }

    // ------------------------------------------------------------- clipboard

    private bool TryGetThumb(string base64, out SKBitmap bitmap)
    {
        if (_thumbs.TryGetValue(base64, out bitmap!)) return true;
        try
        {
            using var data = SKData.CreateCopy(Convert.FromBase64String(base64));
            using var decoded = SKBitmap.Decode(data);
            if (decoded is null) return false;
            bitmap = decoded.Resize(new SKImageInfo(24, 24), SKFilterQuality.Medium);
            if (bitmap is null) return false;
            CacheBitmap(_thumbs, base64, bitmap);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
