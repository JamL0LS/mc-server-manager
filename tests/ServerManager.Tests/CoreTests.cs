using System.IO.Compression;
using ServerManager.Core;

namespace ServerManager.Tests;

public class CoreTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("mcsm").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    string Sub(string name) => Directory.CreateDirectory(Path.Combine(_dir, name)).FullName;

    static void MakeJar(string path, string? versionJson, params string[] entries)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        if (versionJson != null)
            using (var w = new StreamWriter(zip.CreateEntry("version.json").Open())) w.Write(versionJson);
        foreach (var e in entries) zip.CreateEntry(e);
    }

    [Theory]
    [InlineData("21.1.77", "1.21.1")]
    [InlineData("21.0.5-beta", "1.21")]
    [InlineData("20.4.237", "1.20.4")]
    [InlineData("26.1.0.5-beta", "26.1")]
    [InlineData("26.1.2.3", "26.1.2")]
    public void NeoForgeMapsToMinecraft(string neo, string mc) => Assert.Equal(mc, Versions.NeoForgeToMc(neo));

    [Theory]
    [InlineData("1.21.1", 21)]
    [InlineData("1.20.4", 17)]
    [InlineData("1.20.5", 21)]
    [InlineData("1.16.5", 8)]
    [InlineData("26.1", 25)]
    public void GuessesJava(string mc, int java) => Assert.Equal(java, Versions.GuessJava(mc));

    [Fact]
    public void SortsVersionsNewestFirst()
    {
        var l = new List<string> { "21.1.9", "21.1.77", "21.1.77-beta", "26.1.0.1-beta", "20.4.1" };
        l.Sort(Versions.CompareDesc);
        Assert.Equal(["26.1.0.1-beta", "21.1.77", "21.1.77-beta", "21.1.9", "20.4.1"], l);
    }

    [Fact]
    public void DetectsVanilla()
    {
        var d = Sub("v");
        MakeJar(Path.Combine(d, "server.jar"), """{"id":"1.21.4","name":"1.21.4"}""", "net/minecraft/bundler/Main.class");
        Assert.Equal(new DetectResult(ServerType.Vanilla, "1.21.4", "", "server.jar"), Detector.Detect(d));
    }

    [Fact]
    public void DetectsPaper()
    {
        var d = Sub("p");
        MakeJar(Path.Combine(d, "paper-1.21.4.jar"), """{"id":"1.21.4"}""", "io/papermc/paperclip/Main.class");
        var r = Detector.Detect(d);
        Assert.Equal(ServerType.Paper, r.Type);
        Assert.Equal("paper-1.21.4.jar", r.Jar);
    }

    [Fact]
    public void DetectsFabricFromJarName()
    {
        var d = Sub("f");
        MakeJar(Path.Combine(d, "fabric-server-mc.1.21.1-loader.0.16.5-launcher.1.0.1.jar"), null);
        Assert.Equal(new DetectResult(ServerType.Fabric, "1.21.1", "0.16.5", "fabric-server-mc.1.21.1-loader.0.16.5-launcher.1.0.1.jar"),
            Detector.Detect(d));
    }

    [Fact]
    public void DetectsFabricFromLibraries()
    {
        var d = Sub("f2");
        MakeJar(Path.Combine(d, "fabric-server-launch.jar"), null);
        MakeJar(Path.Combine(d, "server.jar"), """{"id":"1.20.1"}""");
        Directory.CreateDirectory(Path.Combine(d, "libraries/net/fabricmc/fabric-loader/0.15.0"));
        Directory.CreateDirectory(Path.Combine(d, "libraries/net/fabricmc/fabric-loader/0.16.10"));
        Assert.Equal(new DetectResult(ServerType.Fabric, "1.20.1", "0.16.10", "fabric-server-launch.jar"), Detector.Detect(d));
    }

    [Fact]
    public void DetectsNeoForgeAndCalcite()
    {
        var n = Sub("n");
        Directory.CreateDirectory(Path.Combine(n, "libraries/net/neoforged/neoforge/21.1.77"));
        Assert.Equal(new DetectResult(ServerType.NeoForge, "1.21.1", "21.1.77", ""), Detector.Detect(n));

        var c = Sub("c");
        File.WriteAllText(Path.Combine(c, "calcite-server.exe"), "");
        Assert.Equal(ServerType.Calcite, Detector.Detect(c).Type);
    }

    [Fact]
    public void EmptyFolderIsRejected() =>
        Assert.Throws<InvalidOperationException>(() => Detector.Detect(Sub("empty")));

    [Fact]
    public void BuildsLaunchArgs()
    {
        var e = new ServerEntry { Folder = _dir, Type = ServerType.NeoForge, LoaderVersion = "21.1.77", MemoryMb = 2048, ExtraJvmArgs = "-XX:+UseG1GC" };
        var argsFile0 = OperatingSystem.IsWindows() ? "win_args.txt" : "unix_args.txt";
        Assert.Throws<FileNotFoundException>(() => Launch.Build(e, "java"));
        Directory.CreateDirectory(Path.Combine(_dir, "libraries/net/neoforged/neoforge/21.1.77"));
        File.WriteAllText(Path.Combine(_dir, "libraries/net/neoforged/neoforge/21.1.77", argsFile0), "");
        var psi = Launch.Build(e, "java");
        var argsFile = OperatingSystem.IsWindows() ? "win_args.txt" : "unix_args.txt";
        Assert.Equal(["-Xms2048M", "-Xmx2048M", "-XX:+UseG1GC", "@" + Path.Combine("libraries", "net", "neoforged", "neoforge", "21.1.77", argsFile), "nogui"],
            psi.ArgumentList);

        var c = new ServerEntry { Folder = _dir, Type = ServerType.Calcite, ServerArgs = "--safeMode", NextStartArgs = "--forceUpgrade --eraseCache" };
        Assert.Equal(["--safeMode", "--forceUpgrade", "--eraseCache", "nogui"], Launch.Build(c, null).ArgumentList);
        c.ShowServerWindow = true; c.NextStartArgs = "";
        Assert.Equal(["--safeMode"], Launch.Build(c, null).ArgumentList);

        e.Type = ServerType.Vanilla; e.Jar = "server.jar"; e.ExtraJvmArgs = "";
        Assert.Equal(["-Xms2048M", "-Xmx2048M", "-jar", "server.jar", "nogui"], Launch.Build(e, "java").ArgumentList);
    }

    [Fact]
    public void RegistryRoundTrips()
    {
        AppPaths.DataDir = Sub("data");
        ServerRegistry.Save([new ServerEntry { Name = "Test", Type = ServerType.Fabric, MemoryMb = 6144 }]);
        var loaded = ServerRegistry.Load().Single();
        Assert.Equal(("Test", ServerType.Fabric, 6144), (loaded.Name, loaded.Type, loaded.MemoryMb));
    }

    [Fact]
    public void SettingsRoundTripAndSurviveABrokenFile()
    {
        AppPaths.DataDir = Sub("data3");
        Assert.Equal(2, AppSettings.Load().Volume);
        new AppSettings { Volume = 0 }.Save();
        Assert.Equal(0, AppSettings.Load().Volume);
        File.WriteAllText(Path.Combine(AppPaths.DataDir, "settings.json"), "{oops");
        Assert.Equal(2, AppSettings.Load().Volume);
    }

    [Fact]
    public void RemembersServersFolder()
    {
        AppPaths.DataDir = Sub("data2");
        AppPaths.RememberServersDir("/some/where");
        AppPaths.ServersDir = null!; // drop the cached value so it re-reads the file
        Assert.Equal("/some/where", AppPaths.ServersDir);
    }

    [Fact]
    public void EulaWriteAndRead()
    {
        Assert.False(Installers.EulaAccepted(_dir));
        Installers.AcceptEula(_dir);
        Assert.True(Installers.EulaAccepted(_dir));
    }

    // Fake "java": prints the vanilla Done line, echoes commands, exits on "stop" or crashes on "crash".
    string FakeJava()
    {
        var script = Path.Combine(_dir, "fakejava.sh");
        File.WriteAllText(script, """
            #!/bin/sh
            echo 'Done (1.0s)! For help, type "help"'
            while read line; do
              echo "got $line"
              [ "$line" = "stop" ] && exit 0
              [ "$line" = "crash" ] && exit 1
            done
            """.Replace("\r", ""));
        File.SetUnixFileMode(script, (UnixFileMode)0b111_101_101);
        return script;
    }

    static async Task WaitFor(Func<bool> cond)
    {
        for (int i = 0; i < 100 && !cond(); i++) await Task.Delay(50);
        Assert.True(cond());
    }

    [Fact]
    public async Task RunsSendsAndStops()
    {
        if (OperatingSystem.IsWindows()) return;
        var java = FakeJava();
        var sp = new ServerProcess(new ServerEntry { Folder = _dir, Type = ServerType.Vanilla, Jar = "x.jar" })
        { ResolveJava = _ => Task.FromResult<string?>(java) };
        var lines = new List<string>();
        sp.Output += l => { lock (lines) lines.Add(l); };

        await sp.Start();
        await WaitFor(() => sp.State == ServerState.Running);
        sp.Send("say hi");
        await WaitFor(() => { lock (lines) return lines.Contains("got say hi"); });
        await sp.Stop();
        await WaitFor(() => sp.State == ServerState.Stopped);
    }

    [Fact]
    public async Task GamingModeLowersTheServersPriority()
    {
        if (OperatingSystem.IsWindows()) return;
        var java = FakeJava();
        var sp = new ServerProcess(new ServerEntry { Folder = _dir, Type = ServerType.Vanilla, Jar = "x.jar" })
        { ResolveJava = _ => Task.FromResult<string?>(java), LowPriority = true };
        await sp.Start();
        await WaitFor(() => sp.State == ServerState.Running);
        Assert.Equal(System.Diagnostics.ProcessPriorityClass.BelowNormal, sp.Priority);
        await sp.Stop();
        await WaitFor(() => sp.State == ServerState.Stopped);
        Assert.Null(sp.Priority);
    }

    [Fact]
    public async Task ASecondCopyOnlyShowsTheFirst()
    {
        var name = "mcsm-test-" + Guid.NewGuid().ToString("N")[..8];
        using var first = SingleInstance.Claim(name);
        Assert.NotNull(first);
        var shown = 0;
        first.Opened += () => Interlocked.Increment(ref shown);
        Assert.Null(SingleInstance.Claim(name, quiet: true));
        await Task.Delay(300);
        Assert.Null(SingleInstance.Claim(name));
        await WaitFor(() => shown == 1);
        first.Dispose();
        using var next = SingleInstance.Claim(name);
        Assert.NotNull(next);
    }

    [Fact]
    public void PopUpWordsStayOutOfTheScript()
    {
        var psi = Toast.Build("$(calc)'", new string('a', 300));
        Assert.DoesNotContain(psi.ArgumentList, a => a.Contains("calc"));
        Assert.Equal("$(calc)'", psi.Environment["MCSM_TITLE"]);
        Assert.Equal(203, psi.Environment["MCSM_TEXT"]!.Length);
    }

    [Fact]
    public async Task StopWhilePreparingJavaCancelsTheStart()
    {
        if (OperatingSystem.IsWindows()) return;
        var java = new TaskCompletionSource<string?>();
        var sp = new ServerProcess(new ServerEntry { Folder = _dir, Type = ServerType.Vanilla, Jar = "x.jar" }) { ResolveJava = _ => java.Task };
        var starting = sp.Start();
        Assert.Equal(ServerState.Starting, sp.State);
        await sp.Stop();
        java.SetResult(FakeJava());
        await starting;
        await Task.Delay(300);
        Assert.Equal(ServerState.Stopped, sp.State);
        Assert.Null(sp.Usage());
    }

    [Fact]
    public async Task StopWhileLoadingClosesAtOnceAndStaysOff()
    {
        if (OperatingSystem.IsWindows()) return;
        var java = FakeJava();
        File.WriteAllText(java, "#!/bin/sh\nsleep 30\n"); // never finishes loading and never reads "stop"
        var sp = new ServerProcess(new ServerEntry { Folder = _dir, Type = ServerType.Vanilla, Jar = "x.jar", AutoRestart = true })
        { ResolveJava = _ => Task.FromResult<string?>(java), RestartDelay = TimeSpan.FromMilliseconds(50) };
        bool? byUser = null;
        sp.Exited += (_, u) => byUser = u;
        await sp.Start();
        Assert.True(sp.CanCancelStart);
        await sp.Stop();
        await WaitFor(() => byUser != null);
        Assert.True(byUser);
        await Task.Delay(300);
        Assert.Equal(ServerState.Stopped, sp.State);
    }

    [Fact]
    public async Task AutoRestartsAfterCrash()
    {
        if (OperatingSystem.IsWindows()) return;
        var java = FakeJava();
        var sp = new ServerProcess(new ServerEntry { Folder = _dir, Type = ServerType.Vanilla, Jar = "x.jar", AutoRestart = true })
        { ResolveJava = _ => Task.FromResult<string?>(java), RestartDelay = TimeSpan.FromMilliseconds(100) };
        int starts = 0;
        sp.StateChanged += () => { if (sp.State == ServerState.Running) Interlocked.Increment(ref starts); };

        await sp.Start();
        await WaitFor(() => starts == 1);
        sp.Send("crash");
        await WaitFor(() => starts == 2);
        await sp.Stop();
        await WaitFor(() => sp.State == ServerState.Stopped);
    }
}
