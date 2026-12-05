# LibreSprite original UI pictograms

The initial assets were extracted as small pixel crops from the original
`YeGuo-LibreSprite/data/skins/default/sheet.png` atlas, using the matching
coordinates in `data/skins/default/skin.xml` (skin: *Neutral Dark*, attributed
in its original README to BlackRaven#7273). The three brush-shape images were subsequently corrected using geometric silhouettes; see the note below.

- `symmetry_off.png`: `no_symmetry` (144,240,13,13)
- `symmetry_vertical.png`: `vertical_symmetry` (176,240,13,13)
- `check_off.png`: `check_normal` (48,64,8,8)
- `check_on.png`: `check_selected` (48,80,8,8)
- `brush_circle.png`: reconstructed semantic 16×16 filled circle, since the earlier extracted native atlas fragment displayed as a black stroke
- `brush_square.png`: reconstructed semantic 16×16 filled square, since the earlier extracted native atlas fragment was visually ambiguous
- `brush_line.png`: reconstructed semantic 16×16 diagonal stroke, since the previous (176,144,6,6) crop was transparent

YeGuo uses the original pictograms on its existing light theme and keeps
native toggle/selection behavior. Do not bundle the whole dark skin.
Additional source crops (same `skin.xml` and `sheet.png`):

| Crop | Source atlas rectangle (x,y,w,h) |
| --- | --- |
| `ink_simple` | `144,144,16,16` |
| `ink_alpha_compositing` | `160,144,16,16` |
| `ink_copy_color` | `144,160,16,16` |
| `ink_lock_alpha` | `160,160,16,16` |
| `ink_shading` | `144,176,16,16` |
| `selection_replace` / `_selected` | `176,160,7,7` / `176,168,7,7` |
| `selection_add` / `_selected` | `192,160,7,7` / `192,168,7,7` |
| `selection_subtract` / `_selected` | `208,160,7,7` / `208,168,7,7` |
| `symmetry_horizontal` | `160,240,13,13` |
| `symmetry_diagonal_45` | `192,240,13,13` |
| `symmetry_diagonal_135` | `208,240,13,13` |
| `symmetry_rotation_180` | `224,240,13,13` |
| `symmetry_rotation_90` | `240,240,13,13` |
| `symmetry_options` | `256,240,13,13` |

Original LibreSprite source/skin license and attribution must be retained in
redistributions; check the upstream `LICENSE` and skin `README.md` before release.
These icons are real cropped source assets; YeGuo's control backgrounds and
visual theme are intentionally independent.
**Note:** The three brush-shape files are now small, crisp semantic UI symbols generated from geometric pixels. Unlike the other unchanged atlas crops, they are not claimed to be original upstream artwork. This replaces a defective source crop that made the brush choices indistinguishable.

- `pal_edit.png`, `pal_sort.png`, `pal_presets.png`, `pal_options.png`: original 8x8 palette-toolbar cells from LibreSprite default skin sheet at y=200 (x=144/152/160/168), rendered with nearest-neighbor scaling in YeGuo.
