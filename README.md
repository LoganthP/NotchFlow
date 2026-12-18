<p align="center"><img src="assets/notchflow-1024.png" width="112" alt="NotchFlow mark" /></p>

<h1 align="center">NotchFlow</h1>

<p align="center">A floating, motion-first activity island for Windows. Open source, local-only, no account.</p>

---

NotchFlow is a small native Windows app that sits at the top of your screen as a soft, floating pill.
It changes shape as things happen: what's playing, the volume you just changed, a running timer, a low battery.
Hover to see more, click to expand, drag it anywhere. It has no taskbar button and no tray icon unless you want one.

> **Status: public beta (v0.1.0-beta.1).** The Windows x64 release workflow has successfully run the tests, published the native app, and compiled the installer. The installer is unsigned; the beta has not yet been validated on all Windows hardware. See [What is verified](#what-is-verified).

[**Visit the official website →**](https://loganthp.github.io/NotchFlow/) · [**Download Windows x64 →**](https://github.com/LoganthP/NotchFlow/releases)

## Features

| | |
|---|---|
| **Adaptive workspace** | Compact indicators you choose, a detail view for whatever you click, and a full Workspace of widget cards (tabs, search, pinned and collapsible sections, profiles). Every enabled module is reachable even when idle. |
| **System and developer widgets** | Real CPU, memory, GPU, storage and network figures from Windows performance counters; running apps grouped with real CPU and memory; Docker containers and health; local dev-server checks; Git status for folders you add. |
| **Live activities** | Now playing from any app that publishes to Windows media controls (Spotify, browsers including YouTube, Media Player…), volume changes, battery and charging, brightness on supported laptops, timers, stopwatch and Pomodoro, an ambient clock. |
| **Smart priorities** | One activity is primary; others show as small indicators. Short events (volume) take over briefly, then the island returns to what it was showing. Pin, dismiss or pick the primary yourself. |
| **Motion engine** | Analytic spring physics: interruptible, velocity-preserving, frame-rate independent. Six presets (Fluid, Snappy, Silky, Elastic, Minimal, Reduced) and custom springs. Follows the Windows "Animation effects" setting. |
| **Idle behaviour** | Fixed notch, reveal from the top edge, magnetic, follow the cursor, appear on approach, floating, or hidden. |
| **Settings Studio** | Custom navigation, an Overview of live state, Widget Studio (drag-and-drop layout, per-widget inspector, undo/redo, apply/discard, import/export), a theme gallery (Obsidian Studio, Aurora Glass, Chromatic Modular, Midnight, Arctic, Graphite, Cyber, Minimal…), notch styles, motion presets and a labelled desktop simulation. |
| **Stays out of the way** | Never steals focus, click-through outside its shape, hides in fullscreen games and presentations, remembers its position per monitor, survives monitor changes and sleep. |
| **Private by design** | No account, no cloud, no telemetry. Cursor position is used per frame and never stored. The only network call is an opt-in update check. |

## Requirements

- Windows 10 version 2004 (build 19041) or later, Windows 11 recommended
- x64 (ARM64 builds are possible but will not be published until tested on ARM64 hardware)
- No administrator rights; installs per user

## Install

Download the current Windows x64 installer from the [official website](https://loganthp.github.io/NotchFlow/) or [GitHub Releases](https://github.com/LoganthP/NotchFlow/releases). The first public beta is [v0.1.0-beta.1](https://github.com/LoganthP/NotchFlow/releases/tag/v0.1.0-beta.1). Verify the installer against the release's `SHA256SUMS.txt` before installing. This build is unsigned and Windows SmartScreen may warn.

To build and run it yourself, see [docs/building.md](docs/building.md).

## Getting around

- **Open settings:** Start menu → NotchFlow, or <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>N</kbd>
- **Show or hide the island:** <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>H</kbd>
- **Open the workspace:** <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>W</kbd>, or the Workspace button on the expanded island
- **Quit:** Start menu → Quit NotchFlow, the tray menu (if enabled), or `NotchFlow.exe --exit`
- On the island: hover to grow, click (or <kbd>Enter</kbd>) to expand, <kbd>Esc</kbd> to collapse, drag to move

## What is verified

On Windows 11 (x64, .NET SDK 10.0.405), 18 December 2026:

| Area | Result |
|---|---|
| Full solution build (`dotnet build src\NotchFlow.App\NotchFlow.App.csproj -c Debug -r win-x64 -p:Platform=x64`) | Succeeded, 0 errors |
| Unit tests | Core 155, Motion 22, Windows 16: **193 passed, 0 failed** |
| App launched and exercised | Island compact/active/expanded/workspace, clock, timer, battery, volume, CPU/memory/GPU/network/storage, running apps, Docker (engine not running: shown as unavailable), dev-server check, profile switching, theme switching, Settings Studio pages, Widget Studio canvas |
| Not exercised | Real media playback (no media session during the test), Docker with containers, Git repositories, light Windows theme, multi-monitor, installer |

See [docs/workspace.md](docs/workspace.md) for how the workspace, widgets and Studio fit together.

## Documentation

- [Workspace, widgets and Settings Studio](docs/workspace.md)

- [Architecture](docs/architecture.md) and [decision records](docs/adr)
- [Building, running and installing](docs/building.md)
- [Testing](docs/testing.md) and [performance](docs/performance.md)
- [Module SDK](docs/module-sdk.md)
- [Design system and motion](docs/design-system.md)
- [Privacy policy](docs/privacy.md) · [Security](SECURITY.md)
- [Release checklist](docs/release-checklist.md) · [Known limitations and roadmap](docs/roadmap.md)
- [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md)

## Licence

[MIT](LICENSE). NotchFlow is an independent project. Its visual identity is original and it is not affiliated
with Apple or Microsoft.
