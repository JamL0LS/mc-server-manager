# Resize flash, v0.9.13

Cause: after a resize the background (Blurred or Scenery) was drawn again and faded in from nothing, over the previously open page's background.

- `src/ServerManager.App/Game.cs`: `Backdrop.Draw` only fades when a page change or setting change asked for it. `Land3D` keeps the creatures on screen across a rebuild.
- `src/ServerManager.App/ServerManager.App.csproj`: 0.9.13.
