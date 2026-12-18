# Performance

## Budgets (engineering targets, not measured results)

| Metric | Target |
|---|---|
| CPU, idle (fixed notch, nothing playing) | < 1% on a mid-range laptop, ideally ~0% |
| Private memory | < 150 MB |
| Animation | steady 60 FPS; higher refresh rates where the display supports them |
| Growth over 8 h | none sustained |
| UI thread | never blocked by system calls |

## How the design keeps idle cost near zero

- No polling for media, audio or power: all are event-driven (GSMTC, Core Audio callbacks, PowerManager events).
- The frame loop subscribes to `CompositionTarget.Rendering` only while a spring is moving.
- The clock wakes once per minute, aligned to the minute (once per second only if seconds are shown).
- Timers tick once per second only while running.
- Activity expiry uses one timer armed for the earliest expiry.
- Cursor polling exists only in the modes that need it: 60 Hz while the cursor moves in follow/magnetic modes,
  backing off to ~8 Hz when it rests; 10 Hz in reveal/proximity modes; off otherwise.
- Settings saves are debounced (400 ms); logs are written on a background thread and capped.
- Artwork is cached in memory, bounded by count and bytes, keyed by content hash.

## Measuring

```powershell
./scripts/measure-performance.ps1 -Minutes 10 -IntervalSeconds 5 -Csv idle.csv
```

Measure each scenario after 2 minutes of warm-up: idle fixed notch; idle follow-cursor with the mouse moving;
music playing; timer running; expanded with the volume slider being dragged. For frame pacing use
Windows Performance Recorder (`wpr -start GeneralProfile -start GPU`) and inspect in WPA.

## Measured results

Measured with `typeperf` (30 one-second samples of `\\Process(NotchFlow)\\*`). CPU is shown as a share of the whole machine (8 logical processors); "one core" is the raw counter.

Record results here with the date, Windows build, CPU, GPU,
display refresh rate and scaling.

| Date | Scenario | CPU avg | CPU max | Private MB (start → end) | Notes |
|---|---|---|---|---|---|
| 2026-12-18 | Island only, compact (clock + battery indicator), started with `--background`, i5-1135G7, Iris Xe | 0.96% (7.7% of one core) | 2.3% | 70 | Private working set 56 MB, 32 threads. Within both budgets, but only just for CPU (the clock ticks every second and the hover timers run); worth trimming. |
| 2026-12-18 | Settings Studio open (Appearance page) + island | 0.86% | 1.9% | 134 | Includes the Studio window and its simulated preview. |
| 2026-12-18 | Workspace open on the System tab (CPU, memory, network charts sampling at 1 s) + Studio open | 2.0% (16% of one core) | 3.8% | 158 | Sampling stops when the workspace closes. |

