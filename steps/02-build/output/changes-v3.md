# Changes: version 0.9.0

- Players: "From a backup..." brings back inventory, ender chest and experience. Place and health stay.
  A backup from another Minecraft version brings back the whole player file, so the game can convert it.
- World: "Roll back an area" (chunks from any backup, after a "before-rollback" backup).
- World: "World border" (size, middle, shrink time) and "Make land early" (/forceload, 256 chunks at a time).
- Connect: "Add a pack" hands a .zip to players from this app, port 8765.
- Fixed: backup and save dates older than today showed "A" or "P" instead of the time.
- Files: Core/PlayerRestore, AreaRollback, Pregen, PackHost (new), WebPanel, Trim, Updater, AppPaths;
  App/WorldTools.cs (new), WorldsTab, Tabs, ShareTab, ViewModels, MainWindow.axaml.cs; tests/WorldToolTests.cs.
