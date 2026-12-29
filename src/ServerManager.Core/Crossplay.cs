using System.Text.RegularExpressions;

namespace ServerManager.Core;

/// <summary>Lets Bedrock players (phones, consoles) join a Paper server: Geyser translates, Floodgate signs them in.</summary>
public static partial class Crossplay
{
    const string Api = "https://download.geysermc.org/v2/projects";
    static readonly (string Project, string Jar)[] Plugins = [("geyser", "Geyser-Spigot.jar"), ("floodgate", "floodgate-spigot.jar")];

    static string Config(ServerEntry e) => Path.Combine(Content.PluginsDir(e), "Geyser-Spigot", "config.yml");

    public static bool IsSetUp(ServerEntry e) => Plugins.All(p => File.Exists(Path.Combine(Content.PluginsDir(e), p.Jar)));

    /// <summary>Downloads (or updates) the plugins. The server has to be stopped, or restarted afterwards.</summary>
    public static async Task Setup(ServerEntry e, IProgress<string> status, IProgress<double> pct, Action<string> log)
    {
        var dir = Content.PluginsDir(e);
        foreach (var (project, jar) in Plugins)
        {
            status.Report($"Downloading {jar}...");
            var build = $"{Api}/{project}/versions/latest/builds/latest";
            var sha256 = (string)(await Http.GetJson(build))["downloads"]!["spigot"]!["sha256"]!;
            await Http.Download($"{build}/downloads/spigot", Path.Combine(dir, jar), pct, sha256);
        }
        // Geyser speaks as the newest Minecraft; ViaVersion lets that reach a server that is a little behind.
        status.Report("Adding ViaVersion...");
        try { await Modrinth.InstallWithDeps(dir, "viaversion", "paper", e.McVersion, await Modrinth.InstalledProjects(dir), log); }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        { log($"Couldn't add ViaVersion ({ex.Message}). Bedrock players may need it if this server isn't on the newest Minecraft."); }
        UseFloodgate(e);
        e.Crossplay = true;
        status.Report("Done");
    }

    /// <summary>Makes Geyser sign Bedrock players in with Floodgate. False if there's nothing to change (it writes its settings on its first start).</summary>
    public static bool UseFloodgate(ServerEntry e)
    {
        var file = Config(e);
        if (!File.Exists(file)) return false;
        var text = File.ReadAllText(file);
        var fixedText = OnlineAuth().Replace(text, "${1}floodgate");
        if (fixedText == text) return false;
        File.WriteAllText(file, fixedText);
        return true;
    }

    /// <summary>The UDP port Bedrock players connect to.</summary>
    // shortcut: every server gets Geyser's default 19132, so two Bedrock servers can't run at once unless one is edited.
    public static int Port(ServerEntry e) =>
        File.Exists(Config(e)) && BedrockPort().Match(File.ReadAllText(Config(e))) is { Success: true } m ? int.Parse(m.Groups[1].Value) : 19132;

    [GeneratedRegex(@"(?m)^([ \t]+auth-type:[ \t]*)online\b")] private static partial Regex OnlineAuth();
    [GeneratedRegex(@"(?m)^bedrock:[ \t]*\r?\n(?:(?:[ \t]+.*|[ \t]*#.*|)\r?\n)*?[ \t]+port:[ \t]*(\d+)")] private static partial Regex BedrockPort();
}
