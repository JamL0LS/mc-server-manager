# Test report, Paper and Bedrock

`dotnet test`: 84 passed, 0 failed. `dotnet build src/ServerManager.App`: 0 errors.
Screens were drawn headlessly with the built-in look.

## Not tested
This cloud machine can't reach PaperMC, Modrinth or GeyserMC, so nothing was downloaded or started.
The download code follows their published answers. The Plugins scene with Minecraft's own textures was not drawn.

## Try on a PC, with a new test server
1. New server > Paper. Does it download, start and show "Done"?
2. Plugins > Browse Modrinth. Install Chunky. After a restart, is it on?
3. Join from Java. Do Players and Today show you?
4. Stop. Connect > Set up Bedrock. Start. Join from a phone on the same Wi-Fi, port 19132.
5. With the whitelist on, try to join from the phone, then press Let in.
6. With Minecraft textures on, open Plugins. Does the trial chamber look right?
