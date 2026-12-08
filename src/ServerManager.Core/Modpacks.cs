using System.IO.Compression;
using System.Text.Json.Nodes;

namespace ServerManager.Core;

/// <summary>Installs Modrinth (.mrpack) and CurseForge modpacks as servers.</summary>
public static partial class Modpacks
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
        prefix = prefix == "" ? "" : prefix.TrimEnd('/') + "/";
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

    // ---------------- CurseForge server packs ----------------
    // CurseForge's API needs an approved developer key, so packs come in as the "Server Pack" zip
    // that the pack author uploads on the pack's Files page.

    public record PackGuess(ServerType? Type, string Mc, string Loader, string Note);

    /// <summary>Reads a server pack zip (without extracting) and guesses its loader and versions.</summary>
    public static PackGuess GuessServerPack(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var root = CommonRoot(zip);
        var names = zip.Entries.Select(e => e.FullName[root.Length..]).ToList();

        string mc = "", loader = ""; ServerType? type = null;
        if (zip.GetEntry(root + "variables.txt") is { } vars)
        {
            using var r = new StreamReader(vars.Open());
            var kv = r.ReadToEnd().Split('\n').Select(l => l.Split('=', 2)).Where(p => p.Length == 2)
                .GroupBy(p => p[0].Trim()).ToDictionary(g => g.Key, g => g.Last()[1].Trim().Trim('"'));
            mc = kv.GetValueOrDefault("MINECRAFT_VERSION", "");
            loader = kv.GetValueOrDefault("MODLOADER_VERSION", "");
            type = kv.GetValueOrDefault("MODLOADER", "").ToLowerInvariant() switch
            {
                "neoforge" => ServerType.NeoForge, "fabric" => ServerType.Fabric, _ => null,
            };
        }
        string? Seg(string prefix) => names.Where(n => n.StartsWith(prefix)).Select(n => n[prefix.Length..].Split('/')[0])
            .Where(v => v != "").OrderBy(v => v, Comparer<string>.Create(Versions.CompareDesc)).FirstOrDefault();

        if (type == null && (Seg("libraries/net/neoforged/neoforge/") ?? names.Select(n => NeoInstaller().Match(n)).FirstOrDefault(m => m.Success)?.Groups[1].Value) is { } neo)
        { type = ServerType.NeoForge; loader = neo; }
        if (type == null && names.FirstOrDefault(n => FabricJar().IsMatch(n)) is { } fj)
        { var m = FabricJar().Match(fj); type = ServerType.Fabric; mc = m.Groups[1].Value; loader = m.Groups[2].Value; }
        if (type == null && Seg("libraries/net/fabricmc/fabric-loader/") is { } fl)
        { type = ServerType.Fabric; loader = fl; }
        if (type == ServerType.Fabric && mc == "") mc = Seg("libraries/net/fabricmc/intermediary/") ?? "";
        if (type == ServerType.NeoForge && mc == "" && loader != "") mc = Versions.NeoForgeToMc(loader);

        var forge = names.Any(n => n.StartsWith("libraries/net/minecraftforge/") || (n.StartsWith("forge-") && n.EndsWith("installer.jar")));
        var note = type != null ? "" : forge
            ? "This is a Forge pack. The app runs Fabric and NeoForge packs only."
            : "Couldn't tell which loader this pack uses. Pick it below (the pack's page says which).";
        return new(type, mc, loader, note);
    }

    /// <summary>Unpacks a server pack into e.Folder and installs the loader if the pack didn't include it.</summary>
    public static async Task InstallServerPack(string zipPath, ServerEntry e, IProgress<string> status, IProgress<double> pct, Action<string> log)
    {
        status.Report("Unpacking the server pack...");
        Directory.CreateDirectory(e.Folder);
        await Task.Run(() =>
        {
            using var zip = ZipFile.OpenRead(zipPath);
            ExtractOverrides(zip, CommonRoot(zip), e.Folder);
        });
        var installed = e.Type == ServerType.NeoForge
            ? Directory.Exists(Path.Combine(e.Folder, "libraries", "net", "neoforged", "neoforge", e.LoaderVersion))
            : File.Exists(Path.Combine(e.Folder, "fabric-server-launch.jar")) && File.Exists(Path.Combine(e.Folder, "server.jar"));
        if (!installed) await Installers.Install(e, status, pct, log);
        else
        {
            e.JavaMajor = await Installers.JavaFor(e.McVersion);
            if (e.Type == ServerType.Fabric) e.Jar = "fabric-server-launch.jar";
        }
        status.Report("Done");
    }

    /// <summary>"Pack-1.0/" when every entry sits inside one folder (common in server packs), else "".</summary>
    static string CommonRoot(ZipArchive zip)
    {
        var firsts = zip.Entries.Select(e => e.FullName.Split('/')).ToList();
        if (firsts.Count == 0 || firsts.Any(p => p.Length < 2)) return "";
        var root = firsts[0][0];
        return firsts.All(p => p[0] == root) ? root + "/" : "";
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^neoforge-([\d.]+(?:-beta)?)-installer\.jar$")]
    private static partial System.Text.RegularExpressions.Regex NeoInstaller();
    [System.Text.RegularExpressions.GeneratedRegex(@"^fabric-server-mc\.(.+?)-loader\.(.+?)-launcher\.")]
    private static partial System.Text.RegularExpressions.Regex FabricJar();
}
