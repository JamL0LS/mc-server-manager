# Events, Discord chat link and command buttons

Goal: run ready-made events on a server, pass chat to and from Discord, and send favourite commands with one click.

- Core/PartyEvents.cs (new): 20 events as console commands, and the runner.
- Core/DiscordChat.cs (new): read and post a channel with the user's own bot.
- App: EventsPage (presets, planning), Pages (buttons on Console), ShareTab (bot setup), ViewModels (runner, chat).
- Could break: existing webhook notices and planned tasks. Both keep their settings; chat is off until set up.
- Left out: custom event builder, slash commands in Discord.
