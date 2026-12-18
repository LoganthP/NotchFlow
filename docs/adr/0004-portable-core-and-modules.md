# ADR 0004: Portable core, modules behind platform interfaces

- Status: accepted
- Date: 2026-12-17

## Decision

Platform capabilities are described by interfaces in `NotchFlow.Core.Platform` (`IMediaSessionService`,
`IAudioEndpointService`, `IPowerService`, `IBrightnessService`, `IRunningApplicationsService`, …).
`NotchFlow.Windows` implements them. Modules depend only on the interfaces and target plain `net10.0`.

## Why

- Module logic (what to show, when, at what priority) is testable with fakes on any machine.
- The interfaces document exactly which OS capabilities exist, which keeps claims honest:
  if Windows offers no documented API (default audio device switching, other apps' download progress),
  there is no interface method pretending otherwise.
- The capability registry can gate each interface per module, which is the basis for third-party modules.
