# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/).
The release workflow copies the section for a tagged version into its GitHub Release notes.

## [Unreleased]

### Added — adaptive workspace and Settings Studio redesign
- Widget registry (15 widgets) separate from module execution; every enabled module is reachable from the island
  workspace even with no live activity, with honest empty and "unavailable" states.
- Three presentation levels: compact indicator strip (per-profile, capped, visibility rules), contextual expanded
  detail (click an activity or indicator), and the Workspace (cards, category tabs, search, pinned/collapsible
  sections, profile switcher, Do Not Disturb). Opens from the expanded island, Settings, or Ctrl+Alt+W.
- Full media player: artwork, title, artist, album, elapsed/total, seek (when the app allows it), system volume,
  session switching, artwork-tinted background, seven layout presets. Browser placeholder icons are rejected as artwork.
- Real system monitoring via PDH and Win32 APIs: CPU (per core, model, base speed, processes, top apps), memory
  (physical, committed, top apps), GPU (utilisation, engines, dedicated/shared memory), storage (drives, read/write,
  activity), network (rates, interface, session totals). Sampling runs only while a widget is visible or an alert is on.
- Shared lightweight charts (time series, ring, meter, histogram, playback bars) with fixed percent scales, gaps for
  missing data and stale indicators.
- Developer integrations: running-app grouping with CPU from CPU-time deltas, Docker Engine API (containers, health,
  stats, confirmed start/stop/restart only), opt-in dev-server health checks, Git status for chosen folders.
- Workspace profiles (Everyday, Minimal, Music, Developer, DevOps, Productivity, System performance, custom) with
  optional rule-based auto-switching.
- Settings Studio: custom navigation rail, central pages, right-hand desktop simulation and property inspector;
  Overview dashboard, Widget Studio (library, canvas, drag-and-drop, resize, pin, undo/redo, apply/discard,
  import/export), theme gallery (11 themes incl. Obsidian Studio, Aurora Glass, Chromatic Modular, Arctic), notch
  styles for compact and expanded states, motion presets, optional first-run guide.
- Clock: ten styles (minimal, large, monospaced, analog, ring, date, seconds, dual zone, world, with metrics).

### Fixed
- Album art stuck on the browser icon: artwork is re-fetched until the real cover arrives, stale fetches are
  cancelled and transparent app icons are never shown as track art.
- Island could paint unbound XAML defaults (transparent, every header button visible) before its first layout.
- A widget or Studio callback exception no longer terminates the app; it is logged to `logs/ui-errors.log`.

### Changed
- Settings schema v2. Existing users keep their corner radii (notch style "Custom") and skip onboarding.

### Earlier in this release

### Added
- Island state machine (11 states), activity scheduler with temporary override and return, grouping,
  replacement, pinning, dismissal and per-module priorities.
- Analytic spring motion engine with six presets, custom springs and reduced-motion support.
- Built-in modules: media (Windows media controls), volume (Core Audio), battery, brightness (WMI), timers
  (countdown, stopwatch, Pomodoro), clock.
- Overlay window (tool window, no activation, region-based click-through), per-monitor DPI placement,
  cursor-aware idle modes, drag with per-monitor memory, fullscreen suppression, sleep/resume and display-change recovery.
- Settings studio with 15 sections, live preview, theme and configuration import/export, undo, factory reset.
- Single-instance lifecycle with `--settings`, `--toggle`, `--exit`, global hotkeys, optional tray icon, crash guard and safe mode.
- Settings store with validation, migrations, atomic writes and backup; local rolling logs; opt-in update check.
- Inno Setup per-user installer; CI and tag-driven release workflows with optional signing and SHA-256 checksums.
- Documentation: architecture, ADRs, building, testing, performance, module SDK, design system, privacy, release checklist, roadmap.
