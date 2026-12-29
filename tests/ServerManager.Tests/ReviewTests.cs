using ServerManager.Core;

namespace ServerManager.Tests;

public class ReviewTests : IDisposable
{
    readonly ServerEntry _e = new() { Folder = Directory.CreateTempSubdirectory().FullName };
    public void Dispose() => Directory.Delete(_e.Folder, true);

    [Fact]
    public void Chat_cannot_pretend_to_be_someone_else()
    {
        Assert.Null(Hub.Entered("[12:00:00 INFO]: <Alex> x]: [Steve] mcsm:portal:3"));
        Assert.Null(Hub.AsksForHub("[12:00:00 INFO]: <Alex> x]: <Steve> !hub"));
        Assert.Null(LogParse.Joined("[12:00:00 INFO]: <Alex> x]: Steve joined the game"));
        Assert.Null(LogParse.Left("[12:00:00 INFO]: <Alex> x]: Steve left the game"));
    }

    [Fact]
    public async Task Restoring_keeps_the_one_address_settings()
    {
        var props = Path.Combine(_e.Folder, "server.properties");
        File.WriteAllText(props, "server-port=25565\nmotd=old\n");
        var backup = await Backups.Create(_e, "manual");
        DoorRules.Connect(_e, "home", []);
        var port = Ports.ServerPort(_e);
        await BackupRestore.Restore(_e, backup);
        var now = PropertiesFile.Load(props).ToDictionary(p => p.Key, p => p.Value);
        Assert.Equal((port.ToString(), "127.0.0.1", "old"), (now["server-port"], now["server-ip"], now["motd"]));
    }

    [Fact]
    public void Old_backups_are_kept_until_the_owner_picks_a_number() => Assert.Equal(0, new ServerEntry().KeepBackups);
}
