# Hub wires, locks, games, stage and trophy hall (v0.9.4)

- **Wires**: drag Button or Players waiting onto a portal. Start, stop (only when empty) or open the portal. A button holds it open 5 minutes.
- **Locks**: whitelisted players, open hours, key item (Give key). Portal only, not the server's address.
- **Drag a player**: heads stand by the spawn point in the app. Dropping one skips the lock.
- **Games**: parkour, boat race, target practice (5 hits), best times on a floating board.
- **Event stage**: floating countdown to the next scheduled event.
- **Trophy hall**: statues of the 3 longest-playing people on each server with a portal (1.21.9+).
- **Fix**: typing `]: [Name] mcsm:portal:3` in chat could move another player. Only the start of a line counts now.

New: Core/HubExtras.cs, Core/HubWorld.cs, App/HubExtrasHost.cs, App/HubPieces.cs, tests/HubExtrasTests.cs.

## Left out
- Custom games, a built stage, a countdown bossbar. Heads don't follow real positions.
