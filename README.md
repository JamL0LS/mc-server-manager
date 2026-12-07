# MC Server Manager

Windows app to create, import and run Minecraft servers (Vanilla, Fabric, NeoForge, Calcite).

Build the .exe: `dotnet publish src/ServerManager.App -c Release -r win-x64 -o publish`
Run tests: `dotnet test`

- New servers go in `%USERPROFILE%\Minecraft Servers\<name>`.
- The server list and downloaded Java live in `%LOCALAPPDATA%\MCServerManager`.
