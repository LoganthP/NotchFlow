<div align="center">

<img src="assets/readme/banner.svg" alt="NotchFlow: Your desktop, in motion." width="100%" />

<a href="https://github.com/LoganthP/NotchFlow">
  <img src="https://readme-typing-svg.demolab.com?font=Inter&weight=600&size=20&duration=2800&pause=900&color=8FD3FF&center=true&vCenter=true&width=720&lines=A+floating+activity+island+for+Windows;Now+playing%2C+timers%2C+battery+and+volume+at+a+glance;Live+CPU%2C+GPU%2C+memory+and+network+widgets;Docker%2C+Git+and+dev-server+status+for+developers;Native+WinUI+3+%E2%80%A2+no+Electron+%E2%80%A2+no+telemetry" alt="Typing summary" />
</a>

<br/>

<img src="https://img.shields.io/badge/C%23-13-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt="C#" />
<img src="https://img.shields.io/badge/.NET-10-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 10" />
<img src="https://img.shields.io/badge/WinUI-3-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="WinUI 3" />
<img src="https://img.shields.io/badge/Windows%20App%20SDK-1.8-0078D4?style=for-the-badge&logo=windows&logoColor=white" alt="Windows App SDK 1.8" />
<img src="https://img.shields.io/badge/XAML-MVVM-7C5CFF?style=for-the-badge&logo=xaml&logoColor=white" alt="XAML / MVVM" />
<br/>
<img src="https://img.shields.io/badge/CommunityToolkit.Mvvm-8.4-6C4CF0?style=for-the-badge" alt="CommunityToolkit.Mvvm" />
<img src="https://img.shields.io/badge/WinUIEx-2.10-6C4CF0?style=for-the-badge" alt="WinUIEx" />
<img src="https://img.shields.io/badge/xUnit-193%20tests-5EF2C2?style=for-the-badge&logo=xunit&logoColor=black" alt="xUnit" />
<img src="https://img.shields.io/badge/Inno%20Setup-installer-264de4?style=for-the-badge" alt="Inno Setup" />
<img src="https://img.shields.io/badge/GitHub%20Actions-CI-2088FF?style=for-the-badge&logo=githubactions&logoColor=white" alt="GitHub Actions" />

<br/>

<a href="https://github.com/LoganthP/NotchFlow/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/LoganthP/NotchFlow/ci.yml?branch=main&style=flat-square&label=CI" alt="CI status" /></a>
<a href="https://github.com/LoganthP/NotchFlow/releases"><img src="https://img.shields.io/github/v/release/LoganthP/NotchFlow?include_prereleases&style=flat-square&color=8FD3FF&label=release" alt="Latest release" /></a>
<a href="https://github.com/LoganthP/NotchFlow/releases"><img src="https://img.shields.io/github/downloads/LoganthP/NotchFlow/total?style=flat-square&color=7C5CFF" alt="Downloads" /></a>
<a href="https://loganthp.github.io/NotchFlow/"><img src="https://img.shields.io/badge/website-online-5EF2C2?style=flat-square&logo=githubpages&logoColor=white" alt="Website" /></a>
<img src="https://img.shields.io/badge/platform-Windows%2010%202004%2B%20%7C%2011-0078D4?style=flat-square&logo=windows" alt="Platform" />
<img src="https://img.shields.io/badge/arch-x64-555?style=flat-square" alt="x64" />
<a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-5EF2C2?style=flat-square" alt="MIT licence" /></a>
<img src="https://img.shields.io/github/stars/LoganthP/NotchFlow?style=flat-square&color=7C5CFF" alt="Stars" />
<img src="https://img.shields.io/github/last-commit/LoganthP/NotchFlow?style=flat-square&color=8FD3FF" alt="Last commit" />

<br/><br/>

[**Features**](#-features) ·
[**Tech stack**](#-tech-stack) ·
[**Architecture**](#-architecture) ·
[**Install**](#-install) ·
[**Build from source**](#-build-from-source) ·
[**Usage**](#-using-notchflow) ·
[**Verified**](#-what-is-verified) ·
[**Docs**](#-documentation)

<br/>

<a href="https://loganthp.github.io/NotchFlow/"><img src="https://img.shields.io/badge/Visit%20the%20website-7C5CFF?style=for-the-badge&logo=githubpages&logoColor=white" alt="Visit the official website" /></a>
<a href="https://github.com/LoganthP/NotchFlow/releases"><img src="https://img.shields.io/badge/Download%20for%20Windows%20x64-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Download for Windows x64" /></a>

</div>

<img src="assets/readme/divider.svg" width="100%" alt="" />

## ✨ About

<img src="assets/notchflow-1024.png" align="right" width="132" alt="NotchFlow app logo" />

**NotchFlow** is a small native Windows app that sits at the top of your screen as a soft, floating pill.
It changes shape as things happen: what's playing, the volume you just changed, a running timer, a low battery,
a CPU spike, a container that went unhealthy. Hover to see more, click to expand, open the Workspace for every
widget at once, or drag the island anywhere.

It has no taskbar button and no tray icon unless you want one, never steals focus, and is click-through outside
its own shape. Everything stays on your machine: **no account, no cloud, no telemetry**.

> [!NOTE]
> **Status: public beta ([v0.1.0-beta.1](https://github.com/LoganthP/NotchFlow/releases/tag/v0.1.0-beta.1)).**
> The Windows x64 release workflow has run the tests, published the native app and compiled the installer.
> The installer is **unsigned**, and the beta has not yet been validated on all Windows hardware.
> See [What is verified](#-what-is-verified).

<br clear="right"/>

<p align="center"><img src="assets/readme/states.svg" width="100%" alt="Dormant, Compact, Expanded and Workspace presentation levels" /></p>

<img src="assets/readme/divider.svg" width="100%" alt="" />

## 🚀 Features

| | Feature | What you get |
|:-:|---|---|
| 🏝️ | **Adaptive workspace** | Three levels: compact indicators you choose, a detail view of whatever you click, and a full **Workspace** of widget cards with tabs, search, pinned and collapsible sections and profiles. Every enabled module is reachable even when idle. |
| 🎵 | **Music player** | Now playing from any app that publishes to Windows media controls (Spotify, browsers incl. YouTube, Media Player…): artwork, title, artist, album, elapsed/total time, seek when supported, source switching, artwork-tinted background and 7 layouts. |
| 📊 | **System monitoring** | Real CPU (per core, model, top apps), memory and commit, GPU, drives and network from Windows performance counters, drawn with shared line, area, ring and bar charts. Opt-in, and nothing is invented when a reading isn't available. |
| 🧑‍💻 | **Developer widgets** | Running apps grouped with their own CPU and memory; Docker containers and health with start/stop/restart behind a confirmation; checks for local dev servers you add; Git status for folders you add. |
| ⏱️ | **Everyday activities** | Volume, battery and charging, brightness on supported laptops, timer, stopwatch, Pomodoro, and a clock with 10 styles. |
| 💤 | **Idle behaviour** | Fixed notch, reveal from the top edge, magnetic, follow the cursor, appear on approach, floating, or hidden. |
| 🧠 | **Smart priorities** | A visibility engine decides what is primary; short events (volume) take over briefly and hand back. Pin, dismiss or pick the primary yourself. |
| 👤 | **Profiles** | 7 presets (Everyday, Minimal, Music, Developer, DevOps, Productivity, System performance) plus your own copies, with optional automatic switching by running app or time of day. |
| 🌀 | **Motion engine** | Analytic spring physics: interruptible, velocity-preserving and frame-rate independent. Six presets (Fluid, Snappy, Silky, Elastic, Minimal, Reduced) and custom springs; follows the Windows "Animation effects" setting. |
| 🎨 | **Settings Studio** | Custom navigation, a live Overview, **Widget Studio** (drag-and-drop layout, per-widget inspector, undo/redo, apply/discard, import/export), a theme gallery of 11 themes, notch styles and a labelled desktop simulation. |
| 🫥 | **Stays out of the way** | Never steals focus, hides during fullscreen games and presentations, remembers its position per monitor, survives monitor changes and sleep. A low-resource mode trims effects and sampling. |
| 🔒 | **Private by design** | No account, no cloud, no telemetry, no admin rights. Cursor position is used per frame and never stored. The only network call is an opt-in update check. |

### 🎨 Design directions

| Theme | Feel | Accent |
|---|---|---|
| **Obsidian Studio** *(default)* | Deep black, quiet and precise | ![](https://img.shields.io/badge/-%237C5CFF-7C5CFF?style=flat-square) |
| **Aurora Glass** | Translucent glass with a soft aurora glow | ![](https://img.shields.io/badge/-%235EF2C2-5EF2C2?style=flat-square) |
| **Chromatic Modular** | Bold, colour-coded modular cards | ![](https://img.shields.io/badge/-%238FD3FF-8FD3FF?style=flat-square) |
| Midnight · Arctic · Graphite · Cyber · Minimal · … | More looks in the theme gallery | — |

<img src="assets/readme/divider.svg" width="100%" alt="" />

## 🧰 Tech stack

| Layer | Technology | Why |
|---|---|---|
| Language | ![C#](https://img.shields.io/badge/C%23-512BD4?style=flat-square&logo=dotnet&logoColor=white) C# 13 | Modern, fast, first-class on Windows |
| Runtime | ![.NET](https://img.shields.io/badge/.NET%2010-512BD4?style=flat-square&logo=dotnet&logoColor=white) .NET 10 | Self-contained win-x64 build, no runtime install needed |
| UI framework | ![WinUI](https://img.shields.io/badge/WinUI%203-0078D4?style=flat-square&logo=windows11&logoColor=white) WinUI 3 + Windows App SDK 1.8 | Native Fluent UI, Mica/Acrylic, composition animations |
| Window helpers | WinUIEx 2.10 | Tool-window, region clipping and placement helpers |
| Pattern | CommunityToolkit.Mvvm 8.4 · Microsoft.Extensions.DependencyInjection | MVVM with source generators and DI |
| Logging | Microsoft.Extensions.Logging | Local rotating logs (7 days, 5 MB/day cap) |
| System data | PDH performance counters · GlobalMemoryStatusEx · System.Management | Real CPU, GPU, memory, disk and network readings |
| Media | Windows Global System Media Transport Controls (GSMTC) | Now playing from any compatible app |
| Developer | Docker Engine API over a named pipe · Git CLI · HTTP checks | Containers, repos and dev servers, all opt-in |
| Motion | Custom analytic spring solver (`NotchFlow.Motion`) | Interruptible, frame-rate independent animation |
| Tests | ![xUnit](https://img.shields.io/badge/xUnit-5EF2C2?style=flat-square&logoColor=black) xUnit · Microsoft.Extensions.TimeProvider.Testing | 193 tests across Core, Motion and Windows |
| Packaging | Inno Setup 6.3+ · optional Authenticode signing | Per-user installer, no admin rights |
| CI/CD | ![Actions](https://img.shields.io/badge/GitHub%20Actions-2088FF?style=flat-square&logo=githubactions&logoColor=white) GitHub Actions | Linux portable tests + Windows build, tests and installer |

<img src="assets/readme/divider.svg" width="100%" alt="" />

## 🏗️ Architecture

<p align="center"><img src="assets/readme/pipeline.svg" width="100%" alt="Data pipeline from Windows APIs to the island" /></p>

### Project layout

```mermaid
flowchart TB
    App["🪟 NotchFlow.App<br/>startup · DI · hotkeys · single instance"]
    UI["🎨 NotchFlow.UI<br/>Island window · Workspace · Settings Studio · widgets"]
    Modules["🧩 NotchFlow.Modules<br/>media · volume · battery · timers · monitoring"]
    Infra["🔌 NotchFlow.Infrastructure<br/>settings · migrations · Docker · Git · dev servers · LiveDataHub"]
    Win["🖥️ NotchFlow.Windows<br/>PDH · GSMTC · WASAPI · overlay & fullscreen detection"]
    Core["🧠 NotchFlow.Core<br/>state machine · coordinator · widget catalog · visibility engine · profiles"]
    Motion["🌀 NotchFlow.Motion<br/>spring physics"]

    App --> UI & Modules & Infra & Win
    UI --> Core & Motion
    Modules --> Core
    Infra --> Core
    Win --> Core

    classDef win fill:#0b2a45,stroke:#60CDFF,color:#fff
    classDef portable fill:#1a1336,stroke:#7C5CFF,color:#fff
    class App,UI,Win win
    class Core,Motion,Modules,Infra portable
```

`Core`, `Motion`, `Modules` and `Infrastructure` are **portable** (they build and test on Linux too); only the
App, UI and Windows layers need Windows. See [ADR 0004](docs/adr/0004-portable-core-and-modules.md).

### Island states

```mermaid
stateDiagram-v2
    direction LR
    [*] --> Idle
    Idle --> Dormant: idle timeout
    Dormant --> Idle: pointer near
    Idle --> Active: activity started
    Dormant --> Active: activity started
    Active --> Compact: pointer leaves / timeout
    Compact --> Active: pointer enters / new activity
    Compact --> Idle: activities cleared
    Active --> Expanded: click / Enter
    Compact --> Expanded: click indicator
    Expanded --> Interacting: using a control
    Interacting --> Expanded: done
    Expanded --> Compact: Esc / pointer leaves
    Compact --> Workspace: Ctrl+Alt+W
    Expanded --> Workspace: Workspace button
    Workspace --> Expanded: open a widget's detail
    Workspace --> Compact: Esc / close
    Compact --> Notification: notification
    Notification --> Compact: ends
    Compact --> Dragging: drag
    Dragging --> Compact: drop
    Compact --> Suspended: fullscreen app
    Suspended --> Compact: resume
```

### Live data flow

```mermaid
sequenceDiagram
    autonumber
    participant W as Widget (on screen)
    participant H as LiveDataHub
    participant S as PollingSource
    participant OS as Windows API
    W->>H: take demand token (Loaded)
    H->>S: start sampling
    loop every interval
        S->>OS: read counters / media / Docker
        OS-->>S: values (or failure)
        S-->>H: sample, or back off on failure
        H-->>W: update chart / value
    end
    W->>H: release token (Unloaded)
    H->>S: stop when no demand and no alert
```

Sources only sample while a widget that shows them is visible or an alert needs them, back off when a source fails,
and mark data as stale instead of showing old numbers as live.

### What appears on the island

```mermaid
flowchart LR
    A[Enabled widgets in active profile] --> B{Visibility rule}
    B -- hidden --> X[Not shown]
    B -- always / when active / above threshold / app running --> C{Fullscreen?}
    C -- yes and hide-in-fullscreen --> X
    C -- no --> D[Rank by priority, pins and recency]
    D --> E[Primary activity]
    D --> F[Compact indicators, up to your limit]
    D --> G[Everything else in the Workspace]
    P[Profile rules: app running or time of day] -. switches .-> A
```

<img src="assets/readme/divider.svg" width="100%" alt="" />

## 📥 Install

### Requirements

| | |
|---|---|
| **OS** | Windows 10 version 2004 (build 19041) or later; Windows 11 recommended |
| **Architecture** | x64. ARM64 builds are possible but won't be published until they're tested on ARM64 hardware |
| **Permissions** | No administrator rights; installs per user |

### Download

1. Get the Windows x64 installer from the [**official website**](https://loganthp.github.io/NotchFlow/) or
   [**GitHub Releases**](https://github.com/LoganthP/NotchFlow/releases). The first public beta is
   [v0.1.0-beta.1](https://github.com/LoganthP/NotchFlow/releases/tag/v0.1.0-beta.1).
2. Verify it against the release's `SHA256SUMS.txt` before installing:

   ```powershell
   Get-FileHash .\<downloaded-installer>.exe -Algorithm SHA256
   # compare the hash with the matching line in SHA256SUMS.txt
   ```

3. Run the installer. Because this build is **unsigned**, Windows SmartScreen may warn: choose
   **More info → Run anyway** only if the hash matched.

```mermaid
flowchart LR
    W[🌐 Website or Releases page] --> D[Download the x64 installer]
    D --> V{SHA-256 matches SHA256SUMS.txt?}
    V -- no --> X[❌ Don't run it, download again]
    V -- yes --> S[SmartScreen: More info → Run anyway]
    S --> I[Per-user install, no admin]
    I --> R[🏝️ Island appears at the top of the screen]
```

<img src="assets/readme/divider.svg" width="100%" alt="" />

## 🛠️ Build from source

### Prerequisites

| Requirement | Version | Notes |
|---|---|---|
| Windows | 10 version 2004 (build 19041) or later | Windows 11 recommended, x64 |
| [.NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) | 10.0.100 or later | Pinned by `global.json` (roll-forward to latest feature) |
| Windows SDK | 10.0.19041 or later | Comes with Visual Studio's WinUI workload |
| Visual Studio *(optional)* | 2022 17.14+ or 2026 | **WinUI application development** workload |
| [Inno Setup](https://jrsoftware.org/isinfo.php) *(optional)* | 6.3+ | Only to build the installer |
| Docker Desktop / Git *(optional)* | any recent | Only for the developer widgets |

No administrator rights are needed to build or run.

### 1. Clone

```powershell
git clone https://github.com/LoganthP/NotchFlow.git
cd NotchFlow
```

### 2. Build

```powershell
dotnet build src\NotchFlow.App\NotchFlow.App.csproj -c Debug -r win-x64 -p:Platform=x64
```

> [!IMPORTANT]
> Always pass `-r win-x64 -p:Platform=x64`. WinUI 3 apps don't build for `AnyCPU`.

### 3. Run

```powershell
.\src\NotchFlow.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\NotchFlow.exe
```

The island appears at the top of your screen and Settings Studio opens. On first run a short optional guide
walks you through the basics.

| Switch | Effect |
|---|---|
| `--background` | Start without opening Settings |
| `--settings Appearance` | Open Settings on a given page |
| `--toggle` | Show or hide the island in the running instance |
| `--exit` | Quit the running instance |

In **Visual Studio**: open `NotchFlow.sln`, set `NotchFlow.App` as the startup project, choose `x64`, press <kbd>F5</kbd>.

### 4. Test

```powershell
dotnet test tests\NotchFlow.Core.Tests
dotnet test tests\NotchFlow.Motion.Tests
dotnet test tests\NotchFlow.Windows.Tests -p:Platform=x64
```

The first two also run on Linux and macOS; Windows integration tests skip themselves there.

### 5. Publish and build the installer *(optional)*

```powershell
./scripts/build.ps1 -Installer -Version 0.1.0
# → artifacts/publish/win-x64/
# → artifacts/installer/NotchFlow-0.1.0-setup-x64.exe  (SHA-256 printed)
```

### Release pipeline

```mermaid
flowchart LR
    T[Push tag vX.Y.Z] --> CI[Release workflow]
    CI --> Te[Run all tests]
    Te --> P[Publish self-contained win-x64]
    P --> S{Signing secrets set?}
    S -- yes --> Sg[Authenticode sign]
    S -- no --> U[Label as unsigned]
    Sg --> I[Inno Setup installer]
    U --> I
    I --> H[SHA256SUMS.txt]
    H --> R[GitHub Release]
```

<img src="assets/readme/divider.svg" width="100%" alt="" />

## 🎮 Using NotchFlow

| Action | How |
|---|---|
| Open Settings Studio | Start menu → **NotchFlow**, or <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>N</kbd> |
| Show / hide the island | <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>H</kbd> |
| Open the Workspace | <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>W</kbd>, or the Workspace button on the expanded island |
| Expand / collapse | Hover to grow, click or <kbd>Enter</kbd> to expand, <kbd>Esc</kbd> to collapse |
| Open one widget's detail | Click its compact indicator |
| Move the island | Drag it; the position is remembered per monitor |
| Quit | Start menu → **Quit NotchFlow**, the tray menu (if enabled), or `NotchFlow.exe --exit` |

### Where your data lives

| What | Where |
|---|---|
| App | `%LOCALAPPDATA%\Programs\NotchFlow` |
| Settings (+ backup) | `%LOCALAPPDATA%\NotchFlow\settings.json` |
| Logs (7 days, 5 MB/day cap) | `%LOCALAPPDATA%\NotchFlow\logs` |
| Start with Windows | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\NotchFlow` |

### 📁 Repository structure

```text
NotchFlow/
├── src/
│   ├── NotchFlow.App/             # entry point, DI, hotkeys, single instance
│   ├── NotchFlow.UI/              # Island, Workspace, Settings Studio, widgets, charts
│   ├── NotchFlow.Core/            # state machine, coordinator, widgets, metrics, profiles
│   ├── NotchFlow.Motion/          # spring physics engine
│   ├── NotchFlow.Modules/         # media, volume, battery, timers, monitoring
│   ├── NotchFlow.Infrastructure/  # settings, migrations, Docker, DevTools, LiveDataHub
│   └── NotchFlow.Windows/         # PDH, media session, overlay and fullscreen interop
├── tests/                         # Core, Motion and Windows xUnit suites
├── installer/NotchFlow.iss        # Inno Setup script
├── scripts/                       # build, sign, icon and performance scripts
├── docs/                          # architecture, ADRs, design system, privacy…
├── assets/                        # app icon, logo and README graphics
└── .github/workflows/             # ci.yml, release.yml
```

<img src="assets/readme/divider.svg" width="100%" alt="" />

## ✅ What is verified

On Windows 11 (x64, .NET SDK 10.0.405), 18 December 2026:

| Area | Result |
|---|---|
| Full app build | ✅ Succeeded, 0 warnings, 0 errors |
| Unit tests | ✅ Core 155 · Motion 22 · Windows 16: **193 passed, 0 failed** |
| App launched and exercised | ✅ Island compact / active / expanded / workspace, clock, timer, battery, volume, CPU / memory / GPU / network / storage, running apps, Docker (engine stopped: shown as unavailable), dev-server check, profile and theme switching, Settings Studio pages, Widget Studio canvas |
| Release workflow | ✅ Tests run, native app published and installer compiled for [v0.1.0-beta.1](https://github.com/LoganthP/NotchFlow/releases/tag/v0.1.0-beta.1) (unsigned) |
| Not yet exercised | ⏳ Real media playback, Docker with containers, Git repositories, light Windows theme, multi-monitor, the beta on a wide range of Windows hardware |

### ⚡ Measured resource use

| Situation | CPU (whole machine, avg) | Private memory |
|---|---|---|
| Island only | 0.96 % | 56 MB |
| Settings Studio open | 0.86 % | 134 MB |
| Workspace open with live charts | 2.0 % | 158 MB |

Details and method in [docs/performance.md](docs/performance.md).

<img src="assets/readme/divider.svg" width="100%" alt="" />

## 📚 Documentation

| Topic | Doc |
|---|---|
| Official website and downloads | [loganthp.github.io/NotchFlow](https://loganthp.github.io/NotchFlow/) · [Releases](https://github.com/LoganthP/NotchFlow/releases) |
| Workspace, widgets and Settings Studio | [docs/workspace.md](docs/workspace.md) |
| Architecture and decision records | [docs/architecture.md](docs/architecture.md) · [docs/adr](docs/adr) |
| Building, running and installing | [docs/building.md](docs/building.md) |
| Testing and performance | [docs/testing.md](docs/testing.md) · [docs/performance.md](docs/performance.md) |
| Module SDK | [docs/module-sdk.md](docs/module-sdk.md) |
| Design system and motion | [docs/design-system.md](docs/design-system.md) |
| Privacy and security | [docs/privacy.md](docs/privacy.md) · [SECURITY.md](SECURITY.md) |
| Release checklist, limitations and roadmap | [docs/release-checklist.md](docs/release-checklist.md) · [docs/roadmap.md](docs/roadmap.md) |
| Contributing and changes | [CONTRIBUTING.md](CONTRIBUTING.md) · [CHANGELOG.md](CHANGELOG.md) · [Code of Conduct](CODE_OF_CONDUCT.md) |

<details>
<summary><b>🩺 Troubleshooting</b></summary>

<br/>

**Build fails with a platform or `AnyCPU` error**
Pass `-r win-x64 -p:Platform=x64` to `dotnet build` and `dotnet test` for the Windows projects.

**`NETSDK1045` / SDK not found**
Install the .NET 10 SDK and check `dotnet --list-sdks`. `global.json` needs 10.0.100 or later.

**The island doesn't appear**
It may be hidden (<kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>H</kbd>) or suspended while a fullscreen app is in front.
Turn off **Hide during fullscreen** in Settings Studio to check.

**Nothing shows for music**
The player must publish to Windows media controls. Check that its media overlay appears when you press a media key.

**Docker widget says "unavailable"**
Start Docker Desktop. NotchFlow only reads the local engine pipe and never changes Docker configuration.

**Something went wrong in a widget**
Widget errors are logged to `%LOCALAPPDATA%\NotchFlow\logs\ui-errors.log` instead of closing the app.
Set `NOTCHFLOW_UI_TRACE=1` before launching for a more detailed trace.

</details>

<img src="assets/readme/divider.svg" width="100%" alt="" />

## 🤝 Contributing

Issues and pull requests are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) first, keep the core logic covered by
tests, and run all three test projects before opening a PR. Security issues go through [SECURITY.md](SECURITY.md),
not public issues.

## 📄 Licence

[MIT](LICENSE). NotchFlow is an independent project. Its visual identity is original and it is not affiliated with
Apple or Microsoft.

<div align="center">

<br/>

<img src="assets/notchflow-1024.png" width="56" alt="NotchFlow logo" />

**NotchFlow** · Your desktop, in motion.

Made by [Loganth P](https://github.com/LoganthP)

<a href="https://loganthp.github.io/NotchFlow/"><img src="https://img.shields.io/badge/Website-NotchFlow-7C5CFF?style=for-the-badge&logo=githubpages&logoColor=white" alt="Website" /></a>
<a href="https://github.com/LoganthP"><img src="https://img.shields.io/badge/GitHub-LoganthP-181717?style=for-the-badge&logo=github" alt="GitHub" /></a>
<a href="https://www.linkedin.com/in/loganth-p-158667280/"><img src="https://img.shields.io/badge/LinkedIn-Loganth%20P-0A66C2?style=for-the-badge&logo=linkedin" alt="LinkedIn" /></a>

<sub>⭐ Star the repo if NotchFlow lives on your desktop.</sub>

</div>
