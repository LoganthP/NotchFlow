# Release checklist

## Before the first release (one-time)

- [ ] Build `NotchFlow.App` on Windows; fix any XAML compile errors in `IslandWindow.xaml` / `SettingsWindow.xaml` / `App.xaml`
- [ ] Clear their warnings, then remove the `UseWinUI` exclusion in `Directory.Build.targets` so CI treats them as errors too
- [ ] Run the overlay validation in [ADR 0001](adr/0001-overlay-window-strategy.md) and record the outcome
- [ ] Complete the manual checklist in [testing.md](testing.md)
- [ ] Measure and record results in [performance.md](performance.md)
- [ ] Protect the `release` environment (required reviewers) and, if available, add `SIGNING_CERT_BASE64` and `SIGNING_CERT_PASSWORD`
- [ ] Update README "Status" and "What is verified"

## Every release

- [ ] CI green on `main` (Linux and Windows jobs)
- [ ] Manual smoke test of the CI installer artifact: install, media, volume, expand, settings, uninstall
- [ ] Move "Unreleased" in `CHANGELOG.md` under `## [X.Y.Z] - YYYY-MM-DD`
- [ ] Settings schema changed? Bump `NotchFlowSettings.CurrentSchemaVersion`, add a migration step and a test
- [ ] Module contract changed? Bump `ModuleContract.Current` (major for breaking changes) and update `module-sdk.md`
- [ ] `git tag vX.Y.Z && git push origin vX.Y.Z` (prerelease: `vX.Y.Z-beta.N`)
- [ ] Approve the `release` environment run
- [ ] Download the installer from the release, check `Get-FileHash` against `SHA256SUMS.txt`
- [ ] If signed: `signtool verify /pa NotchFlow-X.Y.Z-setup-x64.exe`. If not signed: release notes say "Unsigned build"
- [ ] Install on a clean Windows VM and run the smoke test again
- [ ] Only now point the website's download button at the release asset
