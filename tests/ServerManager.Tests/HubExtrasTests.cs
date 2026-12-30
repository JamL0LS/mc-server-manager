using ServerManager.Core;

namespace ServerManager.Tests;

public class HubExtrasTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("mcsm").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void LocksAndOpenWiresShutPortals()
    {
        var x = new HubExtras { Locks = { ["a"] = new PortalLock { Whitelist = true, Key = true, From = "22:00", To = "02:00" } } };
        var night = new DateTime(2026, 1, 1, 23, 0, 0);
        Assert.Contains("whitelisted", x.Shut("a", false, true, 0, false, night));
        Assert.Contains("open from", x.Shut("a", true, true, 0, false, night.AddHours(4)));
        Assert.Contains("key", x.Shut("a", true, false, 0, false, night));
        Assert.Equal("", x.Shut("a", true, true, 0, false, night.AddHours(2))); // past midnight
        x.Wires.Add(new Wire { When = WireWhen.Waiting, Count = 3, Then = WireThen.Open, ServerId = "b" });
        Assert.Contains("3 players", x.Shut("b", true, true, 2, false, night));
        Assert.Equal("", x.Shut("b", true, true, 3, false, night));
    }

    [Fact]
    public void BestTimesAreKept()
    {
        var x = new HubExtras();
        x.Score("parkour", "Alex", 30);
        Assert.Equal(20, x.Score("parkour", "Alex", 20));
        Assert.Equal(20, x.Score("parkour", "Alex", 25));
        x.Score("parkour", "Steve", 10);
        Assert.Equal(["Parkour", "1. Steve  10.0 s", "2. Alex  20.0 s"], x.Board("parkour"));
    }

    [Fact]
    public void ChatCannotSpeakForAnotherPlayer()
    {
        Assert.Equal(("Steve", "button", "ab12"), Hub.Said("[12:00:00 INFO]: [Steve] mcsm:button:ab12"));
        Assert.Null(Hub.Said("[12:00:00 INFO]: <Alex> ]: [Steve] mcsm:portal:3"));
        Assert.Null(Hub.Said("[12:00:00] [Server thread/INFO]: <Alex> ]: [Steve] mcsm:done:boat"));
        Assert.Null(Hub.AsksForHub("[12:00:00 INFO]: <Alex> ]: <Steve> !hub"));
    }

    [Fact]
    public void ExtrasGoIntoTheDatapackWithoutReplacingBlocks()
    {
        AppPaths.DataDir = _dir;
        var hub = new ServerEntry { Folder = Path.Combine(_dir, "hub-server"), Type = ServerType.Paper, IsHub = true };
        Hub.Configure(hub);
        var extras = new HubExtras { Stage = true, On = ["parkour", "boat", "targets"], Locks = { ["s1"] = new PortalLock { Key = true } } };
        extras.Wires.Add(new Wire { Id = "w1", ServerId = "s1" });
        Hub.Write(hub, [new Portal { ServerId = "s1", Title = "One" }], p => HubArt.Title(p.Title, 0), "", extras);
        var data = Path.Combine(hub.Folder, "world", "datapacks", "mcsmhub", "data", "mcsm", "function");
        string Read(string n) => File.ReadAllText(Path.Combine(data, n + ".mcfunction"));
        Assert.All(Read("games").Split('\n', StringSplitOptions.RemoveEmptyEntries), l => Assert.EndsWith(" keep", l));
        Assert.True(Read("enter_0").IndexOf("mcsm.say.key.0") is var k && k > 0 && k < Read("enter_0").IndexOf("mcsm.say.portal.0"));
        Assert.Contains("mcsm.say.button.w1", Read("tick"));
        // Every function that is called has a file.
        foreach (var file in Directory.GetFiles(data))
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), @"function mcsm:(\w+)"))
                Assert.True(File.Exists(Path.Combine(data, m.Groups[1].Value + ".mcfunction")), m.Value);
    }

    [Fact]
    public void TrophiesGoToWhoPlayedLongest()
    {
        var e = new ServerEntry { Folder = _dir };
        var stats = Directory.CreateDirectory(Path.Combine(_dir, "world", "stats")).FullName;
        string a = "11111111-1111-4111-8111-111111111111", b = "22222222-2222-4222-8222-222222222222";
        File.WriteAllText(Path.Combine(_dir, "usercache.json"), $$"""[{"name":"Alex","uuid":"{{a}}"},{"name":"Steve","uuid":"{{b}}"}]""");
        File.WriteAllText(Path.Combine(stats, a + ".json"), """{"stats":{"minecraft:custom":{"minecraft:play_time":72000}}}""");
        File.WriteAllText(Path.Combine(stats, b + ".json"), """{"stats":{"minecraft:custom":{"minecraft:play_time":144000}}}""");
        Assert.Equal([("Steve", 2.0), ("Alex", 1.0)], Hub.TopPlayers(e));
        Assert.Equal(4, Hub.Statues([("One", Hub.TopPlayers(e))]).Count);
    }
}
