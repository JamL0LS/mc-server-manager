# Changes: new design, all 4 stages
Version: 0.7.8 to 0.8.0. Test builds are published as 0.7.9 (`-p:Version=0.7.9`), so the app still offers the real 0.8.0 later.

## Stage 4: finish
- Matched to the design side by side: pale cards and purple button on Mods, headline breaks and bigger buttons on Today, less empty space above every page, flat dropdowns in Settings, icons in the search boxes, an arrow at the server menu, a real grass block on Connect.
- Today: a "Let ... in" button when someone the whitelist keeps out tries to join.

## Stage 3: textures
- `Core/GameAssets.cs`: finds the newest installed Minecraft (1.21 or later; Prism, the normal launcher, Modrinth, CurseForge, or a picked folder) and reads its pictures and models straight from the .jar. Nothing of Mojang's is in the repo or the .exe.
- `Core/Vox.cs`, `VoxScene.cs`, `Scenes.cs`: draw blocks, creatures and the nine page scenes in 3D with the game's own models and light, moving textures included. Mod .jars work the same way.
- `App/Game.cs`: the far background, the land in front with its wave on a page change, the player figures, item pictures.
- `Core/Skins.cs`: skins by account id from the server's files, asked from Mojang and kept for 12 hours. Replaces mc-heads.net.
- `Core/PlayerData.cs`, `ItemPictures.cs`: what a player carries, wears and has in the ender chest, read only.
- Mods: icons from the mod's own .jar, else from Modrinth.
- Settings: Textures (Minecraft or built in, and the folder) and Background (Blurred, Scenery, Block wall, Plain).
- Fixed: World and Players stayed as they were when the server stopped.

## Stage 2: pages
- `App/Look.cs` (new): the line icons, cards, rows and switches all pages share.
- Console: older logs and crash reports beside the live console, load meters, Ctrl+F for search. The Logs view is gone; its parts are here.
- Lag finder: tick time in plain words, and settings that can help with a button to each.
- Players: everyone who has been on the server, with switches for whitelist, operator and ban, kick and a private message.
- World: the map fills the page and draws itself; worlds, resets and backups sit on panels over it.
- Mods: cards with switches, search from 7 files up, files can be dropped on the page.
- Events (`App/EventsPage.cs`, new, was Automation): each task as a redstone line, what still runs today, a form for new ones.
- Connect: this PC in the middle with pipes to everything that connects. Address, Discord and server list look open in small windows.
- Settings: two columns, search, each change is saved at once. A banner says when a restart is needed.
- Phone panel's web page: new colours and font.
- `Core/Monitoring.cs`: reads the time of a log line.

## Fixed on the way
- Settings missing from server.properties showed as off even when Minecraft's default is on (PvP, online mode, structures, the Nether).
- Deleting a backup that is in use shows a message instead of an error window.

## Fixed after Hosps tried test 2 (Minecraft 26.4.1)
- Joins and leaves were missed: 26.4 writes "System chat: " in front of them.
- The map didn't draw: 26.4 saves chunks with new names (`status`, block palettes as plain names). It is now centred on the spawn point.
- New: someone the whitelist keeps out shows under "Wants to join" on Players, with Let in, and on Today.

## Stage 1: frame
- Minecraftia font, page colours, own title bar, server menu, nine tabs, scenery, sounds, command bar, Today page.
- Memory, Java, arguments and auto-restart moved to Settings; Discord to Connect; phone panel and app updates to Settings; restart, force stop, change version, open folder and remove to the menu under the server name.

## Different from the plan
- Text uses smooth edges. Hard edges broke up the letters at the 12 px size.

## Not done yet
- Hub world: the server menu, Today, Connect and creating a server may change once its design is ready.
- Banners and a few other items the game draws in code show their name instead of a picture.
- Pictures come from the newest installed Minecraft, not from the server's version.
- Parts of the design for features the app doesn't have yet (command buttons, web map, Bedrock, gaming mode, sleep when empty, inventory restore, event blocks) come with those features.
