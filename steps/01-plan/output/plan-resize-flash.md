# Stop the screens flashing on window resize

Goal: resizing the window no longer flashes a page.

- `src/ServerManager.App/Game.cs`: the background fades in only on a page change (or a changed setting), not after a resize. The creatures stay drawn while the land is rebuilt for the new width.
- `ServerManager.App.csproj`: version 0.9.13.

Could break: the fade on a page change or a background setting change.
Check: resize the window on each page. Does anything flash or blink? Do pages still fade when switching?
Left out: the hub page's look and scroll bar (another change).
