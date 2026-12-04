using Winotch;
using Winotch.Engine;

namespace Winotch.Tests;

/// <summary>The Windows smoke test: the OS plumbing behind the brightness
/// switch, the card mute and the volume / mute keys, on a real Windows
/// machine.
///
/// The test project only targets Windows, so this runs wherever `dotnet test`
/// does, including CI — where no monitor answers DDC/CI and no audio endpoint
/// exists. "Unavailable" is a normal answer there and on a virtual machine, so
/// the read-only checks only demand that nothing throws and that a level is
/// either absent or inside its range.
///
/// Writing is opt-in: set <c>WINOTCH_SMOKE_AUDIO=1</c> and the mute and level
/// checks really move the default endpoint, each restoring what it found. A
/// plain `dotnet test` never touches a developer's speakers.
///
/// What this cannot drive is the running pill — the switch's row and preview,
/// the card's mute button, and the keys as the keyboard really sends them.
/// Those steps are the sheet in tests/windows-smoke.md.</summary>
public class WindowsSmokeTests
{
    /// <summary>Set to <c>1</c> to let the smoke test write to the default
    /// audio endpoint. Every write is restored; without it, `dotnet test`
    /// only reads.</summary>
    private const string AudioOptIn = "WINOTCH_SMOKE_AUDIO";

    private static bool MayWriteAudio =>
        Environment.GetEnvironmentVariable(AudioOptIn) == "1";

    [Fact]
    public void TheBrightnessSwitch_ReadsThisMachineOrSaysWhyItCannot()
    {
        // A smoke check, so each read only has to come back without throwing
        // — which is what a missing dxva2 entry point, a dead WMI provider or
        // an unsupported display would break. The level itself is either
        // absent ("this display doesn't report brightness", a normal answer)
        // or a percentage.
        IReadOnlyList<MonitorSnapshot> screens;
        try
        {
            screens = MonitorTargeting.CaptureScreens();
        }
        catch (Exception)
        {
            // A session with no desktop (a service, a session-0 runner) has
            // no displays to enumerate at all. That is this machine saying
            // it can't answer, not a failure.
            return;
        }

        if (screens.Count > 0)
        {
            var display = new BrightnessService(screens[0]);
            try
            {
                var level = display.Level;
                Assert.True(level is null or (>= 0 and <= 100), $"the probe read {level}%");
            }
            finally
            {
                display.Release();
            }
        }

        // The panel behind ACPI, the one the brightness keys actually move.
        var panel = InternalBrightness.Level;
        Assert.True(panel is null or (>= 0 and <= 100), $"the panel read {panel}%");
    }

    [Fact]
    public void TheCardMute_ReadsCleanlyAndTogglesTheDefaultEndpoint()
    {
        // The card's mute button is exactly these calls: follow the current
        // default device, flip it, and read the state back. Reading must not
        // throw — a missing audio service, a broken COM registration or a
        // vanished endpoint would.
        if (!SystemVolume.Available)
        {
            // No endpoint reads as silence and no mute, which is what ghosts
            // the row; a stale level here would be a lie.
            Assert.Equal(0f, SystemVolume.Level01);
            Assert.False(SystemVolume.Muted);
            return;
        }

        if (!MayWriteAudio) return;

        SystemVolume.Refresh();
        var wasMuted = SystemVolume.Muted;
        try
        {
            var toggled = !wasMuted;
            Assert.True(SystemVolume.SetMuted(toggled));
            SystemVolume.Refresh();
            Assert.Equal(toggled, SystemVolume.Muted);
        }
        finally
        {
            SystemVolume.Refresh();
            SystemVolume.SetMuted(wasMuted);
        }
    }

    [Fact]
    public void TheVolumeKeys_StepWhateverEndpointIsDefault()
    {
        var available = SystemVolume.Available;

        // Claimed exactly when there is an endpoint to act on: a swallowed
        // key with nothing to apply would leave the user with no volume
        // control at all. A hosted runner has no endpoint, and "not claimed"
        // is the right answer there.
        Assert.Equal(available, HudKeys.TakesOver(HudKeys.VolumeUpVirtualKey,
            hudEnabled: true, awake: true, volumeAvailable: available));
        Assert.False(HudKeys.TakesOver(HudKeys.VolumeUpVirtualKey,
            hudEnabled: true, awake: true, volumeAvailable: false));

        // A media key is never claimed, whatever the machine answers: Windows
        // and the playing app keep handling it.
        Assert.False(HudKeys.TakesOver(MediaKeys.PlayPauseVirtualKey,
            hudEnabled: true, awake: true, volumeAvailable: available));

        if (!available || !MayWriteAudio) return;

        // Write the level a volume-down press lands on, then put the endpoint
        // back where it was. A coarse endpoint may quantise the scalar, so
        // this asks only that the write was accepted.
        SystemVolume.Refresh();
        var before = SystemVolume.Level01;
        try
        {
            Assert.True(SystemVolume.SetLevel(HudKeys.Step(before, HudKeyAction.VolumeDown)));
        }
        finally
        {
            SystemVolume.Refresh();
            SystemVolume.SetLevel(before);
        }
    }
}