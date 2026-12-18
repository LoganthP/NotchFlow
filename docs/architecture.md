# Architecture

NotchFlow is a per-user Windows desktop process with one always-present island window and an on-demand
settings window. Everything that can be platform-independent is, so most behaviour is unit-tested on any OS.

## Projects

```
NotchFlow.App            WinExe. Entry point, single instance, composition root, lifecycle, hotkeys, tray.
  └─ NotchFlow.UI        WinUI 3. Island window, motion host, settings studio, live preview.
       ├─ NotchFlow.Windows        Win32 / WinRT / COM services. No XAML. Compiles on any OS.
       ├─ NotchFlow.Modules        Built-in modules. Portable: depend only on Core contracts.
       ├─ NotchFlow.Infrastructure Settings store, migrations, logging, update check, caches. Portable.
       ├─ NotchFlow.Motion         Springs, presets, shape animator. Portable.
       └─ NotchFlow.Core           State machine, scheduler, coordinator, event bus, module and
                                   platform contracts, settings model, placement maths, design tokens.
```

Dependencies only point downwards. `Core` references nothing but logging abstractions.

## Data flow

```
 Windows (GSMTC, Core Audio, PowerManager, WMI)
        │ events
        ▼
 NotchFlow.Windows services ──(platform interfaces in Core)──▶ Modules
                                                                 │ Publish(Activity)
                                                                 ▼
                                                      ActivityScheduler  (thread-safe)
                                                                 │ Changed(snapshot)  → marshalled to UI thread
                                                                 ▼
 pointer, hotkeys, timers ─────────────────────────▶  IslandCoordinator ──▶ IslandStateMachine
                                                                 │ LayoutChanged(IslandLayout)
                                                                 ▼
                                                      IslandWindow (UI)
                                                       ├─ IslandViewModel  (text, artwork, actions)
                                                       └─ IslandMotionHost (springs → Surface + window region)
```

### Activities and the scheduler

An `Activity` is an immutable record (id, module, category, priority, title, progress, actions, expiry, …).
Modules publish new instances to update. The scheduler:

- picks the **primary**: a live temporary activity wins if its priority ≥ the best persistent one;
  otherwise the user-selected primary, then pinned, then highest priority, then most recent;
- returns to the previous primary automatically when a temporary one expires (one timer armed for the
  earliest expiry; no polling);
- suppresses duplicates, replaces by `ReplacementKey`, groups by `GroupKey` with a count, honours dismissals,
  per-module enable/priority overrides, and a bounded capacity.

### State machine

`IslandStateMachine` is the only place visual states change. Each of the eleven states has a `StateDefinition`
(size role, positioning, hit-testing, focus, auto-exit timer, enter transition). Transitions are a table keyed by
(state, trigger) with guards on an `IslandContext` (has activity, has notification, idle behaviour). Hide and
suspend are global. `Interacting` ignores everything except its own end, hide and suspend, so nothing yanks the
layout from under a user dragging a slider. Tests include a 10,000-step random trigger sequence.

`IslandCoordinator` connects the scheduler, the state machine and settings, owns auto-exit timers and produces
an `IslandLayout` (state, size, radius, opacity, primary, secondary). The UI renders that and nothing else.

### Motion

`SpringSolver` evaluates the closed-form solution of a damped oscillator, so a step of any length is exact and
stable: dropped frames don't change the trajectory, and retargeting keeps position and velocity (interruptible).
`IslandShapeAnimator` animates x, y, width, height, radius, opacity and content opacity. `MotionProfile` maps
presets and accessibility to springs per `TransitionKind`.

`IslandMotionHost` subscribes to `CompositionTarget.Rendering` only while something moves and unsubscribes
when all springs settle, so a resting island does no per-frame work.

### The overlay window

See [ADR 0001](adr/0001-overlay-window-strategy.md). In short: a fixed-size transparent envelope window,
styled as a no-activate tool window, with the island drawn inside it and a **window region** matching the
island shape, updated per frame. Outside the region nothing is drawn or hit, so clicks go to the apps below.

### Lifecycle

- `Program.Main` uses `AppInstance.FindOrRegisterForKey`; a second launch redirects its arguments to the
  running instance (`--settings`, `--toggle`, `--exit`) and exits.
- Settings, hide and exit stay reachable without a tray icon: Start menu shortcuts, two global hotkeys, and
  the `--exit` switch used by the uninstaller.
- `CrashGuard` writes a marker at start and deletes it on clean exit. Two unclean exits in a row start the next
  session in safe mode (clock only) and open settings.
- Sleep/resume and display changes re-anchor the island and clamp it to a visible work area.

## Threading

- UI thread: windows, state machine, coordinator, motion.
- Module callbacks may arrive on any thread (Core Audio and WinRT events do). Modules publish to the
  thread-safe scheduler; its `Changed` event is marshalled to the UI thread by the composition root.
- The settings store raises `Changed` on the caller's thread; windows marshal with `DispatcherQueue`.

## Extension points

Modules implement `IModule` and declare a `ModuleManifest` (id, version, contract version, capabilities,
settings schema). Platform services are reached via `IModuleContext.GetService<T>()`, which returns `null`
unless the matching capability was declared. See [module-sdk.md](module-sdk.md).
