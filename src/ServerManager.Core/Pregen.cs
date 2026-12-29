using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace ServerManager.Core;

/// <summary>
/// Makes land before anyone walks there, with the server's own /forceload, so it works without mods.
/// 256 chunks (the command's limit) are held loaded until they are saved, then let go. Overworld only.
/// </summary>
public class Pregen(ServerEntry entry, Action<string> send, Func<bool> running)
{
    public TimeSpan Poll { get; set; } = TimeSpan.FromSeconds(5);
    public TimeSpan Flush { get; set; } = TimeSpan.FromSeconds(2);
    public TimeSpan Stuck { get; set; } = TimeSpan.FromMinutes(5);

    static string Marker(ServerEntry e) => Path.Combine(e.Folder, "pregen-loaded.txt");

    /// <summary>16x16 chunk squares covering radius blocks around a point, nearest first.</summary>
    public static List<(int X, int Z)> Batches(int blockX, int blockZ, int radius)
    {
        int x1 = (blockX - radius) >> 8, x2 = (blockX + radius - 1) >> 8, z1 = (blockZ - radius) >> 8, z2 = (blockZ + radius - 1) >> 8;
        return (from x in Enumerable.Range(x1, x2 - x1 + 1)
                from z in Enumerable.Range(z1, z2 - z1 + 1)
                orderby Math.Pow(x * 256 + 128 - blockX, 2) + Math.Pow(z * 256 + 128 - blockZ, 2)
                select (x, z)).ToList();
    }

    /// <summary>The chunks named in the answer to "forceload query".</summary>
    public static List<(int X, int Z)> Loaded(string line) => !line.Contains("force loaded chunk") ? [] :
        Regex.Matches(line[(line.IndexOf("force loaded chunk") + 1)..], @"\[(-?\d+), (-?\d+)\]").Select(m => (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value))).ToList();

    /// <summary>keep: chunks that were force loaded before, which must still be afterwards.</summary>
    public async Task Run(int blockX, int blockZ, int radius, List<(int X, int Z)> keep, IProgress<(int Done, int Total)>? progress, CancellationToken stop)
    {
        var batches = Batches(blockX, blockZ, radius);
        for (int n = 0; n < batches.Count; n++)
        {
            progress?.Report((n, batches.Count));
            var (bx, bz) = batches[n];
            stop.ThrowIfCancellationRequested();
            if (Done(bx, bz)) continue; // made earlier, so a second run carries on where the first ended
            if (!running()) throw new IOException("The server stopped. Run it again to carry on.");
            File.WriteAllLines(Marker(entry), [$"{bx} {bz}", .. keep.Select(k => $"{k.X} {k.Z}")]);
            send($"forceload add {bx * 256} {bz * 256} {bx * 256 + 255} {bz * 256 + 255}");
            try
            {
                var until = DateTime.UtcNow + Stuck;
                do
                {
                    await Task.Delay(Poll, stop);
                    if (!running()) throw new IOException("The server stopped. Run it again to carry on.");
                    send("save-all flush"); // chunks only count once they are on disk
                    await Task.Delay(Flush, stop);
                    if (DateTime.UtcNow > until) throw new IOException("No progress for 5 minutes. The server may be paused or overloaded.");
                } while (!Done(bx, bz));
            }
            finally { if (running()) Release(entry, send); }
        }
        progress?.Report((batches.Count, batches.Count));
    }

    /// <summary>Lets go of chunks a run left loaded, e.g. because the server was stopped halfway.</summary>
    public static void Release(ServerEntry e, Action<string> send)
    {
        if (!File.Exists(Marker(e))) return;
        var lines = File.ReadAllLines(Marker(e)).Select(l => l.Split(' ')).Where(p => p.Length == 2).Select(p => (X: int.Parse(p[0]), Z: int.Parse(p[1]))).ToList();
        if (lines.Count > 0)
        {
            var (x, z) = lines[0];
            send($"forceload remove {x * 256} {z * 256} {x * 256 + 255} {z * 256 + 255}");
            foreach (var (cx, cz) in lines.Skip(1).Where(c => c.X >> 4 == x && c.Z >> 4 == z)) send($"forceload add {cx * 16} {cz * 16}");
        }
        File.Delete(Marker(e));
    }

    /// <summary>True when all 256 chunks of the square are fully generated on disk.</summary>
    bool Done(int bx, int bz)
    {
        var file = Path.Combine(WorldMap.RegionDir(Content.WorldDir(entry)), $"r.{bx >> 1}.{bz >> 1}.mca");
        try
        {
            if (!File.Exists(file)) return false;
            byte[] data;
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                data = new byte[f.Length];
                f.ReadExactly(data);
            }
            if (data.Length < 8192) return false;
            for (int x = 0; x < 16; x++)
                for (int z = 0; z < 16; z++)
                    if (!Full(data, (bx & 1) * 16 + x + ((bz & 1) * 16 + z) * 32)) return false;
            return true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidCastException or ArgumentException) { return false; } // being written right now
    }

    static bool Full(byte[] region, int i)
    {
        int offset = (BinaryPrimitives.ReadInt32BigEndian(region.AsSpan(i * 4)) >>> 8) * 4096;
        if (offset == 0 || offset + 5 > region.Length) return false;
        int len = BinaryPrimitives.ReadInt32BigEndian(region.AsSpan(offset));
        if ((region[offset + 4] & 0x80) != 0) return true; // too big for the region file: only finished chunks get that big
        using var raw = new MemoryStream(region, offset + 5, len - 1);
        using Stream s = region[offset + 4] switch
        {
            1 => new GZipStream(raw, CompressionMode.Decompress),
            2 => new ZLibStream(raw, CompressionMode.Decompress),
            3 => raw,
            _ => throw new InvalidDataException(),
        };
        var chunk = Nbt.Read(new BufferedStream(s));
        if (chunk.GetValueOrDefault("Level") is Dictionary<string, object> level) chunk = level;
        return (chunk.GetValueOrDefault("status") ?? chunk.GetValueOrDefault("Status")) is "minecraft:full" or "full";
    }
}

public static class BorderCommands
{
    /// <summary>The console commands for a square border. seconds 0 moves it at once.</summary>
    public static string[] For(string mcVersion, int x, int z, int size, int seconds)
    {
        // From 1.21.11 a bare number means ticks, and older versions don't know the "s".
        var parts = mcVersion.Split('.', '-').Select(p => int.TryParse(p, out var n) ? n : 0).Concat([0, 0, 0]).ToArray();
        var ticks = parts[0] >= 26 || (parts[0] == 1 && (parts[1] > 21 || (parts[1] == 21 && parts[2] >= 11)));
        var time = seconds <= 0 ? "" : ticks ? $" {seconds}s" : $" {seconds}";
        return [$"worldborder center {x} {z}", $"worldborder set {Math.Clamp(size, 1, 59_999_968)}{time}"];
    }
}
