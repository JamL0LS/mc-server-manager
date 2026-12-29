using System.IO.Compression;
using ServerManager.Core;

namespace ServerManager.Tests;

public class MonitorTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("mcsm").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Theory]
    [InlineData("[12:00:01] [Server thread/INFO]: Done (3.2s)!", LogLevel.Info)]
    [InlineData("[12:00:01] [Server thread/WARN]: Can't keep up!", LogLevel.Warn)]
    [InlineData("[12:00:01] [Server thread/ERROR]: oops", LogLevel.Error)]
    [InlineData("[12:00:01] [Server thread/INFO]: <Steve> hello", LogLevel.Chat)]
    [InlineData("[Manager] Starting", LogLevel.Manager)]
    public void ClassifiesLines(string line, LogLevel level) => Assert.Equal(level, LogParse.Classify(line));

    [Theory]
    [InlineData("[02:48:36] [Server thread/INFO]: Disconnecting Hosps (/203.0.113.7:63104): You are not white-listed on this server!", "Hosps")]
    [InlineData("[02:48:36] [Server thread/INFO]: Disconnecting com.mojang.authlib.GameProfile@5a[id=77e4,name=Steve,properties={},legacy=false] (/203.0.113.7:1): You are not white-listed on this server!", "Steve")]
    [InlineData("[02:48:36] [Server thread/INFO]: Hosps (/203.0.113.7:63104) lost connection: You are not white-listed on this server!", null)] // said a second time
    [InlineData("[02:48:36] [Server thread/INFO]: <Bob> Disconnecting Steve: You are not white-listed on this server!", null)]
    public void ReadsWhitelistRefusal(string line, string? name) => Assert.Equal(name, LogParse.Refused(line));

    [Theory]
    [InlineData("[12:00:01] [Server thread/INFO]: Done (3.2s)!", "12:00:01")]
    [InlineData("[29Dec2026 12:00:01.123] [Server thread/INFO] [minecraft/Server]: Done", "12:00:01")] // NeoForge
    [InlineData("\tat java.base/Thread.run(Thread.java:1583) [12:00:01]", "")]
    public void ReadsLineTime(string line, string time) => Assert.Equal(time, LogParse.Time(line));

    [Fact]
    public void ParsesJoinsAndMspt()
    {
        Assert.Equal("Steve", LogParse.Joined("[12:00:01] [Server thread/INFO]: Steve joined the game"));
        Assert.Equal("Alex_2", LogParse.Left("[12:00:01] [Server thread/INFO]: Alex_2 left the game"));
        // 26.4 puts "System chat: " in front.
        Assert.Equal("Hosps", LogParse.Joined("[02:49:32] [Server thread/INFO]: System chat: Hosps joined the game"));
        Assert.Equal("Hosps", LogParse.Left("[02:51:00] [Server thread/INFO]: System chat: Hosps left the game"));
        Assert.Equal("Hosps joined the game", LogParse.Message("[02:49:32] [Server thread/INFO]: System chat: Hosps joined the game"));
        Assert.Null(LogParse.Joined("[12:00:01] [Server thread/INFO]: <Steve> Bob joined the game"));
        Assert.Equal(3.25, LogParse.Mspt("[12:00:01] [Server thread/INFO]: Average time per tick: 3.25ms (Target: 50.0ms)"));
    }

    [Fact]
    public void DailyTaskWaitsForNextSlot()
    {
        var t = new ScheduledTask { Daily = true, Time = "04:00" };
        Assert.False(t.IsDue(new DateTime(2026, 1, 1, 15, 0, 0)));           // created mid-afternoon: don't fire now
        Assert.False(t.IsDue(new DateTime(2026, 1, 2, 3, 59, 0)));
        Assert.True(t.IsDue(new DateTime(2026, 1, 2, 4, 0, 30)));
        var s = new ScheduledTask { Time = "04:00:55" };
        s.IsDue(new DateTime(2026, 1, 1, 15, 0, 0));
        Assert.False(s.IsDue(new DateTime(2026, 1, 2, 4, 0, 54)));
        Assert.True(s.IsDue(new DateTime(2026, 1, 2, 4, 0, 55)));
        t.LastRun = new DateTime(2026, 1, 2, 4, 0, 30);
        Assert.False(t.IsDue(new DateTime(2026, 1, 2, 10, 0, 0)));
    }

    [Fact]
    public void NextRunIsTheComingSlot()
    {
        var now = new DateTime(2026, 1, 1, 15, 0, 0);
        Assert.Equal(new DateTime(2026, 1, 2, 4, 0, 0), new ScheduledTask { Daily = true, Time = "04:00" }.NextRun(now));
        Assert.Equal(new DateTime(2026, 1, 1, 16, 30, 0), new ScheduledTask { Daily = true, Time = "16:30" }.NextRun(now));
        Assert.Equal(now.AddMinutes(20), new ScheduledTask { Daily = false, EveryMinutes = 30, LastRun = now.AddMinutes(-10) }.NextRun(now));
        Assert.Null(new ScheduledTask { Daily = true, Time = "soon" }.NextRun(now));
        Assert.Null(new ScheduledTask { Daily = true, Time = "04:00", Enabled = false }.NextRun(now));
    }

    [Theory]
    [InlineData("[12:00:01] [Server thread/INFO]: Steve joined the game", "Steve joined the game")]
    [InlineData("[12:00:01] [Server thread/INFO] [mod/]: hi [there]: ok", "hi [there]: ok")]
    [InlineData("no prefix", "no prefix")]
    public void MessageDropsThePrefix(string line, string message) => Assert.Equal(message, LogParse.Message(line));

    [Fact]
    public void IntervalTask()
    {
        var t = new ScheduledTask { Daily = false, EveryMinutes = 30 };
        var start = new DateTime(2026, 1, 1, 12, 0, 0);
        Assert.False(t.IsDue(start));
        Assert.False(t.IsDue(start.AddMinutes(29)));
        Assert.True(t.IsDue(start.AddMinutes(30)));
    }

    string ModJar(string file, string name, string cls)
    {
        var mods = Directory.CreateDirectory(Path.Combine(_dir, "mods")).FullName;
        using var zip = ZipFile.Open(Path.Combine(mods, file), ZipArchiveMode.Create);
        using (var w = new StreamWriter(zip.CreateEntry("fabric.mod.json").Open())) w.Write($$"""{"id":"x","name":"{{name}}","version":"1"}""");
        zip.CreateEntry(cls);
        return mods;
    }

    [Fact]
    public void BlamesModFromStackTrace()
    {
        var mods = ModJar("badmod.jar", "Bad Mod", "com/example/badmod/Thing.class");
        ModJar("good.jar", "Good Mod", "org/good/mod/Other.class");
        var report = "Description: Ticking entity\njava.lang.NullPointerException: boom\n\tat com.example.badmod.Thing.tick(Thing.java:10)\n\tat net.minecraft.world.World.tick(World.java:1)\n";
        var r = CrashAnalyzer.AnalyzeText(report, mods, null);
        Assert.Equal("Bad Mod", r.SuspectMod);
        Assert.Contains("Ticking entity", r.Summary);
    }

    [Fact]
    public void SpotsClientOnlyMods()
    {
        var mods = ModJar("shaders.jar", "Fancy Shaders", "net/fancy/shaders/Render.class");
        var report = "java.lang.RuntimeException: Attempted to load class net/minecraft/client/MinecraftClient for invalid dist DEDICATED_SERVER\n\tat net.fancy.shaders.Render.init(Render.java:5)\n";
        var r = CrashAnalyzer.AnalyzeText(report, mods, null);
        Assert.Equal("Fancy Shaders", r.SuspectMod);
        Assert.Contains("client-only", r.Summary);
    }

    [Fact]
    public void UsesNeoForgeSuspect()
    {
        var r = CrashAnalyzer.AnalyzeText("Suspected Mods: Create (create), Version: 6.0.0\n", _dir, null);
        Assert.StartsWith("Create (create)", r.SuspectMod);
    }
}

public class AppUpdateTests
{
    [Fact]
    public void ParsesReleaseTags()
    {
        Assert.Equal(new Version(0, 5, 1), ServerManager.Core.AppUpdate.ParseTag("v0.5.1"));
        Assert.Null(ServerManager.Core.AppUpdate.ParseTag("latest"));
    }
}
