# Privacy policy

_Last updated: 18 December 2026_

NotchFlow runs on your computer. It has no account or analytics. Optional features contact the services listed below.

## What NotchFlow reads, and why

| Data | Why | Kept? |
|---|---|---|
| Media title, artist, album, artwork, playback state (from Windows media controls) | To show what's playing | Artwork in memory only (bounded cache); nothing written to disk |
| Master volume, mute state, output device name | Volume indicator | No |
| Battery level, charging state, energy saver | Battery indicator | No |
| Display brightness (supported laptops) | Brightness control | No |
| Cursor position | To place the island in cursor-aware modes | No: used for the current frame only, never stored, logged or sent |
| Names and paths of running apps' main windows (for widgets, app rules and visibility checks) | App switching | No; window titles and command lines are not read |
| Foreground-window changes | To hide during fullscreen apps | No |

NotchFlow does **not** read keystrokes, clipboard contents, other apps' notifications, browser history or files.

## What NotchFlow stores

In `%LOCALAPPDATA%\NotchFlow` on your computer: your settings (and one backup copy), optional exported themes,
a separate onboarding record, and diagnostic logs kept for 7 days. Logs contain app events and errors, not media titles or cursor positions.
You can open or delete this folder from Settings → Privacy, and the uninstaller offers to remove it.

## Network

Weather is off by default. Enabling it and entering locations allows visible weather widgets to send the
coordinates, units and forecast length to [Open-Meteo](https://open-meteo.com/en/terms) over HTTPS.
Names stay local. Coordinates and names are stored in settings and can appear in exported settings and layouts.
No device location permission is used. Forecasts are cached in memory. Weather data comes from
[Open-Meteo](https://open-meteo.com/) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
The free endpoint is for non-commercial use. Commercial deployments require another provider configuration.

If you turn on **Check for updates**, NotchFlow contacts `api.github.com` over HTTPS to read the list of
NotchFlow releases. The request carries the app version in its User-Agent, as GitHub requires. NotchFlow never
downloads or installs updates itself. GitHub's own privacy statement covers that request.

## Integrations

Future optional integrations that need an account (for example GitHub notifications) will ask for your
permission first and store tokens in the Windows Credential Locker, never in settings files.

## Contact

Open an issue at https://github.com/LoganthP/NotchFlow/issues, or for security matters follow [SECURITY.md](../SECURITY.md).
