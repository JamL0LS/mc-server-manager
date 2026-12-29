using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ServerManager.Core;

/// <summary>Lists versions and installs server software for each supported type.</summary>
public static partial class Installers
{
    const string MojangManifest = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    const string FabricMeta = "https://meta.fabricmc.net/v2/versions";
    const string NeoMaven = "https://maven.neoforged.net";
    const string CalciteSite = "https://calcite.commonpowered.com";

    const string PaperApi = "https://fill.papermc.io/v3/projects/paper";

    static JsonArray? _mojangVersions;
    static List<string>? _neoVersions;

    static async Task<JsonArray> MojangVersions() =>
        _mojangVersions ??= (await Http.GetJson(MojangManifest))["versions"]!.AsArray();

    public static async Task<List<string>> GameVersions(ServerType type, bool snapshots)
    {
        switch (type)
        {
            case ServerType.Vanilla:
                return (await MojangVersions())
                    .Where(v => snapshots || (string)v!["type"]! == "release")
                    .Select(v => (string)v!["id"]!).ToList();
            case ServerType.Fabric:
                return (await Http.GetJson($"{FabricMeta}/game")).AsArray()
                    .Where(v => snapshots || (bool)v!["stable"]!)
                    .Select(v => (string)v!["version"]!).ToList();
            case ServerType.NeoForge:
                return (await NeoVersions())
                    .Where(v => snapshots || !v.Contains("-beta"))
                    .Select(Versions.NeoForgeToMc).Distinct().ToList();
            case ServerType.Calcite:
                return [(await CalciteLatest()).mc];
            case ServerType.Paper:
                return PaperVersions(await PaperJson(PaperApi), snapshots);
            default:
                return [];
        }
    }

    public static async Task<List<string>> LoaderVersions(ServerType type, string mc, bool unstable)
    {
        switch (type)
        {
            case ServerType.Fabric:
                return (await Http.GetJson($"{FabricMeta}/loader")).AsArray()
                    .Where(v => unstable || (bool)v!["stable"]!)
                    .Select(v => (string)v!["version"]!).ToList();
            case ServerType.NeoForge:
                var all = (await NeoVersions()).Where(v => Versions.NeoForgeToMc(v) == mc).ToList();
                var stable = all.Where(v => !v.Contains("-beta")).ToList();
                // Brand new Minecraft versions only have beta NeoForge builds.
                return unstable || stable.Count == 0 ? all : stable;
            default:
                return [];
        }
    }

    // PaperMC turns away requests that don't say which program they are from.
    static async Task<JsonNode> PaperJson(string url)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd($"MCServerManager/1.0 (https://github.com/{AppUpdate.Repo})");
        using var resp = await Http.Client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        return JsonNode.Parse(await resp.Content.ReadAsStringAsync())!;
    }

    /// <summary>Versions from Paper's project answer, newest first. It groups them: {"1.21": ["1.21.1", ...]}.</summary>
    public static List<string> PaperVersions(JsonNode project, bool snapshots)
    {
        var list = project["versions"]!.AsObject().SelectMany(g => g.Value!.AsArray().Select(v => (string)v!))
            .Where(v => snapshots || !v.Contains('-')).ToList();
        list.Sort(Versions.CompareDesc);
        return list;
    }

    /// <summary>The newest finished build. A brand new Minecraft version only has experimental ones, so then the newest of those.</summary>
    public static (int build, string url, string sha256, bool stable) PaperBuild(JsonArray builds)
    {
        static bool Stable(JsonNode b) => (string?)b["channel"] is "STABLE" or "RECOMMENDED";
        var best = builds.Select(b => b!).OrderByDescending(Stable).ThenByDescending(b => (int)b["id"]!).FirstOrDefault()
            ?? throw new InvalidOperationException("Paper has no build for this Minecraft version yet.");
        var file = best["downloads"]!["server:default"]!;
        return ((int)best["id"]!, (string)file["url"]!, (string)file["checksums"]!["sha256"]!, Stable(best));
    }

    static async Task<List<string>> NeoVersions()
    {
        if (_neoVersions != null) return _neoVersions;
        var json = await Http.GetJson($"{NeoMaven}/api/maven/versions/releases/net/neoforged/neoforge");
        var list = json["versions"]!.AsArray().Select(v => (string)v!).ToList();
        list.Sort(Versions.CompareDesc);
        return _neoVersions = list;
    }

    public static async Task<(string url, string sha1, int java)> MojangServer(string mc)
    {
        var entry = (await MojangVersions()).FirstOrDefault(v => (string)v!["id"]! == mc)
            ?? throw new InvalidOperationException($"Minecraft {mc} was not found in Mojang's version list.");
        var info = await Http.GetJson((string)entry["url"]!);
        var server = info["downloads"]?["server"]
            ?? throw new InvalidOperationException($"Minecraft {mc} has no official server download.");
        int java = (int?)info["javaVersion"]?["majorVersion"] ?? Versions.GuessJava(mc);
        return ((string)server["url"]!, (string)server["sha1"]!, java);
    }

    /// <summary>Java version to use for a Minecraft version; falls back to a guess when offline.</summary>
    public static async Task<int> JavaFor(string mc)
    {
        try { return (await MojangServer(mc)).java; }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or TaskCanceledException)
        { return Versions.GuessJava(mc); }
    }

    public static async Task<(string mc, int build)> CalciteLatest()
    {
        var html = await Http.Client.GetStringAsync($"{CalciteSite}/downloads.html");
        var build = BetaBuild().Matches(html).Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max();
        if (build == 0)
            throw new InvalidOperationException(html.Contains("temporarily paused", StringComparison.OrdinalIgnoreCase)
                ? "Calcite's website has paused downloads for now. Try again later, or import a folder that already has calcite-server.exe."
                : "Couldn't find a Calcite download on its website.");
        var mc = McVersionText().Match(html) is { Success: true } m2 ? m2.Groups[1].Value : "";
        return (mc, build);
    }

    public static async Task Install(ServerEntry e, IProgress<string> status, IProgress<double> pct, Action<string> log)
    {
        Directory.CreateDirectory(e.Folder);
        switch (e.Type)
        {
            case ServerType.Vanilla:
            {
                status.Report($"Downloading Minecraft {e.McVersion} server...");
                var (url, sha1, java) = await MojangServer(e.McVersion);
                await Http.Download(url, Path.Combine(e.Folder, "server.jar"), pct, sha1);
                e.Jar = "server.jar";
                e.JavaMajor = java;
                break;
            }
            case ServerType.Fabric:
            {
                status.Report($"Downloading Minecraft {e.McVersion} server...");
                var (url, sha1, java) = await MojangServer(e.McVersion);
                await Http.Download(url, Path.Combine(e.Folder, "server.jar"), pct, sha1);
                status.Report("Downloading Fabric...");
                var installer = (string)(await Http.GetJson($"{FabricMeta}/installer")).AsArray()
                    .First(v => (bool)v!["stable"]!)!["version"]!;
                await Http.Download($"{FabricMeta}/loader/{e.McVersion}/{e.LoaderVersion}/{installer}/server/jar",
                    Path.Combine(e.Folder, "fabric-server-launch.jar"), pct);
                e.Jar = "fabric-server-launch.jar";
                e.JavaMajor = java;
                break;
            }
            case ServerType.NeoForge:
            {
                e.JavaMajor = await JavaFor(e.McVersion);
                var javaPath = await JavaManager.EnsureJava(e.JavaMajor, status, pct);
                status.Report($"Downloading NeoForge {e.LoaderVersion}...");
                var v = e.LoaderVersion;
                var installer = Path.Combine(e.Folder, $"neoforge-{v}-installer.jar");
                await Http.Download($"{NeoMaven}/releases/net/neoforged/neoforge/{v}/neoforge-{v}-installer.jar", installer, pct);
                status.Report("Installing NeoForge (this can take a few minutes)...");
                pct.Report(-1);
                var code = await RunInstaller(javaPath, installer, e.Folder, log);
                if (code != 0) throw new InvalidOperationException($"The NeoForge installer failed (exit code {code}). See the log above.");
                File.Delete(installer);
                e.Jar = "";
                break;
            }
            case ServerType.Paper:
            {
                status.Report($"Looking up Paper for {e.McVersion}...");
                var (build, url, sha256, stable) = PaperBuild((await PaperJson($"{PaperApi}/versions/{e.McVersion}/builds")).AsArray());
                if (!stable) log($"[Manager] Paper for {e.McVersion} is still experimental. Back up often.");
                status.Report($"Downloading Paper {e.McVersion} build {build}...");
                await Http.Download(url, Path.Combine(e.Folder, "paper.jar"), pct, sha256);
                e.Jar = "paper.jar";
                e.LoaderVersion = $"build {build}";
                e.JavaMajor = await JavaFor(e.McVersion);
                break;
            }
            case ServerType.Calcite:
            {
                var (mc, build) = await CalciteLatest();
                status.Report($"Downloading Calcite beta {build}...");
                var file = OperatingSystem.IsWindows() ? "calcite-server.exe" : "calcite-server";
                var dest = Path.Combine(e.Folder, file);
                await Http.Download($"{CalciteSite}/downloads/beta-{build}/{file}", dest, pct);
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(dest, File.GetUnixFileMode(dest) | UnixFileMode.UserExecute);
                e.McVersion = mc;
                e.LoaderVersion = $"beta {build}";
                e.JavaMajor = 0;
                break;
            }
            default:
                throw new NotSupportedException($"Can't create {e.Type} servers.");
        }
        status.Report("Done");
    }

    static async Task<int> RunInstaller(string java, string installer, string folder, Action<string> log)
    {
        // Installs into the working directory.
        var psi = new ProcessStartInfo(java)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var a in new[] { "-jar", installer, "--installServer" }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.OutputDataReceived += (_, d) => { if (d.Data != null) log(d.Data); };
        p.ErrorDataReceived += (_, d) => { if (d.Data != null) log(d.Data); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        await p.WaitForExitAsync();
        return p.ExitCode;
    }

    /// <summary>Writes eula.txt so the server starts without stopping to ask.</summary>
    public static void AcceptEula(string folder) =>
        File.WriteAllText(Path.Combine(folder, "eula.txt"),
            "# Accepted in MC Server Manager (https://aka.ms/MinecraftEULA)\neula=true\n");

    public static bool EulaAccepted(string folder)
    {
        var f = Path.Combine(folder, "eula.txt");
        return File.Exists(f) && File.ReadAllLines(f).Any(l => l.Trim().Equals("eula=true", StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex(@"beta-(\d+)/calcite-server")] private static partial Regex BetaBuild();
    [GeneratedRegex(@"Minecraft version\s*(?:<[^>]+>\s*)*(\d+(?:\.\d+)+)")] private static partial Regex McVersionText();
}
