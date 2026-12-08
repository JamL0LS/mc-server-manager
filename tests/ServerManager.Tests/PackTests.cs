using System.IO.Compression;
using ServerManager.Core;

namespace ServerManager.Tests;

public class PackTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("mcsm").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    string Pack(params (string name, string body)[] entries)
    {
        var p = Path.Combine(_dir, "pack.mrpack");
        using var zip = ZipFile.Open(p, ZipArchiveMode.Create);
        foreach (var (n, b) in entries)
            using (var w = new StreamWriter(zip.CreateEntry(n).Open())) w.Write(b);
        return p;
    }

    [Fact]
    public void ReadsMrpackLoader()
    {
        var p = Pack(("modrinth.index.json", """{"name":"Cool Pack","versionId":"1.2","files":[],"dependencies":{"minecraft":"1.21.1","fabric-loader":"0.16.5"}}"""));
        var e = new ServerEntry();
        Assert.Equal(("Cool Pack", "1.2"), Modpacks.ReadMrpack(p, e));
        Assert.Equal((ServerType.Fabric, "1.21.1", "0.16.5"), (e.Type, e.McVersion, e.LoaderVersion));
    }

    [Fact]
    public void RejectsForgePacks()
    {
        var p = Pack(("modrinth.index.json", """{"files":[],"dependencies":{"minecraft":"1.20.1","forge":"47.2.0"}}"""));
        Assert.Throws<NotSupportedException>(() => Modpacks.ReadMrpack(p, new ServerEntry()));
    }

    [Fact]
    public void ExtractsOverridesButBlocksZipSlip()
    {
        var target = Directory.CreateDirectory(Path.Combine(_dir, "server")).FullName;
        var p = Pack(("overrides/config/a.toml", "x=1"), ("server-overrides/server.properties", "motd=hi"));
        using (var zip = ZipFile.OpenRead(p))
        {
            Modpacks.ExtractOverrides(zip, "overrides", target);
            Modpacks.ExtractOverrides(zip, "server-overrides", target);
        }
        Assert.Equal("x=1", File.ReadAllText(Path.Combine(target, "config", "a.toml")));
        Assert.True(File.Exists(Path.Combine(target, "server.properties")));

        Assert.Throws<InvalidDataException>(() => Modpacks.SafePath(target, "../evil.txt"));
        Assert.Throws<InvalidDataException>(() => Modpacks.SafePath(target, "mods/../../evil.txt"));
        Assert.Equal("evil.jar", Modrinth.SafeName("../../evil.jar"));
    }

    [Fact]
    public void ExtractsServerPacksWithoutATopFolder()
    {
        var target = Directory.CreateDirectory(Path.Combine(_dir, "server")).FullName;
        var p = Pack(("mods/a.jar", "jar"), ("config/b.toml", "x=1"));
        using (var zip = ZipFile.OpenRead(p)) Modpacks.ExtractOverrides(zip, "", target);
        Assert.True(File.Exists(Path.Combine(target, "mods", "a.jar")));
        Assert.True(File.Exists(Path.Combine(target, "config", "b.toml")));
    }

    string Zip(string name, params string[] entries)
    {
        var p = Path.Combine(_dir, name);
        using var zip = ZipFile.Open(p, ZipArchiveMode.Create);
        foreach (var en in entries)
        {
            var parts = en.Split('|');
            using var w = new StreamWriter(zip.CreateEntry(parts[0]).Open());
            w.Write(parts.Length > 1 ? parts[1] : "");
        }
        return p;
    }

    [Fact]
    public void GuessesServerPacks()
    {
        Assert.Equal(new Modpacks.PackGuess(ServerType.NeoForge, "1.21.1", "21.1.77", ""),
            Modpacks.GuessServerPack(Zip("a.zip", "Pack-1.0/mods/x.jar", "Pack-1.0/neoforge-21.1.77-installer.jar")));
        Assert.Equal(new Modpacks.PackGuess(ServerType.Fabric, "1.20.1", "0.15.11", ""),
            Modpacks.GuessServerPack(Zip("b.zip", "mods/x.jar", "variables.txt|MINECRAFT_VERSION=1.20.1\nMODLOADER=Fabric\nMODLOADER_VERSION=0.15.11\n")));
        Assert.Equal(ServerType.Fabric, Modpacks.GuessServerPack(Zip("c.zip", "fabric-server-mc.1.21.4-loader.0.16.10-launcher.1.0.1.jar", "mods/a.jar")).Type);
        var forge = Modpacks.GuessServerPack(Zip("d.zip", "forge-47.2.0-installer.jar", "mods/a.jar"));
        Assert.Null(forge.Type);
        Assert.Contains("Forge", forge.Note);
    }

    [Fact]
    public void ModrinthBodyToPlainText() =>
        Assert.Equal("Title\nSome bold text and a link.\n• one",
            Modrinth.PlainText("# Title\n![img](x.png)Some **bold** text and [a link](http://x).\n- one"));

    [Fact]
    public async Task BackupSkipsOldBackups()
    {
        var e = new ServerEntry { Folder = Directory.CreateDirectory(Path.Combine(_dir, "srv")).FullName };
        File.WriteAllText(Path.Combine(e.Folder, "server.properties"), "a=b");
        Directory.CreateDirectory(Path.Combine(e.Folder, "world"));
        File.WriteAllText(Path.Combine(e.Folder, "world", "level.dat"), "x");
        var first = await Backups.Create(e, "test");
        var second = await Backups.Create(e, "test2");
        using var zip = ZipFile.OpenRead(second);
        Assert.Equal(["server.properties", "world/level.dat"], zip.Entries.Select(x => x.FullName).Order());
    }
}
