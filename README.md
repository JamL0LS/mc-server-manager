# MC Server Manager

A Windows app to create, import, configure and run Minecraft servers: Vanilla, Fabric, NeoForge, Paper (plugins, and Bedrock players through Geyser) and Calcite.

Download the latest `MCServerManager.msi` from [Releases](../../releases/latest) to install it for your user (no admin rights), or `MCServerManager.exe` to run it without installing. The app checks for updates on startup.

The World page's 3D map is made by [BlueMap](https://github.com/BlueMap-Minecraft/BlueMap) (MIT). The app downloads it, and Mojang's game file it needs, only when you turn the map on.

Font: [Minecraftia](http://andrewtyler.net) by Andrew Tyler, licensed as Creative Commons Attribution Share Alike. The copy in this project has its letters moved down onto the baseline.

Build: `dotnet publish src/ServerManager.App -c Release -r win-x64 -o publish`
