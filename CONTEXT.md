# MC Server Manager: the map

A Windows app to create, import, configure and run Minecraft servers.
Each change to the app goes through these steps in order.

| Step | Job | Result |
|---|---|---|
| [01-plan](steps/01-plan/CONTEXT.md) | Turn a request into a short plan | `steps/01-plan/output/plan.md` |
| [02-build](steps/02-build/CONTEXT.md) | Write the code | code in `src/` and `tests/`, `steps/02-build/output/changes.md` |
| [03-test](steps/03-test/CONTEXT.md) | Run the tests, list what to try on a PC | `steps/03-test/output/test-report.md` |
| [04-release](steps/04-release/CONTEXT.md) | Write the notes, hand over the release | `steps/04-release/output/release-notes.md` |

A result name that is taken gets -v2, then -v3. Always read the newest one.

## Files that stay where they are
- `src/ServerManager.Core/`: server logic, no UI
- `src/ServerManager.App/`: the Avalonia UI, and the version number in `ServerManager.App.csproj`
- `tests/ServerManager.Tests/`: tests for Core
- `.github/workflows/release.yml`: builds and publishes the .exe
- `installer/`, `.github/workflows/msi.yml`: the .msi installer, added to every release and nightly
- `.github/workflows/nightly.yml`: a push to `nightly` publishes a test build for people who turn nightly builds on
