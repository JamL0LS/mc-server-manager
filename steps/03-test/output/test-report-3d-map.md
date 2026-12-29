# Test report: 3D map

`dotnet test`: 79 passed, 0 failed. Trimmed win-x64 publish: no warnings, 21.8 MB.
The "Turn on the 3D map" card was checked in a headless screenshot.

Not tested (the build machine can't download BlueMap and has no Windows):
- BlueMap starting with the app's settings, on Minecraft 26.4.1 (BlueMap lists 26.4)
- the download link for the BlueMap jar
- the map showing inside the app (WebView2)
- Nether and End maps, mods

Try on a PC, with a test server:
1. World page > 3D > Turn on the 3D map. Wait a few minutes.
2. The map appears between the panels; drag to look around.
3. Switch tabs and back. The map stays and no window is left floating.
4. Flat map, then 3D again.
5. Close the app. No `java.exe` stays in Task Manager.
