# Winotch

**A Dynamic Island–style notch for Windows 10/11.** A slim pill hangs at the top of your screen showing the essentials — then springs open on hover into a full panel of widgets: media controls, weather, a focus timer, clipboard history, app shortcuts and more.

<!-- Design preview of the Classic surface. -->

<p align="center">
  <img src="tools/preview/classic-collapsed.jpg" alt="The Winotch Classic pill" width="720">
</p>

Written in C# with a custom SkiaSharp renderer — lightweight, smooth, and every pixel of the screen stays clickable except the pill itself.

> **Note:** this `main` branch is the new C# rewrite (v2.0.0+). The earlier WebView2/Tauri build is archived on the [`legacy`](https://github.com/xXNeilplayzXx/Winotch/tree/legacy) branch — its releases (v0.2.3 → v1.0.1) remain downloadable from the [Releases](https://github.com/xXNeilplayzXx/Winotch/releases) page.

## What it looks like

<p align="center">
  <img src="tools/preview/classic-expanded.jpg" alt="The expanded Classic notch with widgets" width="720">
</p>

<p align="center">
  <img src="tools/preview/classic-settings.jpg" alt="Winotch Settings" width="720">
</p>

_Design previews rendered from the shipped Classic tokens; see [`tools/preview`](tools/preview/README.md). They are simulations, not Windows captures._

## Highlights

- **The pill** — a springy, weightless notch that collapses to a tidy pill (clock, status light, live chips) and morphs open on hover. It also changes face: press a volume or media key and it becomes a slider or a transport chip, take a call and it turns green, copy something or plug in a charger and a chip slides in. Hang it flush against the top edge like a notch, or float it like an island.
- **Widgets, your way** — clock, now playing, weather, focus timer, notes, clipboard history, system stats and an app launcher. Add, remove, resize and reorder them; everything persists.
- **Per-monitor profiles** — independently customize the notch, theme and widget settings for each display.
- **Calls at a glance** — when you're on a call the pill turns into a green chip with the app name and a live timer — desktop apps (Discord, Teams, Zoom, Slack, Webex, Skype, WhatsApp, Signal and more) and calls in the browser (Google Meet, web Teams/Slack/Discord, WhatsApp Web, Jitsi, Whereby…).
- **Volume & brightness, not Windows' OSD** — press a volume key and the pill morphs into a slider showing the level; brightness does the same. Winotch claims the volume keys, so Windows' own volume pop-up never appears.
- **Theme it completely** — Dark / Light / System / Colour / Background themes, glass or acrylic surfaces, ten background gradients, your pick of any font installed on your PC (or import your own), and a size that fits your screen.
- **Small touches** — status alerts for low battery, Wi-Fi drops and charger events; a clipboard that keeps your last copies handy; a focus timer that nudges you through work/break cycles.

## Getting started

1. Grab the latest **Winotch-vX.Y.Z-x64.zip** from the [Releases](https://github.com/xXNeilplayzXx/Winotch/releases) page.
2. Unzip the whole folder anywhere and keep it together — it's portable, nothing to install. `Winotch.exe` carries the app; the `.dll` files beside it are the Skia and WPF native libraries it loads.
3. Run **`Winotch.exe`**. A first-run wizard sets up your theme and widgets; Windows may show a SmartScreen prompt because the build isn't code-signed — click **More info → Run anyway**.

Works on **Windows 10 (2004+)** and **Windows 11**.

## Features

### The notch

- **Springy pill** — collapses to a pill and springs open on hover; a critically-damped spring drives the morph so it feels weightless.
- **Idle content** — default (status light + clock), brand + clock, custom text (long text auto-scrolls), or just the light.
- **Pill chips** — show or hide calls, now playing, focus timer and battery chips right on the collapsed pill, plus an optional date chip.
- **Volume & brightness HUD** — press a volume key and the pill morphs into a slider: glyph, bar and percentage (**Muted** when it is). Winotch claims the volume keys themselves, so Windows' own OSD never appears and the level is applied straight to the audio endpoint — where possible the Now playing slider follows immediately, rather than on the next poll. Brightness shows the same HUD whenever it changes, read from either the monitor (DDC/CI) or a built-in panel (the Windows backlight), whichever your PC answers on. Both are toggles in Settings → Pill, and a hidden or paused Winotch hands the keys straight back to Windows. **Media key feedback** (also Settings → Pill) does the same for play / pause / next / previous — except those keys are only watched, never taken over.
- **One pill, many faces** — the collapsed pill has a few ways to take over from its usual row: drag mode, the volume / brightness slider, the call chip, the now-playing chip, and short-lived chips for a media key you just pressed or something worth a glance (charger in, rain coming, something copied). A chip yields to whatever you did last, so the pill always answers the most recent action; drag mode sits on top of all of it.
- **Media key feedback** — press play / pause / next / previous and the pill shows the key you pressed with the track it applies to. Winotch never claims these keys: your player and Windows keep handling them exactly as before, and the chip is purely a readout.
- **Glance chips** — rain starting within the half hour, the charger going in or out, and a fresh copy show as a chip on the pill instead of a toast. The rest (low battery, Wi-Fi, camera and mic) keep their toasts, because they are worth a sentence.
- **Drag it anywhere** — hit the **Drag mode** button in Settings and the pill switches to a draggable handle with **Done / Reset** buttons: drag it anywhere on screen, **Done** keeps the spot, **Reset** snaps back to top-center. The pill can never be pushed off screen.
- **Display targeting** — show it on your main monitor, one specific display (pick by name or on a visual map of your layout), **all monitors**, or **follow the active window** to whichever screen you're using.
- **Side mode** — attach the pill to the **left or right edge** (Settings → Pill → Edge attachment): it rotates 90° into a slim vertical capsule that hugs the side of your screen and slides along it when dragged. Hover it and the panel slides out beside the capsule — opening downward when there's room, upward when the capsule sits low. **Vertical text** (Settings → Pill) renders the pill's letters upright, stacked top-to-bottom, instead of rotated 90°. **Open direction** (Settings → Pill) picks how the panel expands: **Vertical** keeps the single column growing downward, while **Horizontal** blooms wide to a two-column layout with the widgets split across balanced columns — the launch grid adapts from 4 to 3 tiles per row, and drag-to-reorder works across both columns.
- **Bottom edge** — set **Edge attachment** (Settings → Pill) to **Bottom** and the pill docks to the lower edge of the usable screen, above the taskbar: the panel opens upward, and its notifications, LED tooltip and hover area mirror to hang above the pill instead of below it. Drag it to reposition it like any other edge.
- **Click-through everywhere else** — the rest of the screen stays fully interactive; the notch never steals focus and never shows in the taskbar or Alt-Tab.

### Widgets

Add a card with **+** in the panel's header. Hover any card and its controls fade into that card's own header, in the place its quiet status line sits at rest: **↑ ↓** move it through the stack, **⚙** configures it, **✕** removes it — or drag the card itself to reorder. When the stack is taller than the panel, the mouse wheel scrolls it, or you can drag the hairline on the right, so the last cards stay reachable instead of being clipped.

- **Now playing** — title, artist, album art, transport controls and a timeline via Windows SMTC. Toasts announce track changes ("now-playing toasts"). While music plays the pill becomes a compact now-playing chip — rounded album art, the track and the artist, and a hairline progress bar that advances with the track. Pause and the chip dims and shows a play mark for twenty seconds before the pill goes back to the clock, so a long-stopped track doesn't sit there forever, and a title too long for the chip scrolls instead of being cut off. The elapsed time and the track's length print at the ends of the timeline, which you can drag to seek when the media app allows it; the volume row carries the mute button, a slider and its level. Both sliders show their handle only while you are using them, so the card stays quiet at rest.
- **Rain alerts** — a chip on the pill when precipitation is about to start at your weather location (within 30 minutes), once per shower. Toggle in Settings → Alerts.
- **Weather** — current conditions, feels-like, today's high/low and city from Open-Meteo (no API key needed). Set a city or let Windows decide.
- **Focus timer** — work/break presets (15/5, 25/5, 50/10, 90/20) or your own custom minutes, with an optional auto-cycle that keeps alternating; a running block draws its ring on the card, and a live countdown shows on the pill.
- **Clipboard history** — your last 10 copies (text, files, images with thumbnails), kept only in memory — never written to disk. Click an entry to copy it again, hover it for its copy and delete glyphs, or **Clear** the lot.
- **App launcher** — a grid of shortcuts with each app's real icon; its ⚙ settings scan your installed apps so you can add them in one tap, alongside suggested entries (Chrome, Edge, VS Code, Spotify…).
- **System stats** — live CPU, memory, battery and network rates, each proportion drawn as a gauge of ticks under the number.
- **Notes** — a free-form scratchpad that persists; the whole card body opens the editor.
- **Calendar** — the next meeting from Windows calendars or an imported `.ics` file, hung from an accent spine with its time, location and a live in-N-minutes status. The whole card body opens the source picker.
- **Quick actions** — a grid of local shortcuts — Settings, Start focus, Toggle quiet, Notifications, Hide pill — each one a chip that runs it.
- **Notification inbox** — everything Winotch has announced (track changes, focus completions and toasts), newest first; unread rows carry a dot, and clicking one marks it read.
- **Clock** — the time as display type, with the date set small beneath it.

Each card sizes itself independently — hover a card, hit **⚙**, and pick **Compact / Standard / Large** for that widget only. The whole card body — text, icons and rows — scales with the size, so a Compact card is genuinely smaller and never clips, while a Large card fills its taller box.

<p align="center">
  <img src="tools/preview/classic-cards.jpg" alt="Winotch widget cards: notes, launcher, focus timer, clipboard, calendar, quick actions and inbox" width="900">
</p>

### Calls & status light

- **Call chip** — while you're actually on a call the pill becomes a green chip naming the app with a ticking timer. Desktop apps are matched by process name and browser calls (Google Meet, web Teams/Discord/Slack, WhatsApp Web, Jitsi, Whereby) by their tab title. A running app only lights the pill when there's real evidence of a call — a call-style window title, or a hot mic/camera for a known desktop app.
- **Status light** — the little dot beside the clock tells you what's active: **red** while your mic is in use, **amber** while your camera is on, **purple** when both are. Hover it for details.

### Appearance

- **Theme** — Dark, Light, System (follows your Windows theme live), **Colour** (tints the panels with your accent), or **Background** (follows your wallpaper's lightness).
- **Accent** — a paper-on-ink default (the brand pair is unbleached paper in the dark theme, ink in the light one), six quiet preset tones, any custom hex, or **Follow Windows accent** for the live Windows highlight colour.
- **Surface** — Glass (real backdrop blur), Acrylic (heavier blur + accent tint), or Solid.
- **Gradients** — Dusk, Tide, Haze, Rose, Slate, Sand, Sage, Plum, Ink or Moss: low-chroma tints of the island's body, not neon skins.
- **Fonts** — every font family installed on your PC, or **Import font…** to add your own `.ttf`/`.otf` (stored in `%LOCALAPPDATA%\Winotch\Fonts`). Applies to the notch and the whole UI.
- **Size** — Compact / Standard / Wide presets plus fine width/height sliders (draft-and-apply so you can compare before committing). The standard default is 220 × 45 px.
- **Classic** — the default ink-and-paper surface: warm near-black ink, paper type, no border, rim or top highlight.
- **Glance** — the optional smoked-glass skin for the notch and its panel, at the same size as Classic.
- **Glass settings** — opacity and blur strength, with a glass on/off switch.

### Alerts & extras

- **Status alerts** — low battery, Wi-Fi loss/reconnect, mic/camera in use, and charger connected/disconnected (those two show as a chip on the pill, with a little battery-fill animation).
- **Right-click the notch** — hide, restart or close Winotch.
- **Settings window** — everything above plus 24-hour clock, start-with-Windows ("launch when you sign in"), rerun setup, **Reset to defaults** and a **Factory reset** that wipes your settings. A numbered index holds one editorial page at a time, so the window reads like a field manual rather than a long scroll; the page you left is remembered between visits. The stock Windows scrollbar is replaced everywhere by a quiet two-pixel rail with a paper thumb that widens under the pointer.
- **Tray menu** — settings, pause/resume the notch, hide/show, start with Windows, restart, exit.
- **Setup wizard** — a friendly two-page first run (theme → display & widgets) with a live preview; when the App launcher is enabled it scans the Start Menu and offers your installed apps as one-tap chips. Reopen it any time from Settings or the tray.
- **Auto-updates** — checks GitHub for newer builds at startup (toggle in Settings) and offers a one-click download + restart; the tray menu and Settings can check on demand. Needs the GitHub repo to be public.

## Building from source

Requires the **.NET 8 SDK** on Windows (10 2004+ / 11).

```powershell
dotnet restore src/Winotch/Winotch.csproj
dotnet restore tests/Winotch.Tests/Winotch.Tests.csproj
dotnet build   tests/Winotch.Tests/Winotch.Tests.csproj -c Release   # builds the app too
dotnet test    tests/Winotch.Tests/Winotch.Tests.csproj -c Release
```

The projects are named directly because `Winotch.slnx` needs the **.NET 9 SDK or later** to parse; the app itself targets .NET 8. Open the solution in Visual Studio 2022 17.13+ if you prefer — it reads the same projects.

`dotnet test` also runs `WindowsSmokeTests`, which reads this machine's brightness probe, ACPI panel and audio endpoint — and only writes to the audio endpoint when `WINOTCH_SMOKE_AUDIO=1` is set. The checks that need the running pill (the brightness switch, the card's mute and the claimed keys) are a manual sheet in [`tests/windows-smoke.md`](tests/windows-smoke.md).

Run it with `dotnet run --project src/Winotch`, or launch the built exe.

Tagging a commit `vX.Y.Z` and pushing it triggers the [build-test-release](.github/workflows/build-release.yml) workflow, which tests, publishes the self-contained `Winotch.exe` and attaches it to the release. The MSIX packaging project is separate and requires Windows with Visual Studio's MSIX Packaging Tools; the portable zip remains the automated release artifact.

## Good to know

- **Fonts** come from your system (Fluent icons, Segoe UI Emoji, Cascadia Mono for timers) — nothing is bundled. A missing font falls back to the OS default.
- **Glass** blurs the desktop behind the notch. Because the overlay is a full-screen transparent surface, the capture includes the notch's own previous frame, which settles into a soft glow — content on top stays crisp. If the backdrop can't be captured (locked session, etc.) it falls back to a translucent panel.
- **Clipboard** thumbnails live only in memory.
- **Brightness is mirrored, not taken over.** Windows defines no brightness key an app can claim, and on most laptops the brightness keys are handled by your PC maker's utility before Windows ever sees them — so your PC's own brightness indicator can still appear, a beat before Winotch's. Reading the level means asking the display, and Windows exposes brightness through two unrelated interfaces: DDC/CI down the display cable, which is how an external monitor answers, and the ACPI backlight behind WMI, which is how a laptop's own panel answers. Winotch reads both every poll and mirrors whichever one moved. If neither answers — some monitors ship with DDC/CI switched off in their own menu, and a virtual machine usually has no backlight at all — the brightness HUD stays away, and Settings → Pill says so on the brightness row itself.
- **Media keys are watched, not taken over.** Play / pause / next / previous are handled by Windows and whatever app owns the session, exactly as before; Winotch only mirrors the press onto the pill. So the chip names the key you pressed rather than claiming a playing state, and a chip that never appears costs you nothing but a chip.
- **Call detection** matches known desktop call apps and browser calls, and it's heuristic by nature: it looks for a call-style window title, or a hot mic/camera plus a running call app. So a window that keeps a call-like title while idle (a Zoom pre-join page, an open Jitsi tab) can light the pill early, and a web call whose tab title doesn't name the service can be missed.
- The notch is a fully custom surface, so it isn't exposed to screen readers; the Settings window is standard accessible XAML.

## Credits & license

Architecture inspiration: [DynamicWin](https://github.com/FlorianButz/DynamicWin) (SkiaSharp island, spring motion) and [yappologistic/winotch](https://github.com/yappologistic/winotch) (feature set). Both predate this codebase, which is an independent implementation.

Winotch itself is source-available under the [PolyForm Strict License 1.0.0](LICENSE). You're free to read it, build it, and use it for any noncommercial purpose — personal use, study, hobby projects, or at a charity, school, public research body, or government institution. You may not use it commercially, redistribute it, or publish modified or derived versions. It isn't OSI open source, so it isn't meant for package managers or the Microsoft Store.

## Release notes (v5.4.3)

- **A narrow window keeps the running card whole.** The panel lays two columns out only when each card is at least 218 DIP — the ring, its gutters and the widest running chip's column — so an 800×600 desktop at 175% zoom gets full-width cards instead of a 42px column. And a chip's label now fits the column it is drawn in, ellipsizing at the extreme end where even one chip is wider (a 400%-scaled desktop) instead of painting over the ring.
- **The stacked pair keeps a 2px gap.** Stop, auto-break and quiet move to 90 / 120 / 150, so the column reads as three chips rather than a merged block and the card keeps its bottom padding.
- **Hover follows the card's frame.** A focus chip's hover now maps through the widget's size scale like the transport discs beside it, so at Compact or Large the pointer lights the chip it is over.
- **Housekeeping:** version is now 5.4.3. Chip padding and the row gap live in one constant each (`ShellUi.ChipPadding`, `FocusWidgetLayout.ChipGap`), the panel tests check the stack's top edge and the narrowest two-column card, and the release workflow only writes the compare link when it can find a previous tag.

## Previous release notes (v5.4.2)

- **The running card's chips stack instead of shrinking.** On a two-column card laid out at the Large widget scale the ring's column leaves 120px while stop and auto-break measure 132 together, and a wider installed typeface needs more still. The pair now stacks one chip per row under the transport discs, quiet moving to the bottom row — the three never press through the ring's gutter or the card's inset, and no font is asked to shrink. v5.4.1's step to 9px is gone.
- **A tag's release page carries its notes on first publish.** The workflow reads the tag's section from this README when it creates the release, and only falls back to GitHub's generated commit list when the tag has none — v5.4.0's page had to be patched by hand because the workflow had nothing to publish.
- **Housekeeping:** version is now 5.4.2. The Classic preview draws the stacked row too, and the panel's tests gate the one-row decision at the measured widths and the stack's vertical fit.

## Previous release notes (v5.4.1)

- **The running focus card's captions stop truncating.** A break block's end time read *BREAK ENDS 10:51 AM*, 109px against the 96px the ring's grid leaves for the line — the one caption that ellipsized. Both phases now read *ENDS AT*; the ring already says *BREAK* when it is one. On a two-column card laid out at the Large widget scale, stop and auto-break step their labels down from 11px to 9px so the pair fits the column at the design's own typeface instead of pressing through the ring's gutter and the card's right inset — v5.4.2 stacks the pair instead, so a wider installed face fits too.
- **The running card's chips are their own code.** Presets and running chips are two methods now, and the ring draws with a paint of its own, so the shared outline no longer clears a dash it never used and the tick meters no longer leave one behind.
- **Housekeeping:** version is now 5.4.1. The panel's tests cover the ring's column at the Large scale as well as at the two card widths.

## Previous release notes (v5.4.0)

- **The focus card runs on a ring.** The 4px bar is gone: a session pours its elapsed time around a quiet 6px track at the card's left — empty when a block starts, closed when it ends — with the countdown set inside it over its phase, and the block's end time printed on the card's grid beneath (*Ends at 10:36 AM*). Pause / resume and skip are the two quiet discs beside the ring; stop, auto-break and quiet stay as chips in that same column, so a mid-session control is never behind a hover.
- **System stats are tick gauges.** Each proportion is a row of 3px ticks 4px apart, filled from the left over a quiet track, instead of one hairline poured along the bottom of the row: a gauge reads as a count, not as a length to compare. It is two dashed strokes per row rather than one shape per tick, and it shares the cached stroke paint.
- **The desk-widget study is in the tree, and the preview follows it.** `tools/preview/dashboard.html` is the minimalist desk widget the ring and the gauges come from, and the Classic preview (`tools/preview/classic.html`) now draws the new focus and system cards as well, so the documented surface and the app agree. The study stays a design reference, not a window in the app: two of its readouts are in the cards — the ring and the tick gauges — and the rest of the board stays a reference.
- **Brightness follows every display.** Each monitor has its own brightness probe and mirror, so in All mode a change on any screen shows on that screen's pill — and the internal panel's change on every pill — and a display that comes back re-seeds instead of reporting a change it never made. The Settings row answers for the desk; the volume glyph, the now-playing card's mute and accessible dialog buttons landed alongside; and `WindowsSmokeTests` with [`tests/windows-smoke.md`](tests/windows-smoke.md) covers the Windows plumbing (the tests only write to the audio endpoint when `WINOTCH_SMOKE_AUDIO=1` is set).
- **Housekeeping:** version is now 5.4.0. No settings migrate — the release is the two readouts, the brightness plumbing and copy.

## Previous release notes (v5.3.0)

- **The cards are printed slips now:** each widget is a sheet of paper laid on the ink — a fill, a soft sheen across its top, and one edge that is bright where the light lands and gone by the bottom. The even 0.36 stroke that turned eleven cards into a grid of boxes is gone. Names are tracked small caps, and each card's quiet status — a note's length, a city, a session number — sits on the opposite margin.
- **Controls live on the card you are on:** hover any card and **↑ ↓ ⚙ ✕** fade into that same right-hand slot, exactly where its status sits at rest. Only live controls are painted — an arrow with nowhere to go is left out rather than greyed — so the cluster is four, three or two glyphs and never shuffles. The add-widget menu now says *hover a card to manage*, because a hover-only control cannot advertise itself.
- **Every Island card body was redrawn for the sheet:** the clock is display type with the date as a kicker underneath; system stats pour a hairline level to each proportion, with battery turning green while charging; the Island now-playing card pairs a 42px sleeve with one solid play disc, inline elapsed and length times, and a printed volume level; weather sets the temperature as the figure with the city moved into the header; notes fade the last visible line and hold a faint pencil; the calendar hangs its event from an accent spine; quick actions and chips are outlined on paper and fill under the pointer; clipboard rows wash on hover, copy from the text you point at, and keep their glyphs quiet until then; the inbox marks unread items with a dot as well as ink; focus sets the countdown as the figure with the phase opposite it.
- **Fixes found on the way:** the transport no longer sits under the close button, and its three cells tile exactly so a press belongs to one button; the seek strip starts where the track does instead of beneath the mute button; a stale arrow flash can no longer pin the overlay at 60fps; notes and the calendar now register their whole card body, and clipboard rows the row they light up; and controls drawn inside the pill or a scaled card convert out of the canvas's DPI scale, so they sit under the pointer at 125% and 150% instead of a few pixels off.
- **The card stack scrolls when it outgrows the panel:** on a 1080p screen the default eleven cards used to run past the panel and clip with no way to reach them. The wheel now moves the stack under the header band, with a quiet hairline indicator you can also drag, so the full stack stays reachable on a normal desktop instead of clipping on a 1080p screen.
- **Settings is a numbered field manual:** the 1000×700 sheet opens on a printed index — a folio number, the section name, and one page at a time. Each page carries a tracked `SECTION NN` kicker, a 28px display masthead and a single grouped plate of rows. Theme, layout, edge, call-chip and temperature choices sit in segmented trays; the accent row keeps its swatch, hex and Windows-follow controls inline; fonts get live 88×60 tiles and the installed-font picker in one place. The Winotch wordmark and its SETTINGS caption share one text edge, the footer status and its detail share another, and the rows stop drifting by a few pixels each.
- **One custom scrollbar everywhere:** the stock 17px Windows bar with its arrow buttons is gone. Settings, setup, dialogs and text wells now share a 16px hit target around a two-pixel hairline rail, with a four-pixel thumb that widens to six and warms under the pointer, then turns to paper while you drag. It supports both orientations, so no stray horizontal viewport falls back to system chrome.
- **Breathing room for icons and labels:** the call chip's microphone, the battery bolt and the system-stat charging icon no longer touch the text they annotate. Clipboard copy and delete moved from 24px to 30px apart, inbox dots gained space before their titles, and card/dialog icon-to-label gaps grew by 2–7px where they were tightest. The card management cluster and panel header also moved from 28px to 30px centres, with the label reserve widened to match.
- **Housekeeping:** version is now 5.3.0. No settings migrate — the change is surface, layout and copy only.

## Previous release notes (v5.2.2)

- **Ink and paper, not neon:** the accent is a warm paper (`#E8DFCE`) on near-black ink (`#14120F`), and the light theme is the same paper stock with dark type. Colour now appears only where it means something — mic, camera, call, charging, low battery — instead of decorating switches, badges and sliders. The old electric cyan and the blue bloom under the pill are gone.
- **The ten skins are washes, not rainbows:** Dusk, Tide, Haze, Rose, Slate, Sand, Sage, Plum, Ink and Moss, all at low strength. They tint the body without fighting the text; muted type was lifted until it clears 4.5:1 on the warmest tint.
- **Smoked glass:** a neutral contact shadow replaced the blue halo, the specular was pulled back, and the rim is paper instead of cyan — a dark object on the desktop rather than a lit gadget.
- **A mark, and a notch:** the tray icon and the Settings rail mark are the same drawing, a paper tile with an ink capsule and a real notch cut out of it. First-run uses the same face as Settings instead of uppercase monospace kickers.
- **Interaction pass:** menus scale from the pointer (130 ms) instead of appearing finished; rows and chips compress on press and release over 120 ms; the panel closes faster than it opens; toasts leave faster than they arrive; the LED tooltip is reachable again and sits beside the capsule; display type gets optical tracking.
- **Changed behaviour:** a call shows green whether or not the mic is hot (it was blue for call + mic and purple for call + mic + camera). Settings remembers the section and scroll position you left, and fades its scroll edge.
- **Housekeeping:** version is now 5.2.2. No settings migrate — the change is surface, motion, layout and copy only. (5.2.2 corrects two test expectations that still asserted the old cyan default; the app is identical to 5.2.1.)

## Previous release notes (v5.2.0)

- **The HUDs share one material:** the volume / brightness pill, toasts, the context menu, the add-widget menu and the LED tooltip now all draw through a single floating-surface painter — a wide soft shadow, a body a step above the desktop, a sheen across its top half, and one edge that is bright where the light lands and gone at the bottom. Each had been a filled round rect inside a 1px outline of even weight, which is what made a floating surface read as a wireframe around a rectangle.
- **The level bar behaves like a level:** one continuous full-radius groove, filled from the left in the island's own ink rather than the accent (a level readout shouldn't advertise the app), with a floor of one bar-height so 2% still reads as a bar and not a smudge. The percentage is semibold instead of monospace — a system readout, not a clock face.
- **Held keys slide:** the bar is driven by a second-order spring that carries its own velocity into each new reading, so holding a volume key is one continuous slide rather than a restart from wherever the previous frame happened to leave it.
- **Notifications materialise:** toasts are taller with 18px corners, the emoji sits in its own rounded tile the way a notification holds an app icon, and the second line is the same ink at 66% rather than flat grey. They arrive at 96.5% scale, 8px high, then settle — a surface arriving rather than a picture appearing.
- **Quieter cards:** panel cards drop from a 0.62 stroke to 0.36. On an ink sheet a card is defined by its fill, not its frame, and at full weight the stack turned into a grid of boxes.
- **Grouped settings:** each section's rows now sit inside one rounded card with dividers inset from both edges, instead of a column of loose rows separated by full-width hairlines — proximity does the grouping, so a section reads as one object with parts. Headings use Segoe UI Variable Display at 22px, the rail rows are tighter, and the switches grew to 44×26 with a 22px knob.
- **Motion respects the system:** Winotch reads Windows' "Animation effects" setting. With it off, content still arrives and leaves on the same clock but stops travelling, scaling and blurring, because those are the parts that make some people unwell. Toggling the setting takes effect without a restart.
- **Housekeeping:** version is now 5.2.0. No settings migrate — the change is surface, motion and layout only.

## Previous release notes (v5.1.0)

- **Borderless island ink:** the expanded panel is now a solid near-black slab with 32px corners — the reference island's `bg-foreground` surface — instead of a translucent gradient card carrying a 1px outline and a lit top hairline. The ink meets the desktop cleanly and the drop shadow does the separating. Dark theme only: the light palette draws its content dark, so it keeps the gradient rather than swallowing its own text.
- **Content arrives from above:** the motion language had its directions inverted relative to the reference. Content now enters from 8px high at 90% scale behind 5px of blur, and leaves sharp to the same 90% at 6px high. It previously rose from below and blurred *out* on the way — a dissolve where the reference is a quick clip.
- **Settings is a two-pane sheet:** the window is now a 900px bordered card holding a rail of the seven sections on the left, a hairline, and the selected section's pane on the right with its own heading and description. The active item inverts to a black pill with light type in the light theme, and the mirror of that in the dark.
- **Sections no longer collapse:** it is one pane at a time now rather than a stack of fold-outs. The remembered section is the last one you opened, so the window still reopens where you left it.
- **Housekeeping:** version is now 5.1.0. No settings migrate — `OpenSettingsSections` is simply written as a single entry from here on.

## Previous release notes (v5.0.0)

- **New island motion:** the collapsed pill and the expanded panel now share one spring — the Dynamic Island's stiffness 400 / damping 30 — so the collapse and the expand settle on a single curve instead of each easing on its own. The difference is small on paper and obvious in the hand.
- **Content that moves, not just fades:** opening the notch is no longer a cross-fade. The collapsed row sinks, shrinks to 95% and blurs out while the panel springs up from 90% scale, and the same arrival greets transient chips — a media key you press, a glance alert. Both halves are driven by the existing morph, so the motion lasts exactly as long as the resize and reverses cleanly if the pointer leaves mid-animation. The volume / brightness slider is deliberately excluded: it tracks a live value and must not swim under your thumb.
- **Settings chrome:** the accent status light now carries the island's own halo rather than sitting flat, and the header badge and footer well take deeper corners to match the panel. All still follows your accent and Windows theme live.
- **Housekeeping:** version is now 5.0.0. No settings migrate — the change is motion and surface only.

## Previous release notes (v4.7.3)

- **Expanded notch media player:** album art, track details, a seekable timeline with elapsed and remaining time, transport controls, and a system-volume slider in a layout inspired by the macOS media panel.

## Previous release notes (v4.7.2)

- **Brightness HUD stays visible while adjusting.** Its display hold now outlasts the brightness polling interval, preventing the HUD from fading between updates.

## Previous release notes (v4.7.1)

- **Call chip content:** choose app name + timer, timer + app name, or either one alone; timer-first keeps elapsed time visible when a long app name is clipped.
- **Settings organization:** clearer Basics, Appearance, Pill, Calls & media, Widgets, Alerts & quiet mode, and Display & startup sections. Previously-open sections migrate to their new names.
- **Pill polish:** align the call chip label vertically and keep the Glance halo on the collapsed pill instead of letting it overwhelm the expanded panel.

## Previous release notes (v4.7.0)

- **Weather dashboard:** the Weather card now includes a near-term rain outlook (rain now, rain starting soon, dry outlook, or forecast unavailable), alongside current conditions. Rain forecast failures no longer hide temperature and conditions, and per-monitor weather locations remain independent.
- **Weather units:** choose Auto, °C, or °F in Settings or during first-run setup. Auto follows the regional convention; the compact weather readout uses the same selection.
- **Choose your idle pill readout:** select Battery, Weather, CPU, Memory, or None beside the clock, with the existing battery setting preserved for older configurations.
- **Widget polish:** per-widget sizes now influence card corners and borders; the Focus widget controls are rearranged to stay within the card at every scale. Widget text respects monitor-specific font choices, and light glossy cards have clearer text and controls.
- **Settings and setup refinements:** Quick Preferences brings common first-run choices forward, layout switching preserves the Classic glossy preference, and position controls clarify the difference between Notch and Island.
- **Rain alerts:** status is refreshed per monitor, shown in the Weather card, and suppressed consistently during quiet focus sessions.

## Previous release notes (v4.6.1)

- **Glance is a skin, not a layout.** Instead of floating a clock capsule and four glass cards around the pill, Glance now repaints the classic notch and its widget panel in the high-gloss glass material — a milled capsule rim with a pooled blue under-glow and framed slate cards with a top-lit 1px edge.
- The notch keeps its classic width, height, position, hover panel and drag behaviour, so nothing is added to or moved around the desktop. The floating deck from 4.6.0 is gone.
- The glass material is still available on the classic layout through the **Glossy glass** toggle; both settings stay off by default.
