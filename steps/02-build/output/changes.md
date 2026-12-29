# Changes: new design, stage 1 of 4 (the frame)
Version: 0.7.8 to 0.8.0. Test builds are published as 0.7.9 (`-p:Version=0.7.9`), so the app still offers the real 0.8.0 later.

## Changed files
- `App/App.axaml(.cs)`: Minecraftia and the page colours replace the coffee theme.
- `App/MainWindow.axaml(.cs)`: own title bar, server menu, nine tabs, sound menu, scenery, command bar.
- `App/Biomes.cs`, `Motion.cs`, `Sounds.cs`, `Pages.cs`, `TodayPage.cs`: new.
- `App/Assets/Minecraftia-Regular.ttf`: new, letters moved down onto the baseline.
- `App/Tabs.cs`, `WorldsTab.cs`, `ShareTab.cs`, `LogView.cs`, `ProjectCard.cs`, `PackWindows.cs`, `PhonePanel.cs`, `NewServerWindow`, `ImportWindow`: colours from the page, regrouped.
- `App/ViewModels.cs`: facts for the Today sentences.
- `Core/AppPaths.cs` (saved volume), `Models.cs` (`NextRun`), `Monitoring.cs` (`Message`).
- `README.md`: font credit.

## Moved
- Memory, Java, arguments and auto-restart: from the console to Settings.
- Discord messages: from Automation to Connect.
- Phone panel and app updates: from the sidebar to Settings.
- Restart, force stop, change version, open folder, remove: in the menu under the server name.

## Different from the plan
- Text uses smooth edges. Hard edges broke up the letters at the 12 px size.

## Not done yet
- Stage 2: pages rebuilt to the design, pop-up windows, the phone panel's own web page (still coffee coloured).
- Stage 3: Minecraft textures and their setting, skins, mod icons, inventories.
- Stage 4: side by side comparison and release.
- Richer scenery, once the design for it is ready.
