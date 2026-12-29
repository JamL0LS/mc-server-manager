using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using ServerManager.Core;

namespace ServerManager.Tests;

public class MapTests
{
    // Tiny NBT writer for building a test chunk.
    static void Name(BinaryWriter w, string s) { var b = Encoding.UTF8.GetBytes(s); w.Write(BinaryPrimitives.ReverseEndianness((ushort)b.Length)); w.Write(b); }
    static void Int(BinaryWriter w, int v) => w.Write(BinaryPrimitives.ReverseEndianness(v));
    static void Longs(BinaryWriter w, string name, long[] a) { w.Write((byte)12); Name(w, name); Int(w, a.Length); foreach (var l in a) w.Write(BinaryPrimitives.ReverseEndianness(l)); }

    static byte[] Chunk(int surfaceY, bool new264 = false)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write((byte)10); Name(w, "");
        w.Write((byte)8); Name(w, new264 ? "status" : "Status"); Name(w, "minecraft:full");
        w.Write((byte)3); Name(w, "yPos"); Int(w, -4);
        // heightmap value = y - minY + 1, 9 bits, 7 per long
        long h = surfaceY + 64 + 1, packed = 0;
        for (int k = 0; k < 7; k++) packed |= h << (k * 9);
        w.Write((byte)10); Name(w, "Heightmaps"); Longs(w, "MOTION_BLOCKING", Enumerable.Repeat(packed, 37).ToArray()); w.Write((byte)0);
        w.Write((byte)9); Name(w, "sections"); w.Write((byte)10); Int(w, 1);
        w.Write((byte)1); Name(w, "Y"); w.Write((sbyte)(surfaceY >> 4));
        w.Write((byte)10); Name(w, "block_states");
        w.Write((byte)9); Name(w, "palette"); w.Write((byte)10); Int(w, 2);
        // 26.4 mixes {"": name} and {id, properties} in one list.
        w.Write((byte)8); Name(w, new264 ? "id" : "Name"); Name(w, "minecraft:stone"); w.Write((byte)0);
        w.Write((byte)8); Name(w, new264 ? "" : "Name"); Name(w, "minecraft:water"); w.Write((byte)0);
        // 4 bits per block; every block is palette entry 1 (water)
        Longs(w, "data", Enumerable.Repeat(0x1111111111111111L, 256).ToArray());
        w.Write((byte)0); // end block_states
        w.Write((byte)0); // end section
        w.Write((byte)0); // end root
        var z = new MemoryStream();
        using (var zl = new ZLibStream(z, CompressionLevel.Fastest, true)) zl.Write(ms.ToArray());
        return z.ToArray();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RendersTopBlockColour(bool new264)
    {
        var world = Directory.CreateTempSubdirectory().FullName;
        Directory.CreateDirectory(Path.Combine(world, "region"));
        var c = Chunk(62, new264);
        var region = new byte[8192 + 4096];
        BinaryPrimitives.WriteInt32BigEndian(region, (2 << 8) | 1); // chunk 0,0 at sector 2
        BinaryPrimitives.WriteInt32BigEndian(region.AsSpan(8192), c.Length + 1);
        region[8196] = 2;
        c.CopyTo(region, 8197);
        File.WriteAllBytes(Path.Combine(world, "region", "r.0.0.mca"), region);

        var r = WorldMap.Render(world, 32);
        Assert.Equal(1, r.Chunks);
        Assert.Equal(0xFF3F76E4u, r.Pixels[32 * 64 + 32]); // block 0,0 is water
        Assert.Equal(0u, r.Pixels[0]); // -32,-32 not generated

        // Around another middle: block 0,0 moves to the top left corner.
        Assert.Equal(0xFF3F76E4u, WorldMap.Render(world, 32, 32, 32).Pixels[0]);

        // 26.1+ layout
        var modern = Path.Combine(world, "dimensions", "minecraft", "overworld");
        Directory.CreateDirectory(modern);
        Directory.Move(Path.Combine(world, "region"), Path.Combine(modern, "region"));
        Assert.Equal(1, WorldMap.Render(world, 32).Chunks);
    }

    [Fact]
    public void ParsesMotdColours()
    {
        var p = Motd.Parse("§aHello §lWorld");
        Assert.Equal("#55FF55", p[0].Color);
        Assert.True(p[1].Bold);
        Assert.Equal("World", p[1].Text);
    }

    [Fact]
    public void PropertiesKeepSectionSign()
    {
        var f = Path.GetTempFileName();
        PropertiesFile.Save(f, new Dictionary<string, string> { ["motd"] = "§6Gold: yes" });
        Assert.Contains("motd=\\u00a76Gold\\: yes", File.ReadAllText(f));
        Assert.Equal("§6Gold: yes", PropertiesFile.Load(f).Single().Value);
    }
}

public class NatPmpTests
{
    [Fact]
    public void BuildsMapRequest()
    {
        Assert.Equal(new byte[] { 0, 2, 0, 0, 0x63, 0xDD, 0x63, 0xDD, 0, 0, 0x1C, 0x20 }, NatPmp.MapRequest(25565, 7200));
    }

    [Fact]
    public async Task TalksToRouter()
    {
        // Fake router on loopback answering the external-address request.
        using var fake = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 5351));
        var serve = Task.Run(async () =>
        {
            var r = await fake.ReceiveAsync();
            await fake.SendAsync(new byte[] { 0, 128, 0, 0, 0, 0, 0, 1, 203, 0, 113, 7 }, r.RemoteEndPoint);
        });
        var n = await NatPmp.Find(System.Net.IPAddress.Loopback, System.Net.IPAddress.Loopback);
        Assert.NotNull(n);
        await serve;
    }
}

public class BlueMapTests
{
    [Fact]
    public void ConfigStaysOnThisPcAndListsOnlyDimensionsThatExist()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        var e = new ServerEntry { Folder = Path.Combine(root, "server"), McVersion = "26.4.1", Type = ServerType.Vanilla };
        Directory.CreateDirectory(Path.Combine(e.Folder, "world", "dimensions", "minecraft", "the_nether"));
        var dir = Path.Combine(root, "map");

        BlueMap.WriteConfig(e, dir, Path.Combine(root, "data"), 1234);

        Assert.Contains("ip: \"127.0.0.1\"", File.ReadAllText(Path.Combine(dir, "webserver.conf")));
        Assert.Contains("metrics: false", File.ReadAllText(Path.Combine(dir, "core.conf")));
        Assert.Equal(["nether.conf", "overworld.conf"], Directory.GetFiles(Path.Combine(dir, "maps")).Select(Path.GetFileName).Order());
        Assert.Contains("26.4.1", BlueMap.Args(e));
        Assert.DoesNotContain("-n", BlueMap.Args(e));
        // Paper before 26.1: the Nether sits in world_nether beside the world.
        Directory.CreateDirectory(Path.Combine(e.Folder, "world_nether", "DIM-1"));
        BlueMap.WriteConfig(e, dir, Path.Combine(root, "data"), 1234);
        Assert.Contains("world_nether\"", File.ReadAllText(Path.Combine(dir, "maps", "nether.conf")));
        Directory.Delete(root, true);
    }
}
