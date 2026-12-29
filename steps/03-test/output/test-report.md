# Test report: stage 1
`dotnet test`: 63 passed, 0 failed (5 new). The trimmed release build starts on Linux without errors.

Looked at in screenshots: the nine pages at 1280x800, and most of them at 820x560, 960x620 and 1920x1080, with a running, a stopped and no server; the server and sound menus; New server, Import and Remove windows; the tab animation. The running server was a stand-in.

## Plan checks
| Check | Result |
|---|---|
| Every v0.7.8 feature works from its new page | Labels and menu items compared with v0.7.8 and all found; not clicked through |
| Existing server list opens unchanged | Not tested on a real list; its format did not change |
| Minecraft textures, drawn fallback, setting | Stage 3 |
| Text readable at the smallest window size (820x560) | Yes for the pages looked at (Console, Mods, Connect, Settings); lists scroll |
| No Mojang files in the project or .exe | Yes |

## Try on the PC (use a new test server)
1. Open the app and click through all nine tabs. Do they blend smoothly?
2. Do you hear the sounds, and does each volume level sound right?
3. Drag, resize, maximise and minimise the window.
4. Make a new server, start it, send `say hello` from the bottom bar, then stop it.
5. In Settings, change the memory and restart the app. Is it remembered?
