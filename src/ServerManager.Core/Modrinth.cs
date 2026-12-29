using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ServerManager.Core;

public record ModHit(string Id, string Title, string Author, string Description, long Downloads, string ServerSide, string IconUrl);
public record GalleryImage(string Url, string Title);
public record ProjectDetails(string Body, long Followers, List<string> GameVersions, List<string> Loaders, string License,
    List<(string label, string url)> Links, List<GalleryImage> Gallery, string Updated);
public record ModFile(string Url, string Filename, string Sha1, bool Primary);
public record ModDep(string? ProjectId, string? VersionId, string Type);
public record ModVersion(string Id, string ProjectId, string Name, string Number, List<string> GameVersions, List<ModFile> Files, List<ModDep> Deps)
{
    public ModFile PrimaryFile => Files.FirstOrDefault(f => f.Primary) ?? Files[0];
    public override string ToString() => $"{Number}  ({string.Join(", ", GameVersions.TakeLast(3))})";
}

/// <summary>Modrinth API v2: search, versions, hash lookups and update checks.</summary>
public static class Modrinth
{
    const string Api = "https://api.modrinth.com/v2";

    public static string? Loader(ServerType t) => t switch
    {
        ServerType.Fabric => "fabric",
        ServerType.NeoForge => "neoforge",
        ServerType.Paper => "paper",
        _ => null,
    };

    // Paper also runs plugins that only say they are for Spigot or Bukkit.
    public static string[] Loaders(string loader) => loader == "paper" ? ["paper", "spigot", "bukkit"] : [loader];

    public static async Task<List<ModHit>> Search(string query, string projectType, string? loader, string? mc, int limit = 30)
    {
        // Modrinth files plugins under either type, so for them the loader alone decides.
        var facets = projectType == "plugin" ? new List<string>() : [$"[\"project_type:{projectType}\"]"];
        if (loader != null) facets.Add("[" + string.Join(",", Loaders(loader).Select(l => $"\"categories:{l}\"")) + "]");
        if (mc != null) facets.Add($"[\"versions:{mc}\"]");
        if (projectType is "mod" or "plugin") facets.Add("[\"server_side:required\",\"server_side:optional\"]");
        var url = $"{Api}/search?limit={limit}&index=relevance&query={Uri.EscapeDataString(query)}" +
                  $"&facets={Uri.EscapeDataString("[" + string.Join(",", facets) + "]")}";
        var j = await Http.GetJson(url);
        return j["hits"]!.AsArray().Select(h => new ModHit(
            (string)h!["project_id"]!, (string)h["title"]!, (string?)h["author"] ?? "",
            (string?)h["description"] ?? "", (long?)h["downloads"] ?? 0, (string?)h["server_side"] ?? "", (string?)h["icon_url"] ?? "")).ToList();
    }

    public static async Task<List<ModVersion>> Versions(string projectId, string? loader, string? mc)
    {
        var url = $"{Api}/project/{projectId}/version";
        var q = new List<string>();
        if (loader != null) q.Add("loaders=" + Uri.EscapeDataString(Arr(Loaders(loader)).ToJsonString()));
        if (mc != null) q.Add("game_versions=" + Uri.EscapeDataString($"[\"{mc}\"]"));
        if (q.Count > 0) url += "?" + string.Join("&", q);
        return (await Http.GetJson(url)).AsArray().Select(v => ParseVersion(v!)).ToList();
    }

    public static async Task<ModVersion> Version(string id) => ParseVersion(await Http.GetJson($"{Api}/version/{id}"));

    public static async Task<ProjectDetails> Details(string id)
    {
        var p = await Http.GetJson($"{Api}/project/{id}");
        var links = new List<(string, string)>();
        foreach (var (key, label) in new[] { ("source_url", "Source"), ("issues_url", "Issues"), ("wiki_url", "Wiki"), ("discord_url", "Discord") })
            if ((string?)p[key] is { Length: > 0 } u) links.Add((label, u));
        links.Add(("Modrinth page", $"https://modrinth.com/project/{(string?)p["slug"] ?? id}"));
        var gallery = p["gallery"]?.AsArray()
            .OrderByDescending(g => (bool?)g!["featured"] ?? false).ThenBy(g => (int?)g!["ordering"] ?? 0)
            .Select(g => new GalleryImage((string)g!["url"]!, (string?)g["title"] ?? "")).ToList() ?? [];
        var vers = p["game_versions"]?.AsArray().Select(v => (string)v!).Where(v => !v.Contains('w') && !v.Contains("pre") && !v.Contains("rc")).ToList() ?? [];
        return new(PlainText((string?)p["body"] ?? ""), (long?)p["followers"] ?? 0, vers,
            p["loaders"]?.AsArray().Select(l => (string)l!).ToList() ?? [],
            (string?)p["license"]?["name"] is { Length: > 0 } lic ? lic : (string?)p["license"]?["id"] ?? "",
            links, gallery, ((string?)p["updated"] ?? "").Split('T')[0]);
    }

    /// <summary>Turns a Modrinth markdown/HTML description into readable plain text.</summary>
    public static string PlainText(string md)
    {
        var s = System.Text.RegularExpressions.Regex.Replace(md, @"!\[[^\]]*\]\([^)]*\)", "");          // images
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\[([^\]]*)\]\([^)]*\)", "$1");           // links -> text
        s = System.Text.RegularExpressions.Regex.Replace(s, @"<br\s*/?>|</p>|</h\d>|</li>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"<li[^>]*>", "• ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"<[^>]+>", "");                         // other tags
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?m)^#{1,6}\s*", "");                   // headings
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?m)^\s*[-*]\s+", "• ");                // bullets
        s = s.Replace("**", "").Replace("__", "").Replace("`", "");
        s = System.Net.WebUtility.HtmlDecode(s);
        return System.Text.RegularExpressions.Regex.Replace(s, @"\n{3,}", "\n\n").Trim();
    }

    public static async Task<string> ProjectTitle(string id) => (string?)(await Http.GetJson($"{Api}/project/{id}"))["title"] ?? id;

    /// <summary>sha1 -> the Modrinth version that file belongs to (files not on Modrinth are missing).</summary>
    public static async Task<Dictionary<string, ModVersion>> ByHashes(IEnumerable<string> sha1s) =>
        ParseHashMap(await Post($"{Api}/version_files", new JsonObject { ["hashes"] = Arr(sha1s), ["algorithm"] = "sha1" }));

    /// <summary>Mod file -> the address of its project's icon, for the files Modrinth knows. Empty when it can't be reached.</summary>
    public static async Task<Dictionary<string, string>> Icons(List<string> files)
    {
        var found = new Dictionary<string, string>();
        try
        {
            var hashes = files.Where(File.Exists).ToDictionary(f => f, f => { using var s = File.OpenRead(f); return Convert.ToHexStringLower(SHA1.HashData(s)); });
            if (hashes.Count == 0) return found;
            var projects = (await ByHashes(hashes.Values.Distinct())).ToDictionary(v => v.Key, v => v.Value.ProjectId);
            var icons = new Dictionary<string, string>();
            foreach (var ids in projects.Values.Distinct().Chunk(100))
                foreach (var p in (await Http.GetJson($"{Api}/projects?ids={Uri.EscapeDataString("[" + string.Join(",", ids.Select(i => $"\"{i}\"")) + "]")}")).AsArray())
                    if ((string?)p?["icon_url"] is { Length: > 0 } url) icons[(string)p["id"]!] = url;
            foreach (var (f, h) in hashes) if (projects.TryGetValue(h, out var id) && icons.TryGetValue(id, out var url)) found[f] = url;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { } // the plain icon stays
        return found;
    }

    /// <summary>sha1 -> newest version of the same project for a loader and Minecraft version (missing = none exists).</summary>
    public static async Task<Dictionary<string, ModVersion>> Updates(IEnumerable<string> sha1s, string loader, string mc) =>
        ParseHashMap(await Post($"{Api}/version_files/update", new JsonObject
        {
            ["hashes"] = Arr(sha1s), ["algorithm"] = "sha1", ["loaders"] = Arr(Loaders(loader)), ["game_versions"] = Arr([mc]),
        }));

    /// <summary>Installs the newest matching version of a project plus its required dependencies. Returns what was added.</summary>
    public static async Task<List<string>> InstallWithDeps(string modsDir, string projectId, string loader, string mc,
        HashSet<string> installedProjects, Action<string>? log = null)
    {
        var added = new List<string>();
        var queue = new Queue<(string? project, string? version)>([(projectId, null)]);
        while (queue.Count > 0)
        {
            var (pid, vid) = queue.Dequeue();
            if (pid != null && installedProjects.Contains(pid)) continue;
            ModVersion v;
            if (vid != null) v = await Version(vid);
            else
            {
                var versions = await Versions(pid!, loader, mc);
                if (versions.Count == 0)
                {
                    var title = await ProjectTitle(pid!);
                    throw new InvalidOperationException($"{title} has no version for {loader} {mc}.");
                }
                v = versions[0];
            }
            if (!installedProjects.Add(v.ProjectId)) continue;
            var file = v.PrimaryFile;
            log?.Invoke($"Downloading {file.Filename}...");
            await Http.Download(file.Url, Path.Combine(modsDir, SafeName(file.Filename)), hash: file.Sha1);
            added.Add(file.Filename);
            foreach (var d in v.Deps.Where(d => d.Type == "required")) queue.Enqueue((d.ProjectId, d.VersionId));
        }
        return added;
    }

    /// <summary>Project ids of the mods already in a folder, so they aren't downloaded twice.</summary>
    public static async Task<HashSet<string>> InstalledProjects(string modsDir)
    {
        if (!Directory.Exists(modsDir)) return [];
        var hashes = Directory.GetFiles(modsDir).Where(f => f.EndsWith(".jar") || f.EndsWith(".jar.disabled")).Select(Sha1).ToList();
        if (hashes.Count == 0) return [];
        return (await ByHashes(hashes)).Values.Select(v => v.ProjectId).ToHashSet();
    }

    public static string Sha1(string file)
    {
        using var f = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA1.HashData(f));
    }

    // Filenames come from the internet: never let one point outside the target folder.
    public static string SafeName(string name) => Path.GetFileName(name.Replace('\\', '/'));

    static JsonArray Arr(IEnumerable<string> items) => new(items.Select(i => (JsonNode)JsonValue.Create(i)!).ToArray());

    static async Task<JsonNode> Post(string url, JsonObject body)
    {
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var resp = await Http.Client.PostAsync(url, content);
        resp.EnsureSuccessStatusCode();
        return JsonNode.Parse(await resp.Content.ReadAsStringAsync())!;
    }

    static Dictionary<string, ModVersion> ParseHashMap(JsonNode j) =>
        j.AsObject().ToDictionary(kv => kv.Key, kv => ParseVersion(kv.Value!));

    static ModVersion ParseVersion(JsonNode v) => new(
        (string)v["id"]!, (string)v["project_id"]!, (string?)v["name"] ?? "", (string?)v["version_number"] ?? "",
        v["game_versions"]?.AsArray().Select(g => (string)g!).ToList() ?? [],
        v["files"]!.AsArray().Select(f => new ModFile((string)f!["url"]!, (string)f["filename"]!,
            (string?)f["hashes"]?["sha1"] ?? "", (bool?)f["primary"] ?? false)).ToList(),
        v["dependencies"]?.AsArray().Select(d => new ModDep((string?)d!["project_id"], (string?)d["version_id"],
            (string?)d["dependency_type"] ?? "")).ToList() ?? []);
}
