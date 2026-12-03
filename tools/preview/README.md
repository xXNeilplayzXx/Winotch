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

Scenes: `collapsed`, `expanded`, `light`, `glass`, `states`, `skins`, `settings`.
`window.showScene(name)` switches without reloading.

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
for n in ['collapsed','expanded','light','glass','states','skins','settings']:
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
| Panel 398×506, r32; cards 370, r13, 112/124/172; 12px gaps | `IslandShell.ExpandedWidth`, `ExpandedHeight`, `PanelCards`, `WidgetCardHeight` |
| Pill 44 high, 150 min, y=10 (Island) / −13 (Notch) | `MiniHeight`, `MiniWidthMin`, `IslandTopMini`, `NotchTopMini` |
| Panel y=12 (Island) / −6 (Notch); header +66 cards | `IslandTopPanel`, `NotchTopPanel`, `PanelCards` |
| Toast 300×70, r18 | `Toast.cs` |
| Ten gradient stops | `GradientSkin.Stops`, `Models.cs` (ids: sunset…forest) |
| Glass palette, rim, card framing | `GlossyGlass.cs` |
| Settings rows and order | `SettingsWindow.xaml.cs` (`BuildSections`, Appearance) |

The settings sheet follows the real row order, but its controls are simplified:
the app draws Theme and Gradient as chip groups, while the mock uses combos.
Opacity and Blur are absent because Surface is Solid, matching the app's
conditional visibility.

The preview depicts the island layout (`+12` panel, `+10` pill, 112px media
card); the app's default is the notch layout. Product fixes found while making
this preview are in the working tree and are not part of the v5.2.2 release:
the notched rail mark, the capped glass rim and contact stroke, the card
controls moved to `right-20`/`top+18` with label ellipsis, and the toast tile
clipped around a drawn charger bolt.
