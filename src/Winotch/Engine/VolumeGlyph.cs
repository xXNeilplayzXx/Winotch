namespace Winotch.Engine;

/// <summary>The two speaker glyphs, named by what they mean rather than by
/// where they are used. Windows' Segoe icon face has a slashed speaker for
/// muted and a speaker with waves for audible; both media cards and the HUD
/// draw from here so one of them cannot quietly invert the pair.</summary>
public static class VolumeGlyph
{
    /// <summary>Speaker with a slash: the endpoint is muted.</summary>
    public const string Muted = "\uE74F";

    /// <summary>Speaker with sound waves: the endpoint is audible.</summary>
    public const string Unmuted = "\uE767";

    public static string For(bool muted) => muted ? Muted : Unmuted;
}
