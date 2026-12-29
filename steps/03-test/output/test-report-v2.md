# Test report (0.8.1)

`dotnet test`: 81 passed, 0 failed. `dotnet build src/ServerManager.App`: 0 warnings.
Checks: manual and reset backups survive (yes), restore gives back the same region files (yes), used/nearby/spawn/unreadable chunks kept (yes).
The window and a full trim were run headless on a made-up world.

Not tested: Windows, a world made by Minecraft itself, the running-server lock check.
`InhabitedTime` is the name the Minecraft wiki gives; if 26.4 names it otherwise, trim finds nothing to remove.

## Try on a PC, with a new test server
1. Start it, join, walk far out in one direction, stay a few minutes by your house, stop.
2. World > Disk space > Check what would go. It should offer some chunks.
3. Trim it, start, join: your house is unchanged and far land is fresh.
4. Stop, then World > Use on the "Before a trim" backup: the old far land is back.
