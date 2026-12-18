# ADR 0003: Deployment

- Status: accepted
- Date: 2026-12-17

## Decision

- **Unpackaged** (`WindowsPackageType=None`) and **self-contained** for both .NET and the Windows App SDK
  (`SelfContained`, `WindowsAppSDKSelfContained`). The publish folder runs as-is, so the installer only copies
  files: no runtime installers, no MSIX, no Store, no admin rights.
- **Inno Setup**, per-user (`PrivilegesRequired=lowest`) into `%LOCALAPPDATA%\Programs\NotchFlow`.
- Settings live in `%LOCALAPPDATA%\NotchFlow`, outside the install folder, so upgrades keep them.
  The interactive uninstaller asks whether to delete them (default: keep).
- Launch at sign-in uses `HKCU\…\Run` (both the installer task and the app write the same value);
  uninstall removes it. The uninstaller runs `NotchFlow.exe --exit` first.
- x64 is built and published. ARM64 can be cross-published (`-r win-arm64`) and the release workflow can build it
  on request, but it is not published until it has been run on ARM64 hardware.

## Consequences

- Installer size is larger (roughly the .NET and Windows App SDK runtimes) in exchange for zero prerequisites.
- Unpackaged apps have no package identity, so packaged-only APIs (e.g. `UserNotificationListener` for reading
  other apps' notifications) are unavailable. This is reflected in the Notifications settings page.
- Installers are only described as signed after `signtool verify` succeeds in the release workflow; otherwise
  release notes carry an "Unsigned build" notice.
