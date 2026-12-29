# Test report: one address, sleep and wake

`dotnet test`: 90 passed, 0 failed.
In the real app (headless) with a stand-in Calcite server: turn on, server list while asleep, wake on join,
join through, sleep after 1 empty minute, wake again, Stop keeps it off.

Not tested: real Minecraft servers or clients, Windows, `/transfer`, whether Calcite honours `server-ip`.

## Try on the PC (new servers only)
1. Quit any other copy of the app. Make new Vanilla, Fabric, NeoForge and Calcite servers named
   vanilla, fabric, neoforge, calcite. Accept the EULA on each.
2. Connect page > One address > Set up: tick the first and third boxes on each; the second on vanilla only.
   Allow the app if Windows Firewall asks.
3. In Minecraft, add `localhost`. The list should say "Asleep". Join, wait a minute, join again.
4. Add `fabric.127.0.0.1.nip.io` and do the same (NeoForge and Calcite too, with their names).
5. Start two of them. In one's console type `transfer fabric.127.0.0.1.nip.io 25565 YourName`.
6. Leave a server empty for 10 minutes: it should go to sleep.
7. Turn One address off: the server joins on its old port again.
