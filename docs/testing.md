# Testing

## Automated

| Suite | Covers | Runs on |
|---|---|---|
| `NotchFlow.Core.Tests` (103) | state transitions (incl. 10,000-step random fuzz), scheduling, priority resolution, temporary override and return, expiry, grouping, replacement, dismissal, capacity, concurrency; coordinator flows; monitor selection, anchoring, off-screen recovery, mixed DPI; cursor following never covering the cursor; settings validation, migration, atomic save and backup fallback, import limits; themes' contrast ratios; module host isolation, capability gating, module lifecycle; media/battery/timer/clock logic; SemVer and update picking; artwork cache; event bus; launch switches | any OS |
| `NotchFlow.Motion.Tests` (22) | closed-form spring vs numerical integration, frame-size independence, overshoot rules, interruption, huge frame gaps, settling estimates, preset timing ranges, reduced motion | any OS |
| `NotchFlow.Windows.Tests` (13 + 3) | hotkey key mapping, media app names, startup command; **Windows only**: monitor enumeration, HKCU Run round trip, fullscreen detector | pure tests anywhere; integration on Windows |

Last run (Linux, .NET 10.0.405): **138 passed, 3 skipped** (the Windows-only ones). No Windows run yet.

Compile-only check also done on Linux: `NotchFlow.UI` and `NotchFlow.App` C# built against the real WinUI 3
reference assemblies with temporary stubs for XAML-generated members (`InitializeComponent`, `x:Name` fields)
and with Windows-only packaging steps (MakePri, self-contained manifest) switched off. This validates API usage
in code-behind and view models, not the `.xaml` files.

## Manual Windows integration checklist

Record results (pass/fail, Windows build, scaling, hardware) in the release PR. Nothing here has been run yet.

**Window behaviour**
- [ ] Island not in taskbar, not in Alt+Tab, no tray icon by default
- [ ] Clicking the island does not take focus from a text editor (keep typing after a click)
- [ ] Clicks just outside the island reach the window below (100%, 150%, 200% scaling)
- [ ] Expanded view accepts slider and button input
- [ ] Second launch opens settings in the running instance (Task Manager shows one process)
- [ ] `NotchFlow.exe --exit` closes the running instance

**Media and audio**
- [ ] Spotify, Edge/Chrome (YouTube), Firefox, Media Player: title, artist, artwork, play/pause/next/previous
- [ ] Unsupported actions are disabled, not hidden
- [ ] Volume keys show the volume island, then music returns; slider drag does not flicker
- [ ] Changing the default output device keeps volume tracking working

**System**
- [ ] Sleep and resume: island returns to the right place
- [ ] Disconnect the monitor the island is on: it moves to a visible monitor
- [ ] Mixed scaling (e.g. 100% + 175%): correct size and position on each monitor; dragging between them
- [ ] Portrait and ultrawide monitors; taskbar on the left/top
- [ ] Fullscreen video, borderless game, exclusive fullscreen game, PowerPoint slideshow: island hides (setting on)
- [ ] Rapid mouse movement in follow mode; rapid hover in/out; spam volume keys during expand animation
- [ ] High contrast, reduced animation effects, text scaling, Narrator reads the island

**Install**
- [ ] Install without admin; Start menu entries; "launch at sign-in" task honoured after first run
- [ ] Upgrade over an older version keeps settings
- [ ] Uninstall removes files and the Run value; asks about settings

**Endurance**
- [ ] 8 hours with music and timers: no memory growth (see [performance.md](performance.md))
