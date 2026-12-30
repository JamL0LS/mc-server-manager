# Hub portals (0.9.14)

155+ Core tests pass. A headless run of the app (fake hub and server) sends a player through the door, both with and without a recorded join.
The new console commands were accepted by a real Paper 26.4.1 hub.

Not seen in game yet. Try on a PC:
1. Open the new build, press Publish on the Hub page, restart the hub.
2. Join the address. Portals face the middle, sparkle in their colours, outline glows, hum is quiet.
3. Walk in. You land on the server; the hub console says "Sending ... to ...". Chat shows nothing.
4. The floating text beside the portal is on two lines and not behind it.

The first failure's cause was not found: the app skipped the send silently. It now falls back to the hub's address and writes why in the hub console.
