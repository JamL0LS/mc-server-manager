# Force stop (v0.9.7)
- Stopping a server that is still loading closes it at once, from the button, phone panel or hub. It stays off.
- The top button reads "Cancel start" while loading and "Force stop" while saving.
- Force stop on a running or saving server asks first.
- Files: ServerProcess.cs, MainWindow.axaml.cs, ViewModels.cs, CoreTests.cs, ServerManager.App.csproj.
