# Test report: lag finder and plain-English console
`dotnet test`: 87 passed, 0 failed. Both pages checked in headless screenshots.

Not tested: a real `/perf` file (the cloud can't download Minecraft), so the section names in `LagProfile.cs` are unconfirmed on 26.4.1. The console messages were not checked against every current log wording. Nothing ran on Windows.

To try on a PC, with a new test server:
1. Start it, join, open Lag finder, press "Find the cause". A cause should appear after about 15 seconds.
2. Press the fix button if one shows, restart, and check the value on Settings.
3. Start a second copy on the same port and read the console: the port error should have an explanation under it.
If step 1 fails, keep the newest zip in the server's `debug/profiling` folder.
