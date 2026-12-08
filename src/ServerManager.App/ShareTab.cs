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
        var publicRow = Ui.Row(Label("From the internet:"), publicText);
        stack.Children.Add(publicRow);
        if (_publicIp == null)
            _ = Task.Run(Reach.PublicIp).ContinueWith(t => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _publicIp = t.IsCompletedSuccessfully ? t.Result : null;
                publicText.Text = _publicIp == null ? "Couldn't look it up (offline?)" : Addr(_publicIp, port);
            }));
        else publicText.Text = Addr(_publicIp, port);
        stack.Children.Add(Ui.Muted("Friends outside your home need the port forwarded on your router (below) and the internet address."));
        var inviteStatus = Ui.Muted("");
        stack.Children.Add(Ui.Row(Ui.Btn("Copy invite", async () =>
        {
            var motd = PropertiesFile.Load(Path.Combine(e.Folder, "server.properties")).FirstOrDefault(kv => kv.Key == "motd").Value ?? "";
            var plainMotd = string.Concat(Motd.Parse(motd).Select(p => p.Text));
            var text = $"Join my Minecraft server{(plainMotd == "" ? "" : $" \"{plainMotd}\"")}!\n" +
                       $"Address: {(_publicIp != null ? Addr(_publicIp, port) : "(ask me)")}\n" +
                       $"Version: {e.Type} {e.McVersion}" + (e.Type is ServerType.Fabric or ServerType.NeoForge ? " (you need the same mods)" : "");
            await TopLevel.GetTopLevel(this)!.Clipboard!.SetTextAsync(text);
            inviteStatus.Text = "Copied. Paste it to your friends.";
        }, true), inviteStatus));

        // Router
        stack.Children.Add(Ui.Heading("Port forwarding"));
        stack.Children.Add(Ui.Muted($"Opens port {port} on your router with UPnP so friends can connect. Your router needs UPnP turned on (most have it on)."));
        var routerStatus = Ui.Muted("");
        stack.Children.Add(Ui.Row(
            Ui.Btn("Open port", () => _ = Router(routerStatus, port, open: true), true),
            Ui.Btn("Close port", () => _ = Router(routerStatus, port, open: false)),
            Ui.Btn("Check from outside", () => _ = CheckOutside(routerStatus, port))));
        stack.Children.Add(routerStatus);

        // Appearance
        stack.Children.Add(Ui.Heading("How it looks in the server list"));
        stack.Children.Add(Appearance(e));

        Content = new ScrollViewer { Content = stack };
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
        if (_vm!.Process.State != ServerState.Running) { status.Text = "Start the server first, then check."; return; }
        status.Text = "Asking mcsrvstat.us to connect from the internet...";
        try
        {
            _publicIp ??= await Reach.PublicIp();
            status.Text = await Reach.CanJoinFromOutside(_publicIp, port)
                ? $"Yes! Friends can join at {Addr(_publicIp, port)}."
                : "Couldn't get in from outside. Open the port above, and check Windows Firewall allows Java (or Calcite). The check service caches results for a few minutes.";
        }
        catch (Exception ex) { status.Text = $"Couldn't run the check: {ex.Message}"; }
    }

    Control Appearance(ServerEntry e)
    {
        var props = Path.Combine(e.Folder, "server.properties");
        var iconPath = Path.Combine(e.Folder, "server-icon.png");
        var panel = new StackPanel { Spacing = 8 };

        // Preview, drawn like the multiplayer list.
        var icon = new Image { Width = 64, Height = 64 };
        RenderOptions.SetBitmapInterpolationMode(icon, BitmapInterpolationMode.None);
        void LoadIcon() { try { icon.Source = File.Exists(iconPath) ? new Bitmap(iconPath) : null; } catch (Exception) { icon.Source = null; } }
        LoadIcon();
        var motdView = new TextBlock { FontFamily = new FontFamily("Consolas, Courier New, monospace"), TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };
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
}
