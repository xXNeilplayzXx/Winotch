using Winotch.Engine;

namespace Winotch.Tests;

public class BrightnessMirrorTests
{
    [Fact]
    public void FirstRead_OnlySeedsSoNothingFiresAtLaunch()
    {
        var mirror = new BrightnessMirror();

        Assert.Null(mirror.Observe(60, null));
        // The very next identical poll is just as quiet.
        Assert.Null(mirror.Observe(60, null));

        Assert.Equal(new BrightnessReading(40, BrightnessSource.Monitor), mirror.Observe(40, null));
    }

    [Fact]
    public void InternalPanel_RaisesItsOwnReading()
    {
        var mirror = new BrightnessMirror();
        mirror.Observe(null, 80);

        var reading = mirror.Observe(null, 55);

        Assert.Equal(new BrightnessReading(55, BrightnessSource.Internal), reading);
    }

    [Fact]
    public void TheTwoReadersAreIndependent()
    {
        var mirror = new BrightnessMirror();
        mirror.Observe(70, 80);

        // A monitor change must not be mistaken for a panel change, and it must
        // not disturb the panel's remembered level.
        Assert.Equal(new BrightnessReading(65, BrightnessSource.Monitor), mirror.Observe(65, 80));
        Assert.Equal(new BrightnessReading(40, BrightnessSource.Internal), mirror.Observe(65, 40));
        Assert.Null(mirror.Observe(65, 40));
    }

    [Fact]
    public void BothMovingInOnePoll_PrefersThePanelTheBrightnessKeysDrive()
    {
        var mirror = new BrightnessMirror();
        mirror.Observe(70, 80);

        Assert.Equal(new BrightnessReading(50, BrightnessSource.Internal), mirror.Observe(20, 50));
    }

    [Fact]
    public void ASourceAppearingLaterIsNotAChange()
    {
        var mirror = new BrightnessMirror();
        // Launch on a desktop: the panel reader never answers.
        mirror.Observe(60, null);

        // A docked laptop — or a slow first handshake — starts answering. That
        // is an interface appearing, not the user dimming anything.
        Assert.Null(mirror.Observe(60, 90));
        Assert.Equal(new BrightnessReading(70, BrightnessSource.Internal), mirror.Observe(60, 70));
    }

    [Fact]
    public void AFailedRead_KeepsTheLastValue()
    {
        var mirror = new BrightnessMirror();
        mirror.Observe(60, null);

        // DDC/CI drops a beat (a mode switch, a display waking). The level is
        // unknown, not zero, so coming back at the same level is not a change.
        Assert.Null(mirror.Observe(null, null));
        Assert.Null(mirror.Observe(60, null));
        Assert.Equal(new BrightnessReading(45, BrightnessSource.Monitor), mirror.Observe(45, null));
    }

    [Fact]
    public void Source_NamesTheInterfaceThatAnswers()
    {
        var mirror = new BrightnessMirror();
        Assert.Equal(BrightnessSource.None, mirror.Source);

        mirror.Observe(60, null);
        Assert.Equal(BrightnessSource.Monitor, mirror.Source);

        // The panel is the one brightness keys move, so with both live it is the
        // honest answer.
        mirror.Observe(60, 80);
        Assert.Equal(BrightnessSource.Internal, mirror.Source);

        // A failed poll must not make the Settings line flap to "unavailable".
        mirror.Observe(null, null);
        Assert.Equal(BrightnessSource.Internal, mirror.Source);
    }

    [Fact]
    public void Source_SurvivesASourceThatStopsAnswering()
    {
        var mirror = new BrightnessMirror();
        mirror.Observe(60, null);

        // The panel reader is silent on this machine forever; the monitor's
        // repeated answer is still the monitor.
        mirror.Observe(62, null);
        Assert.Equal(BrightnessSource.Monitor, mirror.Source);
    }

    [Fact]
    public void LastPercent_FollowsTheAnsweringSource()
    {
        var mirror = new BrightnessMirror();
        Assert.Null(mirror.LastPercent);

        mirror.Observe(60, null);
        Assert.Equal(60, mirror.LastPercent);

        // The internal panel is the live source when both answer.
        mirror.Observe(60, 80);
        Assert.Equal(80, mirror.LastPercent);

        // A failed poll must not erase the level the switch can preview.
        mirror.Observe(null, null);
        Assert.Equal(80, mirror.LastPercent);
    }

    [Theory]
    [InlineData(BrightnessSource.Internal, "Mirroring this display's brightness (Windows backlight)")]
    [InlineData(BrightnessSource.Monitor, "Mirroring the monitor's brightness (DDC/CI)")]
    [InlineData(BrightnessSource.None, "This display doesn't report brightness, so the HUD can't appear yet")]
    public void Describe_NamesTheLiveInterface(BrightnessSource source, string expected) =>
        Assert.Equal(expected, BrightnessMirror.Describe(source, enabled: true));

    [Fact]
    public void Describe_FallsBackToThePlainSubtitleWhenTheHudIsOff() =>
        Assert.Equal("Mirror brightness changes onto the pill (your PC may show its own too)",
            BrightnessMirror.Describe(BrightnessSource.Internal, enabled: false));
}

public class BrightnessDeskTests
{
    [Fact]
    public void EachDisplayKeepsItsOwnLastLevel()
    {
        var desk = new BrightnessDesk();
        desk.SetDisplays(new[] { "left", "right" });

        Assert.Null(desk.Observe("left", 60, null));
        Assert.Null(desk.Observe("right", 80, null));

        // The right screen moving is its own pill's news; one mirror fed the
        // first pill's monitor only could never report this at all.
        Assert.Equal(new BrightnessHud("right", 70), desk.Observe("right", 70, null));
        Assert.Null(desk.Observe("left", 60, null));

        Assert.Equal(new BrightnessHud("left", 45), desk.Observe("left", 45, null));
    }

    [Fact]
    public void ThePanelIsShownOnceOnEveryPill()
    {
        var desk = new BrightnessDesk();
        desk.SetDisplays(new[] { "left", "right" });
        desk.Observe("left", null, 80);
        desk.Observe("right", null, 80);

        // The internal panel is one reading for the whole machine: every mirror
        // sees it move, so the desk hands it back once — on every pill — rather
        // than once per display, which would show the second pill a stale level
        // a poll later.
        Assert.Equal(new BrightnessHud(null, 55), desk.Observe("left", null, 55));
        Assert.Null(desk.Observe("right", null, 55));

        // A second change is news again.
        Assert.Equal(new BrightnessHud(null, 50), desk.Observe("right", null, 50));
        Assert.Null(desk.Observe("left", null, 50));
    }

    [Fact]
    public void WhenBothMoveInOnePoll_ThePanelWins()
    {
        var desk = new BrightnessDesk();
        desk.SetDisplays(new[] { "laptop" });
        desk.Observe("laptop", 70, 80);
        desk.Observe("laptop", 70, 80);

        // A laptop panel can answer on both interfaces; the one the brightness
        // keys actually move wins, so the other reading can't make the pill
        // flicker between two numbers.
        Assert.Equal(new BrightnessHud(null, 50), desk.Observe("laptop", 20, 50));
        Assert.Null(desk.Observe("laptop", 20, 50));

        // Only the monitor moved: its own change is still its own pill's.
        Assert.Equal(new BrightnessHud("laptop", 10), desk.Observe("laptop", 10, 50));
    }

    [Fact]
    public void ADisplayThatIsUnpluggedSeedsAgainWhenItComesBack()
    {
        var desk = new BrightnessDesk();
        desk.SetDisplays(new[] { "left", "right" });
        desk.Observe("left", 60, null);
        desk.Observe("right", 80, null);

        // The right screen is unplugged: it leaves the desk, and a read that
        // finishes after the layout change is not news for a pill that is gone.
        desk.SetDisplays(new[] { "left" });
        Assert.Null(desk.Observe("right", 40, null));

        // The left keeps its memory while the desk changes around it.
        Assert.Equal(new BrightnessHud("left", 45), desk.Observe("left", 45, null));

        // Plugging it back in is an interface appearing, not the user dimming
        // anything — so it seeds instead of popping a HUD by itself.
        desk.SetDisplays(new[] { "left", "right" });
        Assert.Null(desk.Observe("right", 40, null));
        Assert.Equal(new BrightnessHud("right", 35), desk.Observe("right", 35, null));
    }

    [Fact]
    public void ThePanelIsNewsAgainAfterTheDeskChanges()
    {
        var desk = new BrightnessDesk();
        desk.SetDisplays(new[] { "left" });
        desk.Observe("left", null, 80);
        Assert.Equal(new BrightnessHud(null, 40), desk.Observe("left", null, 40));

        // The screen is unplugged and comes back at a different level, then
        // the panel moves back to the level the desk last showed. That is a
        // change, even though the percent is the one it reported before the
        // screen left — a new mirror seeds fresh, so the marker has to go.
        desk.SetDisplays(Array.Empty<string>());
        desk.SetDisplays(new[] { "left" });
        desk.Observe("left", null, 45);
        Assert.Equal(new BrightnessHud(null, 40), desk.Observe("left", null, 40));
    }

    [Fact]
    public void Source_NamesTheInterfaceLiveOnTheDesk()
    {
        var desk = new BrightnessDesk();
        desk.SetDisplays(new[] { "left", "right" });
        Assert.Equal(BrightnessSource.None, desk.Source());

        desk.Observe("left", 60, null);
        Assert.Equal(BrightnessSource.Monitor, desk.Source());

        // The switch is one row for every pill, so the row speaks for the
        // desk: where the panel answers, the brightness keys' own interface is
        // live, and the row can never say "can't appear yet" while another
        // pill is showing a level.
        desk.Observe("right", null, 80);
        Assert.Equal(BrightnessSource.Internal, desk.Source());
    }

    [Fact]
    public void LastReading_NamesTheDisplayAsked()
    {
        var desk = new BrightnessDesk();
        desk.SetDisplays(new[] { "left", "right" });
        desk.Observe("left", 60, null);
        desk.Observe("right", null, 80);

        // Each display previews its own last level, not the other one's.
        var left = desk.LastReading("left");
        Assert.NotNull(left);
        Assert.Equal("left", left.Value.DeviceName);
        Assert.Equal(60, left.Value.Percent);

        var right = desk.LastReading("right");
        Assert.NotNull(right);
        Assert.Equal("right", right.Value.DeviceName);
        Assert.Equal(80, right.Value.Percent);
    }

    [Fact]
    public void LastReading_FallsBackToTheDisplayThatIsAnswering()
    {
        var desk = new BrightnessDesk();
        desk.SetDisplays(new[] { "pill" });
        Assert.Null(desk.LastReading(null));

        desk.Observe("pill", null, 80);

        // Named and follow-active modes put the pill on a monitor that may not
        // be the one the Settings window was opened on; the preview follows
        // the display that is actually being read.
        var reading = desk.LastReading("elsewhere");
        Assert.NotNull(reading);
        Assert.Equal("pill", reading.Value.DeviceName);
        Assert.Equal(80, reading.Value.Percent);
    }

    [Fact]
    public void ASilentDisplayHasNothingHonestToPreview()
    {
        var desk = new BrightnessDesk();
        desk.SetDisplays(new[] { "left", "right" });
        desk.Observe("left", 60, null);
        desk.Observe("right", null, null);

        // The right screen answered nothing at all; the left screen's level is
        // not this display's, so its own pill has nothing honest to show. The
        // row still names what the desk is answering on, because it speaks for
        // every pill.
        Assert.Null(desk.LastReading("right"));
        Assert.Equal(BrightnessSource.Monitor, desk.Source());
    }
}
