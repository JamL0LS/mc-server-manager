using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;

namespace ServerManager.Core;

/// <summary>Something that can open a port on the home router: UPnP or NAT-PMP.</summary>
public interface IPortMapper
{
    IPAddress LocalIp { get; }
    Task Open(int port, string description);
    Task Close(int port);
    Task<string> ExternalIp();
}

public static class PortMapper
{
    /// <summary>IPv4 adapters that are up, with their gateway (router) if they have one. Adapters with a router come first.</summary>
    public static List<(IPAddress Local, IPAddress? Gateway)> Adapters() =>
        System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up &&
                        n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
            .Select(n => n.GetIPProperties())
            .SelectMany(p => p.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => (a.Address, p.GatewayAddresses.Select(g => g.Address)
                    .FirstOrDefault(g => g.AddressFamily == AddressFamily.InterNetwork && !g.Equals(IPAddress.Any)))))
            .OrderBy(a => a.Item2 == null).ToList();

    /// <summary>Tries UPnP on every adapter, then NAT-PMP on each router. Null if nothing answers.</summary>
    public static async Task<IPortMapper?> Find()
    {
        var adapters = Adapters();
        if (await Upnp.Find(adapters) is { } u) return u;
        foreach (var (local, gw) in adapters.Where(a => a.Gateway != null))
            if (await NatPmp.Find(local, gw!) is { } n) return n;
        return null;
    }
}

/// <summary>Opens a port on the home router with UPnP (the router must have UPnP turned on).</summary>
public class Upnp : IPortMapper
{
    const string Ns = "http://schemas.xmlsoap.org/soap/envelope/";
    readonly Uri _control;
    readonly string _service;
    public IPAddress LocalIp { get; }

    Upnp(Uri control, string service, IPAddress local) { _control = control; _service = service; LocalIp = local; }

    static readonly string[] Targets =
    [
        "urn:schemas-upnp-org:device:InternetGatewayDevice:1", "urn:schemas-upnp-org:device:InternetGatewayDevice:2",
        "urn:schemas-upnp-org:service:WANIPConnection:1", "urn:schemas-upnp-org:service:WANIPConnection:2",
        "urn:schemas-upnp-org:service:WANPPPConnection:1",
    ];

    /// <summary>
    /// Searches from every adapter at once: Windows sends multicast out of just one adapter by default,
    /// which is often a VPN or Hyper-V one. Also asks the router directly, for routers that ignore multicast.
    /// </summary>
    public static async Task<Upnp?> Find(List<(IPAddress Local, IPAddress? Gateway)> adapters, TimeSpan? wait = null)
    {
        using var cts = new CancellationTokenSource(wait ?? TimeSpan.FromSeconds(4));
        var tasks = adapters.Select(a => FindOn(a.Local, a.Gateway, cts.Token)).ToList();
        while (tasks.Count > 0)
        {
            var done = await Task.WhenAny(tasks);
            tasks.Remove(done);
            if (await done is { } u) { cts.Cancel(); return u; }
        }
        return null;
    }

    static async Task<Upnp?> FindOn(IPAddress local, IPAddress? gateway, CancellationToken ct)
    {
        try
        {
            using var udp = new UdpClient(new IPEndPoint(local, 0));
            var ssdp = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
            for (int round = 0; round < 2; round++) // UDP can drop packets
                foreach (var st in Targets)
                {
                    var msg = Encoding.ASCII.GetBytes(
                        $"M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: {st}\r\n\r\n");
                    await udp.SendAsync(msg, ssdp, ct);
                    if (gateway != null) await udp.SendAsync(msg, new IPEndPoint(gateway, 1900), ct);
                }
            var tried = new HashSet<string>();
            while (true)
            {
                var r = await udp.ReceiveAsync(ct);
                var loc = Encoding.ASCII.GetString(r.Buffer).Split("\r\n")
                    .FirstOrDefault(l => l.StartsWith("LOCATION:", StringComparison.OrdinalIgnoreCase))?[9..].Trim();
                if (loc == null || !tried.Add(loc)) continue;
                try { if (await FromDescription(new Uri(loc), local) is { } u) return u; }
                catch (Exception ex) when (ex is HttpRequestException or System.Xml.XmlException or InvalidOperationException or UriFormatException) { }
            }
        }
        catch (OperationCanceledException) { return null; }
        catch (SocketException) { return null; } // adapter went away or can't send multicast
    }

    static async Task<Upnp?> FromDescription(Uri location, IPAddress local)
    {
        var xml = XDocument.Parse(await Http.Client.GetStringAsync(location));
        var svc = xml.Descendants().Where(x => x.Name.LocalName == "service")
            .FirstOrDefault(s => s.Elements().Any(x => x.Name.LocalName == "serviceType" &&
                (x.Value.Contains("WANIPConnection") || x.Value.Contains("WANPPPConnection"))));
        if (svc == null) return null;
        string El(string n) => svc.Elements().First(x => x.Name.LocalName == n).Value.Trim();
        var baseUrl = xml.Descendants().FirstOrDefault(x => x.Name.LocalName == "URLBase")?.Value.Trim();
        var control = new Uri(string.IsNullOrEmpty(baseUrl) ? location : new Uri(baseUrl), El("controlURL"));
        return new Upnp(control, El("serviceType"), local);
    }

    /// <summary>This PC's address on the network that leads to host (no packets are sent).</summary>
    public static IPAddress LocalAddressToward(string host)
    {
        using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        s.Connect(host, 1900);
        return ((IPEndPoint)s.LocalEndPoint!).Address;
    }

    async Task<XElement> Call(string action, params (string, object)[] args)
    {
        var body = $"<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"{Ns}\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">" +
                   $"<s:Body><u:{action} xmlns:u=\"{_service}\">" +
                   string.Concat(args.Select(a => $"<{a.Item1}>{System.Security.SecurityElement.Escape(a.Item2.ToString())}</{a.Item1}>")) +
                   $"</u:{action}></s:Body></s:Envelope>";
        using var req = new HttpRequestMessage(HttpMethod.Post, _control) { Content = new StringContent(body, Encoding.UTF8, "text/xml") };
        req.Headers.TryAddWithoutValidation("SOAPAction", $"\"{_service}#{action}\"");
        using var resp = await Http.Client.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
        {
            var err = text.Contains("<errorDescription>") ? text.Split("<errorDescription>")[1].Split('<')[0] : resp.StatusCode.ToString();
            throw new InvalidOperationException($"The router said no: {err}");
        }
        return XDocument.Parse(text).Root!;
    }

    public Task Open(int port, string description) => Call("AddPortMapping",
        ("NewRemoteHost", ""), ("NewExternalPort", port), ("NewProtocol", "TCP"), ("NewInternalPort", port),
        ("NewInternalClient", LocalIp), ("NewEnabled", 1), ("NewPortMappingDescription", description), ("NewLeaseDuration", 0));

    public Task Close(int port) => Call("DeletePortMapping", ("NewRemoteHost", ""), ("NewExternalPort", port), ("NewProtocol", "TCP"));

    public async Task<string> ExternalIp() =>
        (await Call("GetExternalIPAddress")).Descendants().First(x => x.Name.LocalName == "NewExternalIPAddress").Value;
}

public static class Reach
{
    public static async Task<string> PublicIp() => (await Http.Client.GetStringAsync("https://api.ipify.org")).Trim();

    public static IPAddress? LanIp()
    {
        try { return Upnp.LocalAddressToward("8.8.8.8"); } catch (SocketException) { return null; }
    }

    /// <summary>Asks mcsrvstat.us to connect to the server from the internet. True if it got in.</summary>
    public static async Task<bool> CanJoinFromOutside(string ip, int port)
    {
        var j = await Http.GetJson($"https://api.mcsrvstat.us/3/{ip}:{port}");
        return (bool?)j["online"] == true;
    }

    /// <summary>Carrier-grade NAT: the router's outside address is a shared private one, so port forwarding can't work.</summary>
    public static bool IsSharedAddress(string ip) =>
        IPAddress.TryParse(ip, out var a) && a.GetAddressBytes() is [var b0, var b1, ..] &&
        (b0 == 10 || (b0 == 100 && b1 >= 64 && b1 <= 127) || (b0 == 172 && b1 >= 16 && b1 <= 31) || (b0 == 192 && b1 == 168));
}

/// <summary>NAT-PMP (RFC 6886), used by Apple and some other routers that don't do UPnP.</summary>
public class NatPmp : IPortMapper
{
    // shortcut: mappings last a week and aren't renewed; renew on a timer if routers drop them early.
    const uint Lifetime = 7 * 24 * 3600;
    readonly IPEndPoint _router;
    public IPAddress LocalIp { get; }

    NatPmp(IPAddress local, IPAddress gateway) { LocalIp = local; _router = new IPEndPoint(gateway, 5351); }

    public static async Task<NatPmp?> Find(IPAddress local, IPAddress gateway)
    {
        var n = new NatPmp(local, gateway);
        try { await n.ExternalIp(); return n; }
        catch (Exception ex) when (ex is TimeoutException or SocketException or InvalidOperationException) { return null; }
    }

    async Task<byte[]> Ask(byte[] req, int replyLen)
    {
        using var udp = new UdpClient(new IPEndPoint(LocalIp, 0));
        for (int attempt = 0, wait = 250; attempt < 4; attempt++, wait *= 2)
        {
            await udp.SendAsync(req, _router);
            using var cts = new CancellationTokenSource(wait);
            try
            {
                var r = await udp.ReceiveAsync(cts.Token);
                if (r.Buffer.Length < replyLen || r.Buffer[1] != req[1] + 128) continue;
                var code = (r.Buffer[2] << 8) | r.Buffer[3];
                if (code != 0) throw new InvalidOperationException($"The router refused (NAT-PMP error {code}).");
                return r.Buffer;
            }
            catch (OperationCanceledException) { }
        }
        throw new TimeoutException("No NAT-PMP answer.");
    }

    public static byte[] MapRequest(int port, uint lifetime) =>
    [
        0, 2, 0, 0, (byte)(port >> 8), (byte)port, (byte)(port >> 8), (byte)port,
        (byte)(lifetime >> 24), (byte)(lifetime >> 16), (byte)(lifetime >> 8), (byte)lifetime,
    ];

    public async Task<string> ExternalIp() => new IPAddress((await Ask([0, 0], 12))[8..12]).ToString();
    public Task Open(int port, string description) => Ask(MapRequest(port, Lifetime), 16);
    public Task Close(int port) => Ask(MapRequest(port, 0), 16);
}
