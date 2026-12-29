# Changes: version 0.9.9, resource packs need no extra port

- A pack Modrinth has (matched by SHA-1) is downloaded from Modrinth: nothing to forward, the app needn't be open.
- Any other pack is sent through the front door on 25565. A server that isn't on One address is asked about once and put on it.
- Port 8765 and its listener are gone. Turning One address off asks before it stops handing out the pack.
- Files: Core/PackHost, FrontDoor, WebPanel, AppPaths; App/WorldTools, HubHost, ViewModels, DoorWindow, ShareTab.
