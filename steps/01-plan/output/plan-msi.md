# Plan: .msi installer
Goal: install the app once, and let it update itself from then on.

- `installer/MCServerManager.wxs` (new): per-user install, Start menu shortcut, opens the app after install.
- `.github/workflows/msi.yml` (new): build, install/uninstall check, add to the release.
- `release.yml`, `nightly.yml`: call it. `README.md`, `CONTEXT.md`: mention it.

Could break: nothing for existing servers; settings and server folders are not installed or removed.
Check: the Installer workflow passes on the pull request.
Left out: desktop shortcut, install folder choice, code signing.
