# ADR 0002: Framework and package versions

- Status: accepted
- Date: 2026-12-17

## Versions checked

Checked against nuget.org on 2026-12-17:

| Package | Latest stable | Pinned | Why |
|---|---|---|---|
| .NET SDK | 10.0.405 | 10.0.x (`global.json`, roll forward) | .NET 10 is the current LTS |
| Microsoft.WindowsAppSDK | 2.7.2 | **1.8.260921001** | see below |
| WinUIEx | 2.10.0 | 2.10.0 | targets Windows App SDK 1.8 |
| CommunityToolkit.Mvvm | 8.4.2 | 8.4.2 | |
| Microsoft.Extensions.* | 11.0.1 | 10.0.16 | match the .NET 10 runtime |
| xunit / runner | 2.9.3 / 3.1.5 | same | xUnit v2 line with the VSTest runner |

## Decision

Pin Windows App SDK to **1.8**. The 2.x line is newer than the APIs this code was written against, and
WinUIEx 2.10 declares a dependency on the 1.8 WinUI package. Moving to 2.x should be a separate, tested change:
bump `Directory.Packages.props`, build on Windows, run the overlay checks in ADR 0001, and update this record.

The `NotchFlow.Windows` project deliberately does not reference the Windows App SDK, so Win32/WinRT interop is
compiled in CI on Linux as well.
