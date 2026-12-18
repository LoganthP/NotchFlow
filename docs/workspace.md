# Workspace, widgets and Settings Studio

## Three presentation levels

| Level | What it shows | How to get there |
|---|---|---|
| Compact | The primary activity plus the active profile's compact indicators (capped, filtered by each widget's visibility rule) | Default resting state |
| Expanded detail | The full view of one widget: the indicator or activity you clicked (music player, CPU panel, timer controls, Docker list…) | Click the island or an indicator |
| Workspace | Every widget in the profile as cards, then every other enabled module under "More widgets" | Workspace button on the expanded island, <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>W</kbd>, Overview › Open workspace |

Esc or clicking elsewhere closes the workspace. Right-click a card to pin, resize, add or remove it; double-click for its detail.

## Architecture

```
Windows APIs (PDH, Win32, GSMTC, Docker Engine API, git)      NotchFlow.Windows / Infrastructure
        │  ISystemMetricsCollector, IProcessSampler, DockerClient, DevServerProbe, GitStatusReader
        ▼
LiveDataHub: PollingSource<T> per source (demand-driven, backoff, stale detection) + metric histories (ring buffers)
        │                                    ▲ demand tokens (Visible / Background)
        ▼                                    │
Modules (system, apps, docker, devservers, git): activities and alerts only (hysteresis, cooldowns)
        │
WidgetCatalog (registry) + WidgetConfig per profile + VisibilityEngine (pure, unit-tested)
        │
UI: WidgetView subclasses (code-built), WorkspacePanel, IslandWindow.Widgets, Settings Studio pages
```

- Module **execution** (ModuleHost) and **presentation** (WidgetCatalog) are separate. A module can be running with no
  activity and its widget is still reachable.
- Widgets register sampling demand only while loaded, so a hidden widget costs nothing. With no monitoring widget on
  screen and alerts off, no performance counters are read.
- Every UI callback runs through `UiGuard`, which logs to `%LOCALAPPDATA%\NotchFlow\logs\ui-errors.log` instead of
  terminating the app. Set `NOTCHFLOW_UI_TRACE=1` to also log island state changes and Studio pointer targets.

## Profiles

Everyday, Minimal, Music, Developer, DevOps, Productivity and System performance are presets; duplicate one to make
your own. Optional auto-switching (Settings › Workspaces) uses rules of "profile + app running and/or time window";
it only acts when the matching rule changes, so a manual choice is kept.

## Privacy and safety

- All data stays local. Docker endpoints must be local (npipe, unix, tcp to localhost); dev-server checks only go to
  hosts you add (localhost, 127.0.0.1, ::1); Git only reads folders you add.
- Container actions are limited to start, stop and restart, each behind a confirmation dialog, and can be disabled.
  Nothing is deleted.
- Running apps: process names, counts, CPU time and private memory only. No window titles, command lines or content.
- Temperatures and fan speeds are not shown: Windows does not expose them through a supported API without vendor drivers.

## Known limitations

- VS Code workspace/build/debug status needs an editor extension that does not exist yet; VS Code shows as an app card.
- Brightness supports built-in displays (WMI) only; external monitors (DDC/CI) are not supported.
- The media volume slider is the system volume: Windows has no supported per-session volume for media sessions.
- Widget Studio resizes by size steps (Small, Medium, Wide, Large) rather than free-form handles, and has no alignment guides.
- Metric histories start when sampling starts; a chart opened for the first time fills in over its window.
