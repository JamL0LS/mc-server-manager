using System.Text.RegularExpressions;

namespace ServerManager.Core;

/// <summary>Plain words and a suggested fix for the console errors people meet most.</summary>
public static partial class LogExplain
{
    static readonly (Regex Match, string Text)[] Known =
    [
        (Rx(@"FAILED TO BIND TO PORT|java\.net\.BindException"), "Something else is already using this server's port. Close the other server or program, or change the port in Settings."),
        (Rx(@"OutOfMemoryError"), "The server ran out of memory. Give it more memory in Settings."),
        (Rx(@"UnsupportedClassVersionError|requires running the server with Java \d+"), "This server needs a newer Java. Pick a newer Java version in Settings."),
        (Rx(@"You need to agree to the EULA"), "Minecraft's EULA hasn't been accepted. Press Start and accept it in the bar at the top."),
        (Rx(@"session\.lock|DirectoryLock\$LockException"), "The world is already open somewhere else. Stop the other copy of this server, then start again."),
        (Rx(@"No space left on device|not enough space on the disk"), "The disk is full. Free some space, for example by deleting old backups."),
        (Rx(@"AccessDeniedException"), "Windows wouldn't let the server use a file. Close anything that has the server folder open, then start again."),
        (Rx(@"region file .* (is )?(corrupt|truncated)|Failed to read chunk|Couldn't load chunk"), "Part of the world couldn't be read and may be damaged. If something is missing in game, restore a backup on the World page."),
        (Rx(@"Can't keep up!"), "The server fell behind for a moment. Now and then is fine. If it keeps happening, use Find the cause on the Lag page."),
        (Rx(@"A single server tick took|Considering it to be crashed"), "The server froze for so long that it shut itself down. Restart it, then use Find the cause on the Lag page."),
        (Rx(@"moved too quickly!|moved wrongly!"), "A player or vehicle moved faster than the server expected, usually because of lag. It's harmless unless it keeps happening."),
        (Rx(@"Flying is not enabled"), "A player was kicked for flying. If a mod or lag caused it, turn on Allow flight in Settings."),
        (Rx(@"Failed to verify username|Authentication servers are down|Couldn't verify username"), "Minecraft's sign-in check failed. Ask the player to restart their game. If everyone gets this, Mojang's service is down for now."),
        (Rx(@"lost connection: Timed out"), "The player's connection went quiet. It's usually their internet, or the server freezing."),
        (Rx(@"Outdated (client|server)|Incompatible client"), "That player's Minecraft version doesn't match the server. They need to switch to the server's version."),
        (Rx(@"not white-?listed on this server"), "Someone who isn't on the whitelist tried to join. You can let them in on the Players page."),
        (Rx(@"Incompatible mods? (found|set)"), "A mod is missing, or two mods don't work together. The lines below name them. Fix it on the Mods page."),
        (Rx(@"Mixin apply (for mod \S+ )?failed|MixinApplyError"), "A mod couldn't load into this version of the game. Update or remove the mod named here."),
        (Rx(@"(Couldn't|Failed to) (load|parse) (function|tag|data file|advancement|recipe|loot table)|Parsing error loading recipe"), "A datapack or mod has a file this version can't read. The rest still works. Update or remove the pack named here."),
        (Rx(@"RUNNING IN OFFLINE/INSECURE MODE"), "Online mode is off, so anyone can join under any name. Turn it on in Settings unless you meant to."),
        (Rx(@"Ambiguity between arguments"), "A harmless note about two commands that look alike. Nothing to fix."),
        (Rx(@"Unknown or incomplete command"), "The server doesn't know that command. Check the spelling, or it may need a mod or a newer version."),
        (Rx(@"UnknownHostException"), "The server couldn't reach a website. Check the internet connection."),
    ];

    static Regex Rx(string pattern) => new(pattern, RegexOptions.IgnoreCase);

    /// <summary>What a console line means, or null. Chat is never explained: players can type anything.</summary>
    public static string? Explain(string line) =>
        line.StartsWith("> ") || ChatRx().IsMatch(line) ? null : Known.FirstOrDefault(k => k.Match.IsMatch(line)).Text;

    [GeneratedRegex(@"\]: (System chat: |\w+ chat: )?(\[Not Secure\] )?[<\[]")] private static partial Regex ChatRx();
}
