# Test report: version 0.9.0

`dotnet test`: 91 passed, 0 failed. `dotnet build src/ServerManager.App`: 0 errors.
Each window was drawn headlessly on Linux and looked at.

Not tested: a real Minecraft server or world, Windows, a game client downloading a pack,
/forceload and /worldborder answers on 26.4.

## Try on a PC, with a new test server
1. Join, pick up items, back up, die in lava, leave. Players > your name > From a backup. Join again: items are back.
2. Build something, back up, break it. Stop the server. World > Roll back an area, drag over it, roll back. Start: it is back.
3. Start the server. World > Make land early, 500 blocks (turn pausing off first and restart). It should reach 100%.
4. World > World border, width 200, Set. Walk to it. Then Remove the border.
5. Connect > Add a pack, pick a resource pack, restart, join: the game offers it. Press Yes if Windows asks about the firewall.
6. Friends elsewhere: forward port 8765 on the router, or the pack fails for them.
