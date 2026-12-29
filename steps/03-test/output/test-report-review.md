# Test report: review fixes (v0.9.4)

`dotnet test`: 139 passed, 0 failed (Linux). Not tested: Windows, real Minecraft, the window and tray behaviour (no test covers the app project).

## Try on your PC
Do the list in test-report-all.md and test-report-hub.md with this build. Also:
1. Close the window with nothing running: the app exits without a question.
2. Close it with a server running: it goes to the tray, and you can still join. Quit from the tray stops the server.
3. During a backup, try to quit: it asks you to wait.
