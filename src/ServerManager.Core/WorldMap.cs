using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace ServerManager.Core;

/// <summary>Minimal NBT reader: compounds become dictionaries, lists become lists, arrays stay arrays.</summary>
public static class Nbt
{
    public static Dictionary<string, object> Read(Stream s)
    {
        var r = new BinaryReader(s);
        if (r.ReadByte() != 10) throw new InvalidDataException("Not an NBT compound.");
        ReadString(r);
        return (Dictionary<string, object>)ReadPayload(r, 10);
    }

    static string ReadString(BinaryReader r) => Encoding.UTF8.GetString(r.ReadBytes(BinaryPrimitives.ReverseEndianness(r.ReadUInt16())));
    static int Int(BinaryReader r) => BinaryPrimitives.ReverseEndianness(r.ReadInt32());

    static object ReadPayload(BinaryReader r, byte tag)
    {
        switch (tag)
        {
            case 1: return r.ReadSByte();
            case 2: return BinaryPrimitives.ReverseEndianness(r.ReadInt16());
            case 3: return Int(r);
            case 4: return BinaryPrimitives.ReverseEndianness(r.ReadInt64());
            case 5: return BitConverter.Int32BitsToSingle(Int(r));
            case 6: return BitConverter.Int64BitsToDouble(BinaryPrimitives.ReverseEndianness(r.ReadInt64()));
            case 7: return r.ReadBytes(Int(r));
            case 8: return ReadString(r);
            case 9:
            {
                var t = r.ReadByte();
                var n = Int(r);
                var list = new List<object>(Math.Max(n, 0));
                for (int i = 0; i < n; i++) list.Add(ReadPayload(r, t));
                return list;
            }
            case 10:
            {
                var d = new Dictionary<string, object>();
                for (byte t; (t = r.ReadByte()) != 0;) { var name = ReadString(r); d[name] = ReadPayload(r, t); }
                return d;
            }
            case 11: { var a = new int[Int(r)]; for (int i = 0; i < a.Length; i++) a[i] = Int(r); return a; }
            case 12: { var a = new long[Int(r)]; for (int i = 0; i < a.Length; i++) a[i] = BinaryPrimitives.ReverseEndianness(r.ReadInt64()); return a; }
            default: throw new InvalidDataException($"Unknown NBT tag {tag}.");
        }
    }
}

/// <summary>Top-down map of the Overworld from its region files (Minecraft 1.18+ chunk format).</summary>
public static class WorldMap
{
    public record Result(uint[] Pixels, int Size, int Chunks, int MinX, int MinZ, int Regions = 0, string Skipped = "");

    /// <summary>Where new players start, from level.dat; 0,0 if it can't be read.</summary>
    public static (int X, int Z) Spawn(string worldDir)
    {
        try
        {
            using var s = new GZipStream(File.OpenRead(Path.Combine(worldDir, "level.dat")), CompressionMode.Decompress);
            var data = (Dictionary<string, object>)Nbt.Read(new BufferedStream(s))["Data"];
            if (data.GetValueOrDefault("spawn") is Dictionary<string, object> spawn && spawn.GetValueOrDefault("pos") is int[] { Length: 3 } pos) return (pos[0], pos[2]);
            return (Convert.ToInt32(data["SpawnX"]), Convert.ToInt32(data["SpawnZ"]));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidCastException or KeyNotFoundException) { return (0, 0); }
    }

    /// <summary>Renders the blocks up to radius away from midX,midZ at one pixel per block (ARGB, unseen land transparent).</summary>
    public static Result Render(string worldDir, int radius, int midX = 0, int midZ = 0)
    {
        var size = radius * 2;
        var px = new uint[size * size];
        int drawn = 0, regions = 0;
        var skipped = new Dictionary<string, int>();
        var regionDir = RegionDir(worldDir);
        // Whole chunks only, so the middle moves to a chunk's corner.
        (midX, midZ) = (midX & ~15, midZ & ~15);
        for (int rx = (midX - radius) >> 9; rx <= (midX + radius - 1) >> 9; rx++)
            for (int rz = (midZ - radius) >> 9; rz <= (midZ + radius - 1) >> 9; rz++)
            {
                var file = Path.Combine(regionDir, $"r.{rx}.{rz}.mca");
                if (!File.Exists(file)) continue;
                byte[] data;
                try { data = File.ReadAllBytes(file); } catch (IOException) { continue; }
                if (data.Length < 8192) continue;
                regions++;
                for (int i = 0; i < 1024; i++)
                {
                    int cx = rx * 32 + i % 32, cz = rz * 32 + i / 32;
                    int bx = cx * 16 - midX + radius, bz = cz * 16 - midZ + radius; // pixel of the chunk's corner
                    if (bx < 0 || bz < 0 || bx >= size || bz >= size) continue;
                    string? why;
                    try { why = DrawChunk(data, i, px, size, bx, bz); }
                    catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or InvalidCastException or IndexOutOfRangeException or KeyNotFoundException or FormatException)
                    { why = $"unreadable ({ex.Message})"; }
                    if (why == null) drawn++;
                    else if (why != "") skipped[why] = skipped.GetValueOrDefault(why) + 1;
                }
            }
        return new Result(px, size, drawn, midX - radius, midZ - radius, regions,
            string.Join(", ", skipped.OrderByDescending(k => k.Value).Take(3).Select(k => $"{k.Value} {k.Key}")));
    }

    /// <summary>Minecraft 26.1+ keeps the Overworld in dimensions/minecraft/overworld; older versions at the world's top level.</summary>
    public static string RegionDir(string worldDir)
    {
        var modern = Path.Combine(worldDir, "dimensions", "minecraft", "overworld", "region");
        return Directory.Exists(modern) ? modern : Path.Combine(worldDir, "region");
    }

    /// <summary>Null if drawn, "" for an empty slot, otherwise why the chunk was skipped.</summary>
    static string? DrawChunk(byte[] region, int index, uint[] px, int size, int bx, int bz)
    {
        int loc = BinaryPrimitives.ReadInt32BigEndian(region.AsSpan(index * 4));
        int offset = (loc >> 8) * 4096;
        if (offset == 0 || offset + 5 > region.Length) return "";
        int len = BinaryPrimitives.ReadInt32BigEndian(region.AsSpan(offset));
        byte kind = region[offset + 4];
        if (len <= 1 || offset + 4 + len > region.Length) return "";
        using var raw = new MemoryStream(region, offset + 5, len - 1);
        using Stream s = kind switch
        {
            2 => new ZLibStream(raw, CompressionMode.Decompress),
            1 => new GZipStream(raw, CompressionMode.Decompress),
            3 => raw,
            _ => throw new InvalidDataException(kind == 4 ? "LZ4 compression; set region-file-compression=deflate" : $"compression type {kind}"),
        };
        var chunk = Nbt.Read(new BufferedStream(s));
        if (chunk.ContainsKey("Level")) return "from before 1.18";
        // 26.4 renamed Status to status.
        if ((chunk.GetValueOrDefault("status") ?? chunk.GetValueOrDefault("Status")) is string status && status != "minecraft:full" && status != "full") return "";
        var heightmaps = (Dictionary<string, object>)chunk["Heightmaps"];
        var hm = (long[])(heightmaps.GetValueOrDefault("MOTION_BLOCKING") ?? heightmaps["WORLD_SURFACE"]);
        int minY = chunk.TryGetValue("yPos", out var yp) ? Convert.ToInt32(yp) * 16 : -64;
        var sections = ((List<object>)chunk["sections"]).Cast<Dictionary<string, object>>()
            .Where(x => x.ContainsKey("block_states"))
            .ToDictionary(x => Convert.ToInt32(x["Y"]), x => (Dictionary<string, object>)x["block_states"]);

        var heights = new int[256];
        for (int i = 0; i < 256; i++) heights[i] = minY + (int)Packed(hm, 9, i) - 1;
        for (int z = 0; z < 16; z++)
            for (int x = 0; x < 16; x++)
            {
                int y = heights[z * 16 + x];
                if (!sections.TryGetValue(y >> 4, out var bs)) continue;
                var palette = (List<object>)bs["palette"];
                int idx = 0;
                if (palette.Count > 1)
                {
                    int bits = Math.Max(4, 32 - int.LeadingZeroCount(palette.Count - 1));
                    idx = (int)Packed((long[])bs["data"], bits, ((y & 15) * 16 + z) * 16 + x);
                }
                var name = BlockName(palette[idx]);
                // Shade by the slope to the north so hills show.
                int north = z > 0 ? heights[(z - 1) * 16 + x] : y;
                double shade = y > north ? 1.12 : y < north ? 0.82 : 1.0;
                px[(bz + z) * size + bx + x] = Shade(ColorOf(name), shade);
            }
        return null;
    }

    /// <summary>A block in a palette. Since 26.3 it is its plain name, that name under "" in a mixed list, or a compound with id; before that a compound with Name.</summary>
    static string BlockName(object entry) => entry is Dictionary<string, object> d
        ? (string)(d.GetValueOrDefault("Name") ?? d.GetValueOrDefault("id") ?? d[""])
        : (string)entry;

    /// <summary>Reads entry i from a long array packed with `bits` bits per entry (entries don't span longs, 1.16+).</summary>
    public static long Packed(long[] data, int bits, int i)
    {
        int perLong = 64 / bits;
        return (long)((ulong)data[i / perLong] >> (i % perLong * bits)) & ((1L << bits) - 1);
    }

    static uint Shade(uint rgb, double f)
    {
        uint C(int sh) => (uint)Math.Clamp((int)(((rgb >> sh) & 0xFF) * f), 0, 255) << sh;
        return 0xFF000000 | C(16) | C(8) | C(0);
    }

    static readonly (string Key, uint Rgb)[] Palette =
    [
        ("water", 0x3F76E4), ("bubble_column", 0x3F76E4), ("kelp", 0x3A6FD0), ("seagrass", 0x3A6FD0), ("lava", 0xD45A12),
        ("packed_ice", 0x8DB4F5), ("blue_ice", 0x74A8F5), ("ice", 0xA0C0FF), ("snow", 0xF4F7F8),
        ("cherry_leaves", 0xF0B4C8), ("azalea_leaves", 0x5D8A35), ("leaves", 0x3F7A2E), ("grass_block", 0x6FAE4A),
        ("lily_pad", 0x2D7A24), ("moss", 0x596E2D), ("cactus", 0x4E8A2B), ("vine", 0x3F7A2E), ("mycelium", 0x6F6265),
        ("red_sand", 0xBE6A2D), ("sandstone", 0xD8CB9A), ("sand", 0xDBCFA3), ("gravel", 0x8A8682), ("clay", 0xA0A7B3),
        ("podzol", 0x6A4B2A), ("mud", 0x3C3837), ("farmland", 0x6E4A2A), ("dirt_path", 0x94784A), ("dirt", 0x8B6340),
        ("terracotta", 0x9E6246), ("calcite", 0xDFE0DC), ("deepslate", 0x505055), ("tuff", 0x6C6D66), ("andesite", 0x888888),
        ("diorite", 0xBDBDBD), ("granite", 0x9A6A57), ("cobble", 0x7A7A7A), ("stone", 0x7D7D7D), ("bedrock", 0x555555),
        ("log", 0x6B5232), ("wood", 0x6B5232), ("planks", 0xA2834F), ("pumpkin", 0xE38A1D), ("melon", 0x7DA62B),
        ("netherrack", 0x6F3535), ("nylium", 0x7B2B2B), ("soul", 0x51402F), ("basalt", 0x4B4B50), ("end_stone", 0xDBDB9E),
        ("obsidian", 0x14121E), ("glass", 0xC6E2E8), ("bricks", 0x96503F), ("wool", 0xE8E8E8), ("concrete", 0xA0A0A0),
    ];

    public static uint ColorOf(string name)
    {
        foreach (var (k, c) in Palette) if (name.Contains(k)) return c;
        return 0x8C8C8C;
    }
}
