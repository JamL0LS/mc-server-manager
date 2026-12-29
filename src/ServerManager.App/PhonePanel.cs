using System.Text;
using System.Text.Json;
using Avalonia.Threading;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>The phone panel: a password-protected web page for starting, stopping and watching servers.</summary>
public static class PhonePanel
{
    const string CookieName = "mcsm";
    static MiniHttp? _http;
    static PanelAuth? _auth;
    static MainViewModel? _vm;
    public static PanelSettings Settings { get; private set; } = PanelSettings.Load();
    public static bool Running => _http != null;
    public static string? Error { get; private set; }

    public static string Address => $"http://{Reach.LanIp()?.ToString() ?? "localhost"}:{Settings.Port}";

    /// <summary>Starts or stops the web server to match the settings.</summary>
    public static void Apply(MainViewModel vm)
    {
        _vm = vm;
        _http?.Dispose();
        _http = null;
        Error = null;
        if (!Settings.Enabled || !Settings.HasPassword) return;
        _auth ??= new PanelAuth(Settings);
        try { _http = new MiniHttp(Settings.Port, Handle); }
        catch (System.Net.Sockets.SocketException) { Error = $"Port {Settings.Port} is in use by another program. Pick another."; }
    }

    public static void SetPassword(string pw)
    {
        Settings.SetPassword(pw);
        Settings.Save();
        _auth?.Clear(); // sign out every phone
    }

    static async Task<HttpResp> Handle(HttpReq req)
    {
        var token = req.Cookie(CookieName);
        var signedIn = _auth!.IsValid(token);
        switch (req.Method, req.Path)
        {
            case ("GET", "/"):
                return new HttpResp(200, "text/html; charset=utf-8", signedIn ? MainPage : LoginPage(""));
            case ("POST", "/login"):
            {
                var t = _auth.Login(req.Form().GetValueOrDefault("password") ?? "", req.Remote, out var blocked);
                if (t == null) return new HttpResp(200, "text/html; charset=utf-8",
                    LoginPage(blocked ? "Too many wrong tries. Wait 10 minutes." : "Wrong password."));
                return new HttpResp(303, "text/plain", "", new()
                {
                    ["Location"] = "/",
                    ["Set-Cookie"] = $"{CookieName}={t}; HttpOnly; SameSite=Strict; Path=/; Max-Age={(int)PanelAuth.SessionLength.TotalSeconds}",
                });
            }
            case ("POST", "/logout"):
                _auth.Logout(token);
                return new HttpResp(303, "text/plain", "", new() { ["Location"] = "/", ["Set-Cookie"] = $"{CookieName}=; Path=/; Max-Age=0" });
        }
        if (!req.Path.StartsWith("/api/")) return HttpResp.Text(404, "Not found");
        if (!signedIn) return HttpResp.Text(401, "Sign in first.");
        // Pages can't set custom headers on cross-site form posts, so this blocks forged requests.
        if (req.Method == "POST" && req.Headers.GetValueOrDefault("x-panel") != "1") return HttpResp.Text(403, "Missing header.");
        return req.Path switch
        {
            "/api/state" => HttpResp.Json(await Dispatcher.UIThread.InvokeAsync(() => State(req.QueryArgs().GetValueOrDefault("log")))),
            "/api/action" when req.Method == "POST" => await Dispatcher.UIThread.InvokeAsync(() => Act(req.Form())),
            _ => HttpResp.Text(404, "Not found"),
        };
    }

    static string State(string? logId)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteStartArray("servers");
            foreach (var s in _vm!.Servers)
            {
                w.WriteStartObject();
                w.WriteString("id", s.Entry.Id);
                w.WriteString("name", s.Name);
                w.WriteString("summary", s.Summary);
                w.WriteString("status", s.StatusText);
                w.WriteString("tps", s.TpsText);
                w.WriteString("usage", s.UsageText);
                w.WriteStartArray("players");
                foreach (var p in s.OnlinePlayers) w.WriteStringValue(p);
                w.WriteEndArray();
                if (s.Entry.Id == logId)
                {
                    w.WriteStartArray("log");
                    foreach (var l in s.Lines.Skip(Math.Max(0, s.Lines.Count - 150)))
                    {
                        w.WriteStartObject();
                        w.WriteString("t", l.Text);
                        w.WriteString("l", l.Level.ToString());
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    static HttpResp Act(Dictionary<string, string> f)
    {
        var s = _vm!.Servers.FirstOrDefault(x => x.Entry.Id == f.GetValueOrDefault("id"));
        if (s == null) return HttpResp.Text(404, "No such server.");
        switch (f.GetValueOrDefault("action"))
        {
            case "start": if (s.StartCommand.CanExecute(null)) s.StartCommand.Execute(null); break;
            case "stop": if (s.StopCommand.CanExecute(null)) s.StopCommand.Execute(null); break;
            case "restart": if (s.RestartCommand.CanExecute(null)) s.RestartCommand.Execute(null); break;
            case "cmd":
                var text = (f.GetValueOrDefault("text") ?? "").Trim().TrimStart('/');
                if (text == "" || s.IsStopped) return HttpResp.Text(400, "The server isn't running.");
                s.Process.Send(text);
                break;
            default: return HttpResp.Text(400, "Unknown action.");
        }
        return HttpResp.Text(200, "OK");
    }

    /// <summary>The app's font, inside the page, so a phone needs nothing else.</summary>
    static string Font()
    {
        using var s = Avalonia.Platform.AssetLoader.Open(new Uri("avares://MCServerManager/Assets/Minecraftia-Regular.ttf"));
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return Convert.ToBase64String(ms.ToArray());
    }

    static readonly string Style = $$"""
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <style>
        @font-face{font-family:Minecraftia;src:url(data:font/ttf;base64,{{Font()}})}
        body{margin:0;font-family:Minecraftia,system-ui,sans-serif;background:#0B4F5C;color:#F1FFFB}
        header{padding:14px 16px;background:#083943;font-size:24px;display:flex;justify-content:space-between;align-items:center}
        main{padding:12px;max-width:760px;margin:auto}
        .card{background:#083943;border-radius:10px;padding:12px;margin-bottom:12px}
        .name{font-size:16px}.muted{opacity:.75;font-size:12px}
        button,input{font:inherit;border-radius:8px;border:1px solid #2F8F98;background:#0B4F5C;color:#F1FFFB;padding:9px 14px}
        button.accent{background:#F3DFA2;border-color:#F3DFA2;color:#083943}
        .row{display:flex;gap:8px;flex-wrap:wrap;margin-top:10px}
        .dot{display:inline-block;width:10px;height:10px;border-radius:5px;margin-right:6px}
        pre{background:#07171D;border-radius:8px;padding:8px;height:300px;overflow:auto;font-size:12px;white-space:pre-wrap;margin:10px 0 0}
        .Warn{color:#E8C45A}.Error{color:#FF8579}.Chat{color:#3FD8C6}.Manager{color:#7FB8F0}
        input.cmd{flex:1;min-width:0}
        </style>
        """;

    static string LoginPage(string error) => $$"""
        <!DOCTYPE html><html><head><title>Server panel</title>{{Style}}</head><body>
        <header>Server panel</header><main><form class="card" method="post" action="/login">
        <div class="name">Sign in</div><div class="row"><input type="password" name="password" placeholder="Password" autofocus required style="flex:1">
        <button class="accent">Sign in</button></div><div class="muted" style="color:#ff7b6b;margin-top:8px">{{System.Net.WebUtility.HtmlEncode(error)}}</div>
        </form></main></body></html>
        """;

    static readonly string MainPage = $$"""
        <!DOCTYPE html><html><head><title>Server panel</title>{{Style}}</head><body>
        <header>Servers <form method="post" action="/logout" style="margin:0"><button>Sign out</button></form></header>
        <main id="list"></main>
        <script>
        let open = null, cards = {};
        const colors = {Running:'#32CD32', Starting:'orange', Stopping:'orange', Stopped:'#888'};
        function el(tag, cls, text){ const e=document.createElement(tag); if(cls) e.className=cls; if(text!==undefined) e.textContent=text; return e; }
        async function act(id, action, text){
          const body = new URLSearchParams({id, action, text: text||''});
          const r = await fetch('/api/action', {method:'POST', headers:{'X-Panel':'1'}, body});
          if (!r.ok) alert(await r.text());
          refresh();
        }
        function card(s){
          const c = el('div','card');
          const title = el('div','name'); c.dot = el('span','dot'); title.append(c.dot, c.nm = el('span'));
          c.sub = el('div','muted'); c.stats = el('div','muted'); c.players = el('div','muted');
          const row = el('div','row');
          for (const [label, a, accent] of [['Start','start',1],['Stop','stop'],['Restart','restart']]) {
            const b = el('button', accent?'accent':'', label); b.onclick = () => act(s.id, a); row.append(b);
          }
          const con = el('button','', 'Console'); con.onclick = () => { open = open===s.id ? null : s.id; refresh(); }; row.append(con);
          c.log = el('pre'); c.cmdRow = el('form','row');
          const input = el('input','cmd'); input.placeholder = 'Command (e.g. say hi)';
          c.cmdRow.append(input, el('button','accent','Send'));
          c.cmdRow.onsubmit = e => { e.preventDefault(); act(s.id,'cmd',input.value); input.value=''; };
          c.append(title, c.sub, c.stats, c.players, row, c.log, c.cmdRow);
          return c;
        }
        async function refresh(){
          const r = await fetch('/api/state' + (open ? '?log=' + encodeURIComponent(open) : ''));
          if (r.status === 401) { location.reload(); return; }
          const d = await r.json(), list = document.getElementById('list');
          for (const s of d.servers) {
            const c = cards[s.id] ??= list.appendChild(card(s));
            c.nm.textContent = s.name; c.dot.style.background = colors[s.status] || '#888';
            c.sub.textContent = s.status + ' · ' + s.summary;
            c.stats.textContent = [s.tps, s.usage].filter(x=>x).join('  ·  ');
            c.players.textContent = s.status === 'Stopped' ? '' : (s.players.length ? 'Online: ' + s.players.join(', ') : 'Nobody online');
            const show = open === s.id; c.log.style.display = c.cmdRow.style.display = show ? '' : 'none';
            if (show && s.log) {
              const atBottom = c.log.scrollTop + c.log.clientHeight >= c.log.scrollHeight - 20;
              c.log.replaceChildren(...s.log.map(l => { const e = el('div', l.l, l.t); return e; }));
              if (atBottom) c.log.scrollTop = c.log.scrollHeight;
            }
          }
        }
        refresh(); setInterval(refresh, 2000);
        </script></body></html>
        """;
}

/// <summary>Settings window for the phone panel.</summary>
public static class PhonePanelWindow
{
    public static Task Show(Avalonia.Controls.Window owner, MainViewModel vm)
    {
        var s = PhonePanel.Settings;
        var stack = new Avalonia.Controls.StackPanel { Spacing = 8 };
        var enabled = new Avalonia.Controls.CheckBox { Content = "Turn on the phone panel", IsChecked = s.Enabled };
        var port = new Avalonia.Controls.NumericUpDown { Value = s.Port, Minimum = 1024, Maximum = 65535, FormatString = "0", Width = 160 };
        var pw = new Avalonia.Controls.TextBox { PasswordChar = '•', Watermark = s.HasPassword ? "(leave blank to keep the current password)" : "Choose a password", Width = 320 };
        var status = Ui.Muted("");
        var address = new Avalonia.Controls.SelectableTextBlock { FontSize = 24 };

        void ShowState()
        {
            address.Text = PhonePanel.Running ? PhonePanel.Address : "";
            status.Text = PhonePanel.Error ?? (PhonePanel.Running
                ? "On. Open this address in your phone's browser while it's on the same Wi-Fi:"
                : s.Enabled && !s.HasPassword ? "Set a password to turn it on." : "Off.");
        }

        stack.Children.Add(Ui.Muted("Start, stop and watch your servers from your phone's browser. It works on your home Wi-Fi only; don't forward this port on your router, because the panel isn't encrypted."));
        stack.Children.Add(enabled);
        stack.Children.Add(Ui.Row(new Avalonia.Controls.TextBlock { Text = "Port", Width = 80, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, port));
        stack.Children.Add(Ui.Row(new Avalonia.Controls.TextBlock { Text = "Password", Width = 80, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, pw));
        stack.Children.Add(Ui.Btn("Save", () =>
        {
            var newPw = pw.Text ?? "";
            if (newPw != "" && newPw.Length < 6) { status.Text = "Use at least 6 characters for the password."; return; }
            if (newPw != "") PhonePanel.SetPassword(newPw);
            s.Enabled = enabled.IsChecked == true;
            s.Port = (int)(port.Value ?? 8080);
            s.Save();
            pw.Text = "";
            PhonePanel.Apply(vm);
            ShowState();
        }, true));
        stack.Children.Add(status);
        stack.Children.Add(address);
        stack.Children.Add(Ui.Muted("The first time it turns on, Windows may ask whether to allow the app on networks. Tick Private networks and press Allow. The app must stay open for the panel to work."));
        ShowState();
        var w = Win.Make("Phone panel", 560, new Avalonia.Controls.ScrollViewer { Content = stack });
        w.Height = 480;
        return w.ShowDialog(owner);
    }
}
