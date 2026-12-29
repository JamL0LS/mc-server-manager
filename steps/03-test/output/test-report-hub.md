# Test report: hub world (v0.9.2)

`dotnet test`: 96 passed, 0 failed. Hub page checked in headless screenshots on Linux, including a drag between spots and Publish.

## Not tested
Nothing was run against a real Minecraft server or client, or on Windows: the cloud machine can't download Paper, Modrinth files or Minecraft. The datapack commands, resource pack format, `/transfer`, ViaVersion, the pack download and the plaza drawn with Minecraft's blocks are all untried.

## To try on your PC (with new test servers only)
1. Open the app, press the house button, then **Create a hub**. Start it and accept the EULA.
2. Make a new test server, give it a portal, press **Publish**, restart the hub.
3. Join your address. Do you see the plaza, the swirling portal, its title and the text beside it?
4. Walk into the portal. Do you arrive on the test server? Type `!hub`. Do you come back?
5. Say no to the resource pack and rejoin: stained glass and plain text?
6. Stop the test server: portal goes dark. Turn on sleep when empty: walking in wakes it.
7. Join with an older Minecraft and walk in: are you told the version?
