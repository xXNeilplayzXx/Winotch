using SkiaSharp;

namespace Winotch.Engine;

/// <summary>Design tokens for the Classic skin, in one place so the shell
/// geometry and its ink cannot drift apart.
///
/// Classic is the default ink-and-paper surface: a 32px corner radius on the
/// expanded shell and an opaque warm near-black body with no border, rim or top
/// highlight. The shell supplies the capsule height (44px). Winotch's gradient,
/// glass and acrylic treatments stay available as <see cref="AppearanceSettings.Surface"/>
/// and <see cref="AppearanceSettings.UsesGlossySkin"/>; this is the base the
/// Classic skin paints.</summary>
public static class IslandDesign
{
    /// <summary>Corner radius of the expanded shell.</summary>
    public const double PanelRadius = 32;

    /// <summary>The Classic body colour, from the brand kit: a warm near-black. The
    /// warmth (a little red, less blue) keeps the pill from reading as a hole
    /// punched in the desktop — and is the difference between "ink" and the
    /// blue-black that read as a gadget skin.</summary>
    public static SKColor Ink => new(Brand.Ink.R, Brand.Ink.G, Brand.Ink.B);
}
