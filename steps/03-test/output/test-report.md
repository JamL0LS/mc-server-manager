# Test report: stage 4 (v0.8.0)
`dotnet test`: 78 passed, 0 failed.

Every page was compared with the design in screenshots, at 1280x800 and the smallest size (820x560), and without Minecraft at 1280x800. The release build (trimmed and precompiled, as the Release workflow makes it) was started on Linux with an existing server list: the list opened unchanged and the game's textures showed without touching a setting. No Mojang file is in the repo.

Hosps tried test 3 and test 4 on the PC: both work.

# Test report: stage 3
`dotnet test`: 78 passed, 0 failed (7 new: modded models and items, moving textures, old and new inventories, skin addresses, mod icons, finding the game).

Looked at in screenshots: all nine pages with 26.4.1, plus some with 1.21.1 and without the game, in several window sizes and all four backgrounds. The trimmed build was started on Linux with a Prism folder: it found the game and drew Today.

Memory settles near 480 MB with every page opened (170 MB with built-in textures). With drawing by the processor instead of the graphics card, a page takes most of one core; it draws a third as often while another window is in use, and not at all when minimised.

## Not tested in stage 3
- Real skins and Modrinth icons, which can't be reached from the build machine.
- A real mod's .jar, only made-up ones.
- Speed on a real Windows PC.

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
