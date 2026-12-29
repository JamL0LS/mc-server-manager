using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace ServerManager.Core;

/// <summary>Brings a player's items back from a backup, without touching the world or anyone else.</summary>
public static class PlayerRestore
{
    /// <summary>A place the player's file can come from: a backup zip, or a copy kept before an earlier restore.</summary>
    public record Source(string Path, DateTime When, bool Copy, PlayerState State);

    /// <summary>What is brought back. Health, place and everything else stay as they are now.</summary>
    static readonly string[] Keys = ["Inventory", "equipment", "EnderItems", "SelectedItemSlot", "XpLevel", "XpP", "XpTotal"];

    static string CopyDir(ServerEntry e) => System.IO.Path.Combine(Backups.Dir(e), "players"); // a subfolder, so it isn't offered as a world backup

    /// <summary>Newest first. Looks at no more than max backups that have the player.</summary>
    public static List<Source> Sources(ServerEntry e, string uuid, int max = 20)
    {
        var found = new List<Source>();
        if (Directory.Exists(CopyDir(e)))
            foreach (var f in new DirectoryInfo(CopyDir(e)).GetFiles($"{uuid}-*.dat").OrderByDescending(f => f.Name, StringComparer.Ordinal).Take(5))
                if (State(File.ReadAllBytes(f.FullName), f.LastWriteTime) is { } s) found.Add(new(f.FullName, f.LastWriteTime, true, s));
        foreach (var zip in BackupRestore.List(e).Where(f => !f.Name.StartsWith("reset-")))
        {
            if (found.Count(s => !s.Copy) >= max) break;
            try
            {
                if (FromZip(e, zip.FullName, uuid) is { } raw && State(raw, zip.LastWriteTime) is { } s) found.Add(new(zip.FullName, zip.LastWriteTime, false, s));
            }
            catch (Exception x) when (x is IOException or InvalidDataException or UnauthorizedAccessException) { } // a damaged backup is just not offered
        }
        return found.OrderByDescending(s => s.When).ToList();
    }

    static byte[]? FromZip(ServerEntry e, string zipPath, string uuid)
    {
        var world = System.IO.Path.GetRelativePath(e.Folder, Content.WorldDir(e)).Replace('\\', '/');
        using var zip = ZipFile.OpenRead(zipPath);
        if ((zip.GetEntry($"{world}/players/data/{uuid}.dat") ?? zip.GetEntry($"{world}/playerdata/{uuid}.dat")) is not { } entry) return null;
        using var s = entry.Open();
        var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    static byte[] Unzip(byte[] gz)
    {
        using var s = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress);
        var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    static PlayerState? State(byte[] gz, DateTime when)
    {
        try { return PlayerData.Read(Nbt.Read(new MemoryStream(Unzip(gz))), when); }
        catch (Exception x) when (x is IOException or InvalidDataException or InvalidCastException or FormatException or OverflowException) { return null; }
    }

    /// <summary>
    /// The player must not be in the game, or the server writes over the result when they leave.
    /// The file as it is now is kept first. Returns true if the whole old file had to be used (it was from another Minecraft version).
    /// </summary>
    public static bool Restore(ServerEntry e, string uuid, Source source)
    {
        var raw = (source.Copy ? File.ReadAllBytes(source.Path) : FromZip(e, source.Path, uuid))
            ?? throw new IOException("That backup no longer has this player.");
        var target = PlayerData.Find(Content.WorldDir(e), uuid)
            ?? throw new IOException("This player has no saved file in this world, so there is nothing to put the items into.");
        var current = File.ReadAllBytes(target);
        var (old, now) = (Unzip(raw), Unzip(current));
        // Items are written differently between versions, and only Minecraft can convert them: it does so for a whole file.
        var whole = !Equals(Version(old), Version(now));
        var result = raw;
        if (!whole)
        {
            var m = new MemoryStream();
            using (var z = new GZipStream(m, CompressionMode.Compress, true)) z.Write(Splice(now, old, Keys));
            result = m.ToArray();
        }
        Directory.CreateDirectory(CopyDir(e));
        File.WriteAllBytes(System.IO.Path.Combine(CopyDir(e), $"{uuid}-{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.dat"), current);
        File.WriteAllBytes(target + ".tmp", result);
        File.Move(target + ".tmp", target, true);
        return whole;

        static object? Version(byte[] nbt) => Nbt.Read(new MemoryStream(nbt)).GetValueOrDefault("DataVersion");
    }

    /// <summary>into with the named top-level tags replaced by from's. Bytes are copied as they are, never decoded and re-written.</summary>
    public static byte[] Splice(byte[] into, byte[] from, string[] names)
    {
        var (head, ours) = Tags(into);
        var (_, theirs) = Tags(from);
        var m = new MemoryStream();
        m.Write(into, 0, head);
        foreach (var t in ours.Where(t => !names.Contains(t.Name))) m.Write(into, t.Start, t.Length);
        foreach (var t in theirs.Where(t => names.Contains(t.Name))) m.Write(from, t.Start, t.Length);
        m.WriteByte(0);
        return m.ToArray();
    }

    /// <summary>Where each tag of the outermost compound starts and how long it is.</summary>
    static (int Head, List<(string Name, int Start, int Length)>) Tags(byte[] d)
    {
        int at = 0;
        byte Byte() => at < d.Length ? d[at++] : throw new InvalidDataException("The player file is cut short.");
        int Short() => Byte() << 8 | Byte();
        int Int() => Short() << 16 | Short();
        void Jump(long n) { if (n < 0 || at + n > d.Length) throw new InvalidDataException("The player file is cut short."); at += (int)n; }
        void Skip(byte type, int depth)
        {
            if (depth > 512) throw new InvalidDataException("The player file is nested too deeply.");
            switch (type)
            {
                case 1: Jump(1); break;
                case 2: Jump(2); break;
                case 3 or 5: Jump(4); break;
                case 4 or 6: Jump(8); break;
                case 7: Jump(Int()); break;
                case 8: Jump(Short()); break;
                case 9: var t = Byte(); for (int i = Int(); i > 0; i--) Skip(t, depth + 1); break;
                case 10: for (byte c; (c = Byte()) != 0;) { Jump(Short()); Skip(c, depth + 1); } break;
                case 11: Jump(Int() * 4L); break;
                case 12: Jump(Int() * 8L); break;
                default: throw new InvalidDataException($"Unknown NBT tag {type}.");
            }
        }
        if (Byte() != 10) throw new InvalidDataException("Not a player file.");
        Jump(Short());
        var head = at;
        var tags = new List<(string, int, int)>();
        while (true)
        {
            var start = at;
            var type = Byte();
            if (type == 0) return (head, tags);
            var len = Short();
            var nameAt = at;
            Jump(len);
            var name = Encoding.UTF8.GetString(d, nameAt, len);
            Skip(type, 0);
            tags.Add((name, start, at - start));
        }
    }
}
