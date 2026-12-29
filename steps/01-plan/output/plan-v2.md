# Plan: backup cleanup, disk space view, world trimming

Goal: stop a server folder filling the drive, without losing anything that can't be brought back.

## Files
- Core: `Models.cs` (KeepBackups), `Updater.cs` (Backups.Prune), new `DiskSpace.cs` and `Trim.cs`
- App: new `DiskWindow.cs`; one button in `WorldsTab.cs`; `ViewModels.cs` (prune after a backup, no start while a job runs); `EventsPage.cs` text
- Tests: new `TrimTests.cs`

## Could break for existing servers
- Old "before update" and "before restore" backups past the newest 10 are now deleted too.
- Trimming removes land. A full backup comes first and is checked before anything changes.

## Check
- Do manual and reset backups survive cleanup?
- Does restoring the before-trim backup give back the same region files?
- Are used, nearby, spawn and unreadable chunks kept?

## Left out
Deleting single worlds, automatic trimming on a schedule, reading claim or force-load data.
