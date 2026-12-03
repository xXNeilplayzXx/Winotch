using Winotch.Engine;

namespace Winotch;

/// <summary>The brand kit: the few constants the whole identity hangs from.
///
/// The product is quiet system software, so the identity is monochrome — warm
/// ink surfaces, paper type, and a paper accent. Colour is not decoration here:
/// it is reserved for state (a mic in use, a call, a warning), which is why the
/// default accent is unbleached paper rather than a hue. The blue glow and the
/// rainbow gradients the first builds shipped read as a skin pack; this kit
/// spends its one loud gesture on type and spacing instead.</summary>
public static class Brand
{
    /// <summary>The dark-theme accent: unbleached paper. Solid, not a glow.
    ///
    /// Two forms on purpose: the hex is what settings persist and what
    /// App.xaml mirrors, the Col is what the painter takes. They are the same
    /// value and have to stay that way.</summary>
    public const string DefaultAccentHex = "#E8DFCE";

    /// <summary>See <see cref="DefaultAccentHex"/>.</summary>
    public static readonly Col Accent = new(0xE8, 0xDF, 0xCE);

    /// <summary>The light-theme accent: the same ink the dark theme's text is
    /// printed in, so the accent inverts with the paper instead of turning into
    /// a second colour.</summary>
    public const string LightDefaultAccentHex = "#1B1712";

    /// <summary>The island's body: a warm near-black, not a blue-black. The
    /// warmth is what keeps it from reading as a hole cut in the desktop.</summary>
    public static readonly Col Ink = new(0x14, 0x12, 0x0F);

    /// <summary>Type and rim light on ink surfaces.</summary>
    public static readonly Col Paper = new(0xF4, 0xEF, 0xE6);

    /// <summary>Type printed on a paper accent (primary buttons, checked
    /// switches). Deliberately the same ink as the island body.</summary>
    public static readonly Col OnPaper = new(0x17, 0x13, 0x0F);
}
