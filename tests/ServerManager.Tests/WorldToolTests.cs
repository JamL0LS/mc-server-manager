using System.Buffers.Binary;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using ServerManager.Core;

namespace ServerManager.Tests;

public class WorldToolTests : IDisposable
{
    readonly ServerEntry _e = new() { Folder = Directory.CreateTempSubdirectory().FullName };
    public void Dispose() => Directory.Delete(_e.Folder, true);

    string Put(string rel, byte[] data)
    {
        var p = Path.Combine(_e.Folder, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllBytes(p, data);
        return p;
    }

    /// <summary>A region file holding the given chunks, each tagged with a byte to tell them apart.</summary>
    static byte[] Region(params (int Slot, byte Mark)[] chunks)
    {
        var file = new byte[8192 + 4096 * chunks.Length];
        for (int i = 0; i < chunks.Length; i++)
        {
            BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(chunks[i].Slot * 4), (2 + i) << 8 | 1);
            BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(8192 + i * 4096), 2);
            (file[8192 + i * 4096 + 4], file[8192 + i * 4096 + 5]) = (3, chunks[i].Mark);
        }
        return file;
    }

    static int Mark(string path, int slot)
    {
        var d = File.ReadAllBytes(path);
        int loc = BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(slot * 4));
        return loc == 0 ? 0 : d[(loc >> 8) * 4096 + 5];
    }

    [Fact]
    public async Task Area_rollback_changes_only_the_chosen_chunks()
    {
        var region = Put("world/region/r.0.0.mca", Region((0, 1), (1, 1), (5, 1)));
        var entities = Put("world/entities/r.0.0.mca", Region((1, 1)));
        var backup = await Backups.Create(_e, "manual");
        File.WriteAllBytes(region, Region((0, 2), (1, 2), (2, 2), (5, 2)));
        File.WriteAllBytes(entities, Region((0, 2), (5, 2)));

        // Blocks 0..47 by 0..15 are chunks 0, 1 and 2; chunk 2 is newer than the backup.
        var r = await AreaRollback.Apply(_e, backup, "overworld", 47, 15, 0, 0);

        Assert.Equal((2, 1, 0), (r.Rolled, r.NotInBackup, r.Skipped));
        Assert.Equal([1, 1, 2, 2], new[] { 0, 1, 2, 5 }.Select(s => Mark(region, s)));
        Assert.Equal([0, 1, 2], new[] { 0, 1, 5 }.Select(s => Mark(entities, s))); // animals that came since are gone
        Assert.StartsWith("before-rollback", Path.GetFileName(r.Backup));
    }

    [Fact]
    public async Task Area_rollback_leaves_oversized_chunks_alone()
    {
        var data = Region((0, 1));
        var region = Put("world/region/r.0.0.mca", data);
        var backup = await Backups.Create(_e, "manual");
        var big = Region((0, 2));
        big[8192 + 4] = 0x82; // stored in a .mcc file beside it
        File.WriteAllBytes(region, big);
        var r = await AreaRollback.Apply(_e, backup, "overworld", 0, 0, 15, 15);
        Assert.Equal((0, 1), (r.Rolled, r.Skipped));
        Assert.Equal(big, File.ReadAllBytes(region));
    }

    // Just enough NBT writing for a player file.
    static byte[] Tag(byte type, string name, params byte[] payload) =>
        [type, 0, (byte)name.Length, .. Encoding.UTF8.GetBytes(name), .. payload];
    static byte[] I(int v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
    static byte[] Items(string id, int count)
    {
        var s = Encoding.UTF8.GetBytes(id);
        return Tag(9, "Inventory", [10, .. I(1), .. Tag(8, "id", [0, (byte)s.Length, .. s]), .. Tag(3, "count", I(count)), .. Tag(1, "Slot", 0), 0]);
    }
    static byte[] Player(int version, string item, int level, float health)
    {
        byte[] nbt = [10, 0, 0, .. Tag(3, "DataVersion", I(version)), .. Items(item, 5), .. Tag(3, "XpLevel", I(level)), .. Tag(5, "Health", I(BitConverter.SingleToInt32Bits(health))), 0];
        var m = new MemoryStream();
        using (var z = new GZipStream(m, CompressionMode.Compress, true)) z.Write(nbt);
        return m.ToArray();
    }

    [Fact]
    public async Task Restoring_items_keeps_the_rest_and_can_be_undone()
    {
        const string id = "11111111-2222-3333-4444-555555555555";
        var file = Put($"world/players/data/{id}.dat", Player(100, "minecraft:diamond", 30, 20));
        await Backups.Create(_e, "manual");
        File.WriteAllBytes(file, Player(100, "minecraft:dirt", 0, 7));

        var source = Assert.Single(PlayerRestore.Sources(_e, id));
        Assert.False(PlayerRestore.Restore(_e, id, source));
        var now = PlayerData.Load(Path.Combine(_e.Folder, "world"), id)!;
        Assert.Equal(("minecraft:diamond", 30, 7f), (now.Items[0].Id, now.Level, now.Health));

        Assert.False(PlayerRestore.Restore(_e, id, PlayerRestore.Sources(_e, id).Single(s => s.Copy)));
        Assert.Equal("minecraft:dirt", PlayerData.Load(Path.Combine(_e.Folder, "world"), id)!.Items[0].Id);
        Assert.DoesNotContain(BackupRestore.List(_e), f => f.Extension != ".zip");
    }

    [Fact]
    public async Task A_backup_from_another_version_brings_back_the_whole_file()
    {
        const string id = "11111111-2222-3333-4444-555555555555";
        var file = Put($"world/playerdata/{id}.dat", Player(100, "minecraft:diamond", 30, 20));
        await Backups.Create(_e, "manual");
        File.WriteAllBytes(file, Player(200, "minecraft:dirt", 0, 7));
        Assert.True(PlayerRestore.Restore(_e, id, PlayerRestore.Sources(_e, id).Single()));
        Assert.Equal(20f, PlayerData.Load(Path.Combine(_e.Folder, "world"), id)!.Health);
    }

    [Fact]
    public async Task Pregen_loads_each_square_until_it_is_saved_and_lets_go()
    {
        var chunk = new MemoryStream();
        using (var z = new ZLibStream(chunk, CompressionLevel.Fastest, true))
        {
            var full = Encoding.UTF8.GetBytes("minecraft:full");
            z.Write([10, 0, 0, .. Tag(8, "Status", [0, (byte)full.Length, .. full]), 0]);
        }
        byte[] FullRegion()
        {
            var file = new byte[8192 + 4096 * 1024];
            for (int i = 0; i < 1024; i++)
            {
                BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(i * 4), (2 + i) << 8 | 1);
                BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(8192 + i * 4096), (int)chunk.Length + 1);
                file[8192 + i * 4096 + 4] = 2;
                chunk.ToArray().CopyTo(file, 8192 + i * 4096 + 5);
            }
            return file;
        }
        var sent = new List<string>();
        var p = new Pregen(_e, c =>
        {
            sent.Add(c);
            if (c == "save-all flush")
                foreach (var (x, z) in Pregen.Batches(0, 0, 256)) Put($"world/region/r.{x >> 1}.{z >> 1}.mca", FullRegion());
        }, () => true) { Poll = TimeSpan.Zero, Flush = TimeSpan.Zero };

        await p.Run(0, 0, 256, [(-3, -4)], null, default);

        // One square was made; the file written then holds its three neighbours too, so they are skipped.
        Assert.Equal(["forceload add", "save-all flush", "forceload remove"], sent.Take(3).Select(c => c.StartsWith("forceload") ? c[..c.IndexOf(' ', 10)] : c));
        Assert.Contains("forceload add -48 -64", sent); // what was force loaded before still is
        Assert.False(File.Exists(Path.Combine(_e.Folder, "pregen-loaded.txt")));
    }

    [Fact]
    public void Pregen_covers_the_radius_and_reads_forceload_answers()
    {
        Assert.Equal(4, Pregen.Batches(0, 0, 256).Count);
        Assert.Equal(16, Pregen.Batches(0, 0, 257).Count);
        Assert.Equal([(0, 0), (-3, 12)], Pregen.Loaded("[12:00:00] [Server thread/INFO]: 2 force loaded chunks were found in minecraft:overworld at: [0, 0], [-3, 12]"));
        Assert.Empty(Pregen.Loaded("[12:00:00] [Server thread/INFO]: No force loaded chunks were found in minecraft:overworld"));
    }

    [Theory]
    [InlineData("26.4.1", " 60s")]
    [InlineData("1.21.11", " 60s")]
    [InlineData("1.21.1", " 60")]
    public void Border_time_uses_the_unit_the_version_understands(string version, string time)
    {
        Assert.Equal(["worldborder center 10 -20", "worldborder set 500" + time], BorderCommands.For(version, 10, -20, 500, 60));
        Assert.Equal("worldborder set 500", BorderCommands.For(version, 0, 0, 500, 0)[1]);
    }

    [Fact]
    public async Task A_pack_is_fetched_through_the_front_door()
    {
        var zip = Path.Combine(_e.Folder, "pack.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) z.CreateEntry("pack.mcmeta");
        Put("server.properties", "motd=hi\n"u8.ToArray());
        string Url() => PropertiesFile.Load(Path.Combine(_e.Folder, "server.properties")).Single(p => p.Key == "resource-pack").Value;

        PackHost.Set(_e, zip, "play.example.com:25566");
        Assert.StartsWith("http://play.example.com:25565/pack/", Url());
        using var door = new FrontDoor(_ => Task.FromResult<Answer?>(null), _ => null, PackHost.Find);
        door.Start(0);
        using var http = new HttpClient();
        var local = $"http://127.0.0.1:{door.LocalPort}" + new Uri(Url()).AbsolutePath;
        Assert.Equal(File.ReadAllBytes(zip), await http.GetByteArrayAsync(local));
        Assert.Equal(404, (int)(await http.GetAsync($"http://127.0.0.1:{door.LocalPort}/server.properties")).StatusCode);
        PackHost.Readdress(_e, "203.0.113.5");
        Assert.True(PackHost.IsHosting(_e));

        PackHost.SetLink(_e, "https://cdn.modrinth.com/data/a/pack.zip", PackHost.Check(zip));
        Assert.False(PackHost.IsHosting(_e));
        Assert.False(File.Exists(Path.Combine(_e.Folder, "resource-pack-host.zip")));
        Assert.Equal(404, (int)(await http.GetAsync(local)).StatusCode);
    }
}
