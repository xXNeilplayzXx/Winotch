using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace Winotch;

/// <summary>Monitor brightness through DDC/CI (dxva2), read-only — one probe
/// per display.
///
/// Winotch mirrors brightness rather than claiming its keys: Windows defines no
/// virtual key for brightness, and on most laptops the brightness keys are
/// handled by the embedded controller and the maker's own utility before
/// Windows ever sees a keystroke — nothing an app can hook. Reading the level
/// instead means the HUD appears whenever brightness moves, whatever moved it,
/// at the cost of the poll interval and of the maker's own OSD still showing.
///
/// A probe is one display: it is made for that screen's bounds and reads the
/// middle of them, which MonitorFromPoint then names. It also checks that the
/// point still belongs to that screen, so a display rearranged before the
/// layout poll has rebuilt the probes can't have another screen's level
/// reported as its own. One probe per display is what lets every screen be
/// followed — a single probe pointed at the first pill only ever read that
/// one monitor, so the others could never show a HUD.
///
/// Null (the level is unavailable) is a normal outcome: virtual machines,
/// desktop monitors behind certain adapters and some internal panels don't
/// answer DDC/CI at all.</summary>
public sealed class BrightnessService
{
    private const uint MonitorDefaultToNearest = 2;

    private readonly object _gate = new();
    private readonly System.Drawing.Rectangle _bounds;
    private readonly System.Drawing.Point _point;
    private IntPtr _monitor;
    private uint _minimum;
    private uint _maximum;

    public BrightnessService(MonitorSnapshot display)
    {
        _bounds = BoundsOf(display);
        _point = new System.Drawing.Point(_bounds.Left + _bounds.Width / 2,
            _bounds.Top + _bounds.Height / 2);
    }

    /// <summary>True while this is still the same display in the same place.
    /// A screen that moved or changed resolution needs a fresh probe and a
    /// fresh seed, because its answer is about a different area now.</summary>
    public bool IsOn(MonitorSnapshot display) => BoundsOf(display) == _bounds;

    /// <summary>Brightness as 0..100 for this display, or null when it won't
    /// report it. A failed read also drops the handle, because the display
    /// may have been unplugged or switched.</summary>
    public int? Level
    {
        get
        {
            lock (_gate)
            {
                if (_monitor == IntPtr.Zero && !Open()) return null;
                if (!GetMonitorBrightness(_monitor, out _minimum, out var current, out _maximum))
                {
                    Close();
                    return null;
                }
                if (_maximum <= _minimum) return null;
                var percent = (current - _minimum) / (double)(_maximum - _minimum) * 100;
                return (int)Math.Round(Math.Clamp(percent, 0, 100));
            }
        }
    }

    /// <summary>Drop the cached monitor handle (shutdown, or the display going
    /// away). A DDC/CI read can be stuck inside the display driver for
    /// seconds, and shutdown must not wait for it: if the lock is held, leave
    /// the handle to the process teardown. If it is free, close normally.</summary>
    public void Release()
    {
        if (!System.Threading.Monitor.TryEnter(_gate)) return;
        try { Close(); }
        finally { System.Threading.Monitor.Exit(_gate); }
    }

    private bool Open()
    {
        try
        {
            // The point was the middle of this display when the probe was
            // made. If the displays were rearranged and the layout poll has
            // not rebuilt the probes yet, it can now sit over another screen,
            // and reading that screen would report its level as this one's.
            // A probe that can't find its own display reads nothing.
            if (Forms.Screen.FromPoint(_point).Bounds != _bounds) return false;

            var hMonitor = MonitorFromPoint(new Point { X = _point.X, Y = _point.Y }, MonitorDefaultToNearest);
            if (hMonitor == IntPtr.Zero) return false;
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out var count) || count == 0) return false;

            var physical = new PhysicalMonitor[count];
            if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, physical)) return false;

            // A head can expose more than one physical monitor; the first is
            // the one Windows treats as this display. Release the rest so the
            // handles don't leak on multi-head setups.
            _monitor = physical[0].Handle;
            for (var i = 1; i < physical.Length; i++) DestroyPhysicalMonitor(physical[i].Handle);
            return _monitor != IntPtr.Zero;
        }
        catch
        {
            return false;
        }
    }

    private static System.Drawing.Rectangle BoundsOf(MonitorSnapshot display) =>
        new(display.Bounds.Left, display.Bounds.Top, display.Bounds.Width, display.Bounds.Height);

    private void Close()
    {
        var monitor = _monitor;
        _monitor = IntPtr.Zero;
        if (monitor == IntPtr.Zero) return;
        try
        {
            DestroyPhysicalMonitor(monitor);
        }
        catch
        {
            // Already gone.
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        public IntPtr Handle;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point point, uint flags);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, [Out] PhysicalMonitor[] physical);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorBrightness(IntPtr monitor, out uint minimum, out uint current, out uint maximum);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitor(IntPtr monitor);
}
