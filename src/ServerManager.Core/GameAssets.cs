using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ServerManager.Core;

/// <summary>Finds a Minecraft client on this PC. Its pictures are read from there and never copied.</summary>
public static class GameFinder
{
    /// <summary>The newest installed client .jar, or null. A folder the user picked is searched first.</summary>
    public static string? Newest(string? picked = null)
    {
        if (!string.IsNullOrEmpty(picked) && In(picked) is { } own) return own;
        return Best(Folders().SelectMany(f => Search(f, 3)));
    }

    /// <summary>The newest client in a folder the user points at.</summary>
    public static string? In(string folder) => Best(Search(folder, 8));

    /// <summary>The version a client .jar is, like "26.4.1".</summary>
    public static string Name(string jar)
    {
        try
        {
            using var zip = ZipFile.OpenRead(jar);
            using var s = zip.GetEntry("version.json")!.Open();
            return JsonNode.Parse(s)!["name"]!.ToString();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NullReferenceException) { return ""; }
    }

    static IEnumerable<string> Folders()
    {
        var data = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return Path.Combine(data, ".minecraft", "versions");
        yield return Path.Combine(data, "PrismLauncher", "libraries", "com", "mojang", "minecraft");
        yield return Path.Combine(data, "ModrinthApp", "meta", "versions");
        yield return Path.Combine(home, "curseforge", "minecraft", "Install", "versions");
    }

    static IEnumerable<string> Search(string dir, int depth)
    {
        try
        {
            return File.Exists(dir) ? [dir] : !Directory.Exists(dir) ? [] : Directory.EnumerateFiles(dir, "*.jar", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = depth, IgnoreInaccessible = true })
                .Where(f => new FileInfo(f).Length > 8_000_000).Take(400).ToList(); // clients are big, libraries and mods mostly aren't
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Finished versions win over snapshots, then the newest world format wins.</summary>
    static string? Best(IEnumerable<string> jars) =>
        jars.Select(j => (Jar: j, V: Version(j))).Where(j => j.V > 0).OrderByDescending(j => j.V).Select(j => j.Jar).FirstOrDefault();

    /// <summary>How new a client is, or 0 if the file isn't a client this app can use (1.21 and newer have every block the pages show).</summary>
    static long Version(string jar)
    {
        try
        {
            using var zip = new ZipArchive(new FileStream(jar, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            if (zip.GetEntry("version.json") is not { } v || zip.GetEntry("assets/minecraft/blockstates/vault.json") == null) return 0;
            using var s = v.Open();
            var j = JsonNode.Parse(s)!;
            return ((bool?)j["stable"] ?? false ? 1_000_000 : 0) + (int)j["world_version"]!;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException or NullReferenceException) { return 0; }
    }
}

/// <summary>A picture's pixels, with every frame of a moving one below each other.</summary>
public sealed class Tex
{
    public required byte[] Rgba;
    public required int W, H;
    public int Frames = 1, FrameTime = 1;
    public bool Smooth;
    public int[]? Order;
    /// <summary>Has holes; is see-through like ice.</summary>
    public bool Cut, Thin;
    bool? _grey;

    public Tex Sorted()
    {
        int low = 0, mid = 0;
        for (int q = 3; q < Rgba.Length; q += 4) { if (Rgba[q] < 128) low++; if (Rgba[q] > 8 && Rgba[q] < 250) mid++; }
        (Cut, Thin) = (low > 0, mid > Rgba.Length / 80);
        return this;
    }

    /// <summary>A mod colours its plants in code this app can't read. A grey picture that asks for a colour gets the biome's green.</summary>
    public bool Grey
    {
        get
        {
            if (_grey is { } known) return known;
            int n = 0, k = 0;
            for (int i = 0; i < Rgba.Length; i += 4)
                if (Rgba[i + 3] > 128) { n++; if (Math.Max(Rgba[i], Math.Max(Rgba[i + 1], Rgba[i + 2])) - Math.Min(Rgba[i], Math.Min(Rgba[i + 1], Rgba[i + 2])) < 12) k++; }
            return (_grey = n > 0 && k > n * .9).Value;
        }
    }

    /// <summary>The two frames to mix at a game tick, how much of the second, and a number that changes when the picture does.</summary>
    public (int A, int B, float Mix, int Id) At(double tick)
    {
        var n = Order?.Length ?? Frames;
        var s = tick / FrameTime;
        var i = (int)(Math.Floor(s) % n);
        if (i < 0) i += n;
        var j = (i + 1) % n;
        var m = Smooth ? (int)((s - Math.Floor(s)) * 5) : 0;
        return (Order?[i] ?? i, Order?[j] ?? j, m / 5f, i * 8 + m);
    }
}

/// <summary>Reads block states, models and pictures out of the game's .jar and mods' .jars, the way the game does. Nothing is written to disk.</summary>
public sealed class GameAssets : IDisposable
{
    /// <summary>Turns a .png into pixels. The app sets this, because this library has no picture reader.</summary>
    public static Func<byte[], (int W, int H, byte[] Rgba)?> Decode { get; set; } = _ => null;

    readonly List<(ZipArchive Zip, Dictionary<string, ZipArchiveEntry> Files)> _jars = [];
    readonly ConcurrentDictionary<string, Tex?> _tex = new();
    readonly ConcurrentDictionary<string, JsonObject?> _json = new();

    /// <summary>The game first, then mods. A later file wins over an earlier one, like a resource pack.</summary>
    public GameAssets(IEnumerable<string> jars)
    {
        foreach (var j in jars)
            try
            {
                var zip = new ZipArchive(new FileStream(j, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                var files = new Dictionary<string, ZipArchiveEntry>();
                foreach (var e in zip.Entries) if (e.FullName.StartsWith("assets/")) files[e.FullName] = e;
                _jars.Add((zip, files));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { } // a broken mod only loses its own pictures
    }

    public static (string Space, string Path) Split(string id) => id.IndexOf(':') is >= 0 and var i ? (id[..i], id[(i + 1)..]) : ("minecraft", id);
    public static string Full(string id) => id.Contains(':') ? id : "minecraft:" + id;

    byte[]? Read(string path)
    {
        for (int i = _jars.Count - 1; i >= 0; i--)
            if (_jars[i].Files.TryGetValue(path, out var e))
                lock (_jars[i].Zip) // one reader at a time per zip
                    try
                    {
                        using var s = e.Open();
                        using var ms = new MemoryStream();
                        s.CopyTo(ms);
                        return ms.ToArray();
                    }
                    catch (Exception x) when (x is InvalidDataException or IOException or ObjectDisposedException) { return null; }
        return null;
    }

    /// <summary>A file from assets, like ("blockstates", "minecraft:stone").</summary>
    public JsonObject? Json(string folder, string id)
    {
        var (n, p) = Split(id);
        return _json.GetOrAdd($"assets/{n}/{folder}/{p}.json", path =>
        {
            try { return Read(path) is { } b ? JsonNode.Parse(b, documentOptions: new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject : null; }
            catch (JsonException) { return null; }
        });
    }

    /// <summary>A picture by its place under textures/, like "minecraft:block/stone". Null if there is none.</summary>
    public Tex? Texture(string id) => _tex.GetOrAdd(Full(id), full =>
    {
        var (n, p) = Split(full);
        if (Read($"assets/{n}/textures/{p}.png") is not { } png || Decode(png) is not var (w, h, px)) return null;
        var t = new Tex { Rgba = px, W = w, H = h };
        JsonNode? a = null;
        try { a = Read($"assets/{n}/textures/{p}.png.mcmeta") is { } meta ? JsonNode.Parse(meta)?["animation"] : null; } catch (JsonException) { }
        if (a is JsonObject)
        {
            t.W = (int?)a["width"] ?? (a["height"] == null ? Math.Min(w, h) : w);
            t.H = (int?)a["height"] ?? t.W;
            if (t.W != w || t.H <= 0) (t.W, t.H) = (w, h); // side by side frames aren't used by the game
            t.Frames = Math.Max(1, h / t.H);
            t.FrameTime = Math.Max(1, (int?)a["frametime"] ?? 1);
            t.Smooth = (bool?)a["interpolate"] ?? false;
            if (a["frames"] is JsonArray fr) // frames may each have their own time: repeat them so every step is one frametime
            {
                var order = fr.SelectMany(f => f is JsonObject o ? Enumerable.Repeat((int)o["index"]!, Math.Max(1, (int)Math.Round((double)((int?)o["time"] ?? t.FrameTime) / t.FrameTime))) : [(int)f!])
                    .Where(i => i >= 0 && i < t.Frames).ToArray();
                if (order.Length > 0) t.Order = order;
            }
        }
        return t.Sorted();
    });

    /// <summary>The first of these pictures that exists. The game renames some between versions.</summary>
    public Tex? Texture(params string[] ids) => ids.Select(i => Texture(i)).FirstOrDefault(t => t != null);

    public IEnumerable<string> List(string prefix) => _jars.SelectMany(j => j.Files.Keys).Where(f => f.StartsWith(prefix)).Distinct();

    public void Dispose() { foreach (var j in _jars) lock (j.Zip) j.Zip.Dispose(); }
}
