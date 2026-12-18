# Security policy

## Supported versions

Only the latest release receives security fixes. There is no release yet.

## Reporting a vulnerability

Please **do not open a public issue**. Use GitHub's private vulnerability reporting
(Security → Report a vulnerability) on https://github.com/LoganthP/NotchFlow. Include steps to reproduce, affected
version and impact. Expect an acknowledgement within 7 days.

## Security design

- Runs as the signed-in user (`asInvoker`); never requests elevation. Not a Windows service.
- Does not inject into other processes, hook the keyboard, or modify shell components.
- Imported settings and themes are size-limited, schema-validated and every value is clamped; unknown module
  ids and settings keys are dropped.
- Modules receive platform services only for capabilities they declare; they can only end their own activities.
  Third-party code is not loaded in this release.
- The only network access is the opt-in update check over HTTPS to `api.github.com`; links in the response are
  accepted only for HTTPS GitHub hosts. Nothing is downloaded or executed automatically.
- Future integration tokens go to the Windows Credential Locker, never to settings files. No secrets are in the repository.
- Release installers are Authenticode-signed and verified in CI when a certificate is configured; otherwise they
  are labelled unsigned. Every release publishes SHA-256 checksums.
