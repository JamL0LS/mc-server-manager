# Test report: .msi installer
`dotnet test`: 153 passed, 0 failed. The .msi is built, installed and removed by the Installer workflow on the pull request.

Not tested on a real PC. To try:
1. Quit the app from the tray, then double-click MCServerManager.msi. The app should open with your servers.
2. Start menu has "MC Server Manager".
3. If "Start with Windows" was on, restart the PC: the installed copy starts.
4. After the next release, Settings > App updates should update the installed copy.
