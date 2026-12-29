using System.IO.Compression;
using System.Text;
using ServerManager.Core;

namespace ServerManager.Tests;

public class TextureTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("mcsm").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    // "Pictures" in these tests are a width, a height and one grey value per row.
    public TextureTests() => GameAssets.Decode = b => b.Length < 3 ? null : (b[0], b[1], [.. Enumerable.Range(0, b[0] * b[1]).SelectMany(i => { var v = b[2 + i / b[0]]; return new[] { v, v, v, (byte)255 }; })]);

    string Jar(string name, params (string Path, object Content)[] files)
    {
        var path = Path.Combine(_dir, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (p, c) in files) { using var s = zip.CreateEntry(p).Open(); s.Write(c as byte[] ?? Encoding.UTF8.GetBytes((string)c)); }
        return path;
    }

    const string Cube = """{"textures":{"particle":"#all"},"elements":[{"from":[0,0,0],"to":[16,16,16],"faces":{"up":{"texture":"#all"},"east":{"texture":"#all"},"south":{"texture":"#all"}}}]}""";

    [Fact]
    public void ModdedBlocksAndItemsGetTheirOwnPictures()
    {
        var game = Jar("game.jar", ("assets/minecraft/models/block/cube_all.json", Cube));
        var mod = Jar("mod.jar",
            ("assets/gears/blockstates/cog.json", """{"variants":{"":{"model":"gears:block/cog"}}}"""),
            ("assets/gears/models/block/cog.json", """{"parent":"minecraft:block/cube_all","textures":{"all":"gears:block/cog"}}"""),
            ("assets/gears/textures/block/cog.png", new byte[] { 2, 2, 200, 200 }),
            ("assets/gears/items/cog.json", """{"model":{"type":"minecraft:model","model":"gears:block/cog"}}"""),
            ("assets/gears/models/item/wrench.json", """{"parent":"minecraft:item/generated","textures":{"layer0":"gears:item/wrench"}}"""),
            ("assets/gears/textures/item/wrench.png", new byte[] { 1, 2, 10, 90 }),
            ("assets/gears/lang/en_us.json", """{"item.gears.wrench":"Big Wrench"}"""));
        using var assets = new GameAssets([game, mod, Path.Combine(_dir, "missing.jar")]);
        var pictures = new ItemPictures(new Blocks(assets));

        var block = pictures.Draw("gears:cog", 32)!.Value;
        Assert.Equal((32, 32), (block.W, block.H));
        Assert.Equal(255u, block.Pixels[16 * 32 + 16] >> 24); // solid in the middle, empty in the corner
        Assert.Equal(0u, block.Pixels[0]);

        var item = pictures.Draw("gears:wrench", 32)!.Value; // older mods have no items folder
        Assert.Equal([0xFF0A0A0A, 0xFF5A5A5A], item.Pixels);
        Assert.Equal("Big Wrench", pictures.Name("gears:wrench"));
        Assert.Equal("Odd Thing", pictures.Name("gears:odd_thing"));
        Assert.Null(pictures.Draw("gears:odd_thing", 32));
    }

    [Fact]
    public void MovingPicturesFollowTheirFrames()
    {
        using var assets = new GameAssets([Jar("a.jar",
            ("assets/m/textures/block/x.png", new byte[] { 1, 3, 0, 100, 200 }),
            ("assets/m/textures/block/x.png.mcmeta", """{"animation":{"frametime":2,"frames":[0,{"index":2,"time":4},1]}}"""))]);
        var t = assets.Texture("m:block/x")!;
        Assert.Equal((1, 1, 3), (t.W, t.H, t.Frames));
        Assert.Equal([0, 0, 2, 2, 2, 2, 1, 1, 0], Enumerable.Range(0, 9).Select(i => t.At(i).A));
        Assert.Null(assets.Texture("m:block/none"));
    }

    [Fact]
    public void InventoriesReadInOldAndNewForm()
    {
        static Dictionary<string, object> I(params (string, object)[] kv) => kv.ToDictionary(p => p.Item1, p => p.Item2);
        var old = PlayerData.Read(I(("Inventory", new List<object> {
            I(("id", "minecraft:stone"), ("Count", (sbyte)12), ("Slot", (sbyte)3)), I(("id", "minecraft:shield"), ("Count", (sbyte)1), ("Slot", (sbyte)-106)), I(("id", "minecraft:iron_boots"), ("Count", (sbyte)1), ("Slot", (sbyte)100)) }),
            ("Health", 17f), ("Pos", new List<object> { -0.5, 64.0, 9.9 }), ("Dimension", "minecraft:the_nether")), default);
        Assert.Equal([new ItemStack("minecraft:stone", 12, 3)], old.Items);
        Assert.Equal(("minecraft:shield", "minecraft:iron_boots"), (old.Worn["offhand"].Id, old.Worn["feet"].Id));
        Assert.Equal((17f, 20, (-1, 64, 9), "Nether"), (old.Health, old.Food, old.At, old.Dimension));

        var now = PlayerData.Read(I(("Inventory", new List<object> { I(("id", "gears:cog"), ("count", 4), ("Slot", (sbyte)0)) }),
            ("equipment", I(("head", I(("id", "minecraft:iron_helmet"), ("count", 1))))), ("EnderItems", new List<object> { I(("id", "minecraft:dirt"), ("Slot", (sbyte)26)) })), default);
        Assert.Equal([new ItemStack("gears:cog", 4, 0)], now.Items);
        Assert.Equal("minecraft:iron_helmet", now.Worn["head"].Id);
        Assert.Equal([new ItemStack("minecraft:dirt", 1, 26)], now.Ender);
    }

    [Theory]
    [InlineData("http://textures.minecraft.net/texture/abc", "https://textures.minecraft.net/texture/abc")]
    [InlineData("https://example.com/texture/abc", null)]
    public void SkinsOnlyComeFromMojangsPictureAddress(string url, string? want)
    {
        var value = Convert.ToBase64String(Encoding.UTF8.GetBytes($$$"""{"textures":{"SKIN":{"url":"{{{url}}}","metadata":{"model":"slim"} } } }"""));
        var got = Skins.Address($$"""{"properties":[{"name":"textures","value":"{{value}}"}]}""");
        Assert.Equal(want, got?.Url);
        if (want != null) Assert.True(got!.Value.Slim);
        Assert.Null(Skins.Address(""));
    }

    [Fact]
    public void ModIconsComeOutOfTheJar()
    {
        var png = new byte[] { 1, 2, 3 };
        Assert.Equal(png, Content.ModIcon(Jar("f.jar", ("fabric.mod.json", """{"id":"a","icon":{"16":"small.png","128":"./big.png"}}"""), ("big.png", png))));
        Assert.Equal(png, Content.ModIcon(Jar("n.jar", ("META-INF/neoforge.mods.toml", "[[mods]]\nlogoFile = \"logo.png\"\n"), ("logo.png", png))));
        Assert.Null(Content.ModIcon(Jar("none.jar", ("fabric.mod.json", """{"id":"a"}"""))));
    }

    [Fact]
    public void FinderTakesTheNewestFinishedVersion()
    {
        // Real clients are big, so these hold 9 MB that doesn't compress.
        var fill = new byte[9_000_000];
        new Random(1).NextBytes(fill);
        string Client(string v, int world, bool stable) => Jar(v + ".jar", ("version.json", $$"""{"name":"{{v}}","world_version":{{world}},"stable":{{(stable ? "true" : "false")}}}"""), ("assets/minecraft/blockstates/vault.json", "{}"), ("fill", fill));
        Client("1.21.1", 3955, true);
        var newest = Client("26.4.1", 4900, true);
        Client("27.1-snapshot-1", 5000, false);
        Jar("library.jar", ("fill", fill));
        Assert.Equal(newest, GameFinder.In(_dir));
        Assert.Equal("26.4.1", GameFinder.Name(newest));
        Assert.Null(GameFinder.In(Path.Combine(_dir, "nowhere")));
    }
}
