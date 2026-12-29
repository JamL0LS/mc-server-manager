# Plan: tray, Windows notifications, gaming mode

Named `-tray` rather than `-v2` because other work is writing these folders at the same time.

**Goal:** servers keep running when the window is closed, Windows says when something happens, and a game on the same PC gets the processor first.

## Files
- `Core/Desktop.cs` (new): start with Windows, pop-ups, one copy of the app at a time
- `App/Tray.cs` (new): tray icon and menu, closing, settings rows
- `Core/ServerProcess.cs`, `Core/AppPaths.cs`, `Core/AppUpdate.cs`: low priority, three settings, release the single copy before an update restarts
- `App/Program.cs`, `App.axaml.cs`, `MainWindow.axaml.cs`, `ViewModels.cs`: hook-up

## What could break for existing users
- Closing the window with servers running now hides it instead of asking (setting, on by default).
- A second copy of the app no longer opens; it shows the first.
- The update restart must not be stopped by the one-copy check.

## Checks
- Close with a server running: window gone, server alive. Open the app again: window back.
- Close with nothing running: app exits.
- `--tray` starts with no window.
- Gaming mode lowers a running server's priority.

## Left out
Starting servers automatically when the app starts, detecting that a game is running, clicking a pop-up to open the app.
