using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ServerManager.Core;

public record ModHit(string Id, string Title, string Author, string Description, long Downloads, string ServerSide);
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
        _ => null,
    };

    public static async Task<List<ModHit>> Search(string query, string projectType, string? loader, string? mc, int limit = 30)
    {
        var facets = new List<string> { $"[\"project_type:{projectType}\"]" };
        if (loader != null) facets.Add($"[\"categories:{loader}\"]");
        if (mc != null) facets.Add($"[\"versions:{mc}\"]");
        if (projectType == "mod") facets.Add("[\"server_side:required\",\"server_side:optional\"]");
        var url = $"{Api}/search?limit={limit}&index=relevance&query={Uri.EscapeDataString(query)}" +
                  $"&facets={Uri.EscapeDataString("[" + string.Join(",", facets) + "]")}";
        var j = await Http.GetJson(url);
        return j["hits"]!.AsArray().Select(h => new ModHit(
            (string)h!["project_id"]!, (string)h["title"]!, (string?)h["author"] ?? "",
            (string?)h["description"] ?? "", (long?)h["downloads"] ?? 0, (string?)h["server_side"] ?? "")).ToList();
    }

    public static async Task<List<ModVersion>> Versions(string projectId, string? loader, string? mc)
    {
        var url = $"{Api}/project/{projectId}/version";
        var q = new List<string>();
        if (loader != null) q.Add("loaders=" + Uri.EscapeDataString($"[\"{loader}\"]"));
        if (mc != null) q.Add("game_versions=" + Uri.EscapeDataString($"[\"{mc}\"]"));
        if (q.Count > 0) url += "?" + string.Join("&", q);
        return (await Http.GetJson(url)).AsArray().Select(v => ParseVersion(v!)).ToList();
    }

    public static async Task<ModVersion> Version(string id) => ParseVersion(await Http.GetJson($"{Api}/version/{id}"));

    public static async Task<string> ProjectTitle(string id) => (string?)(await Http.GetJson($"{Api}/project/{id}"))["title"] ?? id;

    /// <summary>sha1 -> the Modrinth version that file belongs to (files not on Modrinth are missing).</summary>
    public static async Task<Dictionary<string, ModVersion>> ByHashes(IEnumerable<string> sha1s) =>
        ParseHashMap(await Post($"{Api}/version_files", new JsonObject { ["hashes"] = Arr(sha1s), ["algorithm"] = "sha1" }));

    /// <summary>sha1 -> newest version of the same project for a loader and Minecraft version (missing = none exists).</summary>
    public static async Task<Dictionary<string, ModVersion>> Updates(IEnumerable<string> sha1s, string loader, string mc) =>
        ParseHashMap(await Post($"{Api}/version_files/update", new JsonObject
        {
            ["hashes"] = Arr(sha1s), ["algorithm"] = "sha1", ["loaders"] = Arr([loader]), ["game_versions"] = Arr([mc]),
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
            await Http.Download(file.Url, Path.Combine(modsDir, SafeName(file.Filename)), sha1: file.Sha1);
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
