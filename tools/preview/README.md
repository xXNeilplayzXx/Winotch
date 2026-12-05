# Winotch Classic preview

The canonical preview of Winotch's **Classic** surface: warm near-black ink,
paper type, and a borderless panel. The old cyan motion preview and the
intermediate `notch-*` / `raw-*` captures have been removed; this set is the
design the app ships as Classic. Glance remains the optional smoked-glass skin
at the same size.

This is a **simulation**, not a capture of the Windows app. The WPF build cannot
run on macOS, so the page redraws the island from the shipped design values on a
canvas at 1080×680 @2x. Colours, radii, card geometry, gradient stops and type
sizes are transcribed from source; the widget bodies are representative
arrangements, and Aptos is substituted with Avenir Next, so letterforms are not
pixel-identical.

## Run

```sh
python3 tools/preview/serve.py
open http://127.0.0.1:8766/classic.html?scene=expanded
```

Scenes: `collapsed`, `expanded`, `light`, `glass`, `states`, `cards`,
`cardsLight`, `manage`, `skins`, `settings`. `window.showScene(name)` switches
without reloading.

`cards` and `cardsLight` are the specimen sheet: two panels holding the seven
cards the four-card panel cannot fit (notes, launcher, focus, clipboard,
calendar, quick actions, inbox), at the real 398px panel width and each card's
real height. They exist so every rewritten body has a rendered reference — the focus card's running layout (ring, end time, transport discs, chips) is
otherwise invisible on the machine this preview was made on.

`manage` shows the two states a still panel cannot: the focus card at rest
(kicker and preset grid, the selected preset in accent) and a card with its
management cluster — ✕ ⚙ and the live arrows — revealed in the header's right
slot, where the status line sits on every other card.

## Capture

The page exposes a PNG sink; each scene is an exact 2160×1360 canvas capture:

```js
window.showScene('expanded');
fetch('/save?name=classic-expanded', { method: 'POST', body: canvas.toDataURL('image/png') });
```

Files land in `renders/` (local captures, ignored by git). Chat-ready JPEGs (1600px wide) are made with:

```sh
python3 - <<'PY'
from PIL import Image
for n in ['collapsed','expanded','light','glass','states','cards','cardsLight','manage','skins','settings']:
    im = Image.open(f'tools/preview/renders/classic-{n}.png').convert('RGB')
    im.resize((1600, round(im.height * 1600 / im.width)), Image.LANCZOS) \
      .save(f'tools/preview/classic-{n}.jpg', quality=93, optimize=True)
PY
```

## Source of truth

| Preview value | Source |
| --- | --- |
| Ink, paper, accent, muted, card, stroke | `Brand.cs`; `ShellTheme` in `ThemeService.cs` |
| Light gradient `#F7F3EA → #EDE7DB`, muted `#6C6458` | `ThemeService.cs` |
| Panel 398 wide, r32, content-driven height (532 in the app; the mock draws the cards to 524 for the four shown); cards 370, r13, 88/86/112/124; 12px gaps | `IslandShell.ExpandedWidth`, `ExpandedHeight`, `PanelCards`, `WidgetCardHeight` |
| Card stack scrolls under the header when taller than the panel; hairline thumb at the right inset | `IslandShell.PanelScrollRange`, `PanelContentExtent`, `DrawPanel` |
| Focus ring 84px at the card's left, 6px track; end time under it; pause / skip discs 30px at the column top; stop / auto-break / quiet chips at 90 / 124, stacked 90 / 118 and quiet 146 when the column cannot hold the pair | `FocusWidgetLayout.RingTop`, `RingDiameter`, `RingStroke`, `EndsAtY`, `DiscDiameter`, `DiscRowY`, `ActionRowY`, `QuietRowY`, `StackedChipOneY`, `StackedChipTwoY`, `StackedQuietY`, `RingColumnWidth`, `ChipsFitOneRow` |
| System meters: 3px ticks 4px apart, 4px tall, filled from the left (two dashed strokes in the app) | `ShellUi.DrawTickMeter`, `IslandShell.DrawSystemWidget` |
| Pill 44 high, 150 min, y=10 (Island) / −13 (Notch) | `MiniHeight`, `MiniWidthMin`, `IslandTopMini`, `NotchTopMini` |
| Panel y=12 (Island) / −6 (Notch); header +66 cards | `IslandTopPanel`, `NotchTopPanel`, `PanelCards` |
| Toast 300×70, r18 | `Toast.cs` |
| Ten gradient stops | `GradientSkin.Stops`, `Models.cs` (ids: sunset…forest) |
| Glass palette, rim, card framing | `GlossyGlass.cs` |
| Settings rows and order | `SettingsWindow.xaml.cs` (`BuildSections`, Appearance) |
| Settings scrollbar | `App.xaml` (`NotchVerticalScrollTemplate`, `NotchScrollBar`) — 16px target, 2px rail, 4→6px thumb |
| Icon/label gaps | `IslandShell.cs` card cluster, clipboard, inbox, battery, system stats; `SettingsWindow.xaml(.cs)` marks, dots and chips |

The settings sheet follows the new numbered index and the real Appearance row
order. Theme, Gradient, Surface and Layout are drawn as chip trays, matching the
app's segmented controls. The page is clipped at the command bar to show the
scroll fade; the app's viewport scrolls the same content. Opacity and Blur are
absent because Surface is Solid, matching the app's conditional visibility.

The preview depicts the island layout (`+12` panel, `+10` pill, 112px media
card); the app's default is the notch layout. Its four cards are clock, system
stats, now playing and weather, so the two display cards and the player are all
visible. Card headers are drawn in their resting state: a tracked kicker and the
card's status. In the app the management controls fade into that same right-hand
slot on hover.

The island preview is the v5.4.0 surface, and the settings sheet documents the
shipped field-manual redesign: the numbered index, the 28px section masthead,
the segmented trays, and the custom vertical slider in the scroll gutter. It
also carries the fixes made while it was built: the notched rail mark, the capped
glass rim and contact stroke, the card controls hovered into the header's right
slot (`right-22`, `top+18`, 30px centres) with label ellipsis, the toast tile
clipped around a drawn charger bolt, and the card hit-testing the redesign
corrected — whole-card targets for notes and the calendar, tiled transport
cells, a seek strip that starts after the times, and clipboard rows that copy
from their text column with 30px between copy and delete.
