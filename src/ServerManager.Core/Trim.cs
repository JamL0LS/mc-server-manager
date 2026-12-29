using System.Buffers.Binary;
using System.IO.Compression;

namespace ServerManager.Core;

/// <summary>
/// Removes chunks nobody has spent time in, so a world takes less room. Minecraft makes them again when someone goes there.
/// Every doubt keeps the chunk: unreadable, no time recorded, near spawn, or near a chunk that was used.
/// </summary>
public static class Trim
{
    const int Margin = 2;      // chunks kept around every used chunk
    const int SpawnKeep = 16;  // chunks kept around spawn and 0,0, in every dimension

    public record Result(int Chunks, int Removed, long Bytes, string? Backup = null);

    /// <summary>Counts what a trim would remove. Changes nothing.</summary>
    public static Task<Result> Preview(ServerEntry e, int minSeconds, IProgress<double>? pct = null) =>
        Task.Run(() => Run(e, minSeconds, false, pct));

    /// <summary>Makes a full "before-trim" backup, checks it holds every file about to change, then trims.</summary>
    public static async Task<Result> Apply(ServerEntry e, int minSeconds, IProgress<string>? status = null, IProgress<double>? pct = null)
    {
        CheckClosed(e);
        var backup = await Backups.Create(e, "before-trim", status, pct);
        status?.Report("Trimming the world...");
        return await Task.Run(() =>
        {
            CheckClosed(e);
            using (var zip = ZipFile.OpenRead(backup))
                foreach (var file in Dimensions(e).SelectMany(d => new[] { "region", "entities", "poi" }.SelectMany(k => Regions(Path.Combine(d, k)))))
                {
                    var rel = Path.GetRelativePath(e.Folder, file.Path).Replace('\\', '/');
                    if (zip.GetEntry(rel)?.Length != new FileInfo(file.Path).Length)
                        throw new IOException($"The backup is missing {rel}, so nothing was trimmed.");
                }
            return Run(e, minSeconds, true, pct) with { Backup = backup };
        });
    }

    /// <summary>A server started outside the app holds session.lock; trimming under it would wreck the world.</summary>
    public static void CheckClosed(ServerEntry e)
    {
        var path = Path.Combine(Content.WorldDir(e), "session.lock");
        if (!File.Exists(path)) return;
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            if (!OperatingSystem.IsMacOS()) { f.Lock(0, 1); f.Unlock(0, 1); }
        }
        catch (IOException) { throw new IOException("The world is open in a running server. Stop it first."); }
    }

    /// <summary>Every folder that has a region folder: the Overworld, Nether, End and any a mod adds.</summary>
    static List<string> Dimensions(ServerEntry e)
    {
        var world = Content.WorldDir(e);
        return new[] { world, world + "_nether", world + "_the_end" }.Where(Directory.Exists)
            .SelectMany(w => Directory.GetDirectories(w, "region", SearchOption.AllDirectories))
            .Select(r => Path.GetDirectoryName(r)!).ToList();
    }

    static IEnumerable<(string Path, int X, int Z)> Regions(string dir)
    {
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.GetFiles(dir, "r.*.mca"))
        {
            var p = System.IO.Path.GetFileName(f).Split('.');
            if (p.Length == 4 && int.TryParse(p[1], out var x) && int.TryParse(p[2], out var z)) yield return (f, x, z);
        }
    }

    static Result Run(ServerEntry e, int minSeconds, bool apply, IProgress<double>? pct)
    {
        var dims = Dimensions(e);
        var (sx, sz) = WorldMap.Spawn(Content.WorldDir(e));
        var total = Math.Max(1, dims.Sum(d => Regions(Path.Combine(d, "region")).Count()));
        int chunks = 0, removed = 0, done = 0;
        long bytes = 0;
        foreach (var dim in dims)
        {
            var all = new List<(int X, int Z)>();
            var keep = new HashSet<(int, int)>();
            foreach (var (path, rx, rz) in Regions(Path.Combine(dim, "region")))
            {
                pct?.Report((double)done++ / total);
                var data = File.ReadAllBytes(path);
                if (data.Length < 8192) continue;
                // Rewrite leaves a broken file as it is, so its animals and job sites must stay too.
                var broken = Enumerable.Range(0, 1024).Any(i => BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(i * 4)) is var loc && loc != 0
                    && ((loc >>> 8) < 2 || (loc >>> 8) * 4096L >= data.Length || (loc & 0xFF) == 0));
                for (int i = 0; i < 1024; i++)
                {
                    if (BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(i * 4)) == 0) continue;
                    int cx = rx * 32 + i % 32, cz = rz * 32 + i / 32;
                    if (!broken) all.Add((cx, cz));
                    if (InhabitedTicks(data, i) is { } ticks && ticks < minSeconds * 20L && !Near(cx, cz, 0, 0) && !Near(cx, cz, sx >> 4, sz >> 4)) continue;
                    for (int x = -Margin; x <= Margin; x++)
                        for (int z = -Margin; z <= Margin; z++) keep.Add((cx + x, cz + z));
                }
            }
            var gone = all.Where(c => !keep.Contains(c)).ToHashSet();
            chunks += all.Count;
            removed += gone.Count;
            if (gone.Count == 0) continue;
            // The same chunks also leave entities/ and poi/, or their animals and villager job sites would be doubled.
            foreach (var kind in new[] { "region", "entities", "poi" })
                foreach (var (path, rx, rz) in Regions(Path.Combine(dim, kind)))
                    bytes += Rewrite(path, rx, rz, gone, apply);
        }
        return new Result(chunks, removed, bytes);
    }

    static bool Near(int x, int z, int midX, int midZ) => Math.Abs(x - midX) <= SpawnKeep && Math.Abs(z - midZ) <= SpawnKeep;

    /// <summary>Ticks players have spent near the chunk, or null if that can't be read.</summary>
    static long? InhabitedTicks(byte[] region, int index)
    {
        try
        {
            int offset = (BinaryPrimitives.ReadInt32BigEndian(region.AsSpan(index * 4)) >>> 8) * 4096;
            int len = BinaryPrimitives.ReadInt32BigEndian(region.AsSpan(offset));
            using var raw = new MemoryStream(region, offset + 5, len - 1);
            using Stream s = region[offset + 4] switch // LZ4 and chunks stored outside the file are kept
            {
                1 => new GZipStream(raw, CompressionMode.Decompress),
                2 => new ZLibStream(raw, CompressionMode.Decompress),
                3 => raw,
                _ => throw new InvalidDataException(),
            };
            var chunk = Nbt.Read(new BufferedStream(s));
            if (chunk.GetValueOrDefault("Level") is Dictionary<string, object> level) chunk = level; // before 1.18
            return (chunk.GetValueOrDefault("InhabitedTime") ?? chunk.GetValueOrDefault("inhabited_time")) is { } t ? Convert.ToInt64(t) : null;
        }
        catch (Exception) { return null; } // damaged in any way: keep it
    }

    /// <summary>Writes the region file again without the chunks in gone. Returns the bytes that frees.</summary>
    static long Rewrite(string path, int rx, int rz, HashSet<(int, int)> gone, bool apply)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length < 8192) return 0;
        var header = new byte[8192];
        var body = new List<(int Start, int Length)>();
        int sector = 2, dropped = 0;
        for (int i = 0; i < 1024; i++)
        {
            int loc = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(i * 4));
            if (loc == 0) continue;
            if (gone.Contains((rx * 32 + i % 32, rz * 32 + i / 32))) { dropped++; continue; }
            int start = (loc >>> 8) * 4096, sectors = loc & 0xFF;
            if (start < 8192 || start >= data.Length || sectors == 0) return 0; // a broken file is left exactly as it is
            body.Add((start, sectors * 4096));
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(i * 4), sector << 8 | sectors);
            data.AsSpan(4096 + i * 4, 4).CopyTo(header.AsSpan(4096 + i * 4));
            sector += sectors;
        }
        if (dropped == 0) return 0;
        long after = body.Count == 0 ? 0 : sector * 4096L;
        if (apply)
        {
            if (after == 0) File.Delete(path);
            else
            {
                using (var f = File.Create(path + ".tmp"))
                {
                    f.Write(header);
                    foreach (var (start, length) in body)
                    {
                        var have = Math.Min(length, data.Length - start);
                        f.Write(data, start, have);
                        if (have < length) f.Write(new byte[length - have]);
                    }
                }
                File.Move(path + ".tmp", path, true);
            }
        }
        return Math.Max(0, data.Length - after);
    }
}
