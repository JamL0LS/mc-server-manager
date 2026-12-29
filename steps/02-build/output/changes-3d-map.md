# 3D map (BlueMap) inside the World page, v0.9.0

- `Core/BlueMap.cs` (new): downloads BlueMap 5.31 (standalone), writes its settings under `%LOCALAPPDATA%/MCServerManager/bluemap`, runs it with Java 25, serves the page on 127.0.0.1 only. Nothing is written to the server folder.
- `App/Map3DView.cs` (new): the view in the World page (turn on, progress, the map in WebView2). One map runs at a time.
- `App/WorldsTab.cs`: "3D" button beside the map sizes; Flat map, Reload, Browser, Turn off. Stops BlueMap before a reset or restore.
- `AppSettings.Map3dAccepted`: the Mojang EULA acceptance.
- New package: Avalonia.Controls.WebView 11.4.1 (MIT).

Choices made without asking: the flat map stays the default; live player markers are left out (the standalone BlueMap has no player positions).
