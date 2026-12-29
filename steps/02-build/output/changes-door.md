# v0.9.1: one address, sleep when empty, wake on join

Built on the Paper branch (PR 5). Design: "One address for all servers".

- `Core/FrontDoor.cs`: listener on 25565, routing rules, safety limits, IP bans, idle clock.
- `App/DoorWindow.cs` and a "One address" card on Connect. Off for every server until turned on.
- Turning it on (server stopped) sets a private `server-port`, `server-ip=127.0.0.1`, `accepts-transfers=true`; turning it off or removing the server puts the old values back.
- Address shared in invites, outside check and router buttons is 25565 for servers on it.

## Differs from the design
- No hub yet: people who type just the address land on the server marked for that; `name.address` picks another.
- A join on a sleeping server is turned away with "waking up", since there is no hub to wait in.
- `DoorRules.Pick` is where the hub's rules (picked portal, refused player) go.
