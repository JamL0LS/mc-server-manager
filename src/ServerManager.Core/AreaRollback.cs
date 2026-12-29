using System.Buffers.Binary;
using System.IO.Compression;

namespace ServerManager.Core;

/// <summary>Puts one area of a world back to how it was in a backup, chunk by chunk. Everything outside it stays.</summary>
public static class AreaRollback
{
    public record Result(int Rolled, int NotInBackup, int Skipped, string? Backup = null);

    static readonly string[] Kinds = ["region", "entities", "poi"];

    /// <summary>The folder holding region/ for "overworld", "DIM-1" or "DIM1", or null if that dimension doesn't exist.</summary>
    public static string? DimensionDir(ServerEntry e, string dim)
    {
        if (dim == "overworld") return Path.GetDirectoryName(WorldMap.RegionDir(Content.WorldDir(e)));
        return Worlds.DimensionDirs(e, dim).SelectMany(d => Directory.GetDirectories(d, "region", SearchOption.AllDirectories))
            .Select(Path.GetDirectoryName).FirstOrDefault();
    }

    /// <summary>
    /// Takes every chunk touching the block rectangle from the backup. A "before-rollback" backup is made first.
    /// Chunks the backup doesn't have are left as they are.
    /// </summary>
    public static async Task<Result> Apply(ServerEntry e, string zipPath, string dim, int x1, int z1, int x2, int z2,
        IProgress<string>? status = null, IProgress<double>? pct = null)
    {
        Trim.CheckClosed(e);
        var folder = DimensionDir(e, dim) ?? throw new IOException("That dimension doesn't exist in this world.");
        using (ZipFile.OpenRead(zipPath)) { } // a broken backup fails here, before anything else happens
        var safety = await Backups.Create(e, "before-rollback", status, pct);
        status?.Report("Rolling back the area...");
        return await Task.Run(() =>
        {
            Trim.CheckClosed(e);
            using var zip = ZipFile.OpenRead(zipPath);
            using var now = ZipFile.OpenRead(safety);
            var (cx1, cx2) = (Math.Min(x1, x2) >> 4, Math.Max(x1, x2) >> 4);
            var (cz1, cz2) = (Math.Min(z1, z2) >> 4, Math.Max(z1, z2) >> 4);
            int rolled = 0, missing = 0, skipped = 0;
            var writes = new List<(string Path, byte[] Data)>();
            for (int rx = cx1 >> 5; rx <= cx2 >> 5; rx++)
                for (int rz = cz1 >> 5; rz <= cz2 >> 5; rz++)
                {
                    var files = Kinds.Select(k =>
                    {
                        var path = Path.Combine(folder, k, $"r.{rx}.{rz}.mca");
                        var rel = Path.GetRelativePath(e.Folder, path).Replace('\\', '/');
                        var current = File.Exists(path) ? File.ReadAllBytes(path) : [];
                        if (current.Length > 0 && now.GetEntry(rel)?.Length != current.Length)
                            throw new IOException($"The safety backup is missing {rel}, so nothing was changed.");
                        return (Path: path, Current: current, Old: Bytes(zip.GetEntry(rel)));
                    }).ToArray();
                    var take = new HashSet<int>();
                    for (int cx = Math.Max(cx1, rx * 32); cx <= Math.Min(cx2, rx * 32 + 31); cx++)
                        for (int cz = Math.Max(cz1, rz * 32); cz <= Math.Min(cz2, rz * 32 + 31); cz++)
                        {
                            int i = (cx & 31) + (cz & 31) * 32;
                            if (Slot(files[0].Old, i) is { Count: 0 }) missing++;
                            // Damaged slots and chunks too big for the file (stored beside it) are left alone.
                            else if (files.Any(f => Slot(f.Old, i) == null || Slot(f.Current, i) == null)) skipped++;
                            else take.Add(i);
                        }
                    if (take.Count == 0) continue;
                    foreach (var f in files)
                        if (Merge(f.Current, f.Old, take) is { } data) { if (f.Current.Length > 0 || data.Length > 8192) writes.Add((f.Path, data)); }
                        else if (f.Current.Length > 0) throw new IOException($"{Path.GetFileName(f.Path)} is damaged, so nothing was changed.");
                    rolled += take.Count;
                }
            // Write everything next to the originals first, so a full disk can't leave the area half done.
            try
            {
                foreach (var (path, data) in writes)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllBytes(path + ".tmp", data);
                }
                foreach (var (path, _) in writes) File.Move(path + ".tmp", path, true);
            }
            finally { foreach (var (path, _) in writes) File.Delete(path + ".tmp"); }
            return new Result(rolled, missing, skipped, safety);
        });
    }

    static byte[] Bytes(ZipArchiveEntry? entry)
    {
        if (entry == null) return [];
        using var s = entry.Open();
        var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    /// <summary>A chunk's bytes in a region file: empty if it has none, null if it can't be moved safely.</summary>
    static ArraySegment<byte>? Slot(byte[] region, int i)
    {
        if (region.Length < 8192) return ArraySegment<byte>.Empty;
        int loc = BinaryPrimitives.ReadInt32BigEndian(region.AsSpan(i * 4));
        if (loc == 0) return ArraySegment<byte>.Empty;
        long start = (loc >>> 8) * 4096L;
        if (start < 8192 || start + 5 > region.Length) return null;
        int len = BinaryPrimitives.ReadInt32BigEndian(region.AsSpan((int)start));
        if (len < 1 || start + 4 + len > region.Length || (region[start + 4] & 0x80) != 0) return null;
        return new ArraySegment<byte>(region, (int)start, 4 + len);
    }

    /// <summary>current with the slots in take replaced by old's. Null if current has a slot that can't be carried over.</summary>
    static byte[]? Merge(byte[] current, byte[] old, HashSet<int> take)
    {
        var header = new byte[8192];
        var body = new MemoryStream();
        for (int i = 0; i < 1024; i++)
        {
            var from = take.Contains(i) ? old : current;
            if (from.Length < 8192) continue;
            int loc = BinaryPrimitives.ReadInt32BigEndian(from.AsSpan(i * 4));
            if (loc == 0) continue;
            long start = (loc >>> 8) * 4096L;
            int sectors = loc & 0xFF;
            if (start < 8192 || start >= from.Length || sectors == 0) return null;
            var have = (int)Math.Min(sectors * 4096L, from.Length - start);
            int at = 2 + (int)(body.Length / 4096);
            body.Write(from, (int)start, have);
            body.Write(new byte[sectors * 4096 - have]);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(i * 4), at << 8 | sectors);
            from.AsSpan(4096 + i * 4, 4).CopyTo(header.AsSpan(4096 + i * 4));
        }
        return [.. header, .. body.ToArray()];
    }
}
