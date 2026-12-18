# Design system and motion

## Principles

Quiet by default, alive when something happens. The island should read as part of the desktop: one calm
silhouette that changes shape continuously instead of swapping layouts.

## Tokens

All visual constants come from `DesignTokens` (`NotchFlow.Core.Theming`); components never hard-code colours.

| Token | Obsidian | Frost | Aurora | Fluent | Midnight |
|---|---|---|---|---|---|
| Surface | `#000000` | `#1C1F26` @ 72% (acrylic) | `#07080C` | `#202020` (mica) | `#0A1024` |
| Text | `#FFFFFF` | `#F5F7FA` | `#F4F4F8` | `#FFFFFF` | `#E8EEFF` |
| Secondary text | `#9A9AA2` | `#B3BAC5` | `#A7A9B8` | `#C5C5C5` | `#9AA6CC` |
| Accent | `#7C5CFF` | `#8FD3FF` | `#5EF2C2` | `#60CDFF` | `#7AA2FF` |
| Artwork accent | yes | no | yes | no | no |

Contrast is tested: primary text ≥ 7:1 and secondary text ≥ 4.5:1 against the surface for every built-in theme.
Artwork-derived accents are lifted until they reach 3:1 against the surface. High contrast replaces all of it
with black, white and yellow and disables translucency.

**Sizes (DIPs, defaults):** compact 160 × 38, active 300 wide, expanded 400 × 160 (+36 per secondary row),
radius 19 compact / 28 expanded, top margin 10. All adjustable and validated.

**Type:** Segoe UI Variable Text, 13 px, semibold titles; Segoe Fluent Icons for glyphs.

## Motion

Springs are defined by *response* (seconds per oscillation) and *damping ratio* (1 = no overshoot).

| Transition | Fluid | Snappy | Silky | Elastic | Minimal | Reduced |
|---|---|---|---|---|---|---|
| Hover | 0.14 / 0.90 | 0.12 / 0.95 | 0.16 / 1.0 | 0.14 / 0.70 | 0.12 / 1.0 | 0.10 / 1.0 |
| Grow (compact → active) | 0.25 / 0.80 | 0.20 / 0.92 | 0.30 / 0.95 | 0.26 / 0.62 | 0.20 / 1.0 | 0.14 / 1.0 |
| Expand | 0.34 / 0.78 | 0.26 / 0.90 | 0.42 / 0.92 | 0.36 / 0.60 | 0.26 / 1.0 | 0.16 / 1.0 |
| Collapse | 0.26 / 0.92 | 0.20 / 1.0 | 0.32 / 1.0 | 0.28 / 0.80 | 0.20 / 1.0 | 0.14 / 1.0 |
| Notify | 0.30 / 0.75 | 0.26 / 0.88 | 0.36 / 0.90 | 0.32 / 0.58 | 0.26 / 1.0 | 0.16 / 1.0 |
| Content reveal | 0.18 / 1.0 | 0.14 / 1.0 | 0.24 / 1.0 | 0.20 / 1.0 | 0.14 / 1.0 | 0.10 / 1.0 |

These start inside the spec's suggested ranges (tested) and should be tuned by hand on real hardware.

Rules:

- Shape channels share one spring per transition so the silhouette morphs coherently; the corner radius is
  never under-damped below 0.9, and opacity is always critically damped.
- Content fades out while a different activity's layout forms and fades back in when it lands (crossfade);
  updates to the same activity change in place.
- Any new target keeps current position and velocity: interruptions never jump.
- Reduced motion: geometry jumps, only opacity fades, no cursor following, no overshoot.
- Nothing animates expensive properties continuously; blur and shadows are static.
