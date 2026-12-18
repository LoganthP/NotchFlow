# Building, running and installing

## Prerequisites (Windows)

- Windows 10 2004+ or Windows 11, x64
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Visual Studio 2022 17.14+ or 2026 with the **WinUI application development** workload, *or* just the SDK
  plus the Windows 10/11 SDK (10.0.19041 or later)
- [Inno Setup 6.3+](https://jrsoftware.org/isinfo.php) for the installer

## Build and run

```powershell
git clone https://github.com/LoganthP/NotchFlow
cd NotchFlow
dotnet build src/NotchFlow.App -c Debug -r win-x64 -p:Platform=x64
.\src\NotchFlow.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\NotchFlow.exe
```

In Visual Studio, set `NotchFlow.App` as the startup project and the platform to `x64`.

Useful switches: `--background` (no settings window), `--settings Appearance`, `--toggle`, `--exit`.

## Tests

```powershell
dotnet test tests/NotchFlow.Core.Tests
dotnet test tests/NotchFlow.Motion.Tests
dotnet test tests/NotchFlow.Windows.Tests -p:Platform=x64   # integration tests run only on Windows
```

On Linux or macOS the same commands work for the first two and for the pure tests of the third
(the Windows integration tests skip themselves).

## Publish and installer

```powershell
./scripts/build.ps1 -Installer -Version 0.1.0
# → artifacts/publish/win-x64/  and  artifacts/installer/NotchFlow-0.1.0-setup-x64.exe (+ SHA-256 printed)
```

## Releasing

See [release-checklist.md](release-checklist.md). In short: update `CHANGELOG.md`, tag `vX.Y.Z` (or
`vX.Y.Z-beta.N` for a prerelease) and push the tag. The Release workflow tests, publishes, signs when the
`SIGNING_CERT_BASE64` / `SIGNING_CERT_PASSWORD` secrets exist, builds the installer, writes `SHA256SUMS.txt`
and creates the GitHub Release.

## Data locations

| What | Where |
|---|---|
| App | `%LOCALAPPDATA%\Programs\NotchFlow` |
| Settings (+ backup) | `%LOCALAPPDATA%\NotchFlow\settings.json` |
| Logs (7 days, 5 MB/day cap) | `%LOCALAPPDATA%\NotchFlow\logs` |
| Sign-in registration | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\NotchFlow` |
