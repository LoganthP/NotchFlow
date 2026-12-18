# Known limitations and roadmap

## Known limitations

**Unverified on Windows.** All C# compiles, but the `.xaml` files, the installer and the running app have not been
built or run on Windows yet. Expect a round of XAML fixes and tuning on the first Windows build.

**Overlay**
- Click-through uses a window region, so a soft drop shadow outside the island is not possible with the
  current approach (themes use a hairline stroke instead). See ADR 0001.
- Clicks within 2 DIPs outside the visible edge still land on the island.

**Media and audio**
- Only apps that publish to Windows media controls appear. Some players and some browser configurations don't.
- Playback position updates when the app reports it; some apps report rarely.
- Switching the default audio output device is not offered: Windows has no documented API for it.
- Per-application volume is not implemented yet.

**System**
- Brightness works only where WMI exposes it (most built-in laptop panels). External monitors need DDC/CI.
- Fullscreen detection is best effort; some exclusive-fullscreen titles may not be detected.
- Reading other apps' notifications is not possible for unpacked apps and is not attempted.
- "Floating" idle mode is a lowered, detached resting position rather than a continuous animation, to keep idle CPU near zero.
- Calendar integration and multiple-time-zone views beyond the clock subtitle are not implemented.
- Running-applications service exists but has no island view yet.

**Distribution**
- No signed release exists. ARM64 is buildable but untested and unpublished.
- The product website is deferred until a real release asset exists.

## Roadmap

1. **First Windows build** — compile fixes, overlay validation, manual checklist, performance numbers, 0.1.0 prerelease.
2. **Polish** — hover scale and press feedback via composition animations, shared-element transitions between
   compact and expanded content, per-theme acrylic for Frost, artwork-driven Aurora gradients.
3. **Integrations** — per-app volume, DDC/CI brightness, running-app switcher view, calendar (user-authorised),
   GitHub notifications and CI status (token in Credential Locker), network usage, weather.
4. **Website** — Next.js site with an interactive demo clearly labelled as a demo, download button bound to the
   latest verified release asset.
5. **Extensibility** — out-of-process third-party modules with signed manifests and capability approval;
   community themes gallery.
