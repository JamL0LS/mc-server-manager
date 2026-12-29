# Changes (version 0.8.1)

- World page has a new "Disk space" button: sizes of worlds, backups, logs, mods and the rest.
- Keep the newest 5, 10 (default), 20, 50 or all automatic backups, counted per kind. Manual and reset backups are never deleted.
- "Clear old logs" deletes zipped logs and all crash reports but the newest.
- "Trim the world" removes chunks where players spent under 1, 5 or 15 minutes. It previews first, needs a stopped server, and makes a "before-trim" backup.
- Trim keeps: unreadable chunks, chunks with no time recorded, 2 chunks around every used chunk, 16 chunks around spawn and 0,0.
- A server can't be started while a backup, trim or restore is running.

Files: as in plan-v2.md. Differs from the plan: nothing.
