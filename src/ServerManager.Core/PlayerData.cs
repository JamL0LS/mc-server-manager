using System.IO.Compression;

namespace ServerManager.Core;

public record ItemStack(string Id, int Count, int Slot);

/// <summary>What a player had with them the last time the server saved. Worn has head, chest, legs, feet and offhand.</summary>
public record PlayerState(float Health, int Food, int Level, float Progress, (int X, int Y, int Z) At, string Dimension, int Selected,
    List<ItemStack> Items, Dictionary<string, ItemStack> Worn, List<ItemStack> Ender, DateTime Saved);

/// <summary>Reads players' own files in the world. It never changes them.</summary>
public static class PlayerData
{
    /// <summary>The player's file, or null if they haven't been saved in this world. Newer versions moved it.</summary>
    public static string? Find(string worldDir, string uuid) =>
        new[] { Path.Combine(worldDir, "players", "data", uuid + ".dat"), Path.Combine(worldDir, "playerdata", uuid + ".dat") }.FirstOrDefault(File.Exists);

    public static PlayerState? Load(string worldDir, string uuid)
    {
        if (Find(worldDir, uuid) is not { } file) return null;
        try
        {
            using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var s = new BufferedStream(new GZipStream(f, CompressionMode.Decompress));
            return Read(Nbt.Read(s), File.GetLastWriteTime(file));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidCastException or FormatException or OverflowException) { return null; } // being saved right now, or damaged
    }

    public static PlayerState Read(Dictionary<string, object> d, DateTime saved)
    {
        List<ItemStack> List(string key) => (d.GetValueOrDefault(key) as List<object> ?? []).OfType<Dictionary<string, object>>().Select(i => Item(i)).OfType<ItemStack>().ToList();
        var all = List("Inventory");
        var worn = new Dictionary<string, ItemStack>();
        foreach (var (slot, name) in new[] { (103, "head"), (102, "chest"), (101, "legs"), (100, "feet"), (-106, "offhand") })
            if (all.FirstOrDefault(i => i.Slot == slot) is { } i) worn[name] = i;
        // 1.21.5 and newer keep these apart from the rest.
        foreach (var (name, v) in d.GetValueOrDefault("equipment") as Dictionary<string, object> ?? [])
            if (v is Dictionary<string, object> e && Item(e) is { } i) worn[name] = i;
        var pos = (d.GetValueOrDefault("Pos") as List<object> ?? []).Select(p => (int)Math.Floor(Convert.ToDouble(p))).ToArray();
        return new(Num("Health", 20), (int)Num("foodLevel", 20), (int)Num("XpLevel", 0), Num("XpP", 0), pos.Length == 3 ? (pos[0], pos[1], pos[2]) : default,
            d.GetValueOrDefault("Dimension")?.ToString() switch { "minecraft:overworld" or "0" or null => "Overworld", "minecraft:the_nether" or "-1" => "Nether", "minecraft:the_end" or "1" => "End", var o => o },
            (int)Num("SelectedItemSlot", 0), all.Where(i => i.Slot is >= 0 and < 36).ToList(), worn, List("EnderItems"), saved);
        float Num(string key, float none) => d.GetValueOrDefault(key) is { } v ? Convert.ToSingle(v) : none;
    }

    /// <summary>An item in the old (Count) or new (count) form.</summary>
    static ItemStack? Item(Dictionary<string, object> i) => i.GetValueOrDefault("id") is string id && id != "minecraft:air"
        ? new(GameAssets.Full(id), Convert.ToInt32(i.GetValueOrDefault("count") ?? i.GetValueOrDefault("Count") ?? 1), Convert.ToInt32(i.GetValueOrDefault("Slot") ?? 0)) : null;
}
