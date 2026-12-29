using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ServerManager.Core;

/// <summary>Someone at the front door: the address they typed, and whether they want in or only to see the server list entry.</summary>
public record Knock(string Host, int Protocol, bool Joining, string Player, IPAddress Ip, int Port = DoorRules.Port);

/// <summary>Pass them to Port if it answers. Otherwise show Status (server list) or Kick (joining) with that text.</summary>
public record Answer(string Id, int? Port, string Status, string Kick);

public interface IDoorServer
{
    ServerEntry Entry { get; }
    /// <summary>Up far enough to be worth connecting to.</summary>
    bool Ready { get; }
    ServerState State { get; }
    /// <summary>Stopped, but a join may start it.</summary>
    bool Asleep { get; }
    /// <summary>Doing a job (like restoring a backup) that a start would get in the way of.</summary>
    bool Busy { get; }
    void Wake(string player);
}

/// <summary>Which server someone lands on, and what happens when it isn't up.</summary>
public static class DoorRules
{
    public const int Port = 25565;

    public static int PublicPort(ServerEntry e) => e.DoorName != "" ? Port : Ports.ServerPort(e);

    public static string ShortName(string name)
    {
        var s = new string(name.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray());
        return string.Join('-', s.Split('-', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Puts a stopped server behind the front door: a private port, reachable only from this PC.</summary>
    public static void Connect(ServerEntry e, string name, IEnumerable<ServerEntry> all)
    {
        if (e.DoorName == "")
        {
            var file = Path.Combine(e.Folder, "server.properties");
            var now = PropertiesFile.Load(file).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Last().Value);
            var port = Ports.NextFree(Port, all.Where(o => o != e).Select(Ports.ServerPort));
            e.BeforeDoor = new()
            {
                ["server-port"] = now.GetValueOrDefault("server-port", "25565"),
                ["server-ip"] = now.GetValueOrDefault("server-ip", ""),
                ["accepts-transfers"] = now.GetValueOrDefault("accepts-transfers", "false"),
            };
            PropertiesFile.Save(file, new Dictionary<string, string> { ["server-port"] = port.ToString(), ["server-ip"] = "127.0.0.1", ["accepts-transfers"] = "true" });
        }
        e.DoorName = name;
    }

    public static void Disconnect(ServerEntry e)
    {
        if (e.DoorName == "") return;
        if (Directory.Exists(e.Folder)) PropertiesFile.Save(Path.Combine(e.Folder, "server.properties"), e.BeforeDoor);
        e.DoorName = "";
        e.BeforeDoor = [];
        e.SleepWhenEmpty = false;
    }

    /// <summary>The server named by the first part of the typed address, else the default one.</summary>
    public static T? Pick<T>(IReadOnlyList<T> connected, string host, string defaultId) where T : class, IDoorServer
    {
        // Forge adds "\0FML..." to the address.
        var label = host.Split('\0')[0].Split('.')[0];
        return connected.FirstOrDefault(s => s.Entry.DoorName.Equals(label, StringComparison.OrdinalIgnoreCase))
            ?? connected.FirstOrDefault(s => s.Entry.Id == defaultId) ?? connected.FirstOrDefault();
    }

    public static Answer? Decide(Knock k, IReadOnlyList<IDoorServer> connected, string defaultId)
    {
        if (Pick(connected, k.Host, defaultId) is not { } s) return null;
        var e = s.Entry;
        Answer Say(string status, string kick, int? port = null) => new(e.Id, port, status, kick);
        // The server only ever sees 127.0.0.1, so bans by address have to be checked here.
        if (Listed(e, "banned-ips.json", "ip", k.Ip.ToString())) return Say("You are banned.", "You are banned from this server.");
        if (s.Ready) return Say($"{e.Name} is starting up.", $"{e.Name} is still starting. Join again in a moment.", Ports.ServerPort(e));
        var motd = PropertiesFile.Load(Path.Combine(e.Folder, "server.properties")).LastOrDefault(p => p.Key == "motd").Value ?? e.Name;
        var line = s.State switch
        {
            ServerState.Stopped => s.Asleep ? "Asleep. Join to wake it up." : "Turned off.",
            ServerState.Stopping => "Stopping...",
            _ => "Starting up...",
        };
        var status = $"{motd}\n§7{line}";
        if (!k.Joining) return Say(status, "");
        if (s.State == ServerState.Stopping) return Say(status, $"{e.Name} is stopping. Join again in a moment.");
        if (s.State != ServerState.Stopped) return Say(status, $"{e.Name} is still starting. Join again in a moment.");
        if (!s.Asleep) return Say(status, $"{e.Name} is turned off.");
        // Only people who could get in may wake it. The name isn't verified yet; the server still checks the account.
        if (Listed(e, "banned-players.json", "name", k.Player)) return Say(status, "You are banned from this server.");
        var whitelisted = PropertiesFile.Load(Path.Combine(e.Folder, "server.properties")).LastOrDefault(p => p.Key == "white-list").Value == "true";
        if (whitelisted && !Listed(e, "whitelist.json", "name", k.Player) && !Listed(e, "ops.json", "name", k.Player))
            return Say(status, "You are not white-listed on this server!");
        if (s.Busy) return Say(status, $"{e.Name} is busy with a backup or similar. Join again in a few minutes.");
        s.Wake(k.Player);
        return Say(status, $"{e.Name} is waking up. Join again in about a minute.");
    }

    /// <summary>On the server's whitelist or an operator.</summary>
    public static bool Whitelisted(ServerEntry e, string player) => Listed(e, "whitelist.json", "name", player) || Listed(e, "ops.json", "name", player);

    /// <summary>Could get in, so may also start it from the hub.</summary>
    public static bool MayWake(ServerEntry e, string player) => !Listed(e, "banned-players.json", "name", player) &&
        (PropertiesFile.Load(Path.Combine(e.Folder, "server.properties")).LastOrDefault(p => p.Key == "white-list").Value != "true" || Whitelisted(e, player));

    static bool Listed(ServerEntry e, string file, string key, string value)
    {
        var path = Path.Combine(e.Folder, file);
        if (!File.Exists(path)) return false;
        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) is JsonArray list && list.Any(x =>
                string.Equals((string?)x?[key], value, StringComparison.OrdinalIgnoreCase) &&
                !(DateTimeOffset.TryParse((string?)x?["expires"], out var until) && until < DateTimeOffset.Now));
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException) { return false; }
    }

    /// <summary>The server list entry shown while a server isn't up.</summary>
    public static string StatusJson(ServerEntry e, string text, int protocol)
    {
        var max = PropertiesFile.Load(Path.Combine(e.Folder, "server.properties")).LastOrDefault(p => p.Key == "max-players").Value;
        var json = new JsonObject
        {
            ["version"] = new JsonObject { ["name"] = e.McVersion, ["protocol"] = protocol },
            ["players"] = new JsonObject { ["max"] = int.TryParse(max, out var m) ? m : 20, ["online"] = 0 },
            ["description"] = new JsonObject { ["text"] = text },
        };
        var icon = new FileInfo(Path.Combine(e.Folder, "server-icon.png"));
        if (icon.Exists && icon.Length < 20_000) json["favicon"] = "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(icon.FullName));
        return json.ToJsonString();
    }
}

/// <summary>True once a server has had nobody on it for long enough.</summary>
public class IdleClock
{
    DateTime? _since;

    public bool Due(bool ready, int players, int minutes, DateTime now)
    {
        if (!ready || players > 0) { _since = null; return false; }
        _since ??= now;
        return now - _since >= TimeSpan.FromMinutes(Math.Max(1, minutes));
    }
}

/// <summary>
/// The listener on the one shared port. It reads just the first two Minecraft packets (sent before encryption),
/// then copies bytes both ways, so login, accounts and mods work as they did.
/// </summary>
public sealed class FrontDoor(Func<Knock, Task<Answer?>> decide, Func<string, ServerEntry?> entry, Func<string, string?>? download = null) : IDisposable
{
    const int MaxPacket = 4096, MaxPerAddress = 16, MaxOpen = 200;
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    TcpListener? _listener;
    int _open;
    readonly ConcurrentDictionary<IPAddress, int> _perAddress = new();
    readonly ConcurrentDictionary<string, int> _playing = new();

    public int LocalPort => ((IPEndPoint)_listener!.LocalEndpoint).Port;
    /// <summary>Open player connections to a server. The only way in is through here, so 0 means empty.</summary>
    public int Playing(string id) => _playing.GetValueOrDefault(id);

    public void Start(int port = DoorRules.Port)
    {
        if (_listener != null) return;
        var l = TcpListener.Create(port); // IPv4 and IPv6
        l.Start();
        _listener = l;
        _ = Accept(l);
    }

    public void Dispose()
    {
        _listener?.Stop();
        _listener = null;
    }

    async Task Accept(TcpListener l)
    {
        while (_listener == l)
        {
            try { _ = Serve(await l.AcceptTcpClientAsync()); }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException) { if (_listener == l) await Task.Delay(200); }
        }
    }

    async Task Serve(TcpClient client)
    {
        using var _ = client;
        IPAddress? ip = null;
        try
        {
            ip = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            var mine = _perAddress.AddOrUpdate(ip, 1, (_, n) => n + 1);
            if (Interlocked.Increment(ref _open) > MaxOpen || mine > MaxPerAddress) return;
            client.NoDelay = true;
            await Talk(client.GetStream(), ip);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or InvalidDataException or ObjectDisposedException) { }
        finally
        {
            if (ip != null)
            {
                Interlocked.Decrement(ref _open);
                if (_perAddress.AddOrUpdate(ip, 0, (_, n) => n - 1) <= 0) _perAddress.TryRemove(new(ip, 0));
            }
        }
    }

    async Task Talk(NetworkStream from, IPAddress ip)
    {
        using var hurry = new CancellationTokenSource(Patience);
        // A game's first packet is longer than four bytes, and "GET " is someone fetching the hub's pack over the same port.
        var first = new byte[4];
        await from.ReadExactlyAsync(first, hurry.Token);
        if (first.AsSpan().SequenceEqual("GET "u8)) { await Web(from, first, hurry.Token); return; }
        var hello = await ReadPacket(from, hurry.Token, first);
        int at = 0;
        var body = hello.Body;
        if (VarInt(body, ref at) != 0) return;
        var protocol = VarInt(body, ref at);
        var host = String(body, ref at);
        var typed = at + 2 <= body.Length ? body[at] << 8 | body[at + 1] : DoorRules.Port;
        at += 2;
        var next = VarInt(body, ref at); // 1 server list, 2 join, 3 sent here by another server
        if (next is < 1 or > 3) return;
        var second = await ReadPacket(from, hurry.Token);
        var player = "";
        if (next != 1) { at = 0; if (VarInt(second.Body, ref at) != 0) return; player = String(second.Body, ref at); }

        if (await decide(new Knock(host, protocol, next != 1, player, ip, typed)) is not { } answer) return;

        if (answer.Port is { } port)
        {
            using var server = new TcpClient { NoDelay = true };
            var up = false;
            try
            {
                using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await server.ConnectAsync(IPAddress.Loopback, port, wait.Token);
                up = true;
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException) { }
            if (up)
            {
                var to = server.GetStream();
                await to.WriteAsync(hello.Raw);
                await to.WriteAsync(second.Raw);
                if (next != 1) _playing.AddOrUpdate(answer.Id, 1, (_, n) => n + 1);
                try { await Task.WhenAny(from.CopyToAsync(to), to.CopyToAsync(from)); }
                finally { if (next != 1) _playing.AddOrUpdate(answer.Id, 0, (_, n) => n - 1); }
                return;
            }
        }

        if (next != 1) { await from.WriteAsync(TextPacket(new JsonObject { ["text"] = answer.Kick }.ToJsonString()), hurry.Token); return; }
        if (entry(answer.Id) is not { } e) return;
        await from.WriteAsync(TextPacket(DoorRules.StatusJson(e, answer.Status, protocol)), hurry.Token);
        var ping = await ReadPacket(from, hurry.Token);
        await from.WriteAsync(ping.Raw, hurry.Token); // the ping is answered with itself
    }

    /// <summary>Hands out the few files the app names, and nothing else.</summary>
    async Task Web(NetworkStream to, byte[] start, CancellationToken hurry)
    {
        var head = new List<byte>(start);
        var one = new byte[1];
        while (head.Count < MaxPacket && !head.TakeLast(4).SequenceEqual("\r\n\r\n"u8.ToArray()))
        {
            await to.ReadExactlyAsync(one, hurry);
            head.Add(one[0]);
        }
        var line = Encoding.ASCII.GetString([.. head]).Split('\r')[0].Split(' ');
        var file = line.Length == 3 ? download?.Invoke(line[1]) : null;
        using var slow = new CancellationTokenSource(TimeSpan.FromMinutes(10)); // a 250 MB pack over a slow line
        if (file == null || !File.Exists(file)) { await to.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), slow.Token); return; }
        await using var body = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        await to.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/zip\r\nContent-Length: {body.Length}\r\nContent-Disposition: attachment\r\nConnection: close\r\n\r\n"), slow.Token);
        await body.CopyToAsync(to, slow.Token);
    }

    /// <summary>The protocol number a running server on this PC speaks, or 0. Players whose number differs can't join it.</summary>
    public static async Task<int> ProtocolOf(int port)
    {
        try
        {
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var c = new TcpClient();
            await c.ConnectAsync(IPAddress.Loopback, port, wait.Token);
            var s = c.GetStream();
            byte[] hello = [0, .. VarInt(-1), 9, .. "localhost"u8, (byte)(port >> 8), (byte)port, 1];
            await s.WriteAsync((byte[])[.. VarInt(hello.Length), .. hello, 1, 0], wait.Token);
            int length = 0, shift = 0;
            var one = new byte[1];
            do { await s.ReadExactlyAsync(one, wait.Token); length |= (one[0] & 0x7F) << shift; shift += 7; } while ((one[0] & 0x80) != 0 && shift < 28);
            if (length is < 3 or > 200_000) return 0;
            var body = new byte[length];
            await s.ReadExactlyAsync(body, wait.Token);
            int at = 1;
            return (int?)JsonNode.Parse(String(body, ref at))?["version"]?["protocol"] ?? 0;
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or InvalidDataException or JsonException or InvalidOperationException) { return 0; }
    }

    static async Task<(byte[] Raw, byte[] Body)> ReadPacket(Stream s, CancellationToken ct, byte[]? already = null)
    {
        var used = 0;
        async ValueTask Fill(Memory<byte> into)
        {
            var n = Math.Min(into.Length, (already?.Length ?? 0) - used);
            if (n > 0) { already.AsMemory(used, n).CopyTo(into); used += n; }
            await s.ReadExactlyAsync(into[Math.Max(0, n)..], ct);
        }
        var head = new List<byte>(3);
        int length = 0;
        var one = new byte[1];
        do
        {
            await Fill(one);
            length |= (one[0] & 0x7F) << (7 * head.Count);
            head.Add(one[0]);
        } while ((one[0] & 0x80) != 0 && head.Count < 3);
        if (length is < 1 or > MaxPacket || (one[0] & 0x80) != 0) throw new InvalidDataException();
        var body = new byte[length];
        await Fill(body);
        if (used < (already?.Length ?? 0)) throw new InvalidDataException();
        return ([.. head, .. body], body);
    }

    static int VarInt(byte[] b, ref int at)
    {
        int v = 0;
        for (int shift = 0; shift < 35; shift += 7)
        {
            if (at >= b.Length) break;
            var x = b[at++];
            v |= (x & 0x7F) << shift;
            if ((x & 0x80) == 0) return v;
        }
        throw new InvalidDataException();
    }

    static string String(byte[] b, ref int at)
    {
        var n = VarInt(b, ref at);
        if (n < 0 || n > b.Length - at) throw new InvalidDataException();
        var s = Encoding.UTF8.GetString(b, at, n);
        at += n;
        return s;
    }

    public static byte[] VarInt(int v)
    {
        var o = new List<byte>(5);
        var u = (uint)v;
        do { o.Add((byte)((u & 0x7F) | (u > 0x7F ? 0x80u : 0))); u >>= 7; } while (u != 0);
        return [.. o];
    }

    /// <summary>Packet 0 with one string: both the server list answer and the "you can't join" message.</summary>
    static byte[] TextPacket(string json)
    {
        var text = Encoding.UTF8.GetBytes(json);
        byte[] body = [0, .. VarInt(text.Length), .. text];
        return [.. VarInt(body.Length), .. body];
    }
}
