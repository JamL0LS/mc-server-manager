# Plan: hub versions two and three

From the design (ideas 53, 54, 55, 59, 60, 61), on top of the first hub (PR 12).

1. Wires: a hub button or "N players waiting" starts, stops or opens. Core/HubExtras.cs.
2. Locks: whitelist, hours, key item. Guard the portal only.
3. Drag a player head onto a portal.
4. Parkour, boat race, target practice with best times. Stage countdown. Trophy statues. Core/HubWorld.cs.

Kept in their own files and a separate hub-extras.json, so each can be changed or removed.
Check: tests for rules, spoofing, datapack; on a PC with a new test server only.
