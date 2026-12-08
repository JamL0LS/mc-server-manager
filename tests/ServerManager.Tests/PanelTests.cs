using System.Net;
using ServerManager.Core;

namespace ServerManager.Tests;

public class PanelTests
{
    [Fact]
    public void PasswordAndLockout()
    {
        var s = new PanelSettings();
        s.SetPassword("hunter22");
        Assert.True(s.CheckPassword("hunter22"));
        Assert.False(s.CheckPassword("Hunter22"));
        var auth = new PanelAuth(s);
        var ip = IPAddress.Parse("192.168.1.5");
        for (int i = 0; i < 5; i++) Assert.Null(auth.Login("nope", ip, out _));
        Assert.Null(auth.Login("hunter22", ip, out var blocked)); // locked out after 5 wrong tries
        Assert.True(blocked);
        var token = auth.Login("hunter22", IPAddress.Parse("192.168.1.6"), out _);
        Assert.True(auth.IsValid(token));
        auth.Clear();
        Assert.False(auth.IsValid(token));
    }

    [Fact]
    public async Task ServesRequests()
    {
        using var http = new MiniHttp(0, req => Task.FromResult(
            HttpResp.Text(200, $"{req.Method} {req.Path} {req.Form().GetValueOrDefault("a")} {req.Cookie("c")}")));
        using var client = new HttpClient();
        var msg = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{http.Port}/x")
        { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["a"] = "hi there" }) };
        msg.Headers.Add("Cookie", "z=1; c=tok");
        var resp = await client.SendAsync(msg);
        Assert.Equal("POST /x hi there tok", await resp.Content.ReadAsStringAsync());
    }
}
