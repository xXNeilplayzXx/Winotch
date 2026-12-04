using System.Runtime.InteropServices;

namespace Winotch;

/// <summary>System-wide volume and mute for the default render endpoint, via
/// the CoreAudio COM API. SMTC (the media session API Winotch watches) has no
/// volume surface, so the Now playing card's slider and mute button control
/// the system volume — the same device the keyboard volume keys drive.
/// Falls back to "unavailable" (the slider is ghosted and inert) when the
/// endpoint cannot be acquired.
///
/// The endpoint is acquired lazily and retried, not captured once forever:
/// Winotch can start before the audio service has a default device, and a
/// failed one-shot acquisition left the card's mute button dead for the whole
/// session. <see cref="Refresh"/> is called when a click should follow the
/// current default device (headphones plugged in after launch).</summary>
public static class SystemVolume
{
    private static readonly object Gate = new();
    private static IAudioEndpointVolume? _endpoint;
    private static DateTime _retryAtUtc;
    private static DateTime _lastRefreshUtc;

    public static bool Available
    {
        get
        {
            lock (Gate) return _endpoint is not null;
        }
    }

    public static float Level01
    {
        get
        {
            var endpoint = Endpoint();
            if (endpoint is null) return 0;
            try
            {
                endpoint.GetMasterVolumeLevelScalar(out var level);
                return Math.Clamp(level, 0f, 1f);
            }
            catch { return 0; }
        }
    }

    public static bool Muted
    {
        get
        {
            var endpoint = Endpoint();
            if (endpoint is null) return false;
            try { endpoint.GetMute(out var mute); return mute != 0; }
            catch { return false; }
        }
    }

    /// <summary>Acquire on the UI thread before the keyboard hook starts, so
    /// the hook's <see cref="Available"/> check never initializes COM from its
    /// own thread.</summary>
    public static void Warm()
    {
        lock (Gate) EnsureLocked();
    }

    /// <summary>Follow the current default endpoint. Cheap enough for a click;
    /// used by the mute button so a device switch does not keep toggling the
    /// device that was default at launch. A failed refresh keeps the previous
    /// endpoint rather than taking a working control away.</summary>
    public static void Refresh()
    {
        lock (Gate)
        {
            _lastRefreshUtc = DateTime.UtcNow;
            var fresh = Acquire();
            if (fresh is null)
            {
                if (_endpoint is null) _retryAtUtc = DateTime.UtcNow.AddSeconds(5);
                return;
            }
            _endpoint = fresh;
            _retryAtUtc = DateTime.MinValue;
        }
    }

    /// <summary>Follow the default device at most once per interval. Used by
    /// the volume keys, which can repeat many times a second but still need to
    /// notice headphones becoming the default.</summary>
    public static void RefreshIfStale(TimeSpan maxAge)
    {
        lock (Gate)
        {
            if (_endpoint is not null && DateTime.UtcNow - _lastRefreshUtc < maxAge) return;
        }
        Refresh();
    }

    public static bool SetLevel(float level01)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var endpoint = Endpoint();
            if (endpoint is null) return false;
            try
            {
                var ctx = Guid.Empty;
                if (endpoint.SetMasterVolumeLevelScalar(Math.Clamp(level01, 0f, 1f), ref ctx) == 0)
                {
                    return true;
                }
            }
            catch
            {
                // Fall through to one re-acquire: the endpoint can disappear
                // when the default render device changes.
            }
            DropLocked();
        }
        return false;
    }

    public static bool SetMuted(bool muted)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var endpoint = Endpoint();
            if (endpoint is null) return false;
            try
            {
                var ctx = Guid.Empty;
                if (endpoint.SetMute(muted ? 1 : 0, ref ctx) == 0) return true;
            }
            catch
            {
                // Same recovery as SetLevel.
            }
            DropLocked();
        }
        return false;
    }

    private static IAudioEndpointVolume? Endpoint()
    {
        lock (Gate) return EnsureLocked();
    }

    private static IAudioEndpointVolume? EnsureLocked()
    {
        if (_endpoint is not null) return _endpoint;
        if (DateTime.UtcNow < _retryAtUtc) return null;
        _endpoint = Acquire();
        if (_endpoint is null)
        {
            _retryAtUtc = DateTime.UtcNow.AddSeconds(5);
        }
        else
        {
            _lastRefreshUtc = DateTime.UtcNow;
        }
        return _endpoint;
    }

    private static void DropLocked()
    {
        _endpoint = null;
        _retryAtUtc = DateTime.MinValue;
    }

    private static IAudioEndpointVolume? Acquire()
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 0 /* eConsole */, out var device) != 0 ||
                device is null)
            {
                return null;
            }
            var iid = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A"); // IAudioEndpointVolume
            if (device.Activate(ref iid, 0x17 /* CLSCTX_ALL */, IntPtr.Zero, out var volumePtr) != 0 ||
                volumePtr == IntPtr.Zero)
            {
                return null;
            }
            try
            {
                return (IAudioEndpointVolume)Marshal.GetObjectForIUnknown(volumePtr);
            }
            finally
            {
                // GetObjectForIUnknown took its own reference; the raw pointer
                // from Activate would otherwise leak one per acquisition.
                Marshal.Release(volumePtr);
            }
        }
        catch
        {
            return null;
        }
    }

    // vtable order must match mmdeviceapi.h / endpointvolume.h exactly.

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject
    {
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        int RegisterEndpointNotificationCallback(IntPtr client);
        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, out IntPtr iface);
        int OpenPropertyStore(int access, out IntPtr properties);
        int GetId(out IntPtr id);
        int GetState(out int state);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr notify);
        int UnregisterControlChangeNotify(IntPtr notify);
        int GetChannelCount(out int count);
        int SetMasterVolumeLevel(float levelDb, ref Guid eventContext);
        int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
        int GetMasterVolumeLevel(out float levelDb);
        int GetMasterVolumeLevelScalar(out float level);
        int SetChannelVolumeLevel(int channel, float levelDb, ref Guid eventContext);
        int SetChannelVolumeLevelScalar(int channel, float level, ref Guid eventContext);
        int GetChannelVolumeLevel(int channel, out float levelDb);
        int GetChannelVolumeLevelScalar(int channel, out float level);
        int SetMute(int mute, ref Guid eventContext);
        int GetMute(out int mute);
        int SetVolumeStep(ref Guid eventContext);
        int GetVolumeStep(ref Guid eventContext);
        int GetVolumeStepInfo(out int step, out int stepCount);
        int QueryHardwareSupport(out int mask);
        int GetVolumeRange(out float minDb, out float maxDb, out float incrementDb);
    }
}
