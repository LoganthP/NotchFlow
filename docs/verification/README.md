# NotchFlow engineering and verification notes

Windows x64, 18 December 2026. The project still uses WinUI 3, the Windows App SDK, .NET 10 and its existing Win32 overlay. This is an incremental Debug build. The original baseline screenshots are in the request. The PNGs in this directory are captures from the actual WinUI visual tree. They exclude native window chrome, popups and other applications.

## Findings and changes

| Area | Finding and response |
|---|---|
| Media | The app keyed sessions by source app ID. Two sessions from one browser could alias. Each live session now receives an identity, and thumbnail reads verify title, artist, album and session before accepting the bytes. Metadata revisions can refresh artwork without a title change. Content hashes index bounded byte and decoded caches. Transparent corners alone no longer discard valid art. Obsolete requests are cancelled and results checked against current identity. |
| Player | Centered transports and volume, added mute and remaining time, made artwork position, opacity and album visibility adjustable. The header no longer repeats the song. Windows must publish duration and permit seeking for the timeline to support seeking. |
| Idle | Paused tracks were persistent and ambient clocks counted as active work. Pause expiry is anchored to the original pause. Resuming removes expiry. Manual pins survive timeout. Stop and closure remove the track. The coordinator uses the existing spring path and splits ambient display from active state. |
| Clock | Separate module and widget options produced conflicting times. ClockFormatter now controls local conversion, locale, separators, seconds, AM/PM, leading zeros and date. The compact face measures its content. Studio offers icon position and symbol options and additional face styles. |
| Workspace | Create empty or based on a template, select widgets, duplicate, rename, edit, favorite, reorder, choose a startup default, hide presets or delete a custom profile. The built-in set is restored when missing. Edit layout, import, export, apply, discard and reset are in Widget Studio. Profile-specific theme, accent, motion, display and idle widget are stored separately from global defaults. |
| Monitoring | Shared samples and bounded histories feed independent widget appearance settings. Line, area, bars, segmented meters, number, ring, details and split throughput are supported where applicable. Refresh controls throttle presentation within the shared sample rate. |
| Layout | Unbounded horizontal headings and equal-height cards caused clipping and excess space. Headings wrap, cards align to the top, controls can stack, and scenario buttons flow into rows. Preview scales the visual tree, measures details, and remeasures after asynchronous content arrives. Narrow windows place the preview below the editor. |
| Preview | Shared widget factory, workspace panel, palette, detail widths and motion. Simulated volume uses local state. Use Detach or Full screen for actual size. The preview remains a separate host with some custom header and scenario content. |
| Rules | Per-profile edge detector with first-match ordering, cooldowns and five-point hysteresis. Test Trigger uses an isolated evaluator. App, schedule, Docker, battery, performance, media, timer, fullscreen, pointer entry and manual signals rely on locally available collectors. Run executes a manual rule. |
| Setup | The former Settings-window check could run again on every reopen. The app now claims a first launch once, before showing the welcome dialog. Skipping or finishing records a terminal state. The Preferences page offers manual setup. |

## Storage and deployment

Schema 3 migrates explicit module clock values over the conflicting widget defaults. It preserves widget-only options and existing workspace IDs. An explicit legacy artwork opt-out remains off. Existing settings or a backup suppress automatic introduction. The independent file `%LOCALAPPDATA%\NotchFlow\onboarding.state` is committed by flushing a new temporary file and moving it into place without overwrite for the initial claim. Its absence represents NotStarted. Interrupted or unreadable claims remain InProgress. Safe mode on a fresh root records Skipped. Completed and Skipped both suppress replay. Existing users get Completed. The old settings flag is retained for compatibility.

Enable Weather in Integrations, then select Weather in Widget Studio. Enter `London | 51.51 | -0.13` or up to three locations separated by semicolons. Coordinates are sent to the [Open-Meteo forecast API](https://open-meteo.com/en/docs). The free service is restricted to non-commercial deployments with fewer than 600 calls per minute, 5,000 per hour and 10,000 per day under the [provider terms](https://open-meteo.com/en/terms). Attribution is shown in the widget. The in-memory cache is limited to 12 entries, with a minimum 15-minute refresh for a configured location. No device location is requested. Commercial distribution requires a suitable endpoint and terms.

Artwork stays within Windows media sessions. Provider-specific lookup would need reliable identity and an authorized connection. Consider [Apple developer tokens](https://developer.apple.com/documentation/applemusicapi/generating-developer-tokens), [Spotify currently playing](https://developer.spotify.com/documentation/web-api/reference/get-the-users-currently-playing-track) or explicit browser cooperation through [Media Session artwork](https://developer.mozilla.org/en-US/docs/Web/API/MediaMetadata/artwork). No external matching, credentials, browser scraping or fabricated covers are used.

## Reproduction from the project root

```powershell
dotnet build src/NotchFlow.App -c Debug -r win-x64 -p:Platform=x64
dotnet test tests/NotchFlow.Core.Tests -c Debug
dotnet test tests/NotchFlow.Motion.Tests -c Debug
dotnet test tests/NotchFlow.Windows.Tests -c Debug -p:Platform=x64
.\nf-run.cmd --settings Overview
```

For the separate Windows session smoke test, run `dotnet run --project tests/NotchFlow.SessionCheck -p:Platform=x64` when no other media is being controlled. This publishes local test metadata and images to Windows without playing audio. It uses the project icon and a weather screenshot as distinct test payloads. Neither is presented as a commercial album cover. The debug visual check uses `NOTCHFLOW_VISUAL_CHECK` for an output directory and `NOTCHFLOW_TEST_ROOT` for a disposable user-data folder. These variables are optional. A fresh root tests welcome. A retained settings file runs the page sweep. Exit the first instance before changing roots.

## Evidence and limits

The automation helper could not connect to its native pipe. The debug host captured the controls directly using RenderTargetBitmap. It navigated all eleven Settings destinations and captured the preview, the island and a 960 × 760 window. The 200-pixel initial pill for a configured 160 DIPs indicates 125% scaling. A capture of the current viewport does not certify all controls below the fold.

- [Welcome content](Welcome.png), [overview](Overview.png), [narrow window](Narrow.png), [workspaces](Workspaces.png), [trigger editor](Triggers.png)
- [Expanded sample](Expanded.png), [workspace](Workspace.png), [live forecast](LiveWeather.png), [simulated CPU](Sample-cpu.png), [simulated network](Sample-network.png)
- [First thumbnail](TrackA.png), [second thumbnail](TrackB.png), [missing thumbnail](TrackC.png), [return to idle](ActualIdle.png), [expanded clock](ActualExpanded.png)

The automated suites passed 174 Core, 22 Motion and 16 Windows tests. Tests added for configuration round trips, independent graph settings, upgrade migration, clocks at noon and midnight, DST, pause and resume, pinning, stale artwork, weather parsing, trigger behavior and onboarding persistence. The interrupted setup check launched twice in a temporary root. Only the first launch wrote a welcome capture. The second opened Overview with the state still InProgress. The existing user root opened normally. A live London forecast rendered after asynchronous remeasurement. Docker Engine was unavailable during the run.

Remaining acceptance work includes real provider playback in Chrome and Edge, Spotify, YouTube and local players, testing the complete interaction matrix, full accessibility review, offline weather recovery, long-run load testing, physical multi-monitor changes, Windows restart, sign-in, installer upgrade, DPI changes at 100%, 150% and 200%, and clicking Finish and Skip in a live window. Store tests cover those terminal states. Default weather cache is memory-only. Session providers can omit artwork, send their own placeholder or reuse indistinguishable metadata. Repeated images spanning unrelated or unnamed albums are conservatively withheld. Timing cannot guarantee provenance for an image mislabeled by the source.

The gallery includes lightweight variants. Flip uses a scale transition. Orbital currently uses a floating day or night illustration. The full requested particle, background and illustration editor, all independent monitoring collectors, adapter selection for GPUs, individual process-group cards, per-workspace clock overrides, exact preview parity across every module, monitor simulation, panning, and all requested trigger combinations are incomplete. Trigger checks for polled data can miss short-lived transitions. Container rules without a name evaluate whether any matching container is present. Restore clock selects the clock. Preview Apply and Discard are the Widget Studio workflow and changes preview live. No installed copy or installer was replaced.

## Resource measurements

Both x64 Debug runs used the default Overview launch and a five-second warm-up. CPU time is process CPU consumed over the six GPU sampling rounds. Working set is the final resident size. GPU values average the per-process engine sums over those rounds, with 132 engine readings per run.

| Build | CPU seconds | Working set | Mean GPU engine sum |
|---|---:|---:|---:|
| Original | 0.906 | 218.07 MiB | 0.209% |
| Updated | 0.859 | 222.45 MiB | 0.155% |

Working set increased by about 4.38 MiB. A single short run per build cannot establish a performance improvement, steady-state idle cost or long-term stability. The final application build had zero warnings and zero errors. The Windows session check received 73,799 bytes and 39,334 bytes matching the two source files, then no thumbnail, then Paused and session removal.

## Source files changed or added

- `docs/privacy.md`
- `docs/verification/README.md`
- `src/NotchFlow.App/App.xaml.cs`
- `src/NotchFlow.Core/Activities/ActivityScheduler.cs`
- `src/NotchFlow.Core/IslandCoordinator.cs`
- `src/NotchFlow.Core/Modules/ModuleContracts.cs`
- `src/NotchFlow.Core/Modules/ModuleHost.cs`
- `src/NotchFlow.Core/Platform/PlatformServices.cs`
- `src/NotchFlow.Core/Settings/NotchFlowSettings.cs`
- `src/NotchFlow.Core/Settings/WidgetSettingsValidator.cs`
- `src/NotchFlow.Core/Widgets/ClockFormatter.cs`
- `src/NotchFlow.Core/Widgets/TriggerEngine.cs`
- `src/NotchFlow.Core/Widgets/VisibilityEngine.cs`
- `src/NotchFlow.Core/Widgets/WidgetCatalog.cs`
- `src/NotchFlow.Core/Widgets/WidgetOptions.cs`
- `src/NotchFlow.Core/Widgets/WidgetSettings.cs`
- `src/NotchFlow.Infrastructure/Configuration/OnboardingStore.cs`
- `src/NotchFlow.Infrastructure/Configuration/SettingsMigrations.cs`
- `src/NotchFlow.Modules/BuiltInModules.cs`
- `src/NotchFlow.Modules/Media/MediaModule.cs`
- `src/NotchFlow.Modules/Productivity/ClockModule.cs`
- `src/NotchFlow.Modules/Productivity/WeatherModule.cs`
- `src/NotchFlow.UI/Island/ArtworkLoader.cs`
- `src/NotchFlow.UI/Island/IslandViewModel.cs`
- `src/NotchFlow.UI/Island/IslandWindow.Triggers.cs`
- `src/NotchFlow.UI/Island/IslandWindow.Widgets.cs`
- `src/NotchFlow.UI/Island/IslandWindow.xaml`
- `src/NotchFlow.UI/Island/IslandWindow.xaml.cs`
- `src/NotchFlow.UI/Settings/IslandPreview.cs`
- `src/NotchFlow.UI/Settings/Onboarding.cs`
- `src/NotchFlow.UI/Settings/SettingsWindow.xaml.cs`
- `src/NotchFlow.UI/Settings/StudioKit.cs`
- `src/NotchFlow.UI/Settings/StudioPages.cs`
- `src/NotchFlow.UI/Settings/WidgetStudio.cs`
- `src/NotchFlow.UI/VisualCheck.cs`
- `src/NotchFlow.UI/Widgets/EssentialWidgets.cs`
- `src/NotchFlow.UI/Widgets/MediaWidget.cs`
- `src/NotchFlow.UI/Widgets/MetricWidgets.cs`
- `src/NotchFlow.UI/Widgets/WeatherWidget.cs`
- `src/NotchFlow.UI/Widgets/WidgetCore.cs`
- `src/NotchFlow.UI/Widgets/WorkspacePanel.cs`
- `src/NotchFlow.Windows/Media/MediaSessionService.cs`
- `tests/NotchFlow.Core.Tests/IslandCoordinatorTests.cs`
- `tests/NotchFlow.Core.Tests/ModuleTests.cs`
- `tests/NotchFlow.Core.Tests/SettingsTests.cs`
- `tests/NotchFlow.Core.Tests/SetupTests.cs`
- `tests/NotchFlow.Core.Tests/TriggerTests.cs`
- `tests/NotchFlow.SessionCheck/NotchFlow.SessionCheck.csproj`
- `tests/NotchFlow.SessionCheck/Program.cs`
