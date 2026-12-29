# Changes: review of the combined build (v0.9.4)

On top of PR 12. Found by reading the code; none of it has run on Windows or real Minecraft.

- Closing the window: a comment had swallowed `e.Cancel = true; return;`, so the tray did not work and the app asked about "0 servers" when none ran.
- Closing, quitting and updating now wait for a trim, restore or backup to finish.
- A planned backup is skipped while another job runs (it used to clear the busy mark, so a server could start mid-job).
- Started with Windows (tray), shared resource packs are now served.
- Restoring a backup keeps the server's one-address port settings, and refuses while a server started elsewhere holds the world.
- Chat text can no longer fake a join, leave, portal or !hub line. A stranger can't change where a player who is online gets sent.
- Old automatic backups are all kept until a number is picked in Disk space (the default was 10, which deleted older ones on the first run after updating).
- Trim leaves the animals and job sites of a damaged region file alone.

Version set to 0.9.4.
