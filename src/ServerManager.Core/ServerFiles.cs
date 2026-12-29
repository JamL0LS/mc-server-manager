using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ServerManager.Core;

/// <summary>Reads and writes server.properties without losing comments or key order.</summary>
public static class PropertiesFile
{
    public static List<KeyValuePair<string, string>> Load(string path)
    {
        if (!File.Exists(path)) return [];
        return File.ReadAllLines(path)
            .Where(l => !l.TrimStart().StartsWith('#') && l.Contains('='))
            .Select(l => l.Split('=', 2))
            .Select(p => new KeyValuePair<string, string>(p[0].Trim(), Unescape(p[1].Trim())))
            .ToList();
    }

    public static void Save(string path, IReadOnlyDictionary<string, string> values)
    {
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : [];
        var written = new HashSet<string>();
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.TrimStart().StartsWith('#') || !l.Contains('=')) continue;
            var key = l.Split('=', 2)[0].Trim();
            if (values.TryGetValue(key, out var v)) { lines[i] = $"{key}={Escape(v)}"; written.Add(key); }
        }
        lines.AddRange(values.Where(kv => !written.Contains(kv.Key)).Select(kv => $"{kv.Key}={Escape(kv.Value)}"));
        File.WriteAllLines(path, lines);
    }

    // Java properties escape ':' and '=' and backslashes; Minecraft writes motd etc. this way.
    // Non-ASCII (like the § colour sign) is written as \uXXXX, the way Minecraft writes it.
    static string Unescape(string v) => Regex.Replace(v, @"\\(u[0-9a-fA-F]{4}|.)", m => m.Groups[1].Value switch
    {
        "n" => "\n", "t" => "\t",
        var u when u.Length == 5 => ((char)Convert.ToInt32(u[1..], 16)).ToString(),
        var c => c,
    });

    static string Escape(string v) => string.Concat(v.Replace("\\", "\\\\").Replace(":", "\\:").Replace("=", "\\=").Replace("\n", "\\n")
        .Select(c => c > 126 ? $"\\u{(int)c:x4}" : c.ToString()));
}

public record ContentItem(string FileName, string Name, string Version, bool Enabled)
{
    public string Display => Version == "" ? Name : $"{Name}  {Version}";
}

/// <summary>Mods and datapacks: list, add, turn on/off (by renaming to .disabled), remove.</summary>
public static class Content
{
    const string Off = ".disabled";

    public static string ModsDir(ServerEntry e) => Path.Combine(e.Folder, "mods");

    public static string PluginsDir(ServerEntry e) => Path.Combine(e.Folder, "plugins");

    /// <summary>Where this server's add-ons go: plugins for Paper, mods for the rest.</summary>
    public static string AddonsDir(ServerEntry e) => e.Type == ServerType.Paper ? PluginsDir(e) : ModsDir(e);

    public static string WorldDir(ServerEntry e)
    {
        var level = PropertiesFile.Load(Path.Combine(e.Folder, "server.properties"))
            .FirstOrDefault(kv => kv.Key == "level-name").Value;
        return Path.Combine(e.Folder, string.IsNullOrWhiteSpace(level) ? "world" : level);
    }

    /// <summary>Paper/Spigot keep the Nether and End in world_nether/DIM-1 and world_the_end/DIM1; vanilla and Calcite want them inside the world.</summary>
    public static List<(string from, string to)> SplitDimensions(ServerEntry e)
    {
        var world = WorldDir(e);
        var name = Path.GetFileName(world);
        return new[] { ($"{name}_nether", "DIM-1"), ($"{name}_the_end", "DIM1") }
            .Select(d => (Path.Combine(e.Folder, d.Item1, d.Item2), Path.Combine(world, d.Item2)))
            .Where(d => Directory.Exists(d.Item1) && !Directory.Exists(d.Item2)).ToList();
    }

    public static string DatapacksDir(ServerEntry e) => Path.Combine(WorldDir(e), "datapacks");

    public static List<ContentItem> ListMods(string dir) =>
        !Directory.Exists(dir) ? [] : Directory.GetFiles(dir)
            .Where(f => f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jar" + Off, StringComparison.OrdinalIgnoreCase))
            .Select(f =>
            {
                var (name, version) = ModInfo(f);
                var file = Path.GetFileName(f);
                return new ContentItem(file, name ?? BaseName(file), version ?? "", !file.EndsWith(Off));
            })
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();

    public static List<ContentItem> ListDatapacks(string dir)
    {
        if (!Directory.Exists(dir)) return [];
        var zips = Directory.GetFiles(dir).Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".zip" + Off, StringComparison.OrdinalIgnoreCase));
        var folders = Directory.GetDirectories(dir).Where(d => File.Exists(Path.Combine(d, "pack.mcmeta")) || d.EndsWith(Off));
        return zips.Concat(folders).Select(Path.GetFileName).OfType<string>()
            .Select(f => new ContentItem(f, BaseName(f), "", !f.EndsWith(Off)))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static string BaseName(string file)
    {
        var f = file.EndsWith(Off) ? file[..^Off.Length] : file;
        return Path.GetExtension(f) is ".jar" or ".zip" ? Path.GetFileNameWithoutExtension(f) : f;
    }

    public static void SetEnabled(string dir, ContentItem item, bool enabled)
    {
        if (item.Enabled == enabled) return;
        var from = Path.Combine(dir, item.FileName);
        var to = enabled ? from[..^Off.Length] : from + Off;
        if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
    }

    public static void Add(string dir, IEnumerable<string> files)
    {
        Directory.CreateDirectory(dir);
        foreach (var f in files) File.Copy(f, Path.Combine(dir, Path.GetFileName(f)), true);
    }

    public static void Remove(string dir, ContentItem item)
    {
        var p = Path.Combine(dir, item.FileName);
        if (Directory.Exists(p)) Directory.Delete(p, true); else File.Delete(p);
    }

    /// <summary>Name and version from fabric.mod.json or neoforge.mods.toml inside a mod jar.</summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, long, DateTime), (string?, string?)> InfoCache = new();

    /// <summary>Name and version from the mod's metadata. Cached per file size and date, since opening every jar is slow.</summary>
    public static (string? name, string? version) ModInfo(string jar)
    {
        var fi = new FileInfo(jar);
        if (!fi.Exists) return (null, null);
        var key = (jar.EndsWith(Off) ? jar[..^Off.Length] : jar, fi.Length, fi.LastWriteTimeUtc);
        return InfoCache.GetOrAdd(key, _ => ReadModInfo(jar));
    }

    /// <summary>The picture a mod brings along for lists of mods, as the bytes of its file. Null if it has none.</summary>
    public static byte[]? ModIcon(string jar)
    {
        try
        {
            using var zip = ZipFile.OpenRead(jar);
            string? path = null;
            if (zip.GetEntry("fabric.mod.json") is { } fe)
            {
                using var s = fe.Open();
                var icon = JsonNode.Parse(s, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })?["icon"];
                path = icon is JsonObject sizes ? sizes.MaxBy(i => int.TryParse(i.Key, out var n) ? n : 0).Value?.ToString() : icon?.ToString();
            }
            else if ((zip.GetEntry("META-INF/neoforge.mods.toml") ?? zip.GetEntry("META-INF/mods.toml")) is { } te)
            {
                using var r = new StreamReader(te.Open());
                path = Regex.Match(r.ReadToEnd(), @"logoFile\s*=\s*[""']([^""']*)[""']").Groups[1].Value;
            }
            if (string.IsNullOrEmpty(path) || zip.GetEntry(path.TrimStart('.', '/')) is not { Length: > 0 and < 8_000_000 } e) return null;
            using var ms = new MemoryStream();
            using (var s = e.Open()) s.CopyTo(ms);
            return ms.ToArray();
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or IOException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    }

    static (string? name, string? version) ReadModInfo(string jar)
    {
        try
        {
            using var zip = ZipFile.OpenRead(jar);
            if (zip.GetEntry("fabric.mod.json") is { } fe)
            {
                using var s = fe.Open();
                var j = JsonNode.Parse(s, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                return ((string?)j?["name"] ?? (string?)j?["id"], (string?)j?["version"]);
            }
            if ((zip.GetEntry("paper-plugin.yml") ?? zip.GetEntry("plugin.yml")) is { } pe)
            {
                using var r = new StreamReader(pe.Open());
                var yml = r.ReadToEnd();
                // Only the two top-level lines are needed, so no YAML reader.
                string? Top(string key) => Regex.Match(yml, $@"(?m)^{key}:[ \t]*[""']?([^""'#\r\n]*)").Groups[1].Value.Trim() is { Length: > 0 } v && !v.Contains("${") ? v : null;
                return (Top("name"), Top("version"));
            }
            var te = zip.GetEntry("META-INF/neoforge.mods.toml") ?? zip.GetEntry("META-INF/mods.toml");
            if (te != null)
            {
                using var r = new StreamReader(te.Open());
                var toml = r.ReadToEnd();
                var name = Regex.Match(toml, @"displayName\s*=\s*""([^""]*)""").Groups[1].Value;
                var version = Regex.Match(toml, @"\bversion\s*=\s*""([^""]*)""").Groups[1].Value;
                if (version.Contains("${") && zip.GetEntry("META-INF/MANIFEST.MF") is { } mf)
                {
                    using var mr = new StreamReader(mf.Open());
                    version = Regex.Match(mr.ReadToEnd(), @"Implementation-Version:\s*(\S+)").Groups[1].Value;
                }
                return (name == "" ? null : name, version.Contains("${") || version == "" ? null : version);
            }
        }
        catch (InvalidDataException) { }
        catch (JsonException) { }
        return (null, null);
    }
}

/// <summary>Editable text config files: mod configs, default configs and per-world server configs.</summary>
public static class ConfigFiles
{
    static readonly string[] Exts = [".toml", ".json", ".json5", ".cfg", ".conf", ".properties", ".yml", ".yaml", ".txt", ".ini", ".snbt"];

    public static List<string> List(ServerEntry e)
    {
        var roots = new[] { "config", "defaultconfigs", Path.Combine(Path.GetFileName(Content.WorldDir(e)), "serverconfig"), "plugins" };
        return roots.Select(r => Path.Combine(e.Folder, r)).Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories))
            .Where(f => Exts.Contains(Path.GetExtension(f).ToLowerInvariant()) && new FileInfo(f).Length < 2_000_000)
            .Select(f => Path.GetRelativePath(e.Folder, f))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
    }
}

public record PlayerRef(string Name, string Uuid);

/// <summary>whitelist.json, ops.json and banned-players.json.</summary>
public static class PlayerLists
{
    public static readonly string[] Files = ["whitelist.json", "ops.json", "banned-players.json"];

    /// <summary>The console command for a player. Floodgate's Bedrock players (names starting with a dot) have their own whitelist command.</summary>
    public static string Command(string command, string name) =>
        name.StartsWith('.') && command.StartsWith("whitelist ") ? $"f{command} {name[1..]}" : $"{command} {name}";

    public static List<PlayerRef> Load(string folder, string file)
    {
        var p = Path.Combine(folder, file);
        if (!File.Exists(p)) return [];
        try
        {
            return (JsonNode.Parse(File.ReadAllText(p)) as JsonArray ?? [])
                .Select(n => new PlayerRef((string?)n?["name"] ?? "?", (string?)n?["uuid"] ?? "")).ToList();
        }
        catch (JsonException) { return []; }
    }

    public static void Add(string folder, string file, PlayerRef player)
    {
        var p = Path.Combine(folder, file);
        var arr = File.Exists(p) ? JsonNode.Parse(File.ReadAllText(p)) as JsonArray ?? [] : [];
        if (arr.Any(n => string.Equals((string?)n?["uuid"], player.Uuid, StringComparison.OrdinalIgnoreCase))) return;
        var obj = new JsonObject { ["uuid"] = player.Uuid, ["name"] = player.Name };
        if (file == "ops.json") { obj["level"] = 4; obj["bypassesPlayerLimit"] = false; }
        if (file == "banned-players.json")
        {
            obj["created"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zz00");
            obj["source"] = "Server"; obj["expires"] = "forever"; obj["reason"] = "Banned by an operator.";
        }
        arr.Add((JsonNode)obj); // non-generic overload stays trim-safe
        Write(p, arr);
    }

    public static void Remove(string folder, string file, PlayerRef player)
    {
        var p = Path.Combine(folder, file);
        if (!File.Exists(p) || JsonNode.Parse(File.ReadAllText(p)) is not JsonArray arr) return;
        foreach (var n in arr.Where(n => string.Equals((string?)n?["uuid"], player.Uuid, StringComparison.OrdinalIgnoreCase)).ToList())
            arr.Remove(n);
        Write(p, arr);
    }

    // Utf8JsonWriter rather than JsonSerializer so it keeps working in the trimmed .exe.
    static void Write(string path, JsonArray arr)
    {
        using var f = File.Create(path);
        using var w = new Utf8JsonWriter(f, new JsonWriterOptions { Indented = true });
        arr.WriteTo(w);
    }

    /// <summary>Looks up a Java Edition player's UUID from Mojang.</summary>
    public static async Task<PlayerRef?> Lookup(string name)
    {
        try
        {
            var j = await Http.GetJson($"https://api.mojang.com/users/profiles/minecraft/{Uri.EscapeDataString(name)}");
            var id = (string)j["id"]!;
            return new((string)j["name"]!, $"{id[..8]}-{id[8..12]}-{id[12..16]}-{id[16..20]}-{id[20..]}");
        }
        catch (HttpRequestException e) when (e.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.NoContent)
        { return null; }
        catch (JsonException) { return null; } // 204 No Content comes back as an empty body
    }
}
