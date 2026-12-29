# Test report: tray, notifications, gaming mode (v0.9.0)

`dotnet test`: 81 passed, 0 failed (on Linux). The win-x64 build publishes at 21.8 MB.

Tried with a trimmed Linux build and a fake server:
- yes: `--tray` starts with no window; opening the app again shows it
- yes: closing with a server running hides the window and the server stays up
- yes: closing with nothing running exits
- yes: the gaming mode switch lowers the running server's priority

Not tested: everything that only exists on Windows.

## Try on your PC, with a new test server
1. Start it, close the window. Is there an icon by the clock (maybe under the ^ arrow), and can you still join?
2. Did a "Still running" pop-up appear? Join while the window is closed: is there a "joined" pop-up?
3. Click the icon, then try Open and Quit from its right-click menu.
4. Turn on Start with Windows, restart the PC, check the icon is there with no window.
5. Turn on gaming mode. In Task Manager > Details, is java.exe's priority "Below normal"?
6. With a server running, restart Windows. Did the world save (no rollback when you next start)?
