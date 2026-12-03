using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Winotch.Engine;

namespace Winotch;

/// <summary>A fully-resolved island palette for one render. Resolved from the
/// settings each poll by <see cref="ThemeService"/>, so the shell's visual
/// tokens (panel, text, accent, …) re-skin live when the user or Windows
/// changes the theme.</summary>
public sealed record ShellTheme(
    Col PanelTop, Col PanelBottom, Col Card, Col CardHover, Col Stroke,
    Col Text, Col Muted, Col Accent, Col Ok, Col Warn, Col Danger, Col Hairline,
    bool IsLight)
{
    // Warm graphite, paper type, and state-only colour. The surfaces sit close
    // together on purpose: hierarchy comes from type and spacing, not from a
    // stack of increasingly blue greys. Ok/Warn/Danger are desaturated so a
    // status light reads as information rather than as an arcade LED.
    public static ShellTheme Dark { get; } = new(
        Col.Rgba(0x1B, 0x18, 0x14), Col.Rgba(0x14, 0x11, 0x10),
        Col.Rgba(0x22, 0x1E, 0x19), Col.Rgba(0x2B, 0x26, 0x1F),
        Col.Rgba(0x3B, 0x34, 0x2B), Col.Rgba(0xF4, 0xEF, 0xE6),
        // Lifted until 10.5px muted type clears 4.5:1 on every gradient tint,
        // including the warm Sand (4.8:1). Still plainly quieter than text.
        Col.Rgba(0xBD, 0xB5, 0xA8), Brand.Accent,
        Col.Rgba(0x7F, 0xA8, 0x82), Col.Rgba(0xD2, 0xA0, 0x5F),
        Col.Rgba(0xD4, 0x76, 0x6A), Col.Rgba(0x2A, 0x25, 0x1F), false);

    public static ShellTheme Light { get; } = new(
        Col.Rgba(0xF7, 0xF3, 0xEA), Col.Rgba(0xED, 0xE7, 0xDB),
        Col.Rgba(0xFF, 0xFD, 0xF8), Col.Rgba(0xF1, 0xEB, 0xDF),
        Col.Rgba(0xD5, 0xCC, 0xBC), Col.Rgba(0x1B, 0x17, 0x12),
        Col.Rgba(0x6C, 0x64, 0x58), Brand.Ink,
        Col.Rgba(0x3F, 0x73, 0x50), Col.Rgba(0x8A, 0x5F, 0x20),
        Col.Rgba(0xA6, 0x45, 0x3A), Col.Rgba(0xE4, 0xDC, 0xCD), true);

    /// <summary>Foreground color with the stronger contrast against the current accent.</summary>
    public Col OnAccent => ContrastRatio(Col.White, Accent) >= ContrastRatio(Brand.OnPaper, Accent)
        ? Col.White
        : Brand.OnPaper;

    public Color WpfOnAccent => FromCol(OnAccent);

    /// <summary>The dark palette with a custom accent substituted.</summary>
    public ShellTheme WithAccent(Col accent) => this with { Accent = accent };

    public static ShellTheme ForAppearance(AppearanceSettings appearance, IWindowsThemeSource? os = null)
    {
        var source = os ?? WindowsTheme.Instance;
        var service = new ThemeService(source);
        var light = service.ResolveLight(appearance);
        var accent = service.ResolveAccent(appearance, light);
        var theme = (light ? Light : Dark).WithAccent(accent);
        return appearance.Theme == ThemeMode.Color ? theme.WithAccentTint(accent) : theme;
    }

    private static double ContrastRatio(Col foreground, Col background)
    {
        var foregroundLuminance = RelativeLuminance(foreground);
        var backgroundLuminance = RelativeLuminance(background);
        return (Math.Max(foregroundLuminance, backgroundLuminance) + 0.05) /
               (Math.Min(foregroundLuminance, backgroundLuminance) + 0.05);
    }

    private static double RelativeLuminance(Col color)
    {
        static double Linear(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    /// <summary>The palette with its panel/card surfaces tinted toward the
    /// accent — the "Colour" theme — while text/stroke stay readable.</summary>
    public ShellTheme WithAccentTint(Col accent) => this with
    {
        PanelTop = Col.Lerp(PanelTop, accent, 0.30),
        PanelBottom = Col.Lerp(PanelBottom, accent, 0.14),
        Card = Col.Lerp(Card, accent, 0.10),
        CardHover = Col.Lerp(CardHover, accent, 0.08),
        Hairline = Col.Lerp(Hairline, accent, 0.10),
    };

    public Color WpfPanelTop => FromCol(PanelTop);
    public Color WpfPanelBottom => FromCol(PanelBottom);
    public Color WpfCard => FromCol(Card);
    public Color WpfCardHover => FromCol(CardHover);
    public Color WpfStroke => FromCol(Stroke);
    public Color WpfText => FromCol(Text);
    public Color WpfMuted => FromCol(Muted);
    public Color WpfAccent => FromCol(Accent);
    public Color WpfOk => FromCol(Ok);
    public Color WpfWarn => FromCol(Warn);
    public Color WpfDanger => FromCol(Danger);
    public Color WpfHairline => FromCol(Hairline);

    private static Color FromCol(Col c) => Color.FromArgb(c.A, c.R, c.G, c.B);
}

/// <summary>Updates the app-wide WPF design tokens when the resolved palette changes.</summary>
public static class ThemeResources
{
    public static void Apply(ShellTheme theme)
    {
        var resources = Application.Current?.Resources;
        if (resources is null) return;

        resources["NotchPanel"] = Brush(theme.PanelTop);
        resources["NotchPanelRaised"] = Brush(theme.Card);
        resources["NotchPanelHover"] = Brush(theme.CardHover);
        resources["NotchStroke"] = Brush(theme.Stroke);
        resources["NotchAccent"] = Brush(theme.Accent);
        resources["NotchOk"] = Brush(theme.Ok);
        resources["NotchDanger"] = Brush(theme.Danger);
        resources["NotchText"] = Brush(theme.Text);
        resources["NotchMutedText"] = Brush(theme.Muted);
        resources["NotchHairline"] = Brush(theme.Hairline);
        resources["NotchOnAccent"] = Brush(theme.OnAccent);
    }

    private static SolidColorBrush Brush(Col color) =>
        new(FromCol(color));

    private static Color FromCol(Col color) =>
        Color.FromArgb(color.A, color.R, color.G, color.B);
}

/// <summary>Reads the two Windows theme sources the legacy app used: the app
/// light/dark preference (Personalize\AppsUseLightTheme) and the DWM accent
/// (ColorizationColor). Pure registry reads, cheap enough to poll.</summary>
public interface IWindowsThemeSource
{
    /// <summary>True when Windows uses light app theme; null when unreadable.</summary>
    bool? AppsUseLightTheme();

    /// <summary>The Windows accent color (DWM ColorizationColor), alpha-stripped.</summary>
    System.Windows.Media.Color? OsAccent();

    /// <summary>True when the desktop wallpaper is predominantly light
    /// (luminance >= 0.5); null when it cannot be read. Powers the
    /// Background theme.</summary>
    bool? WallpaperIsLight();
}

public sealed class WindowsTheme : IWindowsThemeSource
{
    public static readonly WindowsTheme Instance = new();

    private const string PersonalizePath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string DwmPath = @"Software\Microsoft\Windows\DWM";

    public bool? AppsUseLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizePath);
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int number ? number != 0 : null;
        }
        catch
        {
            return null;
        }
    }

    public System.Windows.Media.Color? OsAccent()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(DwmPath);
            var value = key?.GetValue("ColorizationColor");
            if (value is not int raw) return null;
            var argb = unchecked((uint)raw);
            return System.Windows.Media.Color.FromArgb(255, (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Wallpaper luminance via a 32×32 downscale sample of the
    /// current wallpaper image (registry path, per-user desktop).</summary>
    public bool? WallpaperIsLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            var path = key?.GetValue("WallPaper") as string;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;

            using var stream = File.OpenRead(path);
            var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(stream,
                System.Windows.Media.Imaging.BitmapCreateOptions.None,
                System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            if (frame.PixelWidth == 0 || frame.PixelHeight == 0) return null;

            const int sample = 32;
            var scaled = new System.Windows.Media.Imaging.TransformedBitmap(frame, new ScaleTransform(
                sample / (double)frame.PixelWidth, sample / (double)frame.PixelHeight));
            var pixels = new byte[sample * sample * 4];
            scaled.CopyPixels(pixels, sample * 4, 0);

            double luminance = 0;
            double count = 0;
            for (var i = 0; i + 3 < pixels.Length; i += 4)
            {
                if (pixels[i + 3] < 64) continue; // skip transparent pixels
                luminance += 0.2126 * pixels[i + 2] + 0.7152 * pixels[i + 1] + 0.0722 * pixels[i];
                count++;
            }
            return count == 0 ? null : luminance / count / 255.0 >= 0.5;
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>A fake <see cref="IWindowsThemeSource"/> for tests.</summary>
public sealed class FakeWindowsThemeSource : IWindowsThemeSource
{
    public bool? Light { get; set; }
    public System.Windows.Media.Color? Accent { get; set; }
    public bool? Wallpaper { get; set; }

    public bool? AppsUseLightTheme() => Light;
    public System.Windows.Media.Color? OsAccent() => Accent;
    public bool? WallpaperIsLight() => Wallpaper;
}

/// <summary>Resolves <see cref="ShellTheme"/> from settings plus live Windows
/// state. Call <see cref="Refresh"/> whenever settings change and on a slow
/// timer so System/Folow-Os themes track Windows live.</summary>
public sealed class ThemeService
{
    public const string DefaultAccentHex = Brand.DefaultAccentHex;
    public const string LightDefaultAccentHex = Brand.LightDefaultAccentHex;

    // A curated range of quiet tones. Every one is low-chroma enough to sit on
    // the warm surfaces without turning the pill into a toy. The first is the
    // brand paper; the light theme's ink default comes from the theme rather
    // than this list (a near-black swatch would vanish on a dark panel), and
    // "Follow Windows accent" is always there for the system colour instead.
    private static readonly string[] Swatches =
    {
        Brand.DefaultAccentHex,
        "#C08563", "#8FA98C", "#8FA6BE", "#A392B0", "#8E8B84", "#7FA0C8",
    };

    private readonly IWindowsThemeSource _os;

    public ThemeService(IWindowsThemeSource? os = null)
    {
        _os = os ?? WindowsTheme.Instance;
    }

    public static IReadOnlyList<string> AccentSwatches => Swatches;

    public ShellTheme Current { get; private set; } = ShellTheme.Dark;

    public event EventHandler? ThemeChanged;

    public ShellTheme Resolve(WinotchSettings settings) => ShellTheme.ForAppearance(settings.Appearance, _os);

    public ShellTheme Refresh(WinotchSettings settings)
    {
        var resolved = Resolve(settings);
        if (resolved != Current)
        {
            Current = resolved;
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }
        return Current;
    }

    public bool ResolveLight(AppearanceSettings appearance) => appearance.Theme switch
    {
        ThemeMode.Light => true,
        ThemeMode.System => _os.AppsUseLightTheme() ?? false,
        ThemeMode.Background => _os.WallpaperIsLight() ?? false,
        ThemeMode.Color => false, // colour keeps the dark base, like the legacy app
        _ => false,
    };

    public Col ResolveAccent(AppearanceSettings appearance, bool light)
    {
        var fallback = ParseHex(light ? LightDefaultAccentHex : DefaultAccentHex);
        return appearance.Accent switch
        {
            AccentMode.FollowOs => (_os.OsAccent() is { } os ? (Col?)ParseWpf(os) : null) ?? fallback,
            AccentMode.Custom => ParseHex(appearance.AccentHex),
            _ => fallback,
        };
    }

    /// <summary>DefaultAccentHex parsed once, without recursion (ParseHex used
    /// to call itself to build this fallback, which never terminated).</summary>
    private static readonly Col DefaultAccentFallback = ParseHexCore(DefaultAccentHex);

    public static Col ParseHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return DefaultAccentFallback;
        var trimmed = hex.Trim();
        if (trimmed[0] == '#') trimmed = trimmed[1..];
        if (trimmed.Length is 6 or 8 &&
            uint.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            // 6-digit RRGGBB, or 8-digit RRGGBBAA where the trailing alpha
            // byte is dropped (accents are always opaque).
            var shift = trimmed.Length == 8 ? 8 : 0;
            return Col.Rgba((byte)(value >> (16 + shift)), (byte)(value >> (8 + shift)), (byte)(value >> shift));
        }
        return DefaultAccentFallback;
    }

    private static Col ParseHexCore(string hex)
    {
        var trimmed = hex[0] == '#' ? hex[1..] : hex;
        uint.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value);
        return Col.Rgba((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    private static Col ParseWpf(Color color) => Col.Rgba(color.R, color.G, color.B);
}