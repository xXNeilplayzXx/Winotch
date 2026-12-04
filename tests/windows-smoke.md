# Windows smoke test

The UI half of the Windows smoke test: **the brightness switch**, **the card
mute** and **the volume / mute keys** in the running pill. The plumbing
beneath them is `tests/Winotch.Tests/WindowsSmokeTests.cs`, which `dotnet
test` runs. Walk the checks below on Windows; each one names what to see, and
anything else is a failure.

Run it on the current branch:

```powershell
dotnet build tests/Winotch.Tests/Winotch.Tests.csproj -c Release
dotnet run --project src/Winotch
```

Two displays (a laptop and an external monitor is the interesting pair) make
section 2 worth running; one is enough for the rest. Note each display's
brightness and the default audio device's level and mute, and put them back
afterwards.

## 1. The brightness switch

Settings → Pill → **Brightness on the pill**.

- **Off** — the subtitle reads *Mirror brightness changes onto the pill (your PC
  may show its own too)*, and changing any display's brightness shows no HUD.
- **On** — the subtitle names the interface that actually answered: *Mirroring
  this display's brightness (Windows backlight)* (the laptop panel over WMI),
  *Mirroring the monitor's brightness (DDC/CI)* (a monitor on the cable), or
  *This display doesn't report brightness, so the HUD can't appear yet*
  (nothing answered). The row is a snapshot from when the window opened, so
  reopen Settings after a couple of seconds if it still says the last line
  while the pill is showing levels. That last line is honest, not a bug —
  confirm it:
  `Get-CimInstance -Namespace root/WMI -ClassName WmiMonitorBrightness`
  returns the panel's level on a laptop, and a monitor may need DDC/CI switched
  on in its own menu.
- **Turning it on** — if a level had already been read for the display the
  Settings window is open on, the pill previews it for about two seconds (the
  brightness hold), on that display's pill. Turning it on never changes a
  display's brightness.
- **Changing it** — with the switch on, change a display's brightness in
  Windows Settings → System → Display, or with the monitor's own buttons. The
  pill becomes the brightness slider within a poll or two (a 1.5 s read, folded
  in at the next poll), showing the new level, and holds for about two seconds.
  Every change counts, whatever made it.

## 2. Every display, in All mode

Settings → Display → **All monitors**, with two or more screens — each screen
has its own pill. (Before this branch only the first pill's monitor was read, so
the other screens could never show a HUD.)

- **Display A only** — change A's brightness. A's pill becomes the slider at
  A's new level within a poll or two; the pill on B stays quiet, because B is at
  its own level and A's number isn't true for it.
- **Display B only** — the same the other way round. Both directions matter:
  the read used to follow one anchor only, so whichever display it wasn't could
  never raise the HUD.
- **The laptop's own brightness keys** — every pill shows the internal panel's
  level. Windows doesn't say which monitor the panel is, so the panel's change
  deliberately goes on every pill.
- **A display that can't answer** — switch DDC/CI off in one monitor's own
  menu, then change the other display's brightness: the answering display still
  raises its HUD. One stalled or silent display must not cost the others their
  poll. Reopen Settings on the silent screen and its row still names the
  interface the machine is answering on, because one switch governs every pill.

## 3. The card mute (Now playing)

Play or load a track, open the panel, and use the volume row on the card (the
notch player's volume row is the same control).

- **Mute** — the glyph turns muted, the number reads *Muted* (not *0%*), the
  fill empties, and Windows' volume mixer shows the device muted.
- **Unmute** — the glyph is normal again, the level comes back exactly as it
  was, and the mixer shows the device unmuted.
- **A device plugged in after launch** — connect headphones (or a headset),
  then click mute: the *new* default device mutes, not the one that was default
  when Winotch started.
- **The slider** — drag it: the level follows under the pointer, and after
  release the number matches what Windows' mixer shows.
- **No endpoint** — with no audio device the glyph and slider are ghosted and
  do nothing; that is the machine's limit, not a broken button.

## 4. The volume and mute keys

Winotch claims these, so Windows' own volume OSD must never appear.

- **One press** — volume up once: the pill becomes the slider, about 2% higher
  (Windows 11's step), the number follows, and the Now playing card's own
  volume label and slider move immediately — not on the two-second status poll.
- **Repeats** — press it five times quickly: the bar slides rather than
  restarting, and the number climbs about 2% per press. Hold the key: it keeps
  climbing and stops at 100%.
- **The ends** — volume down to 0%: it stops at 0% and stays there; holding
  volume up at 100% does nothing.
- **Mute key** — it toggles and reads *Muted*. Pressing volume up while muted
  unmutes and steps up, the way Windows' own keys do.
- **A device plugged in during a run** — connect headphones, then press a
  volume key: the new default device moves (the keys re-acquire within two
  seconds).
- **Handing the keys back** — switch Settings → Pill → **Volume keys** off, or
  hide the pill from the tray, or pause it: the keys are Windows' again, with
  its own OSD, and the pill stays quiet. Turn it on (or show and resume) and
  the keys are Winotch's again — no restart needed.

## If it fails

| What | Where |
| --- | --- |
| The switch's row and subtitle | `SettingsWindow.xaml.cs` (`pillRows`, `BrightnessSubtitle`); `BrightnessMirror.Describe` |
| Which display a change goes on | `BrightnessDesk` in `Engine/BrightnessMirror.cs`; `OverlayWindowManager.ShowHud` |
| Reading every display | `OverlayWindowManager.SyncBrightnessDisplays` and `StartBrightnessMirror`; `BrightnessService` (one probe per display) |
| The panel over WMI | `InternalBrightness.cs` |
| The card's mute | `OverlayWindowManager.MediaVolumeMuteToggled`; `SystemVolume.cs` |
| The keys | `HudKeys.cs` (policy), `KeyboardHudHook.cs` (the hook), `OverlayWindowManager.ClaimVolumeKey` and `ApplyVolumeKey` |
| The HUD's hold | `Engine/Hud.cs` (`BrightnessHold`) |

Record what you saw for any failed check, and with which display, audio device
and Windows version.
