using System.IO.Compression;
using System.Text.Json.Nodes;
using ServerManager.Core;

namespace ServerManager.Tests;

public class PaperTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("mcsm").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    ServerEntry Entry => new() { Folder = _dir, Type = ServerType.Paper, McVersion = "1.21.4" };

    string Write(string rel, string text)
    {
        var p = Path.Combine(_dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
        return p;
    }

    [Fact]
    public void ReadsVersionsNewestFirst()
    {
        var project = JsonNode.Parse("""{"versions":{"1.21":["1.21.4","1.21.10","1.21.10-rc1"],"26.1":["26.1"]}}""")!;
        Assert.Equal(["26.1", "1.21.10", "1.21.4"], Installers.PaperVersions(project, false));
        Assert.Contains("1.21.10-rc1", Installers.PaperVersions(project, true));
    }

    [Fact]
    public void PicksTheNewestStableBuildElseTheNewest()
    {
        static string Build(int id, string channel) =>
            "{\"id\":" + id + ",\"channel\":\"" + channel + "\",\"downloads\":{\"server:default\":{\"url\":\"u" + id + "\",\"checksums\":{\"sha256\":\"h\"}}}}";
        var both = JsonNode.Parse($"[{Build(3, "ALPHA")},{Build(2, "STABLE")},{Build(1, "STABLE")}]")!.AsArray();
        Assert.Equal((2, "u2", "h", true), Installers.PaperBuild(both));
        var alpha = JsonNode.Parse($"[{Build(1, "ALPHA")},{Build(2, "BETA")}]")!.AsArray();
        Assert.Equal((2, "u2", "h", false), Installers.PaperBuild(alpha));
    }

    [Fact]
    public void ReadsBedrockNamesInTheLog()
    {
        Assert.Equal(".Steve", LogParse.Joined("[12:00:00 INFO]: .Steve joined the game"));
        Assert.Equal(".Steve", LogParse.Left("[12:00:00 INFO]: .Steve left the game"));
        Assert.Equal("fwhitelist add Steve", PlayerLists.Command("whitelist add", ".Steve"));
        Assert.Equal("op .Steve", PlayerLists.Command("op", ".Steve"));
    }

    [Fact]
    public void PointsGeyserAtFloodgateAndKeepsTheRest()
    {
        Assert.False(Crossplay.UseFloodgate(Entry)); // no settings yet
        var file = Write("plugins/Geyser-Spigot/config.yml", "bedrock:\n  # where Bedrock connects\n  port: 19133\njava:\n  auth-type: online\nmotd: hi\n");
        Assert.True(Crossplay.UseFloodgate(Entry));
        Assert.Equal("bedrock:\n  # where Bedrock connects\n  port: 19133\njava:\n  auth-type: floodgate\nmotd: hi\n", File.ReadAllText(file));
        Assert.False(Crossplay.UseFloodgate(Entry));
        Assert.Equal(19133, Crossplay.Port(Entry));
    }

    [Fact]
    public void ListsPluginsByTheirOwnNameAndKeepsPluginSettingsFiles()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "plugins"));
        using (var zip = ZipFile.Open(Path.Combine(_dir, "plugins", "x-1.jar"), ZipArchiveMode.Create))
        using (var w = new StreamWriter(zip.CreateEntry("plugin.yml").Open()))
            w.Write("name: CoreProtect\nversion: '23.0'\ncommands:\n  co:\n    name: no\n");
        var item = Assert.Single(Content.ListMods(Content.AddonsDir(Entry)));
        Assert.Equal(("CoreProtect", "23.0"), (item.Name, item.Version));
        Write("plugins/CoreProtect/config.yml", "a: 1");
        Assert.Contains(Path.Combine("plugins", "CoreProtect", "config.yml"), ConfigFiles.List(Entry));
    }

    [Fact]
    public async Task PaperNetherAndEndBelongToTheirWorld()
    {
        Write("world/level.dat", "x");
        Write("world_nether/level.dat", "x");
        Write("world_nether/DIM-1/region/r.0.0.mca", "n");
        Write("world_the_end/level.dat", "x");
        Assert.Equal(["world"], Worlds.List(Entry));
        var zip = Path.Combine(_dir, "out.zip");
        await Worlds.Export(Entry, "world", zip);
        using var read = ZipFile.OpenRead(zip);
        Assert.Contains(read.Entries, x => x.FullName == "world/DIM-1/region/r.0.0.mca");
    }
}
