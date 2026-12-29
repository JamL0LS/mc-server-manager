using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>The pieces beyond portals: wires and locks that are dragged onto a portal, and the games, stage and trophies.</summary>
partial class HubPage
{
    static T Named<T>(T c, string name) where T : Control { AutomationProperties.SetName(c, name); return c; }

    void Keep(bool world = true)
    {
        _vm.Extras.Unpublished |= world;
        _vm.Extras.Save();
        Rebuild();
    }

    /// <summary>A piece that's dragged onto a portal, or clicked to add it to the picked one.</summary>
    Button Piece(string icon, string text, Action<Portal> drop)
    {
        void On(int spot)
        {
            if (_vm.Layout.Draft.FirstOrDefault(p => p.Spot == spot) is not { } p) { Say("Drop it on a portal, or pick a portal first."); return; }
            _spot = spot;
            drop(p);
        }
        var b = Look.Btn(icon, text, () => On(_spot));
        b.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            var at = e.GetPosition(_view);
            if (_view.SpotAt(at) is var spot and >= 0 && new Rect(_view.Bounds.Size).Contains(at)) On(spot);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        return b;
    }

    void AddWire(Portal p, WireWhen when, WireThen then)
    {
        var wires = _vm.Extras.Wires;
        if (when == WireWhen.Button && wires.Count(w => w.When == WireWhen.Button) >= HubExtras.MaxButtons) { Say($"The hub has room for {HubExtras.MaxButtons} buttons."); return; }
        wires.Add(new Core.Wire { When = when, Then = then, ServerId = p.ServerId });
        Keep(when == WireWhen.Button);
    }

    Control Pieces()
    {
        var x = _vm.Extras;
        var list = new StackPanel { Spacing = 6, Children =
        {
            Look.Text("Drag a piece onto a portal", 14),
            new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { Piece("bolt", "Button", p => AddWire(p, WireWhen.Button, WireThen.Start)),
                Piece("users", "Players waiting", p => AddWire(p, WireWhen.Waiting, WireThen.Open)),
                Piece("x", "Lock", p => { x.Locks.TryAdd(p.ServerId, new PortalLock { Whitelist = true }); Keep(false); }) } },
        } };
        foreach (var w in x.Wires.ToList())
        {
            var i = x.Wires.IndexOf(w);
            var name = Server(w.ServerId)?.Name ?? "a removed server";
            var then = Named(new ComboBox { ItemsSource = new[] { "start", "stop when empty", "open the portal of" }, SelectedIndex = (int)w.Then }, "What the wire does");
            then.SelectionChanged += (_, _) => { if (then.SelectedIndex >= 0 && then.SelectedIndex != (int)w.Then) { x.Wires[i] = w with { Then = (WireThen)then.SelectedIndex }; Avalonia.Threading.Dispatcher.UIThread.Post(() => Keep(w.When == WireWhen.Button)); } };
            var when = Ui.Row(new TextBlock { Text = w.When == WireWhen.Button ? "Button:" : "Waiting in the hub:", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            if (w.When == WireWhen.Waiting)
            {
                var count = Named(new TextBox { Text = w.Count.ToString(), Width = 50 }, "How many players");
                count.LostFocus += (_, _) => { if (int.TryParse(count.Text, out var n) && n >= 1 && n != w.Count) { x.Wires[i] = w with { Count = n }; Keep(false); } };
                when.Children.Add(count);
            }
            when.Children.Add(Look.Small("x", $"Remove the wire for {name}", () => { x.Wires.Remove(w); Keep(w.When == WireWhen.Button); }));
            list.Children.Add(new StackPanel { Spacing = 4, Margin = new Thickness(0, 4, 0, 0), Children = { when, Ui.Row(then, new TextBlock { Text = name, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }) } });
        }
        return Look.Card(list);
    }

    /// <summary>The picked portal's lock, and sending a player through it.</summary>
    Control Guard(Portal p)
    {
        var x = _vm.Extras;
        var now = x.Locks.GetValueOrDefault(p.ServerId) ?? new PortalLock();
        void Set(PortalLock l, bool world = false)
        {
            if (l == new PortalLock()) x.Locks.Remove(p.ServerId);
            else x.Locks[p.ServerId] = l;
            Keep(world);
        }
        var listed = new CheckBox { Content = "Whitelisted players only", IsChecked = now.Whitelist };
        listed.IsCheckedChanged += (_, _) => Set(now with { Whitelist = listed.IsChecked == true });
        var key = new CheckBox { Content = "Needs the key", IsChecked = now.Key };
        key.IsCheckedChanged += (_, _) => Set(now with { Key = key.IsChecked == true }, true);
        TextBox Time(string name, string text, Func<string, PortalLock> with)
        {
            var box = Named(new TextBox { Text = text, Width = 80, Watermark = name }, name);
            box.LostFocus += (_, _) =>
            {
                var t = (box.Text ?? "").Trim();
                if (t == text) return;
                if (t != "" && !TimeOnly.TryParseExact(t, "H:mm", out _)) { Say("A time looks like 18:00."); return; }
                Set(with(t));
            };
            return box;
        }
        var card = new StackPanel { Spacing = 6, Children =
        {
            Look.Text("Lock", 14), listed, key,
            Look.Text("Open only between"),
            Ui.Row(Time("Opens", now.From, t => now with { From = t }), Time("Closes", now.To, t => now with { To = t })),
            Ui.Muted("A lock guards the portal. Someone who types the server's own address still gets to it, so use its whitelist to keep people out."),
        } };
        if (_vm.Hub is { } hub)
        {
            var who = Named(new ComboBox { ItemsSource = hub.OnlinePlayers, PlaceholderText = "Player in the hub" }, "Player in the hub");
            string? Picked() { if (who.SelectedItem is string n) return n; Say("Pick a player first."); return null; }
            card.Children.Add(who);
            card.Children.Add(Ui.Row(
                Look.Btn("right", "Send here", () => { if (Picked() is { } n) Say(_vm.SendPlayer(n, p.ServerId)); }),
                Look.Btn("plus", "Give key", () =>
                {
                    if (Picked() is not { } n) return;
                    hub.Process.Send($"give {n} {Core.Hub.KeyItem(p.ServerId, p.Title)}");
                    Say($"{n} got the key.");
                })));
        }
        return Look.Card(card);
    }

    Control Fun()
    {
        var x = _vm.Extras;
        var list = new StackPanel { Spacing = 4, Children = { Look.Text("Games and places", 14) } };
        void Tick(string name, bool on, Action<bool> set)
        {
            var box = new CheckBox { Content = name, IsChecked = on };
            box.IsCheckedChanged += (_, _) => { set(box.IsChecked == true); Keep(); };
            list.Children.Add(box);
        }
        foreach (var (id, name) in HubExtras.Games) Tick(name, x.On.Contains(id), on => { if (on) x.On.Add(id); else x.On.Remove(id); });
        Tick("Event stage", x.Stage, on => x.Stage = on);
        Tick("Trophy hall (Minecraft 1.21.9+)", x.Trophies, on => x.Trophies = on);
        list.Children.Add(Ui.Muted("They appear after Publish, away from the plaza and only where there's empty air. Turning a game off leaves its blocks."));
        return Look.Card(list);
    }

    void SendTo(string player, int spot)
    {
        if (_vm.Layout.Published.FirstOrDefault(p => p.Spot == spot) is { } p) Say(_vm.SendPlayer(player, p.ServerId));
        else Say("Publish first, then drop a player on a portal.");
    }
}

/// <summary>Players in the hub as heads that can be dropped on a portal, and the wires as redstone lines.</summary>
partial class HubView
{
    readonly Dictionary<string, WriteableBitmap> _faces = [];
    string? _head;
    public Action<string, int> Sent = (_, _) => { };

    // shortcut: heads stand in a row by the spawn point, not where the player really is; read positions if that matters.
    Rect HeadAt(int i)
    {
        var at = P(-7 + 2 * (i % 8), 1, 3 + 2 * (i / 8));
        return new Rect(at.X - .7 * Scale, at.Y - .7 * Scale, 1.4 * Scale, 1.4 * Scale);
    }

    bool GrabHead(Point at)
    {
        var names = _vm.Hub?.OnlinePlayers;
        for (int i = 0; names != null && i < names.Count; i++)
            if (HeadAt(i).Contains(at)) { _head = names[i]; _mouse = at; return true; }
        return false;
    }

    bool DropHead(Point at)
    {
        if (_head is not { } name) return false;
        _head = null;
        if (SpotAt(at) is var spot and >= 0) Sent(name, spot);
        InvalidateVisual();
        return true;
    }

    WriteableBitmap? Face(string name)
    {
        if (_faces.TryGetValue(name, out var f)) return f;
        var id = _vm.Hub is { } hub ? Skins.Uuid(hub.Folder, name) : null;
        var own = id != null && Skins.Get(id) is { IsCompletedSuccessfully: true, Result: { } s } ? s : null;
        var skin = own ?? (Game.Blocks is { } b ? Skins.Default(id, b.Assets) : null);
        if (skin == null) return null;
        var picture = Game.Picture(Skins.Face(skin.Tex), 8, 8);
        if (own != null) _faces[name] = picture; // until their own arrives, look again
        return picture;
    }

    void DrawHeads(DrawingContext ctx)
    {
        var names = _vm.Hub?.OnlinePlayers;
        for (int i = 0; names != null && i < names.Count; i++)
        {
            var box = HeadAt(i);
            if (names[i] == _head) box = new Rect(_mouse.X - box.Width / 2, _mouse.Y - box.Height / 2, box.Width, box.Height);
            if (Face(names[i]) is { } f) ctx.DrawImage(f, box);
            else ctx.FillRectangle(Brushes.SteelBlue, box, 3);
            Words(ctx, names[i], new Point(box.Center.X, box.Bottom), 10, Brushes.White);
        }
    }

    void DrawWires(DrawingContext ctx)
    {
        var red = new SolidColorBrush(Color.Parse("#E5483C"));
        int i = 0;
        foreach (var w in _vm.Extras.Wires)
        {
            if (_vm.Layout.Draft.FirstOrDefault(p => p.ServerId == w.ServerId) is not { } portal) continue;
            var (x, z) = Core.Hub.At(portal.Spot);
            var from = P(-6 + 2 * (i++ % 7), 0, 7);
            ctx.DrawLine(new Pen(red, 3), from, P(x, 0, z));
            ctx.FillRectangle(red, new Rect(from.X - .4 * Scale, from.Y - .4 * Scale, .8 * Scale, .8 * Scale));
            Words(ctx, w.When == WireWhen.Button ? "Button" : $"{w.Count} waiting", from + new Point(0, .5 * Scale), 9, Brushes.White);
        }
    }
}
