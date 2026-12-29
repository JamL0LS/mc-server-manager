# Paper, plugins and Bedrock crossplay: plan

Goal: create and run Paper servers, add plugins inside the app, and let Bedrock players join.

## Changes
- `Core/Installers.cs`, `Models.cs`, `Detector.cs`, `Launch.cs`, `Http.cs`: Paper as a server type, downloaded from PaperMC and checked by SHA-256.
- `Core/Modrinth.cs`, `ServerFiles.cs`, `Updater.cs`: the plugin browser, the plugins folder, plugin version changes.
- `Core/Crossplay.cs` (new): Geyser, Floodgate and ViaVersion.
- `Core/Monitoring.cs`, `Worlds.cs`: Bedrock player names (a dot first) and Paper's separate Nether and End folders.
- `App/`: a Plugins page (trial chamber look) kept apart from Mods, a Bedrock box on Connect, Paper in New server and Import.

## Could break existing servers
- A folder imported from now on that holds Paper is read as Paper, not as a custom jar. Servers already in the list don't change.

## Check
- Do the tests pass? Does a new Paper server start? Does a plugin install and load? Can a phone join?

## Left out
- Hangar (Paper's own plugin site), a Bedrock port picker, the hub, the other picks.
