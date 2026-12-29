# Test report: force stop (v0.9.7)
`dotnet test`: 145 passed, 0 failed.

Not tested: the buttons on screen, and a real Minecraft server.

Try on a PC, with a new test server:
1. Start it and click "Cancel start" straight away. It should stop at once and stay off.
2. Start it, wait until it runs, click Stop, then "Force stop". It should ask first.
3. Server menu > "Force stop (no save)". It should ask first.
