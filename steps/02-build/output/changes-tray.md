# Changes: tray, Windows notifications, gaming mode (v0.9.0)

- Closing the window while servers run keeps the app by the clock. Its icon menu has Open, Gaming mode and Quit. A setting turns this off.
- Start with Windows (in Settings): opens in the tray when you sign in. It does not start servers by itself.
- Windows pop-ups for crashes, failed backups and players joining: Everything, Problems only or Off. None while you're looking at the app.
- Gaming mode: servers run at below normal priority.
- Opening the app a second time shows the copy that's already running.
- Windows shutting down stops and saves the servers first.

Files: `Core/Desktop.cs` and `App/Tray.cs` (new), `Core/AppPaths.cs`, `Core/AppUpdate.cs`, `Core/ServerProcess.cs`, `App/App.axaml.cs`, `App/MainWindow.axaml.cs`, `App/Program.cs`, `App/ViewModels.cs`, `CoreTests.cs`, csproj.

Differs from the plan: nothing.
