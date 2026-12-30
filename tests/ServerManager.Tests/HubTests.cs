using System.IO.Compression;
using System.Text.Json.Nodes;
using ServerManager.Core;

namespace ServerManager.Tests;

public class HubTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("mcsm").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    static Portal P(string id, int spot = 0) => new() { ServerId = id, Spot = spot, Title = id, Colour = 0x3AB3DA, Colour2 = 0xF9801D };

    [Fact]
    public void PortalsSwapPublishAndGoBack()
    {
        var hub = new HubLayout();
        hub.Place(P("a"), 0);
        hub.Place(P("b"), 1);
        hub.Publish();
        hub.Place(P("a"), 1); // onto b: they trade places
        Assert.Equal(["a1", "b0"], hub.Draft.Select(p => p.ServerId + p.Spot).Order());
        hub.Place(P("c"), 1); // a new one takes the spot
        Assert.Equal(["b0", "c1"], hub.Draft.Select(p => p.ServerId + p.Spot).Order());
        Assert.True(hub.Changed);
        hub.Publish();
        Assert.False(hub.Changed);
        hub.GoBack();
        Assert.Equal(["a0", "b1"], hub.Draft.Select(p => p.ServerId + p.Spot).Order());
        Assert.True(hub.Changed);
    }

    [Fact]
    public void OnlyThePortalItselfCanSayWhoEnteredIt()
    {
        Assert.Equal(("Steve", 3), Hub.Entered("[12:00:00 INFO]: [Steve] mcsm:portal:3"));
        Assert.Equal(("Steve", 3), Hub.Entered("[12:00:00] [Server thread/INFO]: [Not Secure] [Steve] mcsm:portal:3"));
        Assert.Null(Hub.Entered("[12:00:00 INFO]: <Alex> [Steve] mcsm:portal:3"));
        Assert.Null(Hub.Entered("[12:00:00 INFO]: <Alex> x]: [Steve] mcsm:portal:3 and more"));
        Assert.Equal("Alex", Hub.AsksForHub("[12:00:00 INFO]: <Alex> !hub"));
        Assert.Null(Hub.AsksForHub("[12:00:00 INFO]: <Alex> type !hub"));
    }

    [Fact]
    public void ReportsComeFromTheConsoleAndTextKeepsItsLines()
    {
        Assert.Equal(("Steve", 0), Hub.Entered("[12:00:00 INFO]: Removed tag 'mcsm.say.portal.0' from Steve"));
        Assert.Equal(("Steve", 0), Hub.Entered("[12:00:00] [Server thread/INFO]: System chat: Removed tag 'mcsm.say.portal.0' from Steve"));
        Assert.Null(Hub.Entered("[12:00:00 INFO]: <Alex> Removed tag 'mcsm.say.portal.0' from Steve"));
        Assert.EndsWith(@"text set value {text:""Nobody\nMinecraft""}", Hub.SetInfo(0, ["Nobody", "Minecraft"]));
    }

    [Fact]
    public void TheHubStartsOpenToEveryoneOnce()
    {
        var hub = new ServerEntry { Folder = Path.Combine(_dir, "open-hub"), IsHub = true };
        Hub.Configure(hub);
        var file = Path.Combine(hub.Folder, "server.properties");
        Assert.Equal("false", PropertiesFile.Load(file).Last(p => p.Key == "white-list").Value);
        PropertiesFile.Save(file, new Dictionary<string, string> { ["white-list"] = "true" });
        Assert.False(Hub.OpenUp(hub)); // the owner's later choice stays
    }

    [Fact]
    public void TextCannotBreakOutOfACommand()
    {
        var command = Hub.Tell("Steve", "a\"}\nop Alex");
        Assert.DoesNotContain('\n', command);
        Assert.Contains("a\\\"}op Alex", command);
    }

    [Fact]
    public void PublishingWritesTheDatapackAndAPackThatFallsBack()
    {
        AppPaths.DataDir = _dir;
        var hub = new ServerEntry { Folder = Path.Combine(_dir, "hub-server"), Type = ServerType.Paper, IsHub = true };
        Hub.Configure(hub);
        var portals = new[] { P("Survival", 0), P("Modded", 1) };
        Assert.True(Hub.Write(hub, portals, p => HubArt.Title(p.Title, p.Colour), "play.example.com"));
        Assert.False(Hub.Write(hub, portals, p => HubArt.Title(p.Title, p.Colour), "play.example.com")); // same pictures, same file

        var data = Path.Combine(hub.Folder, "world", "datapacks", "mcsmhub", "data", "mcsm", "function");
        Assert.Contains("mcsm.say.portal.1", File.ReadAllText(Path.Combine(data, "enter_1.mcfunction")));
        Assert.Equal(6, File.ReadAllLines(Path.Combine(data, "portals.mcfunction")).Count(l => l.StartsWith("summon ")));

        var url = PropertiesFile.Load(Path.Combine(hub.Folder, "server.properties")).Last(p => p.Key == "resource-pack").Value;
        Assert.StartsWith("http://play.example.com:25565/mcsm/", url);
        using var zip = ZipFile.OpenRead(Path.Combine(Hub.Folder, "pack.zip"));
        foreach (var e in zip.Entries.Where(e => e.Name.EndsWith(".json") || e.Name.EndsWith(".mcmeta")))
        {
            using var s = e.Open();
            Assert.NotNull(JsonNode.Parse(s));
        }
        using var item = zip.GetEntry($"assets/minecraft/items/{Hub.Pane(0x3AB3DA)}.json")!.Open();
        var model = JsonNode.Parse(item)!["model"]!;
        Assert.Equal(6, model["cases"]!.AsArray().Count);
        Assert.Equal($"minecraft:item/{Hub.Pane(0x3AB3DA)}", (string)model["fallback"]!["model"]!);
    }

    [Fact]
    public void PicturesAndColours()
    {
        var title = HubArt.Title("A very long modpack name here", 0x3AB3DA);
        Assert.True(title.W <= 256 && title.H <= 256);
        Assert.Equal([137, 80, 78, 71], title.Png()[..4]);
        var strip = HubArt.Strip(0x3AB3DA, 0xF9801D, PortalLook.Open);
        Assert.Equal((48, 48 * HubArt.Frames), (strip.W, strip.H));
        var icon = Pixels.Blank(8, 8);
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++) icon.Set(x, y, x < 6 ? (200, 40, 40) : (40, 60, 200));
        Assert.Equal((0xC82828u, 0x283CC8u), HubArt.Colours(icon));
    }

    [Fact]
    public async Task TheDoorHandsOutOnlyThePackAndAnswersProtocolPings()
    {
        var file = Path.Combine(_dir, "pack.zip");
        File.WriteAllText(file, "PACK");
        var entry = new ServerEntry { Folder = _dir, McVersion = "1.21.4" };
        using var door = new FrontDoor(k => Task.FromResult<Answer?>(new Answer(entry.Id, null, "off", "off")), _ => entry, p => p == "/mcsm/a.zip" ? file : null);
        door.Start(0);
        using var web = new HttpClient();
        Assert.Equal("PACK", await web.GetStringAsync($"http://127.0.0.1:{door.LocalPort}/mcsm/a.zip"));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await web.GetAsync($"http://127.0.0.1:{door.LocalPort}/servers.json")).StatusCode);
        Assert.Equal(-1, await FrontDoor.ProtocolOf(door.LocalPort)); // the door repeats the number it was asked with
    }
}
