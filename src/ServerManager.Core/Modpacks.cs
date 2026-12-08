using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace ServerManager.Core;

public record CfHit(int Id, string Name, string Summary, long Downloads);
public record CfFile(int Id, string Name, List<string> GameVersions)
{
    public override string ToString() => Name;
}

/// <summary>Installs Modrinth (.mrpack) and CurseForge modpacks as servers.</summary>
public static class Modpacks
{
    /// <summary>Resolves a path from an archive inside folder, refusing anything that escapes it (zip-slip).</summary>
    public static string SafePath(string folder, string relative)
    {
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('\\', '/')));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"The modpack tried to write outside the server folder ({relative}).");
        return full;
    }

    /// <summary>Copies every entry under prefix/ in the zip into folder.</summary>
    public static void ExtractOverrides(ZipArchive zip, string prefix, string folder)
    {
        prefix = prefix.TrimEnd('/') + "/";
        foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith(prefix) && e.FullName.Length > prefix.Length))
        {
            var dest = SafePath(folder, e.FullName[prefix.Length..]);
            if (e.FullName.EndsWith('/')) { Directory.CreateDirectory(dest); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            e.ExtractToFile(dest, true);
        }
    }

    static (ServerType type, string loader) LoaderFrom(string loaderKey, string version) => loaderKey switch
    {
        "fabric-loader" or "fabric" => (ServerType.Fabric, version),
        "neoforge" => (ServerType.NeoForge, version),
        _ => throw new NotSupportedException($"This modpack uses {loaderKey}, which the app can't run yet. Fabric and NeoForge packs work."),
    };

    /// <summary>Reads a .mrpack's Minecraft and loader versions into the entry.</summary>
    public static (string name, string version) ReadMrpack(string mrpack, ServerEntry e)
    {
        using var zip = ZipFile.OpenRead(mrpack);
        var index = ReadIndex(zip);
        var deps = index["dependencies"]!.AsObject();
        e.McVersion = (string)deps["minecraft"]!;
        var (key, value) = deps.First(kv => kv.Key != "minecraft");
        (e.Type, e.LoaderVersion) = LoaderFrom(key, (string)value!);
        return ((string?)index["name"] ?? "Modpack", (string?)index["versionId"] ?? "");
    }

    static JsonNode ReadIndex(ZipArchive zip)
    {
        var entry = zip.GetEntry("modrinth.index.json") ?? throw new InvalidDataException("This isn't a Modrinth modpack (no modrinth.index.json).");
        using var s = entry.Open();
        return JsonNode.Parse(s)!;
    }

    public static async Task InstallMrpack(string mrpack, ServerEntry e, IProgress<string> status, IProgress<double> pct, Action<string> log)
    {
        ReadMrpack(mrpack, e);
        await Installers.Install(e, status, pct, log);
        using var zip = ZipFile.OpenRead(mrpack);
        var files = ReadIndex(zip)["files"]!.AsArray()
            .Where(f => (string?)f!["env"]?["server"] != "unsupported").ToList();
        for (int i = 0; i < files.Count; i++)
        {
            var f = files[i]!;
            var path = (string)f["path"]!;
            status.Report($"Downloading mods ({i + 1}/{files.Count}): {Path.GetFileName(path)}");
            pct.Report((double)i / files.Count);
            var url = (string)f["downloads"]![0]!;
            await Http.Download(url, SafePath(e.Folder, path), sha1: (string?)f["hashes"]?["sha1"]);
        }
        status.Report("Copying pack files...");
        ExtractOverrides(zip, "overrides", e.Folder);
        ExtractOverrides(zip, "server-overrides", e.Folder);
        status.Report("Done");
    }

    // ---------------- CurseForge ----------------

    const string Cf = "https://api.curseforge.com/v1";
    static string KeyFile => Path.Combine(AppPaths.DataDir, "curseforge-key.txt");

    public static string CurseForgeKey
    {
        get => File.Exists(KeyFile) ? CleanKey(File.ReadAllText(KeyFile)) : "";
        set { Directory.CreateDirectory(AppPaths.DataDir); File.WriteAllText(KeyFile, CleanKey(value)); }
    }

    /// <summary>Strips spaces, line breaks and quotes that sneak in when copying the key from the console page.</summary>
    public static string CleanKey(string key) =>
        new(key.Where(c => !char.IsWhiteSpace(c) && c is not ('"' or '\'' or '\u200B' or '\uFEFF')).ToArray());

    static async Task<JsonNode> CfGet(string path)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Cf + path);
        return await CfSend(req);
    }

    static async Task<JsonNode> CfSend(HttpRequestMessage req)
    {
        if (CurseForgeKey == "") throw new InvalidOperationException("Add your CurseForge API key first.");
        // TryAddWithoutValidation: send the key exactly as given ($ signs and all).
        req.Headers.TryAddWithoutValidation("x-api-key", CurseForgeKey);
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        using var resp = await Http.Client.SendAsync(req);
        if (!resp.IsSuccessStatusCode)
        {
            var body = (await resp.Content.ReadAsStringAsync()).Trim();
            var hint = body.Length > 160 ? body[..160] + "..." : body;
            throw new InvalidOperationException(resp.StatusCode == System.Net.HttpStatusCode.Forbidden && !body.StartsWith('<')
                ? $"CurseForge refused the key (403, {CurseForgeKey.Length} characters, starts \"{CurseForgeKey[..Math.Min(4, CurseForgeKey.Length)]}\"). A console key is 60 characters starting \"$2a$\". {hint}"
                : $"CurseForge answered {(int)resp.StatusCode} {resp.ReasonPhrase}. {hint}");
        }
        return JsonNode.Parse(await resp.Content.ReadAsStringAsync())!;
    }

    public static async Task<List<CfHit>> CfSearch(string query)
    {
        // gameId 432 = Minecraft, classId 4471 = modpacks, sortField 2 = popularity
        var j = await CfGet($"/mods/search?gameId=432&classId=4471&sortField=2&sortOrder=desc&pageSize=30&searchFilter={Uri.EscapeDataString(query)}");
        return j["data"]!.AsArray().Select(m => new CfHit((int)m!["id"]!, (string)m["name"]!, (string?)m["summary"] ?? "", (long?)m["downloadCount"] ?? 0)).ToList();
    }

    public static async Task<List<CfFile>> CfFiles(int modId)
    {
        var j = await CfGet($"/mods/{modId}/files?pageSize=50");
        return j["data"]!.AsArray().Select(f => new CfFile((int)f!["id"]!, (string?)f["displayName"] ?? (string)f["fileName"]!,
            f["gameVersions"]?.AsArray().Select(g => (string)g!).ToList() ?? [])).ToList();
    }

    /// <summary>Installs a CurseForge pack. Returns mods the author doesn't allow apps to download, for manual install.</summary>
    public static async Task<List<string>> InstallCurseForge(int modId, int fileId, ServerEntry e,
        IProgress<string> status, IProgress<double> pct, Action<string> log)
    {
        status.Report("Downloading modpack...");
        var file = (await CfGet($"/mods/{modId}/files/{fileId}"))["data"]!;
        var url = (string?)file["downloadUrl"] ?? throw new InvalidOperationException("This modpack's author doesn't allow downloads from other apps.");
        var zipPath = Path.Combine(Path.GetTempPath(), $"cfpack-{fileId}.zip");
        await Http.Download(url, zipPath, pct);
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var manifestEntry = zip.GetEntry("manifest.json") ?? throw new InvalidDataException("This file isn't a CurseForge modpack (no manifest.json).");
            JsonNode manifest;
            using (var s = manifestEntry.Open()) manifest = JsonNode.Parse(s)!;

            e.McVersion = (string)manifest["minecraft"]!["version"]!;
            var loaders = manifest["minecraft"]!["modLoaders"]!.AsArray();
            var loaderId = (string)(loaders.FirstOrDefault(l => (bool?)l!["primary"] == true) ?? loaders[0])!["id"]!; // e.g. "fabric-0.16.5"
            var dash = loaderId.IndexOf('-');
            (e.Type, e.LoaderVersion) = LoaderFrom(loaderId[..dash] == "fabric" ? "fabric-loader" : loaderId[..dash], loaderId[(dash + 1)..]);
            await Installers.Install(e, status, pct, log);

            var ids = manifest["files"]!.AsArray().Where(f => (bool?)f!["required"] != false).Select(f => (int)f!["fileID"]!).ToList();
            var body = new JsonObject { ["fileIds"] = new JsonArray(ids.Select(i => (JsonNode)JsonValue.Create(i)!).ToArray()) };
            using var req = new HttpRequestMessage(HttpMethod.Post, Cf + "/mods/files")
            { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
            var files = (await CfSend(req))["data"]!.AsArray();

            var manual = new List<string>();
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i]!;
                var name = Modrinth.SafeName((string)f["fileName"]!);
                status.Report($"Downloading mods ({i + 1}/{files.Count}): {name}");
                pct.Report((double)i / files.Count);
                if ((string?)f["downloadUrl"] is not { } dl) { manual.Add(name); continue; }
                await Http.Download(dl, Path.Combine(e.Folder, "mods", name));
            }
            status.Report("Copying pack files...");
            ExtractOverrides(zip, (string?)manifest["overrides"] ?? "overrides", e.Folder);
            status.Report("Done");
            return manual;
        }
        finally { File.Delete(zipPath); }
    }
}
