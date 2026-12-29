using System.Net;
using System.Net.Sockets;
using System.Text;
using ServerManager.Core;

namespace ServerManager.Tests;

public class DoorTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("mcsm").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    class Stand(ServerEntry entry) : IDoorServer
    {
        public ServerEntry Entry => entry;
        public bool Ready { get; set; }
        public ServerState State { get; set; }
        public bool Asleep { get; set; }
        public bool Busy { get; set; }
        public int Woken;
        public void Wake(string player) => Woken++;
    }

    Stand Server(string name, string properties = "")
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, name)).FullName;
        File.WriteAllText(Path.Combine(folder, "server.properties"), properties);
        return new Stand(new ServerEntry { Name = name, DoorName = name, Folder = folder, McVersion = "1.21.4" });
    }

    static Knock Join(string host = "play.example.com", string player = "Steve") => new(host, 769, true, player, IPAddress.Parse("203.0.113.5"));

    [Fact]
    public void PicksByNameElseTheDefault()
    {
        Stand a = Server("vanilla"), b = Server("fabric");
        Assert.Equal(b, DoorRules.Pick([a, b], "Fabric.example.com.", a.Entry.Id));
        Assert.Equal(b, DoorRules.Pick([a, b], "fabric.example.com\0FML3\0", a.Entry.Id));
        Assert.Equal(b, DoorRules.Pick([a, b], "203.0.113.9", b.Entry.Id));
        Assert.Equal(a, DoorRules.Pick([a, b], "play.example.com", "gone"));
    }

    [Fact]
    public void WakesOnlyForPeopleWhoCouldGetIn()
    {
        var s = Server("a", "white-list=true");
        s.Asleep = true;
        File.WriteAllText(Path.Combine(s.Entry.Folder, "whitelist.json"), """[{"name":"Steve"}]""");
        Assert.Contains("white-listed", DoorRules.Decide(Join(player: "Bot"), [s], "")!.Kick);
        Assert.Contains("turned off", DoorRules.Decide(Join(), [Server("off")], "")!.Kick);
        DoorRules.Decide(Join() with { Joining = false }, [s], ""); // a server list ping never wakes it
        Assert.Equal(0, s.Woken);
        Assert.Contains("waking", DoorRules.Decide(Join(), [s], "")!.Kick);
        Assert.Equal(1, s.Woken);
        File.WriteAllText(Path.Combine(s.Entry.Folder, "banned-ips.json"), """[{"ip":"203.0.113.5","expires":"forever"}]""");
        s.Ready = true;
        var banned = DoorRules.Decide(Join(), [s], "")!;
        Assert.Null(banned.Port);
        Assert.Contains("banned", banned.Kick);
    }

    [Fact]
    public void ConnectingAndDisconnectingPutsSettingsBack()
    {
        var s = Server("a", "server-port=25565\nmotd=hi");
        var e = s.Entry;
        e.DoorName = "";
        DoorRules.Connect(e, "a", [e]);
        var file = Path.Combine(e.Folder, "server.properties");
        var on = PropertiesFile.Load(file).ToDictionary(p => p.Key, p => p.Value);
        Assert.NotEqual("25565", on["server-port"]);
        Assert.Equal("127.0.0.1", on["server-ip"]);
        Assert.Equal(25565, DoorRules.PublicPort(e));
        DoorRules.Disconnect(e);
        var off = PropertiesFile.Load(file).ToDictionary(p => p.Key, p => p.Value);
        Assert.Equal(("25565", "", "hi"), (off["server-port"], off["server-ip"], off["motd"]));
        Assert.Equal("my-modded-server", DoorRules.ShortName(" My Modded  Server! "));
    }

    [Fact]
    public void SleepsOnlyAfterStayingEmpty()
    {
        var clock = new IdleClock();
        var t = DateTime.Now;
        Assert.False(clock.Due(true, 0, 10, t));
        Assert.False(clock.Due(true, 1, 10, t.AddMinutes(9)));
        Assert.False(clock.Due(true, 0, 10, t.AddMinutes(11)));
        Assert.True(clock.Due(true, 0, 10, t.AddMinutes(21)));
        Assert.False(clock.Due(false, 0, 10, t.AddMinutes(40)));
    }

    static byte[] Str(string s) => [.. FrontDoor.VarInt(s.Length), .. Encoding.UTF8.GetBytes(s)];
    static byte[] Packet(params byte[] body) => [.. FrontDoor.VarInt(body.Length), .. body];
    static byte[] Hello(int next) => Packet([0, .. FrontDoor.VarInt(769), .. Str("a.example.com"), 0x63, 0xDD, (byte)next]);

    static async Task<byte[]> Send(int port, byte[] bytes, int expect)
    {
        using var c = new TcpClient();
        await c.ConnectAsync(IPAddress.Loopback, port);
        await c.GetStream().WriteAsync(bytes);
        var got = new byte[expect];
        using var wait = new CancellationTokenSource(5000);
        var n = await c.GetStream().ReadAtLeastAsync(got, expect, false, wait.Token);
        return got[..n];
    }

    [Fact]
    public async Task PassesBytesThroughAndAnswersForASleeper()
    {
        var s = Server("a");
        s.Asleep = true;
        using var door = new FrontDoor(k => Task.FromResult(DoorRules.Decide(k, [s], "")), _ => s.Entry);
        door.Start(0);

        var list = Encoding.UTF8.GetString(await Send(door.LocalPort, [.. Hello(1), .. Packet(0)], 60));
        Assert.Contains("\"protocol\":769", list);

        byte[] login = [.. Hello(2), .. Packet([0, .. Str("Steve")])];
        Assert.Contains("waking", Encoding.UTF8.GetString(await Send(door.LocalPort, login, 500)));
        Assert.Equal(1, s.Woken);

        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        File.WriteAllText(Path.Combine(s.Entry.Folder, "server.properties"), $"server-port={((IPEndPoint)server.LocalEndpoint).Port}");
        s.Ready = true;
        var sent = Send(door.LocalPort, login, 2);
        using (var inside = await server.AcceptTcpClientAsync())
        {
            var got = new byte[login.Length];
            await inside.GetStream().ReadExactlyAsync(got);
            Assert.Equal(login, got);
            Assert.Equal(1, door.Playing(s.Entry.Id));
            await inside.GetStream().WriteAsync(new byte[] { 4, 2 });
            Assert.Equal([4, 2], await sent);
        }
        server.Stop();
        for (int i = 0; i < 100 && door.Playing(s.Entry.Id) > 0; i++) await Task.Delay(20);
        Assert.Equal(0, door.Playing(s.Entry.Id));
    }

    [Fact]
    public async Task HangsUpOnJunk()
    {
        using var door = new FrontDoor(_ => throw new InvalidOperationException("not reached"), _ => null);
        door.Start(0);
        Assert.Empty(await Send(door.LocalPort, [0xFF, 0xFF, 0xFF, 0xFF, 0x0F], 10));
        Assert.Empty(await Send(door.LocalPort, Packet(0, 5, 0xFF, 0x7F), 10));
    }
}
