using System.IO.Compression;
using ServerManager.Core;

namespace ServerManager.Tests;

public class FilesTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("mcsm").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void PropertiesKeepCommentsAndOrder()
    {
        var p = Path.Combine(_dir, "server.properties");
        File.WriteAllText(p, "#Minecraft server properties\nmotd=A \\: B\npvp=true\nlevel-name=world\n");
        var props = PropertiesFile.Load(p);
        Assert.Equal("A : B", props.Single(kv => kv.Key == "motd").Value);
        PropertiesFile.Save(p, new Dictionary<string, string> { ["pvp"] = "false", ["motd"] = "Hi=there", ["new-key"] = "1" });
        Assert.Equal(["#Minecraft server properties", "motd=Hi\\=there", "pvp=false", "level-name=world", "new-key=1"], File.ReadAllLines(p));
        Assert.Equal("Hi=there", PropertiesFile.Load(p).First(kv => kv.Key == "motd").Value);
    }

    [Fact]
    public async Task RestorePutsFilesBackAndKeepsBackups()
    {
        var e = new ServerEntry { Folder = Directory.CreateDirectory(Path.Combine(_dir, "srv")).FullName };
        Directory.CreateDirectory(Path.Combine(e.Folder, "world"));
        File.WriteAllText(Path.Combine(e.Folder, "world", "level.dat"), "old");
        Directory.CreateDirectory(Backups.Dir(e));
        File.WriteAllText(Path.Combine(Backups.Dir(e), "keep.zip"), "x");
        var zip = await Backups.Create(e, "test");

        File.WriteAllText(Path.Combine(e.Folder, "world", "level.dat"), "new");
        File.WriteAllText(Path.Combine(e.Folder, "added-later.txt"), "x");
        await Task.Delay(1100); // the before-restore backup gets its own timestamp
        await BackupRestore.Restore(e, zip);

        Assert.Equal("old", File.ReadAllText(Path.Combine(e.Folder, "world", "level.dat")));
        Assert.False(File.Exists(Path.Combine(e.Folder, "added-later.txt")));
        Assert.True(File.Exists(Path.Combine(Backups.Dir(e), "keep.zip")));
        Assert.True(File.Exists(zip));
        Assert.Contains(BackupRestore.List(e), f => f.Name.StartsWith("before-restore-"));
    }

    [Fact]
    public void ModsListToggleRemove()
    {
        var mods = Directory.CreateDirectory(Path.Combine(_dir, "mods")).FullName;
        using (var zip = ZipFile.Open(Path.Combine(mods, "lithium.jar"), ZipArchiveMode.Create))
        using (var w = new StreamWriter(zip.CreateEntry("fabric.mod.json").Open()))
            w.Write("""{"id":"lithium","name":"Lithium","version":"0.15.0"}""");
        using (var zip = ZipFile.Open(Path.Combine(mods, "neo.jar"), ZipArchiveMode.Create))
        using (var w = new StreamWriter(zip.CreateEntry("META-INF/neoforge.mods.toml").Open()))
            w.Write("[[mods]]\nmodId=\"jei\"\nversion=\"19.0.1\"\ndisplayName=\"Just Enough Items\"\n");
        File.WriteAllText(Path.Combine(mods, "notes.txt"), "");

        var list = Content.ListMods(mods);
        Assert.Equal(["Just Enough Items  19.0.1", "Lithium  0.15.0"], list.Select(m => m.Display));

        Content.SetEnabled(mods, list[1], false);
        var off = Content.ListMods(mods).Single(m => m.Name == "Lithium");
        Assert.False(off.Enabled);
        Assert.Equal("lithium.jar.disabled", off.FileName);
        Content.SetEnabled(mods, off, true);
        Assert.True(File.Exists(Path.Combine(mods, "lithium.jar")));

        Content.Remove(mods, Content.ListMods(mods)[0]);
        Assert.Single(Content.ListMods(mods));
    }

    [Fact]
    public void DatapacksUseLevelName()
    {
        File.WriteAllText(Path.Combine(_dir, "server.properties"), "level-name=survival\n");
        var e = new ServerEntry { Folder = _dir };
        var dp = Content.DatapacksDir(e);
        Assert.Equal(Path.Combine(_dir, "survival", "datapacks"), dp);
        Directory.CreateDirectory(Path.Combine(dp, "folderpack"));
        File.WriteAllText(Path.Combine(dp, "folderpack", "pack.mcmeta"), "{}");
        File.WriteAllText(Path.Combine(dp, "zippack.zip"), "");
        Assert.Equal(["folderpack", "zippack"], Content.ListDatapacks(dp).Select(p => p.Name));
        Content.SetEnabled(dp, Content.ListDatapacks(dp)[0], false);
        Assert.False(Content.ListDatapacks(dp)[0].Enabled);
    }

    [Fact]
    public void FindsPaperDimensions()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "world_nether", "DIM-1"));
        Directory.CreateDirectory(Path.Combine(_dir, "world"));
        var moves = Content.SplitDimensions(new ServerEntry { Folder = _dir });
        Assert.Equal([(Path.Combine(_dir, "world_nether", "DIM-1"), Path.Combine(_dir, "world", "DIM-1"))], moves);
    }

    [Fact]
    public void ListsConfigFiles()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "config", "sub"));
        File.WriteAllText(Path.Combine(_dir, "config", "a.toml"), "");
        File.WriteAllText(Path.Combine(_dir, "config", "sub", "b.json"), "");
        File.WriteAllText(Path.Combine(_dir, "config", "c.bin"), "");
        Assert.Equal([Path.Combine("config", "a.toml"), Path.Combine("config", "sub", "b.json")],
            ConfigFiles.List(new ServerEntry { Folder = _dir }));
    }

    [Fact]
    public void PlayerListsAddRemove()
    {
        var steve = new PlayerRef("Steve", "8667ba71-b85a-4004-af54-457a9734eed7");
        PlayerLists.Add(_dir, "ops.json", steve);
        PlayerLists.Add(_dir, "ops.json", steve);
        Assert.Equal([steve], PlayerLists.Load(_dir, "ops.json"));
        Assert.Contains("\"level\": 4", File.ReadAllText(Path.Combine(_dir, "ops.json")));
        PlayerLists.Remove(_dir, "ops.json", steve);
        Assert.Empty(PlayerLists.Load(_dir, "ops.json"));
    }
}
