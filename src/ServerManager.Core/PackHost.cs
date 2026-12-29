using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;

namespace ServerManager.Core;

/// <summary>
/// Serves a server's resource pack to players while the app is open. Only the chosen packs can be fetched:
/// an address either matches one exactly or gets "not found".
/// </summary>
public static class PackHost
{
    const long MaxBytes = 250L * 1024 * 1024; // the game refuses bigger packs
    static readonly ConcurrentDictionary<string, string> Packs = new();
    static MiniHttp? _http;

    static string CopyPath(ServerEntry e) => Path.Combine(e.Folder, "resource-pack-host.zip");
    static string Props(ServerEntry e) => Path.Combine(e.Folder, "server.properties");
    static string Prop(ServerEntry e, string key) => PropertiesFile.Load(Props(e)).LastOrDefault(p => p.Key == key).Value ?? "";
    static string Sha1(string file) { using var f = File.OpenRead(file); return Convert.ToHexString(SHA1.HashData(f)).ToLowerInvariant(); }

    /// <summary>True when this server's settings point at the copy the app holds.</summary>
    public static bool IsHosting(ServerEntry e) =>
        File.Exists(CopyPath(e)) && Prop(e, "resource-pack").EndsWith($"/pack/{Prop(e, "resource-pack-sha1")}.zip");

    public static string Url(string host, int port, string sha1)
    {
        // A saved domain may carry the game's port; the pack has its own.
        if (host.Count(c => c == ':') == 1) host = host.Split(':')[0];
        else if (host.Contains(':')) host = $"[{host}]";
        return $"http://{host}:{port}/pack/{sha1}.zip";
    }

    /// <summary>Copies the pack into the server folder and points server.properties at it.</summary>
    public static void Set(ServerEntry e, string zipPath, string host, int port)
    {
        if (new FileInfo(zipPath).Length > MaxBytes) throw new InvalidDataException("Minecraft only accepts resource packs up to 250 MB.");
        using (var zip = ZipFile.OpenRead(zipPath))
            if (zip.GetEntry("pack.mcmeta") == null)
                throw new InvalidDataException("That zip has no pack.mcmeta at its top, so it isn't a resource pack.");
        Start(port);
        File.Copy(zipPath, CopyPath(e) + ".tmp", true);
        File.Move(CopyPath(e) + ".tmp", CopyPath(e), true);
        var sha = Sha1(CopyPath(e));
        PropertiesFile.Save(Props(e), new Dictionary<string, string> { ["resource-pack"] = Url(host, port, sha), ["resource-pack-sha1"] = sha });
        Packs[$"/pack/{sha}.zip"] = CopyPath(e);
    }

    /// <summary>Serves this server's pack again, e.g. after the app starts.</summary>
    public static void Register(ServerEntry e, int port)
    {
        if (!IsHosting(e)) return;
        Start(port);
        Packs[$"/pack/{Prop(e, "resource-pack-sha1")}.zip"] = CopyPath(e);
    }

    /// <summary>Rewrites the address, because a home's public IP changes now and then.</summary>
    public static void Readdress(ServerEntry e, string host, int port)
    {
        if (IsHosting(e)) PropertiesFile.Save(Props(e), new Dictionary<string, string> { ["resource-pack"] = Url(host, port, Prop(e, "resource-pack-sha1")) });
    }

    public static void Remove(ServerEntry e)
    {
        if (IsHosting(e)) PropertiesFile.Save(Props(e), new Dictionary<string, string> { ["resource-pack"] = "", ["resource-pack-sha1"] = "" });
        foreach (var p in Packs.Where(p => p.Value == CopyPath(e)).ToList()) Packs.TryRemove(p.Key, out _);
        File.Delete(CopyPath(e));
    }

    static void Start(int port)
    {
        if (_http?.Port == port) return;
        var next = new MiniHttp(port, r => Task.FromResult(
            r.Method is "GET" or "HEAD" && Packs.TryGetValue(r.Path, out var file) && File.Exists(file)
                ? new HttpResp(200, "application/zip", "", File: file)
                : HttpResp.Text(404, "Not found")));
        _http?.Dispose();
        _http = next;
    }
}
