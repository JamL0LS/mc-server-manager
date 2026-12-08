using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;

namespace ServerManager.Core;

/// <summary>Opens a port on the home router with UPnP (the router must have UPnP turned on).</summary>
public class Upnp
{
    const string Ns = "http://schemas.xmlsoap.org/soap/envelope/";
    readonly Uri _control;
    readonly string _service;
    public IPAddress LocalIp { get; }

    Upnp(Uri control, string service, IPAddress local) { _control = control; _service = service; LocalIp = local; }

    /// <summary>Finds the router, or null if none answers (UPnP off, or not a home router).</summary>
    public static async Task<Upnp?> Find(TimeSpan? wait = null)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
        var msg = Encoding.ASCII.GetBytes(
            "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\n" +
            "ST: urn:schemas-upnp-org:device:InternetGatewayDevice:1\r\n\r\n");
        var ssdp = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
        await udp.SendAsync(msg, ssdp);
        await udp.SendAsync(msg, ssdp); // UDP can drop one
        using var cts = new CancellationTokenSource(wait ?? TimeSpan.FromSeconds(3));
        var tried = new HashSet<string>();
        while (true)
        {
            UdpReceiveResult r;
            try { r = await udp.ReceiveAsync(cts.Token); }
            catch (OperationCanceledException) { return null; }
            var loc = Encoding.ASCII.GetString(r.Buffer).Split("\r\n")
                .FirstOrDefault(l => l.StartsWith("LOCATION:", StringComparison.OrdinalIgnoreCase))?[9..].Trim();
            if (loc == null || !tried.Add(loc)) continue;
            try { if (await FromDescription(new Uri(loc)) is { } u) return u; }
            catch (Exception ex) when (ex is HttpRequestException or System.Xml.XmlException or TaskCanceledException) { }
        }
    }

    static async Task<Upnp?> FromDescription(Uri location)
    {
        var xml = XDocument.Parse(await Http.Client.GetStringAsync(location));
        var svc = xml.Descendants().Where(x => x.Name.LocalName == "service")
            .FirstOrDefault(s => s.Elements().Any(x => x.Name.LocalName == "serviceType" &&
                (x.Value.Contains("WANIPConnection") || x.Value.Contains("WANPPPConnection"))));
        if (svc == null) return null;
        string El(string n) => svc.Elements().First(x => x.Name.LocalName == n).Value.Trim();
        var baseUrl = xml.Descendants().FirstOrDefault(x => x.Name.LocalName == "URLBase")?.Value.Trim();
        var control = new Uri(string.IsNullOrEmpty(baseUrl) ? location : new Uri(baseUrl), El("controlURL"));
        return new Upnp(control, El("serviceType"), LocalAddressToward(location.Host));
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
