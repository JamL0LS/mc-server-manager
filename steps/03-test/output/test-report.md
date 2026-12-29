# Test report: stage 2
`dotnet test`: 71 passed, 0 failed (8 new).

The join, whitelist and map fixes were run against a copy of the log and world of a real 26.4.1 test server.

Looked at in screenshots: the nine pages at 1280x800, 820x560 and 1920x1080 with a stand-in running server, all pages with a stopped one, the world map with made-up land, and the pop-up windows except the phone panel's setup window. The phone panel's web page was looked at in a browser, without servers in it.

Tried by script: loading every page repeatedly, saving settings (the other lines in server.properties stay), switching a mod off, adding events and switching one off.

## Not tested
- A real server: player switches, kick, private message, backups and bringing one back.
- Modrinth, version lists and player faces, which can't be reached from the build machine.
- Dropping files on the Mods page.

## Try on the PC (use a new test server)
1. World: start and stop a new server once. Does the map draw?
2. World: back up, then stop the server and use that backup.
3. Players: join, then use the operator switch and send yourself a message.
4. Mods: drop a .jar on the page and switch it off and on.
5. Events: add a message for a minute from now.
6. Settings: change the memory and difficulty. Does the restart banner show?
