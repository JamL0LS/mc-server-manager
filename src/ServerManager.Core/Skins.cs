using System.Collections.Concurrent;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ServerManager.Core;

public record Skin(Tex Tex, bool Slim);

/// <summary>Players' own skins, found by the account id the server knows them by. Mojang's profile service has them.</summary>
public static class Skins
{
    static readonly ConcurrentDictionary<string, Task<Skin?>> Known = new();
    static readonly TimeSpan Fresh = TimeSpan.FromHours(12);

    static string Dir => Path.Combine(AppPaths.DataDir, "skins");

    /// <summary>The account id of a player, from the files the server keeps. Null if it has never seen the name.</summary>
    public static string? Uuid(string folder, string name)
    {
        foreach (var f in PlayerLists.Files.Prepend("usercache.json"))
            if (PlayerLists.Load(folder, f).FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } p && Guid.TryParse(p.Uuid, out var id)) return id.ToString();
        return null;
    }

    /// <summary>The player's skin, or null if there is none or it can't be reached. Asked once per run, and kept on disk for half a day because Mojang limits how often it may be asked.</summary>
    public static Task<Skin?> Get(string uuid) => Known.GetOrAdd(uuid, async id =>
    {
        try { return await Task.Run(() => Load(id)); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException) { return null; }
    });

    static async Task<Skin?> Load(string uuid)
    {
        var id = Guid.Parse(uuid).ToString("N");
        // Version 4 ids are real accounts; offline servers make up version 3 ids that Mojang doesn't know.
        if (id[12] != '4') return null;
        var file = new[] { true, false }.Select(slim => (Slim: slim, Path: Path.Combine(Dir, id + (slim ? "-slim.png" : ".png")))).FirstOrDefault(f => File.Exists(f.Path));
        if (file.Path != null && DateTime.UtcNow - File.GetLastWriteTimeUtc(file.Path) < Fresh) return Read(await File.ReadAllBytesAsync(file.Path), file.Slim);
        try
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var profile = await Http.Client.GetStringAsync($"https://sessionserver.mojang.com/session/minecraft/profile/{id}", stop.Token);
            if (Address(profile) is not var (url, slim)) return null;
            var png = await Http.Client.GetByteArrayAsync(url, stop.Token);
            if (Read(png, slim) is not { } skin) return null;
            Directory.CreateDirectory(Dir);
            if (file.Path != null) File.Delete(file.Path);
            await File.WriteAllBytesAsync(Path.Combine(Dir, id + (slim ? "-slim.png" : ".png")), png);
            return skin;
        }
        catch (Exception e) when (file.Path != null && e is HttpRequestException or TaskCanceledException) { return Read(await File.ReadAllBytesAsync(file.Path!), file.Slim); } // an older skin beats none
    }

    /// <summary>Where a profile says its skin is, and whether the arms are slim. Only Mojang's own picture address counts.</summary>
    public static (string Url, bool Slim)? Address(string profile)
    {
        if (string.IsNullOrWhiteSpace(profile) || JsonNode.Parse(profile)?["properties"] is not JsonArray props) return null;
        var value = props.FirstOrDefault(p => (string?)p?["name"] == "textures")?["value"]?.ToString();
        if (value == null || JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(value)))?["textures"]?["SKIN"] is not { } skin) return null;
        return Uri.TryCreate((string?)skin["url"], UriKind.Absolute, out var u) && u.Host == "textures.minecraft.net"
            ? ("https://textures.minecraft.net" + u.AbsolutePath, (string?)skin["metadata"]?["model"] == "slim") : null;
    }

    static Skin? Read(byte[] png, bool slim)
    {
        if (GameAssets.Decode(png) is not var (w, h, px) || w != 64 || h is not (32 or 64)) return null;
        if (h == 32) // from before 1.8: both arms and both legs share one picture
        {
            var n = new byte[64 * 64 * 4];
            px.CopyTo(n, 0);
            for (int y = 0; y < 16; y++)
            {
                Array.Copy(px, ((16 + y) * 64) * 4, n, ((48 + y) * 64 + 16) * 4, 64);
                Array.Copy(px, ((16 + y) * 64 + 40) * 4, n, ((48 + y) * 64 + 32) * 4, 64);
            }
            px = n;
        }
        return new(new Tex { Rgba = px, W = 64, H = 64 }.Sorted(), slim);
    }

    static readonly string[] Names = ["alex", "ari", "efe", "kai", "makena", "noor", "steve", "sunny", "zuri"];

    /// <summary>The skin the game itself gives a player who has none, from the installed game.</summary>
    public static Skin? Default(string? uuid, GameAssets game)
    {
        var n = 15; // Steve
        if (Guid.TryParse(uuid, out var g))
        {
            var s = g.ToString("N");
            long a = Convert.ToInt64(s[..16], 16), b = Convert.ToInt64(s[16..], 16), x = a ^ b;
            var hash = (int)(x >> 32) ^ (int)x;
            n = (hash % 18 + 18) % 18;
        }
        return game.Texture($"entity/player/{(n < 9 ? "slim" : "wide")}/{Names[n % 9]}") is { } t ? new(t, n < 9) : null;
    }

    /// <summary>The 8 by 8 face with the hat over it, as BGRA.</summary>
    public static uint[] Face(Tex t)
    {
        var o = new uint[64];
        for (int i = 0; i < 64; i++)
        {
            int x = 8 + i % 8, y = 8 + i / 8, p = (y * t.W + x) * 4, q = (y * t.W + x + 32) * 4;
            if (t.Rgba[q + 3] > 128) p = q;
            o[i] = Vox.Pack(new Vector3(t.Rgba[p], t.Rgba[p + 1], t.Rgba[p + 2]), 1);
        }
        return o;
    }
}
