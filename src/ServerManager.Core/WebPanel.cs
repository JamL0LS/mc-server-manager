using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ServerManager.Core;

public class PanelSettings
{
    public bool Enabled { get; set; }
    public int Port { get; set; } = 8080;
    public string Salt { get; set; } = "";
    public string Hash { get; set; } = "";
    public bool HasPassword => Hash != "";

    static string FilePath => Path.Combine(AppPaths.DataDir, "panel.json");

    public static PanelSettings Load()
    {
        try { return JsonSerializer.Deserialize(File.ReadAllText(FilePath), RegistryJson.Default.PanelSettings) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException) { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.DataDir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, RegistryJson.Default.PanelSettings));
    }

    public void SetPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        Salt = Convert.ToBase64String(salt);
        Hash = Convert.ToBase64String(Derive(password, salt));
    }

    public bool CheckPassword(string password) =>
        HasPassword && CryptographicOperations.FixedTimeEquals(Derive(password, Convert.FromBase64String(Salt)), Convert.FromBase64String(Hash));

    static byte[] Derive(string pw, byte[] salt) => Rfc2898DeriveBytes.Pbkdf2(pw, salt, 200_000, HashAlgorithmName.SHA256, 32);
}

/// <summary>Sign-in sessions for the phone panel, with a limit on wrong passwords.</summary>
public class PanelAuth(PanelSettings settings)
{
    public static readonly TimeSpan SessionLength = TimeSpan.FromDays(7);
    readonly ConcurrentDictionary<string, DateTime> _sessions = new();
    readonly ConcurrentDictionary<IPAddress, List<DateTime>> _fails = new();

    /// <summary>A new session token, or null if the password is wrong or this address tried too often.</summary>
    public string? Login(string password, IPAddress from, out bool blocked)
    {
        var fails = _fails.GetOrAdd(from, _ => []);
        lock (fails)
        {
            fails.RemoveAll(t => DateTime.UtcNow - t > TimeSpan.FromMinutes(10));
            blocked = fails.Count >= 5;
            if (blocked) return null;
            if (!settings.CheckPassword(password)) { fails.Add(DateTime.UtcNow); return null; }
        }
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _sessions[token] = DateTime.UtcNow + SessionLength;
        return token;
    }

    public bool IsValid(string? token) =>
        token != null && _sessions.TryGetValue(token, out var exp) && (exp > DateTime.UtcNow || !_sessions.TryRemove(token, out _));

    public void Logout(string? token) { if (token != null) _sessions.TryRemove(token, out _); }

    /// <summary>Signs everyone out, e.g. after the password changes.</summary>
    public void Clear() => _sessions.Clear();
}

public record HttpReq(string Method, string Path, string Query, Dictionary<string, string> Headers, string Body, IPAddress Remote)
{
    public string? Cookie(string name) =>
        Headers.GetValueOrDefault("cookie")?.Split(';').Select(c => c.Trim().Split('=', 2))
            .FirstOrDefault(c => c.Length == 2 && c[0] == name)?[1];

    public Dictionary<string, string> Form() => ParseForm(Body);
    public Dictionary<string, string> QueryArgs() => ParseForm(Query);

    static Dictionary<string, string> ParseForm(string s) =>
        s.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2))
            .GroupBy(p => Uri.UnescapeDataString(p[0].Replace('+', ' ')))
            .ToDictionary(g => g.Key, g => g.First().Length > 1 ? Uri.UnescapeDataString(g.First()[1].Replace('+', ' ')) : "");
}

public record HttpResp(int Status, string ContentType, string Body, Dictionary<string, string>? Headers = null, string? File = null)
{
    public static HttpResp Json(string json) => new(200, "application/json", json);
    public static HttpResp Text(int status, string text) => new(status, "text/plain; charset=utf-8", text);
}

/// <summary>
/// A tiny HTTP/1.1 server. Windows' HttpListener needs admin rights to listen beyond localhost,
/// so this sits on a plain TcpListener. One request per connection.
/// </summary>
public sealed class MiniHttp : IDisposable
{
    const int MaxHeader = 16 * 1024, MaxBody = 64 * 1024;
    readonly TcpListener _listener;
    readonly Func<HttpReq, Task<HttpResp>> _handler;
    readonly CancellationTokenSource _cts = new();
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public MiniHttp(int port, Func<HttpReq, Task<HttpResp>> handler)
    {
        _handler = handler;
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Start();
        _ = AcceptLoop();
    }

    async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch (Exception) { return; } // stopped
            _ = Handle(c);
        }
    }

    async Task Handle(TcpClient client)
    {
        using var _ = client;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var stream = client.GetStream();
        HttpResp resp;
        var head = false;
        try
        {
            var req = await Read(stream, ((IPEndPoint)client.Client.RemoteEndPoint!).Address, timeout.Token);
            if (req == null) return;
            head = req.Method == "HEAD";
            try { resp = await _handler(req); }
            catch (Exception ex) { resp = HttpResp.Text(500, ex.Message); }
        }
        catch (InvalidDataException ex) { resp = HttpResp.Text(400, ex.Message); }
        catch (Exception) { return; } // dropped connection or timeout
        if (resp.File != null) timeout.CancelAfter(TimeSpan.FromMinutes(10)); // a big file over a slow line
        try { await Write(stream, resp, head, timeout.Token); } catch (Exception) { }
    }

    static async Task<HttpReq?> Read(NetworkStream s, IPAddress remote, CancellationToken ct)
    {
        var buf = new byte[MaxHeader];
        int len = 0, end;
        while ((end = IndexOf(buf, len)) < 0)
        {
            if (len == buf.Length) throw new InvalidDataException("Headers too large.");
            var n = await s.ReadAsync(buf.AsMemory(len), ct);
            if (n == 0) return null;
            len += n;
        }
        var head = Encoding.ASCII.GetString(buf, 0, end).Split("\r\n");
        var first = head[0].Split(' ');
        if (first.Length < 3) throw new InvalidDataException("Bad request line.");
        var headers = head.Skip(1).Select(h => h.Split(':', 2)).Where(h => h.Length == 2)
            .GroupBy(h => h[0].Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First()[1].Trim());
        var bodyLen = headers.TryGetValue("content-length", out var cl) && int.TryParse(cl, out var l) ? l : 0;
        if (bodyLen < 0 || bodyLen > MaxBody) throw new InvalidDataException("Body too large.");
        var body = new byte[bodyLen];
        var have = Math.Min(len - end - 4, bodyLen);
        Array.Copy(buf, end + 4, body, 0, have);
        while (have < bodyLen)
        {
            var n = await s.ReadAsync(body.AsMemory(have), ct);
            if (n == 0) return null;
            have += n;
        }
        var target = first[1].Split('?', 2);
        return new HttpReq(first[0], Uri.UnescapeDataString(target[0]), target.Length > 1 ? target[1] : "", headers, Encoding.UTF8.GetString(body), remote);
    }

    static int IndexOf(byte[] b, int len)
    {
        for (int i = 3; i < len; i++) if (b[i - 3] == '\r' && b[i - 2] == '\n' && b[i - 1] == '\r' && b[i] == '\n') return i - 3;
        return -1;
    }

    static async Task Write(NetworkStream s, HttpResp r, bool headOnly, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(r.Body);
        using var file = r.File == null ? null : new FileStream(r.File, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var sb = new StringBuilder($"HTTP/1.1 {r.Status} {(r.Status < 400 ? "OK" : "Error")}\r\n");
        sb.Append($"Content-Type: {r.ContentType}\r\nContent-Length: {file?.Length ?? body.Length}\r\nConnection: close\r\n");
        sb.Append("Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nReferrer-Policy: no-referrer\r\n");
        foreach (var (k, v) in r.Headers ?? []) sb.Append($"{k}: {v}\r\n");
        sb.Append("\r\n");
        await s.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct);
        if (headOnly) return;
        if (file != null) await file.CopyToAsync(s, ct);
        else await s.WriteAsync(body, ct);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
    }
}
