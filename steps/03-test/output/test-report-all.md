# Test report: everything combined (v0.9.0)

`dotnet test`: 130 passed, 0 failed (Linux). win-x64 publish works. Pages looked at headless on Linux.
The fixes in changes-all.md are not covered by tests, except the 3D map one.

Not tested: Windows, real Minecraft servers or clients, downloads (Paper, Modrinth, Geyser, BlueMap), a real Discord bot.

Test build: MCServerManager-v0.9.0-all-test1.exe (calls itself 0.8.9, so the real 0.9.0 is still offered as an update).

## Try on your PC, most important first
Before you start: quit the old app (also from the tray). Copy the folder %LOCALAPPDATA%\MCServerManager
somewhere safe. After you add a Paper server, v0.8.0 can't read the server list.
Use new test servers only.

1. Your server list and old pages still work. Make a new Vanilla server, start, join, stop.
2. Backups and undo (these change world files): World > Disk space > trim, join, then restore the "Before a trim" backup.
3. Players > From a backup: give yourself items back. World > Roll back an area.
4. Close the window with a server running: it stays by the clock and you can still join.
5. Connect > One address: join a sleeping server, leave it empty, check it sleeps and wakes. Do it with the window closed too.
6. Make a Paper server with crossplay. Join from Java, and from a phone or console if you have one.
7. World > 3D (asks you to accept Mojang's EULA). Does the map show, including the Nether?
8. Events: run one short event. Console: try the buttons. Lag finder > Find the cause.
9. Optional: Discord bot, resource pack sharing, gaming mode, Start with Windows.
