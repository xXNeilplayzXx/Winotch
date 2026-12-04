namespace Winotch.Engine;

/// <summary>Which interface a brightness reading came out of. Windows exposes
/// screen brightness twice and the two are unrelated: DDC/CI travels down the
/// display cable, while an internal panel answers ACPI through WMI. A machine
/// usually speaks only one of them.</summary>
public enum BrightnessSource { None, Monitor, Internal }

/// <summary>One reading worth showing: the level 0..100 and who reported it.</summary>
public readonly record struct BrightnessReading(int Percent, BrightnessSource Source);

/// <summary>Decides when a brightness *change* is worth a HUD.
///
/// Both interfaces are read every poll and each is compared against its own
/// last value: a machine can answer on one and stay silent on the other, and the
/// two levels are unrelated anyway (the panel in a laptop lid and the monitor on
/// the desk behind it are not at the same brightness).
///
/// A source that has never answered only *seeds* the mirror. Brightness
/// appearing for the first time is not a change — a monitor waking up, or a
/// handshake with a slow DDC/CI endpoint, must not pop a HUD nobody asked for.
/// A source that drops out keeps its last value, so one failed read doesn't make
/// the next identical reading look like a change either.
///
/// When both move in the same poll the internal panel wins: it is the one a
/// laptop's own brightness keys drive.
///
/// Pure on purpose. The seeding, the independence of the two readers and the
/// priority are the parts that were wrong before, and they can be tested here
/// without a monitor.</summary>
public sealed class BrightnessMirror
{
    private readonly object _gate = new();
    private int? _monitor;
    private int? _internal;
    private BrightnessSource _source;
    private bool _seeded;

    /// <summary>The interface the mirror last heard from, for the Settings
    /// window's diagnostic line. It holds its answer while a reader is failing,
    /// so a flaky poll can't make the line flap between sources.</summary>
    public BrightnessSource Source
    {
        get { lock (_gate) return _source; }
    }

    /// <summary>The most recent level from the source that is answering. Used
    /// to preview the HUD when the switch is turned on, so enabling it is not
    /// silent until the next brightness change.</summary>
    public int? LastPercent
    {
        get
        {
            lock (_gate)
            {
                return _source switch
                {
                    BrightnessSource.Internal => _internal,
                    BrightnessSource.Monitor => _monitor,
                    _ => null,
                };
            }
        }
    }

    /// <summary>Fold one poll into the mirror: a reading when a level actually
    /// moved, otherwise null (a quiet poll, or the first read ever).</summary>
    public BrightnessReading? Observe(int? monitor, int? internalPanel)
    {
        lock (_gate)
        {
            var source = internalPanel is not null ? BrightnessSource.Internal
                : monitor is not null ? BrightnessSource.Monitor
                : BrightnessSource.None;
            if (source != BrightnessSource.None) _source = source;

            if (!_seeded)
            {
                _seeded = true;
                _monitor = monitor;
                _internal = internalPanel;
                return null;
            }

            var internalMoved = internalPanel is not null && _internal is not null && internalPanel != _internal;
            var monitorMoved = monitor is not null && _monitor is not null && monitor != _monitor;
            if (internalPanel is not null) _internal = internalPanel;
            if (monitor is not null) _monitor = monitor;

            if (internalMoved) return new BrightnessReading(internalPanel!.Value, BrightnessSource.Internal);
            if (monitorMoved) return new BrightnessReading(monitor!.Value, BrightnessSource.Monitor);
            return null;
        }
    }

    /// <summary>The line under the brightness toggle. It says which interface is
    /// live, or that this display simply doesn't report brightness — the
    /// difference between a bug and a machine that can't do it.</summary>
    public static string Describe(BrightnessSource source, bool enabled)
    {
        if (!enabled) return "Mirror brightness changes onto the pill (your PC may show its own too)";
        return source switch
        {
            BrightnessSource.Internal => "Mirroring this display's brightness (Windows backlight)",
            BrightnessSource.Monitor => "Mirroring the monitor's brightness (DDC/CI)",
            _ => "This display doesn't report brightness, so the HUD can't appear yet",
        };
    }
}

/// <summary>One brightness change worth showing, and the pill it belongs on: a
/// display's device name, or null for every pill.
///
/// The internal panel is the machine's own display and Windows doesn't say
/// which monitor it is, so its changes go on every pill. A monitor's own change
/// belongs on its own pill only: the pills on the other screens are at their
/// own levels, and showing this one there would be a number that isn't true
/// for them.</summary>
public readonly record struct BrightnessHud(string? DeviceName, int Percent);

/// <summary>The brightness of every display on the desk: one BrightnessMirror
/// per display, so each screen keeps its own last level.
///
/// With one display the desk is the mirror it always was. With several — All
/// monitors puts a pill on each screen — a single mirror fed one monitor could
/// only ever follow the first pill's display, so the others could never show a
/// HUD.
///
/// The internal panel is the whole desk's reading, not one display's: every
/// mirror sees it move and every mirror reports it, so only the first fold that
/// sees it for that level hands it back. A display that drops out of the desk
/// (unplugged) and comes back seeds again, so reattaching one never pops a HUD
/// by itself.
///
/// Pure on purpose: the routing can be tested without a monitor.</summary>
public sealed class BrightnessDesk
{
    private readonly object _gate = new();
    private readonly Dictionary<string, BrightnessMirror> _displays =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The last internal level the desk handed back, so the panel's
    /// move is shown once rather than once per display.</summary>
    private int? _panelShown;

    /// <summary>Match the displays on screen: keep the memory of the ones that
    /// stayed, forget the ones that went away. A probe that comes back seeds
    /// again instead of reporting a level it never moved from.</summary>
    public void SetDisplays(IEnumerable<string> deviceNames)
    {
        lock (_gate)
        {
            var onScreen = new HashSet<string>(deviceNames, StringComparer.OrdinalIgnoreCase);
            var changed = false;
            foreach (var name in _displays.Keys.Where(stale => !onScreen.Contains(stale)).ToArray())
            {
                _displays.Remove(name);
                changed = true;
            }
            foreach (var name in onScreen)
            {
                if (_displays.TryAdd(name, new BrightnessMirror())) changed = true;
            }

            // A display arriving or leaving takes a mirror's memory with it,
            // so "already shown" no longer means anything: a new mirror seeds
            // at the panel's current level, and keeping the marker could
            // swallow the next real change if it landed back on that level.
            if (changed) _panelShown = null;
        }
    }

    /// <summary>Fold one display's poll into the desk: the change worth
    /// showing, or null — a quiet poll, the display's first read ever, or a
    /// display that is no longer on screen.</summary>
    public BrightnessHud? Observe(string deviceName, int? monitor, int? internalPanel)
    {
        lock (_gate)
        {
            if (!_displays.TryGetValue(deviceName, out var display)) return null;

            // The mirror is fed both interfaces in the same call, so they are
            // compared against the same poll and the panel keeps its priority
            // when this display answers on both. That priority can cost a
            // different display its own change in the same poll — the two
            // would have to land inside one poll — and the next change shows.
            if (display.Observe(monitor, internalPanel) is not { } reading) return null;

            if (reading.Source == BrightnessSource.Monitor)
            {
                return new BrightnessHud(deviceName, reading.Percent);
            }

            // Every mirror sees the panel move; show it once, on every pill.
            if (_panelShown == reading.Percent) return null;
            _panelShown = reading.Percent;
            return new BrightnessHud(null, reading.Percent);
        }
    }

    /// <summary>The interface the desk is mirroring, for the Settings window's
    /// diagnostic line. The switch is one row for every pill, so the row speaks
    /// for the desk rather than for one display: the panel counts wherever it
    /// answered — it is the interface the brightness keys drive — and a monitor
    /// counts when one is answering, because the HUD really does appear on that
    /// screen. None only when nothing on the desk answers, so the row can never
    /// say "can't appear yet" while another pill is showing a level.</summary>
    public BrightnessSource Source()
    {
        lock (_gate)
        {
            var monitor = BrightnessSource.None;
            foreach (var display in _displays.Values)
            {
                if (display.Source == BrightnessSource.Internal) return BrightnessSource.Internal;
                if (display.Source == BrightnessSource.Monitor) monitor = BrightnessSource.Monitor;
            }
            return monitor;
        }
    }

    /// <summary>The last level a display read and the display it was, so
    /// switching the HUD on previews the number on the pill it came from.
    ///
    /// A display the desk knows but has never heard from has nothing honest to
    /// preview — another screen's level is not this display's, and showing it
    /// here would be a lie. Only a display that isn't on the desk at all (a
    /// named or follow-active pill the Settings window wasn't opened on) falls
    /// back to any display that has a level.</summary>
    public (string DeviceName, int Percent)? LastReading(string? deviceName)
    {
        lock (_gate)
        {
            if (deviceName is not null && _displays.TryGetValue(deviceName, out var named))
            {
                if (named.LastPercent is { } own) return (deviceName, own);
                return null;
            }
            foreach (var (name, display) in _displays)
            {
                if (display.LastPercent is { } any) return (name, any);
            }
            return null;
        }
    }
}
