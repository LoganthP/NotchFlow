# Contributing to NotchFlow

Thanks for helping. Small, focused pull requests are easiest to review.

## Getting started

1. Read [docs/architecture.md](docs/architecture.md).
2. Build and test as in [docs/building.md](docs/building.md). The portable projects and their tests work on
   Linux and macOS too, which is handy for core and module work.
3. For anything larger than a bug fix, open an issue first so we can agree on the approach.

## Guidelines

- **Behaviour goes in Core, not in views.** New states or transitions go in `IslandStateMachine` with tests.
  The UI renders `IslandLayout`; it doesn't decide.
- **Event-driven over polling.** If you must poll, explain why in a comment and keep it off when not needed.
- **Honest capabilities.** Don't add features that pretend to access data Windows doesn't expose.
- **Privacy.** Never log or persist media titles, cursor positions, keystrokes or window titles.
- **Accessibility.** Every control needs an automation name; respect reduced motion and high contrast.
- **Tests.** New logic needs unit tests. Don't mark something as tested unless the test actually ran.
- **Dependencies.** Add one only when it clearly earns its place; versions live in `Directory.Packages.props`.
- **Style.** `.editorconfig` is enforced in the build; CI treats warnings as errors.

## Commits and PRs

- Conventional, descriptive messages (`fix(scheduler): return to music after volume expires`).
- Update `CHANGELOG.md` under "Unreleased" for user-visible changes.
- Include screenshots or a short clip for visual changes, with the Windows build and scaling you used.

## Code of conduct

Participation is governed by [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).
