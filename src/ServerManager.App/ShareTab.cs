using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>Letting friends join: addresses, invite text, UPnP, outside check, and how the server looks in the list.</summary>
public class ShareTab : UserControl, IServerTab
{
    ServerViewModel? _vm;
    string? _publicIp;

    public void Load(ServerViewModel vm)
    {
        _vm = vm;
        var e = vm.Entry;
        var port = Ports.ServerPort(e);
        var stack = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 16, 16) };

        // Addresses and invite
        stack.Children.Add(Ui.Heading("Addresses"));
        var lan = Reach.LanIp()?.ToString() ?? "?";
        var publicText = new TextBlock { Text = _publicIp ?? "Looking up...", VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(AddressRow("Same Wi-Fi / home network:", Addr(lan, port)));
        stack.Children.Add(AddressRow("This PC:", Addr("localhost", port)));
        stack.Children.Add(Ui.Row(Label("Public IP:"), publicText));
        if (_publicIp == null)
            _ = Task.Run(Reach.PublicIp).ContinueWith(t => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _publicIp = t.IsCompletedSuccessfully ? t.Result : null;
                publicText.Text = _publicIp == null ? "Couldn't look it up (offline?)" : Addr(_publicIp, port);
            }));
        else publicText.Text = Addr(_publicIp, port);

        // Domain
        if (e.Domain == "") e.Domain = _domainGuess(vm);
        var domain = new TextBox { Text = e.Domain, Watermark = "e.g. play.example.com", Width = 260 };
        var domainStatus = Ui.Muted("");
        stack.Children.Add(Ui.Row(Label("Your domain (optional):"), domain, Ui.Btn("Save", () => _ = SaveDomain(domain, domainStatus))));
        stack.Children.Add(domainStatus);
        stack.Children.Add(Ui.Muted("If you have a domain pointing at your home, it's used in invites and the outside check instead of the IP."));
        if (e.Domain != "") _ = CheckDns(e.Domain, domainStatus);
        stack.Children.Add(Ui.Muted("Friends outside your home need the port forwarded on your router (below)."));
        var inviteStatus = Ui.Muted("");
        stack.Children.Add(Ui.Row(Ui.Btn("Copy invite", async () =>
        {
            await TopLevel.GetTopLevel(this)!.Clipboard!.SetTextAsync(Invite(e, Shared()));
            inviteStatus.Text = "Copied. Paste it to your friends.";
        }, true), inviteStatus));

        // Router
        stack.Children.Add(Ui.Heading("Port forwarding"));
        stack.Children.Add(Ui.Muted($"Opens port {port} on your router with UPnP so friends can connect. Your router needs UPnP turned on (most have it on)."));
        var routerStatus = Ui.Muted("");
        stack.Children.Add(Ui.Row(
            Ui.Btn("Open port", () => _ = Router(routerStatus, port, open: true), true),
            Ui.Btn("Close port", () => _ = Router(routerStatus, port, open: false)),
            Ui.Btn("Check from outside", () => _ = CheckOutside(routerStatus, port)),
            Ui.Btn("Allow through Windows Firewall", () => _ = AllowFirewall(routerStatus, port))));
        stack.Children.Add(routerStatus);

        // Appearance
        stack.Children.Add(Ui.Heading("How it looks in the server list"));
        stack.Children.Add(Appearance(e));
        DiscordSection(stack, vm);

        Content = Ui.Scroll(this, stack);
    }

    /// <summary>The message to send to friends.</summary>
    public static string Invite(ServerEntry e, string? host)
    {
        var motd = PropertiesFile.Load(Path.Combine(e.Folder, "server.properties")).FirstOrDefault(kv => kv.Key == "motd").Value ?? "";
        var plainMotd = string.Concat(Motd.Parse(motd).Select(p => p.Text));
        return $"Join my Minecraft server{(plainMotd == "" ? "" : $" \"{plainMotd}\"")}!\n" +
               $"Address: {(host != null ? Addr(host, Ports.ServerPort(e)) : "(ask me)")}\n" +
               $"Version: {e.Type} {e.McVersion}" + (e.Type is ServerType.Fabric or ServerType.NeoForge ? " (you need the same mods)" : "");
    }

    string? Shared() => _vm!.Entry.Domain != "" ? _vm.Entry.Domain : _publicIp;

    // Most people use one domain for all their servers, so start from one already typed.
    readonly Func<ServerViewModel, string> _domainGuess = vm =>
        (TopLevelVm(vm)?.Servers.Select(s => s.Entry.Domain).FirstOrDefault(d => d != "")) ?? "";

    static MainViewModel? TopLevelVm(ServerViewModel vm) =>
        (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow?.DataContext as MainViewModel;

    async Task SaveDomain(TextBox box, TextBlock status)
    {
        var d = (box.Text ?? "").Trim().ToLowerInvariant();
        if (d.Contains("://")) d = new Uri(d).Host; // pasted a link
        d = d.Split(':')[0].TrimEnd('/');
        box.Text = d;
        _vm!.Entry.Domain = d;
        _vm.SaveEntry();
        status.Text = d == "" ? "Removed. Invites use your public IP." : "Saved.";
        if (d != "") await CheckDns(d, status);
    }

    /// <summary>Warns when the domain doesn't point at this home's current public IP (e.g. the IP changed).</summary>
    async Task CheckDns(string domain, TextBlock status)
    {
        try
        {
            var ips = (await System.Net.Dns.GetHostAddressesAsync(domain)).Select(a => a.ToString()).ToList();
            _publicIp ??= await Reach.PublicIp();
            status.Text = ips.Contains(_publicIp)
                ? $"✓ {domain} points to your public IP."
                : $"⚠ {domain} points to {string.Join(", ", ips)}, but your public IP is {_publicIp}. Update the domain's A record to {_publicIp}.";
        }
        catch (System.Net.Sockets.SocketException) { status.Text = $"⚠ {domain} doesn't exist yet in DNS (or was mistyped). New records can take a while to show up."; }
        catch (Exception) { } // offline: nothing useful to say
    }

    static string Addr(string host, int port) => port == 25565 ? host : $"{host}:{port}";
    static TextBlock Label(string t) => new() { Text = t, Width = 210, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.8 };

    StackPanel AddressRow(string label, string addr)
    {
        var copied = Ui.Muted("");
        return Ui.Row(Label(label), new TextBlock { Text = addr, VerticalAlignment = VerticalAlignment.Center, MinWidth = 160 },
            Ui.Btn("Copy", async () => { await TopLevel.GetTopLevel(this)!.Clipboard!.SetTextAsync(addr); copied.Text = "Copied"; }), copied);
    }

    async Task Router(TextBlock status, int port, bool open)
    {
        status.Text = "Looking for your router...";
        try
        {
            var r = await PortMapper.Find();
            if (r == null)
            {
                var gw = PortMapper.Adapters().FirstOrDefault(a => a.Gateway != null).Gateway;
                status.Text = "Your router didn't answer, so it probably has UPnP turned off. " +
                    (gw != null ? $"Open http://{gw} in a browser, sign in (the password is often on a sticker on the router), and turn on UPnP, " : "Turn on UPnP in your router's settings, ") +
                    $"or add a port forward there: TCP port {port} to {Reach.LanIp()}. If you use a VPN, turn it off and try again.";
                return;
            }
            if (!open) { await r.Close(port); status.Text = $"Port {port} closed."; return; }
            await r.Open(port, $"Minecraft {_vm!.Name}");
            var outside = await r.ExternalIp();
            status.Text = Reach.IsSharedAddress(outside)
                ? $"Port opened, but your internet provider shares your address with other homes ({outside}), so friends still can't reach you. A tunnel like playit.gg works instead."
                : $"Port {port} is open and points to this PC ({r.LocalIp}). Start the server and press Check from outside.";
        }
        catch (Exception ex) { status.Text = $"Couldn't change the router: {ex.Message}"; }
    }

    async Task CheckOutside(TextBlock status, int port)
    {
        if (_vm!.Process.State != ServerState.Running) { status.Text = "The server isn't running. Start it, wait for \"Done\" in the console, then check."; return; }
        status.Text = "Asking mcsrvstat.us to connect from the internet...";
        try
        {
            _publicIp ??= await Reach.PublicIp();
            var host = Shared()!;
            if (await Reach.CanJoinFromOutside(host, port)) { status.Text = $"✓ Yes! Friends can join at {Addr(host, port)}."; return; }
            if (host != _publicIp && await Reach.CanJoinFromOutside(_publicIp, port))
            {
                status.Text = $"The server is reachable at {Addr(_publicIp, port)}, but not through {host}. Check that the domain's A record points to {_publicIp}.";
                return;
            }
            status.Text = $"Couldn't get in from outside. Check that your router forwards TCP port {port} to {Reach.LanIp()}, and that Windows Firewall lets the server in " +
                          "(use the button below). The check service remembers results for about 5 minutes, so wait a bit after a fix.";
        }
        catch (Exception ex) { status.Text = $"Couldn't run the check: {ex.Message}"; }
    }

    async Task AllowFirewall(TextBlock status, int port)
    {
        try
        {
            var name = $"Minecraft server port {port}";
            var psi = new System.Diagnostics.ProcessStartInfo("netsh",
                $"advfirewall firewall add rule name=\"{name}\" dir=in action=allow protocol=TCP localport={port}")
            { UseShellExecute = true, Verb = "runas", WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden };
            using var p = System.Diagnostics.Process.Start(psi)!;
            await p.WaitForExitAsync();
            status.Text = p.ExitCode == 0 ? $"✓ Windows Firewall now allows port {port}." : "Windows Firewall didn't accept the rule.";
        }
        catch (System.ComponentModel.Win32Exception) { status.Text = "Cancelled. Windows needs you to press Yes to change the firewall."; }
    }

    Control Appearance(ServerEntry e)
    {
        var props = Path.Combine(e.Folder, "server.properties");
        var iconPath = Path.Combine(e.Folder, "server-icon.png");
        var panel = new StackPanel { Spacing = 8 };

        // Preview, drawn like the multiplayer list.
        var icon = new Image { Width = 64, Height = 64 };
        RenderOptions.SetBitmapInterpolationMode(icon, BitmapInterpolationMode.None);
        void LoadIcon()
        {
            try { icon.Source = File.Exists(iconPath) ? new Bitmap(iconPath) : null; } catch (Exception) { icon.Source = null; }
            _vm!.Refresh(); // sidebar and header show the icon too
        }
        LoadIcon();
        var motdView = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };
        var preview = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#1A1A1A")), Padding = new Thickness(8), CornerRadius = new CornerRadius(4),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = Ui.Row(new Border { Width = 64, Height = 64, Background = new SolidColorBrush(Color.Parse("#333")), Child = icon },
                new StackPanel { Spacing = 2, Children = { new TextBlock { Text = _vm!.Name, Foreground = Brushes.White }, motdView } }),
        };
        panel.Children.Add(preview);

        var motd = new TextBox
        {
            Text = PropertiesFile.Load(props).FirstOrDefault(kv => kv.Key == "motd").Value ?? "A Minecraft Server",
            AcceptsReturn = true, Width = 460, HorizontalAlignment = HorizontalAlignment.Left, Watermark = "MOTD (2 lines max)",
        };
        void Render()
        {
            motdView.Inlines!.Clear();
            foreach (var p in Motd.Parse(motd.Text ?? ""))
                motdView.Inlines.Add(new Run(p.Text)
                {
                    Foreground = new SolidColorBrush(Color.Parse(p.Color)),
                    FontWeight = p.Bold ? FontWeight.Bold : FontWeight.Normal,
                    FontStyle = p.Italic ? FontStyle.Italic : FontStyle.Normal,
                    TextDecorations = p.Underline ? TextDecorations.Underline : p.Strike ? TextDecorations.Strikethrough : null,
                });
        }
        motd.TextChanged += (_, _) => Render();
        Render();

        void Insert(string code)
        {
            var at = Math.Clamp(motd.CaretIndex, 0, (motd.Text ?? "").Length);
            motd.Text = (motd.Text ?? "").Insert(at, code);
            motd.CaretIndex = at + code.Length;
            motd.Focus();
        }
        var swatches = new WrapPanel { MaxWidth = 470, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var c in Motd.Colors)
        {
            var b = new Button { Width = 24, Height = 24, Margin = new Thickness(0, 0, 4, 4), Background = new SolidColorBrush(Color.Parse(c.Hex)) };
            ToolTip.SetTip(b, c.Name);
            b.Click += (_, _) => Insert($"§{c.Code}");
            swatches.Children.Add(b);
        }
        foreach (var (code, label) in new[] { ("l", "Bold"), ("o", "Italic"), ("n", "Underline"), ("m", "Strike"), ("r", "Reset") })
        {
            var b = new Button { Content = label, Height = 24, Padding = new Thickness(6, 0), Margin = new Thickness(0, 0, 4, 4), FontSize = 12 };
            b.Click += (_, _) => Insert($"§{code}");
            swatches.Children.Add(b);
        }
        panel.Children.Add(motd);
        panel.Children.Add(swatches);

        var status = Ui.Muted("");
        panel.Children.Add(Ui.Row(
            Ui.Btn("Save MOTD", () =>
            {
                PropertiesFile.Save(props, new Dictionary<string, string> { ["motd"] = (motd.Text ?? "").Replace("\r", "") });
                status.Text = _vm.IsStopped ? "Saved." : "Saved. Restart the server to show it.";
            }, true),
            Ui.Btn("Choose icon...", async () =>
            {
                var files = await Ui.Owner(this).StorageProvider.OpenFilePickerAsync(new()
                { Title = "Choose a picture", FileTypeFilter = [FilePickerFileTypes.ImageAll] });
                if (files.FirstOrDefault()?.TryGetLocalPath() is not { } src) return;
                try
                {
                    using var bmp = new Bitmap(src);
                    using var scaled = bmp.CreateScaledBitmap(new PixelSize(64, 64), BitmapInterpolationMode.HighQuality);
                    scaled.Save(iconPath); // Bitmap.Save always writes PNG, which Minecraft needs
                    LoadIcon();
                    status.Text = _vm.IsStopped ? "Icon saved." : "Icon saved. Restart the server to show it.";
                }
                catch (Exception ex) { status.Text = $"Couldn't use that picture: {ex.Message}"; }
            }),
            Ui.Btn("Remove icon", () => { File.Delete(iconPath); LoadIcon(); status.Text = "Icon removed."; }),
            status));
        panel.Children.Add(Ui.Muted("Square pictures look best; they're shrunk to 64×64."));
        return panel;
    }

    static void DiscordSection(StackPanel stack, ServerViewModel vm)
    {
        var e = vm.Entry;
        stack.Children.Add(Ui.Heading("Discord"));
        stack.Children.Add(Ui.Muted("Posts to a Discord channel when the server starts, stops or crashes. In Discord: channel settings → Integrations → Webhooks → New webhook → Copy URL."));
        var hook = new TextBox { Text = e.DiscordWebhook, Watermark = "https://discord.com/api/webhooks/...", Width = 520, HorizontalAlignment = HorizontalAlignment.Left };
        var joins = new CheckBox { Content = "Also post when players join or leave", IsChecked = e.DiscordJoins };
        var status = Ui.Muted("");
        status.VerticalAlignment = VerticalAlignment.Center;
        stack.Children.Add(hook);
        stack.Children.Add(joins);
        stack.Children.Add(Ui.Row(
            Ui.Btn("Save", () =>
            {
                var url = hook.Text?.Trim() ?? "";
                if (url != "" && !url.StartsWith("https://")) { status.Text = "That doesn't look like a webhook link."; return; }
                e.DiscordWebhook = url; e.DiscordJoins = joins.IsChecked == true; vm.SaveEntry(); status.Text = "Saved.";
            }, true),
            Ui.Btn("Send test message", async () => { await Discord.Send(hook.Text ?? "", $"👋 Test from **{e.Name}**"); status.Text = "Sent. Check your Discord channel."; }),
            status));
    }
}
