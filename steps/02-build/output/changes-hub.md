# Hub world, first version (v0.9.2)

- **Hub page** (house button, opens with the app once a hub exists): Create a hub; drag servers onto 8 spots; drag portals between spots; title, colours, title picture; Publish; Previous layout (10 kept).
- **Hub server**: Paper with ViaVersion, ViaBackwards and ViaRewind, flat world with a stone plaza, default on the one address.
- **In the game**: a datapack makes floating portals, titles and text beside them; walking in sends the player with `/transfer`; `!hub` brings them back. Portals go dark when asleep or off, grey and cracked after a crash.
- **Pictures**: a resource pack drawn by the app (no Mojang files), served on port 25565. Without it players see stained glass and plain text.
- **Setup helper**: a player with the wrong version is told which one, and gets a link to a .mrpack of the server's Modrinth mods.

New files: Core/Hub.cs, Core/HubArt.cs, App/HubHost.cs, App/HubPage.cs, tests/HubTests.cs.

## Left out
- Hub versions two and three (wires, locks, sending players, games, stage, trophies).
- Reading your own hub's blocks into the view; finding a modpack's own title picture.
- The "Give it a portal" tick box and moving Connect's address parts to the Hub page.
- Sending a refused modded player to their server by itself.
