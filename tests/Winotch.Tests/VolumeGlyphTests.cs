using Winotch.Engine;

namespace Winotch.Tests;

public class VolumeGlyphTests
{
    [Fact]
    public void Muted_DrawsTheSlashedSpeaker()
    {
        Assert.Equal("\uE74F", VolumeGlyph.For(true));
    }

    [Fact]
    public void Audible_DrawsTheSpeakerWithWaves()
    {
        Assert.Equal("\uE767", VolumeGlyph.For(false));
    }
}
