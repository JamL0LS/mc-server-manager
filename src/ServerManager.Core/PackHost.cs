using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;

namespace ServerManager.Core;

/// <summary>
/// Gets a server's resource pack to players. A pack Modrinth has is downloaded from there; any other is sent by the app
/// through the front door, so no second port is opened. Only chosen packs can be fetched.
/// </summary>
public static class PackHost
{
    const long MaxBytes = 250L * 1024 * 1024; // the game refuses bigger packs
    static readonly ConcurrentDictionary<string, string> Packs = new();

    static string CopyPath(ServerEntry e) => Path.Combine(e.Folder, "resource-pack-host.zip");
    static string Props(ServerEntry e) => Path.Combine(e.Folder, "server.properties");
    static string Prop(ServerEntry e, string key) => PropertiesFile.Load(Props(e)).LastOrDefault(p => p.Key == key).Value ?? "";
    static void Point(ServerEntry e, string url, string sha1) =>
        PropertiesFile.Save(Props(e), new Dictionary<string, string> { ["resource-pack"] = url, ["resource-pack-sha1"] = sha1 });

    /// <summary>True when this server's settings point at the copy the app holds.</summary>
    public static bool IsHosting(ServerEntry e) =>
        File.Exists(CopyPath(e)) && Prop(e, "resource-pack").EndsWith($"/pack/{Prop(e, "resource-pack-sha1")}.zip");

    public static string Url(string host, string sha1)
    {
        // A saved domain may carry a port; the front door is always on 25565.
        if (host.Count(c => c == ':') == 1) host = host.Split(':')[0];
        else if (host.Contains(':')) host = $"[{host}]";
        return $"http://{host}:{DoorRules.Port}/pack/{sha1}.zip";
    }

    /// <summary>The pack's SHA-1. Throws if Minecraft wouldn't accept the file as a pack.</summary>
    public static string Check(string zipPath)
    {
        if (new FileInfo(zipPath).Length > MaxBytes) throw new InvalidDataException("Minecraft only accepts resource packs up to 250 MB.");
        using (var zip = ZipFile.OpenRead(zipPath))
            if (zip.GetEntry("pack.mcmeta") == null)
                throw new InvalidDataException("That zip has no pack.mcmeta at its top, so it isn't a resource pack.");
        using var f = File.OpenRead(zipPath);
        return Convert.ToHexString(SHA1.HashData(f)).ToLowerInvariant();
    }

    /// <summary>Copies the pack into the server folder and points server.properties at the app's front door.</summary>
    public static void Set(ServerEntry e, string zipPath, string host)
    {
        var sha = Check(zipPath);
        File.Copy(zipPath, CopyPath(e) + ".tmp", true);
        File.Move(CopyPath(e) + ".tmp", CopyPath(e), true);
        Point(e, Url(host, sha), sha);
        Forget(e);
        Packs[$"/pack/{sha}.zip"] = CopyPath(e);
    }

    /// <summary>Players download it from somewhere else, so the app keeps no copy.</summary>
    public static void SetLink(ServerEntry e, string url, string sha1)
    {
        Point(e, url, sha1);
        Forget(e);
        File.Delete(CopyPath(e));
    }

    /// <summary>Serves this server's pack again, e.g. after the app starts.</summary>
    public static void Register(ServerEntry e)
    {
        if (IsHosting(e)) Packs[$"/pack/{Prop(e, "resource-pack-sha1")}.zip"] = CopyPath(e);
    }

    /// <summary>The file behind an address asked of the front door, or null.</summary>
    public static string? Find(string path) => Packs.GetValueOrDefault(path);

    /// <summary>Rewrites the address, because a home's public IP changes now and then.</summary>
    public static void Readdress(ServerEntry e, string host)
    {
        if (IsHosting(e)) Point(e, Url(host, Prop(e, "resource-pack-sha1")), Prop(e, "resource-pack-sha1"));
    }

    public static void Remove(ServerEntry e)
    {
        if (IsHosting(e)) Point(e, "", "");
        Forget(e);
        File.Delete(CopyPath(e));
    }

    static void Forget(ServerEntry e)
    {
        foreach (var p in Packs.Where(p => p.Value == CopyPath(e)).ToList()) Packs.TryRemove(p.Key, out _);
    }
}
