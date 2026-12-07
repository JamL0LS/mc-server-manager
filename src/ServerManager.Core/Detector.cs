using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ServerManager.Core;

public record DetectResult(ServerType Type, string McVersion, string LoaderVersion, string Jar);

/// <summary>Works out what kind of server an existing folder holds. Read-only: never changes the folder.</summary>
public static partial class Detector
{
    public static DetectResult Detect(string folder)
    {
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);

        if (File.Exists(Path.Combine(folder, "calcite-server.exe")) || File.Exists(Path.Combine(folder, "calcite-server")))
            return new(ServerType.Calcite, "", "", "");

        var neoDir = Path.Combine(folder, "libraries", "net", "neoforged", "neoforge");
        if (Directory.Exists(neoDir))
        {
            var neo = Directory.GetDirectories(neoDir).Select(Path.GetFileName).OfType<string>()
                .OrderBy(v => v, Comparer<string>.Create(Versions.CompareDesc)).FirstOrDefault();
            if (neo != null) return new(ServerType.NeoForge, Versions.NeoForgeToMc(neo), neo, "");
        }

        var jars = Directory.GetFiles(folder, "*.jar").Select(Path.GetFileName).OfType<string>().ToList();

        // Fabric: launcher jar named either plainly or with versions baked in.
        var fabricJar = jars.FirstOrDefault(j => j.StartsWith("fabric-server", StringComparison.OrdinalIgnoreCase));
        if (fabricJar != null)
        {
            string mc = "", loader = "";
            if (FabricJarName().Match(fabricJar) is { Success: true } m) { mc = m.Groups[1].Value; loader = m.Groups[2].Value; }
            var loaderDir = Path.Combine(folder, "libraries", "net", "fabricmc", "fabric-loader");
            if (loader == "" && Directory.Exists(loaderDir))
                loader = Directory.GetDirectories(loaderDir).Select(Path.GetFileName).OfType<string>()
                    .OrderBy(v => v, Comparer<string>.Create(Versions.CompareDesc)).FirstOrDefault() ?? "";
            if (mc == "")
            {
                var serverJar = ReadProp(Path.Combine(folder, "fabric-server-launcher.properties"), "serverJar") ?? "server.jar";
                mc = JarVersion(Path.Combine(folder, serverJar)) ?? "";
            }
            return new(ServerType.Fabric, mc, loader, fabricJar);
        }

        if (jars.Count == 0)
            throw new InvalidOperationException("No server was found in this folder (no .jar or Calcite program).");

        // Prefer server.jar, otherwise the biggest jar in the folder.
        var jar = jars.FirstOrDefault(j => j.Equals("server.jar", StringComparison.OrdinalIgnoreCase))
            ?? jars.OrderByDescending(j => new FileInfo(Path.Combine(folder, j)).Length).First();
        var path = Path.Combine(folder, jar);
        var version = JarVersion(path) ?? "";
        return new(IsVanilla(path) ? ServerType.Vanilla : ServerType.CustomJar, version, "", jar);
    }

    /// <summary>Reads version.json from a server jar (vanilla and most forks ship one).</summary>
    public static string? JarVersion(string jarPath)
    {
        if (!File.Exists(jarPath)) return null;
        try
        {
            using var zip = ZipFile.OpenRead(jarPath);
            var entry = zip.GetEntry("version.json");
            if (entry == null) return null;
            using var s = entry.Open();
            var json = JsonNode.Parse(s);
            return (string?)json?["id"] ?? (string?)json?["name"];
        }
        catch (InvalidDataException) { return null; }
    }

    static bool IsVanilla(string jarPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(jarPath);
            if (zip.GetEntry("version.json") == null) return false;
            return !zip.Entries.Any(e => e.FullName.StartsWith("io/papermc/") || e.FullName.StartsWith("org/bukkit/")
                || e.FullName.StartsWith("net/md_5/") || e.FullName.StartsWith("io/papermc/paperclip"));
        }
        catch (InvalidDataException) { return false; }
    }

    static string? ReadProp(string file, string key) =>
        File.Exists(file)
            ? File.ReadLines(file).Select(l => l.Split('=', 2)).Where(p => p.Length == 2 && p[0].Trim() == key)
                .Select(p => p[1].Trim()).FirstOrDefault()
            : null;

    [GeneratedRegex(@"fabric-server-mc\.(.+?)-loader\.(.+?)-launcher\.", RegexOptions.IgnoreCase)]
    private static partial Regex FabricJarName();
}
