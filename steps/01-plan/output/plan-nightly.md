# Plan: nightly builds
Goal: quick fixes reach the owner through the app's own update offer, and nobody else.

- `.github/workflows/nightly.yml` (new): push to `nightly` replaces the `nightly` pre-release.
- `Core/AppUpdate.cs`: also look at that pre-release when nightly builds are on.
- `Core/AppPaths.cs`, `App/MainWindow.axaml.cs`: the setting and its row in Settings.
- `tests/ServerManager.Tests/UpdateTests.cs` (new).

Could break: update checks for normal users. They still read only `releases/latest`, which skips pre-releases.
Check: tests pass; after a push to `nightly`, a nightly app is offered it and a normal one is not.
Left out: the .msi installer, a timed (midnight) run.
