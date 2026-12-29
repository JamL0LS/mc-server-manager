using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>Letting friends join: this PC in the middle, with everything that connects to it around it.</summary>
public class ShareTab : UserControl, IServerTab
{
    static readonly Biome Sand = Biome.All[Biome.Connect] with { Dark = false, Bg = "#F3DFA2", Ink = "#083943", Mut = "#2B5A62", Card = "#FFFFFF", Acc = "#083943", AccInk = "#F1FFFB", Line = "#D8C27F" };
    readonly TextBlock _outside = Look.Text(""), _router = Look.Text(""), _dns = Look.Text(""), _address = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly StackPanel _left = new() { Spacing = 20 }, _right = new() { Spacing = 20 }, _middle = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly Grid _grid = new() { Margin = new Thickness(0, 0, 0, 16) };
    readonly Pipes _pipes;
    ServerViewModel? _vm;
    string? _publicIp;
    bool? _reached; // whether the last check from outside got in

    public ShareTab()
    {
        _pipes = new Pipes(_left, _middle, _right);
        foreach (var c in new Control[] { _pipes, _left, _middle, _right }) _grid.Children.Add(c);
        Content = new ScrollViewer { Content = _grid };
        SizeChanged += (_, e) => Arrange(e.NewSize.Width < 1000);
        Arrange(false);
    }

    void Arrange(bool narrow)
    {
        _grid.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "300,*,300,*,300");
        _grid.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto,Auto" : "Auto");
        _grid.RowSpacing = narrow ? 20 : 0;
        Look.At(_middle, narrow ? 0 : 2);
        Look.At(_left, 0, narrow ? 1 : 0);
        Look.At(_right, narrow ? 0 : 4, narrow ? 2 : 0);
        Grid.SetColumnSpan(_pipes, narrow ? 1 : 5);
        _pipes.IsVisible = !narrow;
    }

    public void Load(ServerViewModel vm)
    {
        if (_vm != vm) { _reached = null; _router.Text = _dns.Text = ""; _outside.Text = "Not checked yet."; }
        _vm = vm;
        var e = vm.Entry;
        var port = DoorRules.PublicPort(e);
        if (e.Domain == "") e.Domain = _domainGuess(vm);
        if (_publicIp == null)
            _ = Task.Run(Reach.PublicIp).ContinueWith(t => Avalonia.Threading.Dispatcher.UIThread.Post(() => { _publicIp = t.IsCompletedSuccessfully ? t.Result : null; ShowAddress(); }));
        foreach (var t in new[] { _outside, _router, _dns }) Ui.Detach(t);
        ShowAddress();
        if (e.Domain != "") _ = CheckDns(e.Domain, _dns);

        // This PC
        var icon = new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(16), ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Center }.Paint(Border.BackgroundProperty, "Ink");
        var picture = new Image { Source = vm.Icon ?? Game.Icon("grass_block") ?? AppIcon, Margin = new Thickness(vm.HasIcon ? 0 : Game.Blocks != null ? 6 : 12) };
        RenderOptions.SetBitmapInterpolationMode(picture, !vm.HasIcon && Game.Blocks != null ? BitmapInterpolationMode.HighQuality : BitmapInterpolationMode.None);
        icon.Child = picture;
        Ui.Detach(_address);
        if (_address.Parent is Grid old) old.Children.Remove(_address);
        var copy = Look.Small("copy", "Copy the address", () => _ = Copy(Shared() is { } h ? Addr(JoinHost(h), port) : null, "Address copied."));
        (copy.CornerRadius, copy.Width, copy.Height, copy.HorizontalContentAlignment) = (new CornerRadius(20), 40, 40, HorizontalAlignment.Center);
        copy.Classes.Add("accent");
        var box = Look.Card(new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { _address, Look.At(copy, 1) } }, 0, 20);
        box.Padding = new Thickness(16, 0, 0, 0);
        var invite = Wide(Ui.Btn("Copy invite message", () => _ = Copy(Invite(e, Shared() is { } s ? JoinHost(s) : null), "Invite copied. Paste it to your friends."), true));
        var change = Wide(Ui.Btn(e.Domain == "" ? "Use your own address" : "Change the address", () => _ = DomainWindow()));
        var card = new Border { Padding = new Thickness(20), CornerRadius = new CornerRadius(20), Child = new StackPanel { Spacing = 12, Children =
        {
            icon,
            new StackPanel { Spacing = 2, Children = { new TextBlock { Text = "This PC", FontSize = 20, TextAlignment = TextAlignment.Center }, new TextBlock { Text = $"Port {port}", TextAlignment = TextAlignment.Center } } },
            box, invite, change, _dns,
        } } }.Paint(Border.BackgroundProperty, "Bg");
        _middle.Children.Clear();
        _middle.Children.Add(Look.Scope(Sand, card));

        // Who comes in
        _left.Children.Clear();
        _left.Children.Add(Node("globe", "Friends elsewhere", _outside, Ui.Btn("Check from outside", () => _ = CheckOutside(_outside, port))));
        _left.Children.Add(Node("box", "Your router", new StackPanel { Spacing = 6, Children = { Look.Text($"It has to send port {port} to this PC."), _router } },
            Ui.Btn("Open port", () => _ = Router(_router, port, open: true)), Ui.Btn("Close port", () => _ = Router(_router, port, open: false)), Ui.Btn("Allow in Windows Firewall", () => _ = AllowFirewall(_router, port))));
        var lan = Addr(Reach.LanIp()?.ToString() ?? "localhost", port);
        _left.Children.Add(Node("home", "Same house", Look.Text($"Use {lan} on your own Wi-Fi, or localhost on this PC."), Ui.Btn("Copy it", () => _ = Copy(lan, "Address copied."))));
        if (e.Type == ServerType.Paper) _left.Children.Add(Bedrock(e));

        // What goes out
        _right.Children.Clear();
        _right.Children.Add(Node("home", "One address", Look.Text(DoorText(vm)),
            Ui.Btn(e.DoorName == "" ? "Set up" : "Change", () => _ = OneAddress())));
        _right.Children.Add(Node("chat", "Discord", Look.Text(e.HasDiscordBot && e.DiscordChat ? "Chat goes both ways between the game and your channel." : e.DiscordWebhook == "" && !e.HasDiscordBot ? "Can tell a channel when the server starts, stops or crashes." : e.DiscordJoins ? "Tells your channel about starts, stops, crashes and who joins." : "Tells your channel about starts, stops and crashes."),
            Ui.Btn(e.DiscordWebhook == "" && !e.HasDiscordBot ? "Set up" : "Choose what is sent", () => _ = DiscordWindow())));
        _right.Children.Add(Node("search", "In the server list", Look.Text("The picture and text friends see in Minecraft."), Ui.Btn("Change how it looks", () => _ = LookWindow())));
        var pack = PropertiesFile.Load(Path.Combine(e.Folder, "server.properties")).LastOrDefault(p => p.Key == "resource-pack").Value ?? "";
        if (!e.IsHub) // the hub brings its own pack
        _right.Children.Add(Node("file", "Resource pack", Look.Text(pack == "" ? "None. Players see the normal game." : "Players get it when they join."), Ui.Btn(pack == "" ? "Add a pack" : "Change pack", async () => { await WorldTools.ResourcePack(Ui.Owner(this), vm); Load(vm); }),
            Ui.Btn("More pack settings", () => MainWindow.Open!.Go(Biome.Settings, "Resource pack"))));
        ShowPipes();
    }

    static Bitmap? _appIcon;
    static Bitmap AppIcon => _appIcon ??= new Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://MCServerManager/Assets/app.ico")));

    static Button Wide(Button b)
    {
        (b.HorizontalAlignment, b.HorizontalContentAlignment, b.Height, b.CornerRadius) = (HorizontalAlignment.Stretch, HorizontalAlignment.Center, 40, new CornerRadius(20));
        return b;
    }

    static Border Node(string icon, string name, Control text, params Button[] buttons)
    {
        var title = Ui.Row(Look.Icon(icon, 20), new TextBlock { Text = name, FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
        title.Spacing = 10;
        var p = new StackPanel { Spacing = 10, Children = { title, text } };
        foreach (var b in buttons) { Wide(b).Height = 36; p.Children.Add(b); }
        return Look.Card(p, 16, 12);
    }

    void ShowAddress() => _address.Text = Shared() is { } h ? Addr(JoinHost(h), DoorRules.PublicPort(_vm!.Entry)) : "Looking up...";

    /// <summary>A server on the one address that isn't the default is reached by name.address, which needs your own domain.</summary>
    string JoinHost(string host) => _vm!.Entry is { DoorName: not "" } e && TopLevelVm(_vm)?.IsDoorDefault(_vm) == false && e.Domain != ""
        ? $"{e.DoorName}.{host}" : host;

    static string DoorText(ServerViewModel vm)
    {
        var e = vm.Entry;
        var main = TopLevelVm(vm);
        if (e.DoorName == "") return "Share one address between servers, and let this one sleep when empty.";
        if (main?.DoorError is { Length: > 0 } error) return "⚠ " + error;
        var who = main?.IsDoorDefault(vm) == true ? "Your plain address leads here."
            : e.Domain != "" ? $"Reached at {e.DoorName}.{e.Domain} (add that name to your domain's DNS)."
            : "⚠ Reaching it needs your own domain, or make it the one your plain address leads to.";
        return who + (e.SleepWhenEmpty ? $" Sleeps after {e.SleepMinutes} empty minutes." : "") + " Friends can only join while this app is open.";
    }

    async Task OneAddress()
    {
        await DoorWindow.Show(Ui.Owner(this), TopLevelVm(_vm!)!, _vm!);
        Load(_vm!);
    }

    /// <summary>The pipe from outside turns coral and breaks up while friends can't get in.</summary>
    void ShowPipes() => _pipes.Broken = _reached == false;

    async Task Copy(string? text, string said)
    {
        if (text == null || TopLevel.GetTopLevel(this)?.Clipboard is not { } board) return;
        await board.SetTextAsync(text);
        _vm!.LastNote = said;
    }

    async Task DomainWindow()
    {
        var domain = new TextBox { Text = _vm!.Entry.Domain, Watermark = "like play.example.com" };
        var status = Look.Text("");
        Window win = null!;
        win = Win.Small("Your address", new StackPanel { Spacing = 12, Children = { Look.Title("Your own address"),
            Look.Text("If you have a domain that points at your home, invites and the outside check use it instead of your public IP. Leave it empty to use the IP."), domain, status,
            Win.Buttons(Ui.Btn("Save", () => _ = SaveDomain(domain, status), true), Ui.Btn("Close", () => win.Close())) } });
        await win.ShowDialog(Ui.Owner(this));
        Load(_vm);
    }

    async Task DiscordWindow()
    {
        var stack = new StackPanel { Spacing = 12 };
        DiscordSection(stack, _vm!);
        await Win.Make("Discord", 580, new ScrollViewer { Content = stack }).ShowDialog(Ui.Owner(this));
        Load(_vm!);
    }

    async Task LookWindow()
    {
        var w = Win.Small("In the server list", new StackPanel { Spacing = 12, Children = { Look.Title("How friends see your server"), Appearance(_vm!.Entry) } }, 580);
        await w.ShowDialog(Ui.Owner(this));
        Load(_vm);
    }

    /// <summary>The message to send to friends.</summary>
    public static string Invite(ServerEntry e, string? host)
    {
        var motd = PropertiesFile.Load(Path.Combine(e.Folder, "server.properties")).FirstOrDefault(kv => kv.Key == "motd").Value ?? "";
        var plainMotd = string.Concat(Motd.Parse(motd).Select(p => p.Text));
        return $"Join my Minecraft server{(plainMotd == "" ? "" : $" \"{plainMotd}\"")}!\n" +
               $"Address: {(host != null ? Addr(host, DoorRules.PublicPort(e)) : "(ask me)")}\n" +
               $"Version: {e.Type} {e.McVersion}" + (e.Type is ServerType.Fabric or ServerType.NeoForge ? " (you need the same mods)" : "");
    }

    string? Shared() => _vm!.Entry.Domain != "" ? _vm.Entry.Domain : _publicIp;

    // Most people use one domain for all their servers, so start from one already typed.
    readonly Func<ServerViewModel, string> _domainGuess = vm =>
        (TopLevelVm(vm)?.Servers.Select(s => s.Entry.Domain).FirstOrDefault(d => d != "")) ?? "";

    static MainViewModel? TopLevelVm(ServerViewModel vm) => MainWindow.Open?.DataContext as MainViewModel;

    async Task SaveDomain(TextBox box, TextBlock status)
    {
        var d = (box.Text ?? "").Trim().ToLowerInvariant();
        if (Uri.TryCreate(d, UriKind.Absolute, out var link) && link.Host != "") d = link.Host; // pasted a link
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
        if (_vm!.Process.State != ServerState.Running && !_vm.Asleep) { status.Text = "The server isn't running. Start it, wait for \"Done\" in the console, then check."; return; }
        status.Text = "Asking mcsrvstat.us to connect from the internet...";
        try
        {
            _publicIp ??= await Reach.PublicIp();
            _reached = false;
            var host = JoinHost(Shared()!);
            if (await Reach.CanJoinFromOutside(host, port)) { status.Text = $"✓ Friends can join at {Addr(host, port)}."; _reached = true; ShowPipes(); return; }
            if (host != _publicIp && await Reach.CanJoinFromOutside(_publicIp, port))
            {
                status.Text = $"The server is reachable at {Addr(_publicIp, port)}, but not through {host}. Check that the domain's A record points to {_publicIp}.";
                ShowPipes();
                return;
            }
            status.Text = $"Couldn't get in from outside. Check that your router forwards TCP port {port} to {Reach.LanIp()}, and that Windows Firewall lets the server in " +
                          "(use the button below). The check service remembers results for about 5 minutes, so wait a bit after a fix.";
            ShowPipes();
        }
        catch (Exception ex) { status.Text = $"Couldn't run the check: {ex.Message}"; }
    }

    Border Bedrock(ServerEntry e)
    {
        var port = Crossplay.Port(e);
        var status = Look.Text("");
        if (!e.Crossplay || !Crossplay.IsSetUp(e))
            return Node("globe", "Phones and consoles", new StackPanel { Spacing = 6, Children = { Look.Text("Lets Bedrock players join with their own account. Adds the Geyser, Floodgate and ViaVersion plugins."), status } },
                Ui.Btn("Set up Bedrock", () => _ = SetUpBedrock(e, status)));
        var lan = $"{Reach.LanIp()?.ToString() ?? "localhost"}";
        return Node("globe", "Phones and consoles", new StackPanel { Spacing = 6, Children = {
                Look.Text($"Bedrock players join with port {port}. On your Wi-Fi the address is {lan}. From elsewhere, your router also has to send UDP port {port} to this PC."), status } },
            Ui.Btn("Copy address and port", () => _ = Copy($"{Shared() ?? lan}  port {port}", "Bedrock address copied.")),
            Ui.Btn("Allow in Windows Firewall", () => _ = AllowFirewall(status, port, "UDP")),
            Ui.Btn("Update the plugins", () => _ = SetUpBedrock(e, status)));
    }

    bool _settingUp;

    async Task SetUpBedrock(ServerEntry e, TextBlock status)
    {
        var vm = _vm!;
        if (_settingUp) return;
        if (!vm.IsStopped) { status.Text = "Stop the server first."; return; }
        _settingUp = true;
        try
        {
            await Crossplay.Setup(e, new Progress<string>(s => status.Text = s), new Progress<double>(), s => status.Text = s);
            vm.SaveEntry();
            if (_vm == vm) Load(vm);
            vm.LastNote = "Bedrock is set up. Start the server, then phones and consoles can join.";
        }
        catch (Exception ex) { status.Text = $"Couldn't set it up: {ex.Message}"; }
        finally { _settingUp = false; }
    }

    async Task AllowFirewall(TextBlock status, int port, string protocol = "TCP")
    {
        try
        {
            var name = $"Minecraft server port {port}" + (protocol == "UDP" ? " (Bedrock)" : "");
            var psi = new System.Diagnostics.ProcessStartInfo("netsh",
                $"advfirewall firewall add rule name=\"{name}\" dir=in action=allow protocol={protocol} localport={port}")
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
        stack.Children.Add(Look.Title("Discord"));
        stack.Children.Add(Ui.Muted("Posts to a Discord channel when the server starts, stops or crashes. In Discord: channel settings → Integrations → Webhooks → New webhook → Copy URL. With a webhook, chat, joins and leaves show the player's name and face. If you also use the bot, make the webhook in the same channel."));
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
            Ui.Btn("Send test message", async () => { status.Text = await Discord.Send(hook.Text ?? "", $"👋 Test from **{e.Name}**") ? "Sent. Check your Discord channel." : "Discord didn't take it. Check the link."; }),
            status));

        stack.Children.Add(Ui.Heading("Chat between the game and Discord"));
        stack.Children.Add(Ui.Muted("This needs your own free Discord bot:\n1. Open the developer portal below and press New Application.\n2. Bot tab: press Reset Token and copy it. Turn on Message Content Intent and save.\n3. OAuth2 tab: under URL Generator tick bot, then View Channels, Send Messages and Read Message History. Open the link and add the bot to your Discord server.\n4. In Discord: Settings → Advanced → Developer Mode. Then right-click the channel → Copy Channel ID."));
        stack.Children.Add(new HyperlinkButton { Content = "Discord developer portal", NavigateUri = new Uri("https://discord.com/developers/applications"), Padding = new Thickness(0) });
        var token = new TextBox { Text = e.DiscordBotToken, Watermark = "Bot token (keep it secret)", PasswordChar = '•', Width = 520, HorizontalAlignment = HorizontalAlignment.Left };
        var channel = new TextBox { Text = e.DiscordChannel, Watermark = "Channel ID", Width = 520, HorizontalAlignment = HorizontalAlignment.Left };
        var chat = new CheckBox { Content = "Pass chat between the game and this channel", IsChecked = e.DiscordChat || !e.HasDiscordBot };
        var said = Ui.Muted("");
        bool Store()
        {
            var (t, c) = ((token.Text ?? "").Trim(), (channel.Text ?? "").Trim());
            if (t == "" && c == "") { (e.DiscordBotToken, e.DiscordChannel, e.DiscordChat) = ("", "", false); vm.SaveEntry(); said.Text = "Bot removed."; return false; }
            if (!DiscordChat.IsToken(t)) { said.Text = "That doesn't look like a bot token."; return false; }
            if (!DiscordChat.IsChannelId(c)) { said.Text = "A channel ID is a long number."; return false; }
            (e.DiscordBotToken, e.DiscordChannel, e.DiscordChat) = (t, c, chat.IsChecked == true);
            vm.SaveEntry();
            said.Text = "Saved.";
            return true;
        }
        stack.Children.Add(token);
        stack.Children.Add(channel);
        stack.Children.Add(chat);
        stack.Children.Add(Ui.Row(
            Ui.Btn("Save bot", () => Store(), true),
            Ui.Btn("Test bot", async () =>
            {
                if (!Store()) return;
                said.Text = "Sending...";
                var problem = await DiscordChat.Tell(e, $"👋 Test from **{e.Name}**");
                said.Text = problem == "" ? "Sent. Check your Discord channel." : problem;
            })));
        stack.Children.Add(said);
        stack.Children.Add(Ui.Muted("With the bot set up, it sends the server notices too. Emoji, stickers and images from Discord are drawn in the game with coloured blocks. The token is saved on this PC only, unencrypted."));
    }
}

/// <summary>The pipes between this PC and the cards on both sides.</summary>
class Pipes(Panel left, Panel middle, Panel right) : Control
{
    static readonly IBrush Good = new SolidColorBrush(Color.Parse("#8FE3CF")), Bad = new SolidColorBrush(Color.Parse("#FF7F6B"));
    readonly List<Rect> _seen = [];
    bool _broken;

    public bool Broken { set { _broken = value; InvalidateVisual(); } }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LayoutUpdated += Follow;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        LayoutUpdated -= Follow;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Draws again when a card has moved.</summary>
    void Follow(object? s, EventArgs e)
    {
        var now = left.Children.Concat(middle.Children).Concat(right.Children).Select(c => c.Bounds).Append(middle.Bounds).Append(right.Bounds).ToList();
        if (now.SequenceEqual(_seen)) return;
        _seen.Clear();
        _seen.AddRange(now);
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        foreach (var side in new[] { left, right })
            for (int i = 0; i < side.Children.Count; i++)
            {
                var card = side.Children[i].Bounds;
                var y = side.Bounds.Y + card.Center.Y;
                // Pipes meet this PC spread around its middle.
                var to = Math.Clamp(middle.Bounds.Center.Y + (i - (side.Children.Count - 1) / 2.0) * 70, middle.Bounds.Y + 30, Math.Max(middle.Bounds.Y + 30, middle.Bounds.Bottom - 30));
                var (a, b) = side == left ? (side.Bounds.Right, middle.Bounds.X) : (side.Bounds.X, middle.Bounds.Right);
                var bend = (a + b) / 2;
                var bad = _broken && side == left && i == 0;
                var line = new StreamGeometry();
                using (var g = line.Open())
                {
                    g.BeginFigure(new Point(a, y), false);
                    g.LineTo(new Point(bend, y));
                    g.LineTo(new Point(bend, to));
                    g.LineTo(new Point(b, to));
                }
                ctx.DrawGeometry(null, new Pen(bad ? Bad : Good, 10, bad ? new DashStyle([1.6, 1.2], 0) : null, lineJoin: PenLineJoin.Miter), line);
            }
    }
}
