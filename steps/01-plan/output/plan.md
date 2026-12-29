# New app design: build plan

Dec 29, 2026 · @Hosps

The “Animated” design becomes the real app, with the nine biome pages, Minecraftia, movement and sounds. It uses Minecraft’s own textures when the game is on the PC, and the design’s drawn ones when it isn’t.

## What changes and what doesn’t

Everything today’s app can do stays, moved into the nine pages. New in this build:

- The new look on every page and every pop-up window
- A Today page
- Minecraft textures, with a setting to switch
- Full player skins and real mod icons
- A view of what each player is carrying

Your servers, worlds, backups and saved server list are not touched. The project stays public, and no Minecraft textures go into it or into the .exe.

The design also shows features the app doesn’t have yet. Those parts are left out until the feature is built, so no button does nothing.

## Where everything goes

The server name at the top left opens your server list, with New server, Modpack and Import. The command bar at the bottom works from every page.

| Page | Biome | In this build | Waits for its feature |
| --- | --- | --- | --- |
| Today | Snowy plains | Plain sentences on who is playing, lag, crashes, the next scheduled task and app updates, plus buttons for what needs you | Join requests, events |
| Console | Deep dark | Live console, old logs, crash finder, tick, CPU and memory bars | Your own command buttons |
| Lag finder | Nether | Tick time graph and the lag warnings the app already gives | The boxes that show what causes the lag |
| Players | Cherry grove | Online players, skins, inventory (view only), message, kick, ban, operators, whitelist | Going back to an earlier inventory, join requests |
| World | Plains | Map preview, worlds, zip import and export, Nether and End reset, backups | Trim, border, build ahead, undo an area, markers |
| Mods | The End | Mods, Modrinth browser, datapacks, mod settings files, changing Minecraft version | Paper plugins |
| Events | Redstone cave | Scheduled tasks, drawn as redstone lines | Conditions, dragged blocks, the 20 ready events |
| Connect | Ocean | Address, invite, outside check, router port, server icon and description, Discord messages, resource pack link | Bedrock, web map, two-way Discord chat |
| Settings | Badlands | Server settings, memory, Java, Calcite options, phone panel, app updates, textures, sounds | Start with Windows, notifications, gaming mode, sleep when empty |

Vanilla and Calcite servers can’t run mods, so their Mods page shows only datapacks.

## Textures

Settings gets a **Textures** choice: *Minecraft’s* or *The app’s own*. Until you pick one, the app uses Minecraft’s if it finds the game, and its own if it doesn’t. Switching applies right away.

- **Finding the game:** the app looks in the usual `.minecraft` folder and in Prism Launcher’s folder for an installed version. It prefers the version your server runs, then the newest one. If your launcher keeps the game elsewhere, a *Choose folder* button points the app to it.
- **Reading it:** textures are read straight from your installed game and only kept in memory. Nothing is downloaded or copied.
- **What changes:** the ground and block decorations on each page, the small block pictures on the tabs, and items in inventories. Trees, cacti and coral keep the design’s shapes, built from the real block textures.

| Picture | Where it comes from | If it can’t be found |
| --- | --- | --- |
| Blocks and scenery | Your installed Minecraft | The design’s drawn textures |
| Minecraft items | Your installed Minecraft | The app’s drawing, or a plain tile with the item’s name |
| Items from mods | The mod files on your server | A plain tile with the item’s name |
| Mod icons | The mod’s own file, then Modrinth | A plain block icon |
| Player skins | The player’s UUID from the server, then their current skin from Mojang’s profile service | A default figure |

Skins, mod icons and mod items stay real with both choices. The design has drawings for only about a dozen items, so with *The app’s own* most items show as named tiles.

Some items, such as chests, beds and shields, are 3D models in the game with no flat picture. They get a simple drawing at first.

## Font, movement and sound

- **Font:** Minecraftia for all text, built into the app, at the sizes the design uses. It covers Latin, Greek and Cyrillic letters. Other scripts and emoji fall back to a normal Windows font. Andrew Tyler is credited in Settings and in the project’s README, as the font’s licence asks.
- **Movement:** the same timing as the design. Tabs blend from one biome to the next, menus grow out of their button, and most moves take under 0.3 seconds. A new click never waits for an old movement. If animations are off in Windows, the app keeps still too.
- **Sound:** the design’s own sounds, one block material per biome, made by the app and not copied from the game. The volume button has Off, Quiet, Normal and Loud, and the app remembers your choice.
- **Window size:** the design is drawn at 1280 by 800. In a smaller window the tabs shrink to their block pictures and pages scroll. In a bigger one the scenery stretches out in whole blocks.

## Build order

Each stage ends with a test .exe for you to try. The public release comes only after stage 4, so nobody updates to a half-finished look.

1. **Frame:** font, tabs, the nine biomes, tab blending, sounds and command bar. Today’s pages sit inside it, so everything keeps working.
2. **Pages:** each page rebuilt to match the design, then the pop-up windows for new server, modpack, import and updates.
3. **Textures:** Minecraft’s textures and the setting, skins, mod icons and inventories.
4. **Finish:** compare every page with the design side by side, fix what differs, then release as v0.8.0.

The other features you picked come after this, each filling in its waiting part of the design.

## What could go wrong, and the checks

- **A feature gets lost in the move.** Every button and setting in v0.7.8 is listed first and ticked off on its new page.
- **Animations slow down a busy PC.** They stop when the window is minimised or hidden. A console with 5,000 lines must still scroll smoothly.
- **Inventories can be a few minutes old.** The server writes them to disk when it saves, so the page shows the time of the last save and has a *Save now* button.
- **Player files moved in Minecraft 26.1.** [Mojang moved them](https://www.minecraft.net/en-us/article/minecraft-26-1-snapshot-6) from `playerdata` to `players/data`, so the app reads both places. Items are also stored differently before and after 1.20.5, and both are tested.

Yes or no checks before the release:

- [ ] Does every v0.7.8 feature work from its new page?
- [ ] Does an existing server list open unchanged?
- [ ] With Minecraft installed, do its textures show without touching a setting?
- [ ] Without Minecraft, do the drawn textures show on every page?
- [ ] Does the setting switch both ways without a restart?
- [ ] Is all text readable, with nothing cut off, at the smallest window size?
- [ ] Are there no Mojang files in the project or the .exe?

The cloud computer I build on has no Minecraft, so I test with stand-in files. The real textures need a look on your PC in stage 3.

## Files to change

This part is for the build step. You can skip it.

| File in `src/` | New or changed | What happens |
| --- | --- | --- |
| `ServerManager.App/App.axaml` | Changed | Minecraftia, biome colours and control styles replace the coffee theme |
| `ServerManager.App/MainWindow.axaml` and `.axaml.cs` | Changed | New frame: title bar, tabs, server menu, command bar; hosts the nine pages |
| `ServerManager.App/Tabs.cs`, `WorldsTab.cs`, `ShareTab.cs`, `LogView.cs` | Changed | Existing tabs regrouped and restyled as pages |
| `ServerManager.App/ProjectCard.cs`, `PackWindows.cs`, `PhonePanel.cs` | Changed | Restyled; the image loader also reads pictures from files |
| `ServerManager.App/NewServerWindow.axaml`, `ImportWindow.axaml` | Changed | Restyled |
| `ServerManager.App/ViewModels.cs` | Changed | Facts for the Today sentences |
| `ServerManager.App/TodayPage.cs` | New | Today page |
| `ServerManager.App/Biomes.cs` | New | Colours, ground and scenery per page, tab blending |
| `ServerManager.App/Sounds.cs` | New | Port of the design’s `sound.js`, played through Windows with no added package |
| `ServerManager.App/Assets/Minecraftia-Regular.ttf` | New | Font, with its credit |
| `ServerManager.Core/AppPaths.cs` | Changed | Saves app settings: textures, game folder, volume |
| `ServerManager.Core/GameTextures.cs` | New | Finds the installed game, reads block and item textures from game and mod files |
| `ServerManager.Core/PlayerData.cs` | New | Reads health, position and inventory with the existing `Nbt` reader |
| `ServerManager.Core/ServerFiles.cs` | Changed | Mod info also returns the mod’s icon |
| `ServerManager.App/ServerManager.App.csproj` | Changed | Font asset, version 0.8.0 |

Tests for `GameTextures`, `PlayerData` and mod icons go in `tests/ServerManager.Tests/`. `README.md` gets the font credit.

## Added by Hosps after approval (2026-12-29)
- Stage 3: 3D blocks and items also work for mods, using the block models and textures inside the mod files. This replaces "a plain tile" for modded items, which stays only as the fallback.
- Stage 3: use only the modern vanilla textures, never the old programmer art ones. Chests, hoppers, repeaters and similar blocks use their real game models, not a flat icon.
- Mods and plugins are two separate tabs. The Mods tab holds no plugins; Plugins gets its own tab when Paper support is built.
