using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ServerManager.Core;

public enum LogLevel { Info, Warn, Error, Chat, Manager }

public record LogLine(string Text, LogLevel Level);

public static partial class LogParse
{
    public static LogLevel Classify(string line)
    {
        if (line.StartsWith("[Manager]") || line.StartsWith("> ")) return LogLevel.Manager;
        if (ErrorRx().IsMatch(line) || line.StartsWith("\tat ") || line.StartsWith("Caused by:")) return LogLevel.Error;
        if (WarnRx().IsMatch(line)) return LogLevel.Warn;
        if (ChatRx().IsMatch(line) || line.Contains(" joined the game") || line.Contains(" left the game")) return LogLevel.Chat;
        return LogLevel.Info;
    }

    /// <summary>Who said what, if the line is a player's chat.</summary>
    public static (string Name, string Text)? Chat(string line) =>
        SaidRx().Match(line) is { Success: true } m ? (m.Groups[1].Value, m.Groups[2].Value) : null;

    /// <summary>Player name if the line is a join ("Steve joined the game"), else null.</summary>
    public static string? Joined(string line) => JoinRx().Match(line) is { Success: true } m ? m.Groups[1].Value : null;
    public static string? Left(string line) => LeftRx().Match(line) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>Player name if the line says the whitelist kept someone out, else null.</summary>
    public static string? Refused(string line) => RefusedRx().Match(line) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>MSPT from /tick query's "Average time per tick: 3.2ms" line.</summary>
    public static double? Mspt(string line) =>
        MsptRx().Match(line) is { Success: true } m && double.TryParse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>Lines printed by our own /tick query polling, hidden from the console.</summary>
    public static bool IsTickQueryOutput(string line) =>
        line.Contains("Average time per tick") || line.Contains("Target tick rate") || line.Contains("Percentiles:")
        || line.Contains("The game is running normally") || line.Contains("Game is running normally");

    /// <summary>The time a line starts with, like 12:00:01, or "".</summary>
    public static string Time(string line) => TimeRx().Match(line).Groups[1].Value;

    /// <summary>A console line without its time and thread, e.g. "[12:00:01] [Server thread/INFO]: Steve joined the game" to "Steve joined the game".</summary>
    public static string Message(string line) => PrefixRx().Replace(line, "");

    public static bool IsCantKeepUp(string line) => line.Contains("Can't keep up!");

    /// <summary>Reads a log file, including old .log.gz ones.</summary>
    public static List<string> ReadLogFile(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using Stream s = path.EndsWith(".gz") ? new GZipStream(fs, CompressionMode.Decompress) : fs;
        using var r = new StreamReader(s);
        var lines = new List<string>();
        while (r.ReadLine() is { } l) lines.Add(l);
        return lines;
    }

    [GeneratedRegex(@"\b(ERROR|FATAL|SEVERE)\b|Exception\b|Crash")] private static partial Regex ErrorRx();
    [GeneratedRegex(@"^(\[[^\]]*\] ?)+:? ?(System chat: )?")] private static partial Regex PrefixRx();
    [GeneratedRegex(@"^\[[^\]]*?(\d\d:\d\d:\d\d)[^\]]*\]")] private static partial Regex TimeRx();
    [GeneratedRegex(@"\bWARN(ING)?\b")] private static partial Regex WarnRx();
    [GeneratedRegex(@"\]: (\w+ chat: )?(\[Not Secure\] )?<[^>]+> ")] private static partial Regex ChatRx();
    [GeneratedRegex(@"^(?:\[[^\]]*\] ?)+: (?:\w+ chat: )?(?:\[Not Secure\] )?<([^>]+)> (.*)$")] private static partial Regex SaidRx();
    [GeneratedRegex(@"^(?:\[[^\]]*\] ?)+: (?:System chat: )?(\.?\w{2,16}) joined the game")] private static partial Regex JoinRx();
    [GeneratedRegex(@"^(?:\[[^\]]*\] ?)+: (?:System chat: )?(\.?\w{2,16}) left the game")] private static partial Regex LeftRx();
    // Before 1.20.2 the name sat inside "com.mojang.authlib.GameProfile@1a2b[id=...,name=Steve,...]".
    [GeneratedRegex(@"\]: Disconnecting (?:\S*GameProfile\S*\bname=)?(\.?\w{2,16})\b.*: You are not white-?listed on this server")] private static partial Regex RefusedRx();
    [GeneratedRegex(@"Average time per tick: ([\d.]+) ?ms")] private static partial Regex MsptRx();
}

public record CrashResult(string Summary, string? SuspectMod, string? File);

/// <summary>Reads crash reports and logs and guesses which mod caused a crash.</summary>
public static partial class CrashAnalyzer
{
    public static CrashResult Analyze(ServerEntry e, DateTime since)
    {
        var dir = Path.Combine(e.Folder, "crash-reports");
        var report = Directory.Exists(dir)
            ? Directory.GetFiles(dir, "*.txt").Select(f => new FileInfo(f)).Where(f => f.LastWriteTime >= since)
                .OrderByDescending(f => f.LastWriteTime).FirstOrDefault()
            : null;
        var log = Path.Combine(e.Folder, "logs", "latest.log");
        string text = report != null ? File.ReadAllText(report.FullName)
            : File.Exists(log) ? string.Join('\n', LogParse.ReadLogFile(log).TakeLast(400)) : "";
        if (text == "") return new("No crash report or log was found.", null, null);
        return AnalyzeText(text, Content.ModsDir(e), report?.FullName ?? log);
    }

    public static CrashResult AnalyzeText(string text, string modsDir, string? file)
    {
        var mods = Content.ListMods(modsDir).Where(m => m.Enabled).ToList();

        // 1. Loaders that already name the culprit.
        if (SuspectedRx().Match(text) is { Success: true } s)
            return new($"NeoForge suspects {s.Groups[1].Value.Trim()}.", s.Groups[1].Value.Trim(), file);
        if (EntrypointRx().Match(text) is { Success: true } ep)
            return new($"The mod '{ep.Groups[1].Value}' failed while starting.", ModName(mods, ep.Groups[1].Value), file);
        if (MixinRx().Match(text) is { Success: true } mx)
            return new($"The mod '{mx.Groups[1].Value}' failed to patch the game (mixin error). It may need updating or be for another version.", ModName(mods, mx.Groups[1].Value), file);
        if (RequiresRx().Match(text) is { Success: true } rq)
            return new($"A mod is missing something it needs: {rq.Value.Trim()}", rq.Groups[1].Value, file);
        if (text.Contains("Incompatible mods found") || text.Contains("Incompatible mod set"))
        {
            var detail = text[text.IndexOf("Incompatible mod", StringComparison.Ordinal)..];
            return new($"Fabric found incompatible mods:\n{string.Join('\n', detail.Split('\n').Skip(1).Take(6))}", null, file);
        }

        // 2. Client-only mods on a server.
        var clientOnly = text.Contains("net/minecraft/client") || text.Contains("for invalid dist DEDICATED_SERVER") || text.Contains("Environment type CLIENT");

        // 3. Count stack frames that belong to each installed mod.
        var counts = new Dictionary<string, int>();
        var packages = PackageIndex(modsDir, mods);
        foreach (Match m in FrameRx().Matches(text))
        {
            var cls = m.Groups[1].Value;
            foreach (var (pkg, mod) in packages)
                if (cls.StartsWith(pkg)) { counts[mod] = counts.GetValueOrDefault(mod) + 1; break; }
        }
        var top = counts.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault();
        var cause = DescriptionRx().Match(text) is { Success: true } d ? d.Groups[1].Value.Trim() : FirstException(text);

        if (clientOnly)
            return new($"A client-only mod is installed on the server{(top != null ? $", most likely {top}" : "")}. Remove it or turn it off in the Mods tab.", top, file);
        if (top != null)
            return new($"Most likely caused by {top}. ({cause})", top, file);
        return new($"Couldn't link the crash to a mod. Cause: {cause}", null, file);
    }

    static string ModName(List<ContentItem> mods, string id) =>
        mods.FirstOrDefault(m => m.FileName.Contains(id, StringComparison.OrdinalIgnoreCase) || m.Name.Replace(" ", "").Contains(id, StringComparison.OrdinalIgnoreCase))?.Name ?? id;

    static string FirstException(string text) =>
        ExceptionRx().Match(text) is { Success: true } m ? m.Value.Trim() : "unknown";

    /// <summary>Package prefix (e.g. "me.jellysquid.mods.lithium.") -> mod name, from the classes in each jar.</summary>
    static List<(string pkg, string mod)> PackageIndex(string modsDir, List<ContentItem> mods)
    {
        var list = new List<(string, string)>();
        foreach (var m in mods)
        {
            try
            {
                using var zip = ZipFile.OpenRead(Path.Combine(modsDir, m.FileName));
                var prefixes = zip.Entries.Where(x => x.FullName.EndsWith(".class") && !x.FullName.StartsWith("META-INF"))
                    .Select(x => x.FullName.Split('/')).Where(p => p.Length >= 4)
                    .Select(p => string.Join('.', p.Take(3)) + ".").Distinct()
                    .Where(p => !p.StartsWith("net.minecraft.") && !p.StartsWith("com.mojang."));
                foreach (var p in prefixes) list.Add((p, m.Name));
            }
            catch (InvalidDataException) { }
            catch (IOException) { }
        }
        return list.OrderByDescending(x => x.Item1.Length).ToList(); // most specific first
    }

    [GeneratedRegex(@"Suspected Mods?:\s*([^\r\n]+)")] private static partial Regex SuspectedRx();
    [GeneratedRegex(@"provided by '([\w\-]+)'")] private static partial Regex EntrypointRx();
    [GeneratedRegex(@"Mixin apply for mod ([\w\-]+) failed")] private static partial Regex MixinRx();
    [GeneratedRegex(@"requires (?:any )?version [^\n]*? of '?([\w\- ]+)'?[^\n]*")] private static partial Regex RequiresRx();
    [GeneratedRegex(@"\bat ([\w$.]+)\.[\w$<>]+\(")] private static partial Regex FrameRx();
    [GeneratedRegex(@"Description: ([^\r\n]+)")] private static partial Regex DescriptionRx();
    [GeneratedRegex(@"[\w.]+(?:Exception|Error)(?::[^\r\n]*)?")] private static partial Regex ExceptionRx();
}

public static class Ports
{
    public static int ServerPort(ServerEntry e)
    {
        var v = PropertiesFile.Load(Path.Combine(e.Folder, "server.properties")).FirstOrDefault(kv => kv.Key == "server-port").Value;
        return int.TryParse(v, out var p) ? p : 25565;
    }

    public static bool IsFree(int port)
    {
        try
        {
            var l = new TcpListener(IPAddress.Any, port);
            l.Start();
            l.Stop();
            return true;
        }
        catch (SocketException) { return false; }
    }

    public static int NextFree(int from, IEnumerable<int> taken)
    {
        var t = taken.ToHashSet();
        for (int p = from + 1; p < from + 200; p++) if (!t.Contains(p) && IsFree(p)) return p;
        throw new InvalidOperationException("No free port found.");
    }
}

public static class Discord
{
    public static async Task<bool> Send(string webhook, string message, string name = "MC Server Manager", string? face = null)
    {
        if (string.IsNullOrWhiteSpace(webhook)) return false;
        try
        {
            var body = new JsonObject { ["content"] = message, ["username"] = name, ["avatar_url"] = face, ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() } }.ToJsonString();
            using var c = new StringContent(body, Encoding.UTF8, "application/json");
            using var resp = await Http.Client.PostAsync(webhook.Trim(), c);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException or InvalidOperationException) { return false; }
    }
}
