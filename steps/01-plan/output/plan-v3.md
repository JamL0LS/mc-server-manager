# Plan: world and inventory tools (ideas 17, 19, 20, 42, 45)

Goal: undo a bad death or a griefed area, make land early, limit the world and hand out a resource pack, all from the app.

Built on PR 3 (version 0.8.1), which has the safety backups and chunk handling.

- Core (new): PlayerRestore, AreaRollback, Pregen (and the border commands), PackHost.
- Core: MiniHttp can send a file; "before-rollback" backups are pruned like the others.
- App (new): WorldTools.cs, one window per tool.
- App: buttons on World, Players and Connect; pre-generation runs on the server's view model.

Could break for existing servers: restore and rollback overwrite player and world files (each keeps a copy first);
pre-generation uses /forceload (what was force loaded before stays); a hosted pack rewrites resource-pack in server.properties.

Check: `dotnet test`, screenshots of each window, then the list in the test report on a new server.

Left out: Nether and End pre-generation and border, plugin or mod based pre-generators, hosting the pack on another service.
