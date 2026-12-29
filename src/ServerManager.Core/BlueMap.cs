using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace ServerManager.Core;

/// <summary>
/// Runs BlueMap's standalone program beside the app: it draws a 3D map from a world's files and serves it
/// as a web page on this PC only. Nothing is added to the server folder.
/// </summary>
public sealed class BlueMap : IDisposable
{
    public const string Version = "5.31"; // supports Minecraft 1.13.2 to 26.4
    public const int Java = 25;
    static readonly string Url = $"https://github.com/BlueMap-Minecraft/BlueMap/releases/download/v{Version}/bluemap-{Version}-cli.jar";

    static string Root => Path.Combine(AppPaths.DataDir, "bluemap");
    static string Jar => Path.Combine(Root, $"bluemap-{Version}-cli.jar");

    readonly Process _proc;

    /// <summary>Where the map page is served.</summary>
    public string Address { get; }
    /// <summary>The world folder being drawn.</summary>
    public string World { get; }
    /// <summary>The newest line BlueMap printed.</summary>
    public string LastLine { get; private set; } = "";
    public bool Running => !_proc.HasExited;

    BlueMap(Process proc, string world, int port)
    {
        (_proc, World, Address) = (proc, world, $"http://127.0.0.1:{port}/");
        proc.OutputDataReceived += (_, d) => Take(d.Data);
        proc.ErrorDataReceived += (_, d) => Take(d.Data);
    }

    void Take(string? line)
    {
        // Java's own notes and blank lines say nothing about the map.
        if (!string.IsNullOrWhiteSpace(line) && !line.StartsWith("Picked up ") && !line.StartsWith("WARNING:")) LastLine = line.Trim();
    }

    /// <summary>Downloads what's missing and starts drawing. BlueMap also downloads Minecraft's own game file,
    /// so only call this after the user has accepted Mojang's EULA.</summary>
    public static async Task<BlueMap> Start(ServerEntry e, IProgress<string>? status = null)
    {
        var world = Content.WorldDir(e);
        if (!File.Exists(Path.Combine(world, "level.dat")))
            throw new IOException("Start the server once first, so there is a world to draw.");
        var java = await JavaManager.EnsureJava(Java, status);
        if (!File.Exists(Jar))
        {
            status?.Report($"Downloading BlueMap {Version}...");
            await Http.Download(Url, Jar);
        }
        var port = FreePort();
        var dir = Path.Combine(Root, "maps", $"{e.Id}-{AppPaths.SafeName(Path.GetFileName(world), "world")}");
        WriteConfig(e, dir, Path.Combine(Root, "data"), port);

        var psi = new ProcessStartInfo(java)
        {
            WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in Args(e)) psi.ArgumentList.Add(a);
        var proc = new Process { StartInfo = psi };
        var map = new BlueMap(proc, world, port);
        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        return map;
    }

    public static List<string> Args(ServerEntry e)
    {
        // render, keep watching for changes, serve the page
        List<string> args = ["-Xmx2G", "-jar", Jar, "-c", ".", "-r", "-u", "-w"];
        if (e.McVersion != "") args.AddRange(["-v", e.McVersion]);
        var mods = Path.Combine(e.Folder, "mods"); // modded blocks are drawn from the mod files
        if (e.Type is ServerType.Fabric or ServerType.NeoForge && Directory.Exists(mods)) args.AddRange(["-n", mods]);
        return args;
    }

    /// <summary>Writes the settings BlueMap reads; it makes the rest itself.</summary>
    public static void WriteConfig(ServerEntry e, string dir, string data, int port)
    {
        static string Text(string s) => "\"" + s.Replace('\\', '/').Replace("\"", "\\\"") + "\"";
        var maps = Path.Combine(dir, "maps");
        Directory.CreateDirectory(maps);
        File.WriteAllText(Path.Combine(dir, "core.conf"),
            $"accept-download: true\ndata: {Text(data)}\nrender-thread-count: 1\nmetrics: false\n");
        // 127.0.0.1: only this PC can open the map.
        File.WriteAllText(Path.Combine(dir, "webserver.conf"),
            $"enabled: true\nwebroot: \"web\"\nip: \"127.0.0.1\"\nport: {port}\n");

        var world = Content.WorldDir(e);
        var (x, z) = WorldMap.Spawn(world);
        foreach (var old in Directory.GetFiles(maps, "*.conf")) File.Delete(old);
        void Map(string id, string name, string dimension, int sorting, string extra) =>
            File.WriteAllText(Path.Combine(maps, id + ".conf"),
                $"world: {Text(MapWorld(world, dimension))}\ndimension: \"minecraft:{dimension}\"\nname: \"{name}\"\nsorting: {sorting}\n{extra}");

        Map("overworld", "Overworld", "overworld", 0, $"start-pos: {{ x: {x}, z: {z} }}\nambient-light: 0.1\ncave-detection-ocean-floor: -5\n");
        if (Worlds.DimensionDirs(e, "DIM-1").Count > 0)
            Map("nether", "Nether", "the_nether", 1, "sky-color: \"#290000\"\nvoid-color: \"#150000\"\nambient-light: 0.6\nremove-caves-below-y: -10000\n" +
                "render-mask: [ {}, { subtract: true, min-y: 90, max-y: 127 } ]\n"); // cuts off the bedrock roof
        if (Worlds.DimensionDirs(e, "DIM1").Count > 0)
            Map("end", "End", "the_end", 2, "sky-color: \"#080010\"\nvoid-color: \"#080010\"\nambient-light: 0.6\nremove-caves-below-y: -10000\n");
    }

    // Paper before 26.1 keeps the Nether and End in folders beside the world.
    static string MapWorld(string world, string dimension)
    {
        var (side, dim) = dimension switch { "the_nether" => ("_nether", "DIM-1"), "the_end" => ("_the_end", "DIM1"), _ => ("", "") };
        return side != "" && Directory.Exists(Path.Combine(world + side, dim)) ? world + side : world;
    }

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    /// <summary>True once the map page answers.</summary>
    public async Task<bool> Ready()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var r = await Http.Client.GetAsync(Address, cts.Token);
            return r.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { return false; }
    }

    public void Dispose()
    {
        try
        {
            if (!_proc.HasExited) { _proc.Kill(true); _proc.WaitForExit(5000); }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } // already gone
    }
}
