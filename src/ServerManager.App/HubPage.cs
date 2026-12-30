using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>The hub page: the hub's plaza, where servers are dragged onto spots to get a portal, then published.</summary>
partial class HubPage : UserControl
{
    readonly MainViewModel _vm;
    readonly HubView _view;
    readonly StackPanel _side = new() { Spacing = 10, Margin = new Thickness(0, 0, 14, 0) }; // room for the scroll bar
    readonly TextBlock _status = Look.Text("");
    int _spot = -1;
    bool _busy;

    public HubPage(MainViewModel vm, Action close)
    {
        _vm = vm;
        _view = new HubView(vm) { Picked = s => { _spot = s; Rebuild(); }, Moved = Move, Sent = SendTo, Title = TitleOf };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var back = Look.Btn("undo", "Back to servers", close);
        DockPanel.SetDock(back, Dock.Right);
        top.Children.Add(back);
        top.Children.Add(Look.Title("Your hub"));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,320"), RowDefinitions = new RowDefinitions("Auto,*"), ColumnSpacing = 16, Margin = new Thickness(24, 12, 24, 154) }; // 154 leaves the command bar clear, as on other pages
        Grid.SetColumnSpan(top, 2);
        grid.Children.Add(top);
        grid.Children.Add(Look.At(new Border { Child = _view, CornerRadius = new CornerRadius(8), ClipToBounds = true }, 0, 1));
        grid.Children.Add(Look.At(Look.Scope(WorldsTab.Paper, new ScrollViewer { Content = _side }), 1, 1)); // the same light panels as the World page
        Content = grid;
        Rebuild();
    }

    ServerViewModel? Server(string id) => _vm.Servers.FirstOrDefault(s => s.Entry.Id == id);

    public static Pixels TitleOf(Portal p)
    {
        if (p.TitlePicture != "" && File.Exists(p.TitlePicture) && GameAssets.Decode(File.ReadAllBytes(p.TitlePicture)) is var (w, h, rgba))
            return new Pixels(w, h, rgba).Fit(256, 256);
        return HubArt.Title(p.Title == "" ? "Server" : p.Title, p.Colour);
    }

    Portal NewPortal(ServerViewModel s)
    {
        uint a, b;
        var icon = System.IO.Path.Combine(s.Folder, "server-icon.png");
        _ = Game.Ready; // the picture reader is set up there
        if (File.Exists(icon) && GameAssets.Decode(File.ReadAllBytes(icon)) is var (w, h, rgba)) (a, b) = HubArt.Colours(new Pixels(w, h, rgba));
        else
        {
            var c = ((ISolidColorBrush)s.TypeBrush).Color;
            a = b = (uint)c.R << 16 | (uint)c.G << 8 | c.B;
        }
        return new Portal { ServerId = s.Entry.Id, Title = s.Name, Colour = a, Colour2 = b };
    }

    /// <summary>A server or portal dropped on a spot, or off the plaza (-1).</summary>
    void Move(string serverId, int spot)
    {
        var layout = _vm.Layout;
        if (spot < 0) { layout.Draft.RemoveAll(p => p.ServerId == serverId); _spot = -1; }
        else if (Server(serverId) is { } s)
        {
            layout.Place(layout.Draft.FirstOrDefault(p => p.ServerId == serverId) ?? NewPortal(s), spot);
            _spot = spot;
        }
        layout.Save();
        Rebuild();
    }

    void Change(Portal old, Portal now)
    {
        var d = _vm.Layout.Draft;
        var i = d.IndexOf(old);
        if (i < 0) return;
        d[i] = now;
        _vm.Layout.Save();
        Rebuild();
    }

    void Say(string text) => _status.Text = text;

    async Task Run(Func<Task<string>> job)
    {
        if (_busy) return;
        _busy = true;
        try { Say(await job()); }
        catch (Exception e) { Say($"That didn't work: {e.Message}"); }
        finally { _busy = false; Rebuild(); }
    }

    public void Rebuild()
    {
        _side.Children.Clear();
        ((Panel?)_status.Parent)?.Children.Remove(_status);
        _view.Selected = _spot;
        _view.InvalidateVisual();
        if (_vm.Hub is not { } hub)
        {
            _side.Children.Add(Look.Card(new StackPanel { Spacing = 10, Children =
            {
                Look.Text("A small world your friends arrive in, with a portal to each server.", 14),
                Look.Text("Downloads Paper and ViaVersion and uses port 25565. Accept the EULA on first start."),
                Look.Btn("plus", "Create a hub", () => _ = Run(async () =>
                {
                    await _vm.CreateHub(new Progress<string>(Say), new Progress<double>(_ => { }));
                    return "Drag servers onto the spots, then publish.";
                }), true),
                _status,
            } }));
            return;
        }

        var layout = _vm.Layout;
        var power = hub.IsStopped
            ? Look.Btn("bolt", "Start", () => _ = Run(async () => { await hub.StartCommand.ExecuteAsync(null); return hub.EulaNeeded ? "Go back to the servers, pick Hub and accept the EULA." : hub.PortConflict; }))
            : Look.Btn("x", "Stop", () => _ = Run(async () => { await hub.StopCommand.ExecuteAsync(null); return ""; }));
        _side.Children.Add(Look.Row("home", hub.Name, hub.PlayingText, power));

        var publish = Look.Btn("check", "Publish", () => _ = Run(() => _vm.PublishHub(TitleOf)), true);
        var undo = Look.Btn("undo", "Previous layout", () => { layout.GoBack(); layout.Save(); Say("The earlier layout is back here. Publish to put it in the game."); Rebuild(); });
        undo.IsEnabled = layout.History.Count > 0;
        _side.Children.Add(Ui.Row(publish, undo));
        _side.Children.Add(Look.Card(new StackPanel { Spacing = 6, Children = { Ui.Muted(layout.Changed || _vm.Extras.Unpublished ? "Not published yet." : "Published."), _status } }));

        var address = new TextBox { Text = hub.Entry.Domain, Watermark = "Found when you publish" };
        AutomationProperties.SetName(address, "Address friends use");
        address.LostFocus += (_, _) => { hub.Entry.Domain = (address.Text ?? "").Trim(); _vm.Save(); };
        _side.Children.Add(Look.Card(new StackPanel { Spacing = 6, Children = { Look.Text("Address friends use (your domain or public IP)"), address } }));

        var list = new StackPanel { Spacing = 6, Children = { Look.Text("Drag a server onto a spot", 14) } };
        foreach (var s in _vm.Servers.Where(s => !s.Entry.IsHub))
        {
            var placed = layout.Draft.Any(p => p.ServerId == s.Entry.Id);
            var chip = new Border { Child = Look.Two(s.Name, placed ? "Has a portal" : s.Summary), Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(6), Cursor = new Cursor(StandardCursorType.Hand) }.Paint(Border.BackgroundProperty, "Bg");
            var id = s.Entry.Id;
            chip.PointerReleased += (_, e) => { var at = _view.SpotAt(e.GetPosition(_view)); if (at >= 0) Move(id, at); }; // the pointer stays with the chip while held
            var row = new DockPanel();
            var free = Enumerable.Range(0, Core.Hub.Spots).FirstOrDefault(i => layout.Draft.All(p => p.Spot != i), -1);
            if (!placed && free >= 0)
            {
                var add = Look.Small("plus", $"Give {s.Name} a portal", () => Move(id, free));
                DockPanel.SetDock(add, Dock.Right);
                add.Margin = new Thickness(6, 0, 0, 0);
                row.Children.Add(add);
            }
            row.Children.Add(chip);
            list.Children.Add(row);
        }
        if (list.Children.Count == 1) list.Children.Add(Look.Text("Make or import a server first."));
        _side.Children.Add(Look.Card(list));

        if (layout.Draft.FirstOrDefault(p => p.Spot == _spot) is { } portal)
        {
            _side.Children.Add(Editor(portal));
            _side.Children.Add(Guard(portal));
        }
        _side.Children.Add(Pieces());
        _side.Children.Add(Fun());
    }

    Control Editor(Portal p)
    {
        TextBox Field(string name, string text, Action<string> done)
        {
            var box = new TextBox { Text = text };
            AutomationProperties.SetName(box, name);
            void Commit() { if (box.Text != null && box.Text != text) done(box.Text); }
            box.LostFocus += (_, _) => Commit();
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
            return box;
        }
        TextBox Colour(string name, uint now, Func<uint, Portal> with) => Field(name, $"#{now:X6}", t =>
        {
            if (uint.TryParse(t.TrimStart('#'), NumberStyles.HexNumber, null, out var c) && c <= 0xFFFFFF) Change(p, with(c));
            else Say("A colour looks like #3AB3DA.");
        });
        var spot = new ComboBox { ItemsSource = Enumerable.Range(1, Core.Hub.Spots).Select(i => $"Spot {i}").ToList(), SelectedIndex = p.Spot };
        AutomationProperties.SetName(spot, "Spot");
        spot.SelectionChanged += (_, _) => { var to = spot.SelectedIndex; if (to >= 0 && to != p.Spot) Dispatcher.UIThread.Post(() => Move(p.ServerId, to)); };
        var picture = p.TitlePicture == ""
            ? Look.Btn("file", "Use a title picture", () => _ = Pick(p))
            : Look.Btn("x", "Use the app's lettering", () => Change(p, p with { TitlePicture = "" }));
        return Look.Card(new StackPanel { Spacing = 6, Children =
        {
            Look.Text("This portal", 14),
            Look.Text("Title"), Field("Title", p.Title, t => Change(p, p with { Title = t.Trim() })),
            picture,
            Look.Text("Colours"), Ui.Row(Colour("First colour", p.Colour, c => p with { Colour = c }), Colour("Second colour", p.Colour2, c => p with { Colour2 = c })),
            Ui.Row(spot, Look.Btn("x", "Remove", () => Move(p.ServerId, -1))),
        } });
    }

    async Task Pick(Portal p)
    {
        var files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new()
        {
            Title = "Choose a title picture", FileTypeFilter = [new FilePickerFileType("PNG picture") { Patterns = ["*.png"] }],
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } from) return;
        if (new FileInfo(from).Length > 4_000_000 || GameAssets.Decode(File.ReadAllBytes(from)) == null) { Say("That picture couldn't be read. Use a .png under 4 MB."); return; }
        Directory.CreateDirectory(Core.Hub.Folder);
        var to = System.IO.Path.Combine(Core.Hub.Folder, $"title-{p.ServerId}-{DateTime.Now.Ticks}.png"); // a new name, so older layouts keep theirs
        File.Copy(from, to);
        Change(p, p with { TitlePicture = to });
    }
}

/// <summary>The plaza as it is in the game, seen from above and behind where players arrive.</summary>
partial class HubView : Control
{
    const float Pitch = .62f;
    readonly MainViewModel _vm;
    readonly DispatcherTimer _timer;
    readonly Dictionary<(uint, uint, PortalLook, int), WriteableBitmap> _frames = [];
    readonly Dictionary<Portal, WriteableBitmap> _titles = [];
    WriteableBitmap? _ground;
    Size _groundSize;
    bool _drawing;
    int _tick;
    string? _held;
    Point _mouse;

    public int Selected = -1;
    public Action<int> Picked = _ => { };
    public Action<string, int> Moved = (_, _) => { };
    public Func<Portal, Pixels> Title = _ => Pixels.Blank(1, 1);

    public HubView(MainViewModel vm)
    {
        _vm = vm;
        MinHeight = 300;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        AutomationProperties.SetName(this, "The hub's plaza. Portals can be dragged between spots; the list beside it does the same.");
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => { _tick++; if (IsEffectivelyVisible && !Motion.Off) InvalidateVisual(); });
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    float Scale => (float)Math.Min(Bounds.Width / 35, Bounds.Height / 21);
    Projection View => Vox.Camera((float)Bounds.Width / 2, (float)Bounds.Height * .6f, Scale, 0, Pitch);
    Point P(double x, double y, double z) { var q = View(new((float)x, (float)y, (float)z)); return new(q.X, q.Y); }

    /// <summary>The spot under a point, or -1.</summary>
    public int SpotAt(Point at)
    {
        if (Bounds.Width < 1) return -1;
        for (int i = 0; i < Core.Hub.Spots; i++)
        {
            var (x, z) = Core.Hub.At(i);
            var (floor, top) = (P(x, 0, z), P(x, 3.4, z));
            if (Math.Abs(at.X - floor.X) < 2.2 * Scale && at.Y < floor.Y + 1.2 * Scale && at.Y > top.Y) return i;
        }
        return -1;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (GrabHead(e.GetPosition(this))) return;
        var spot = SpotAt(e.GetPosition(this));
        if (_vm.Layout.Draft.FirstOrDefault(p => p.Spot == spot) is not { } p) return;
        _held = p.ServerId;
        _mouse = e.GetPosition(this);
        Selected = spot;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e) { if (_held != null || _head != null) { _mouse = e.GetPosition(this); InvalidateVisual(); } }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (DropHead(e.GetPosition(this))) return;
        if (_held is not { } id) return;
        _held = null;
        var at = e.GetPosition(this);
        var spot = SpotAt(at);
        var from = _vm.Layout.Draft.FirstOrDefault(p => p.ServerId == id)?.Spot ?? -1;
        if (spot == from) Picked(spot);
        else if (spot >= 0) Moved(id, spot);
        else if (at.X < 0 || at.Y < 0 || at.X > Bounds.Width || at.Y > Bounds.Height) Moved(id, -1); // dragged right off the plaza
        else InvalidateVisual();
    }

    static uint[] Bgra(Pixels p)
    {
        var o = new uint[p.W * p.H];
        for (int i = 0; i < o.Length; i++)
        {
            var (r, g, b, a) = (p.Rgba[i * 4], p.Rgba[i * 4 + 1], p.Rgba[i * 4 + 2], p.Rgba[i * 4 + 3]);
            o[i] = (uint)a << 24 | (uint)(r * a / 255) << 16 | (uint)(g * a / 255) << 8 | (uint)(b * a / 255);
        }
        return o;
    }

    /// <summary>With Minecraft on this PC the floor is drawn from its blocks, off the window's own thread.</summary>
    async void Ground()
    {
        if (_drawing || Game.Blocks is not { } blocks || Bounds.Width < 1 || _groundSize == Bounds.Size) return;
        _drawing = true;
        var (size, view) = (Bounds.Size, View);
        try
        {
            var (w, h) = ((int)size.Width, (int)size.Height);
            var pixels = await Task.Run(() =>
            {
                var s = new VoxScene(blocks);
                for (int x = -16; x < 16; x++)
                    for (int z = -16; z < 16; z++)
                        s.Set(x, -1, z, Math.Abs(x) <= 3 && Math.Abs(z) <= 3 ? "polished_andesite" : "smooth_stone");
                for (int i = 0; i < Core.Hub.Spots; i++)
                {
                    var (px, pz) = Core.Hub.At(i);
                    int bx = (int)Math.Floor(px), bz = (int)Math.Floor(pz);
                    for (int x = -1; x <= 1; x++)
                        for (int z = -1; z <= 1; z++)
                            s.Set(bx + x, -1, bz + z, x == 0 && z == 0 ? "sea_lantern" : "chiseled_stone_bricks");
                }
                return Vox.Bake(s.Build(), view, w, h).Pixels;
            });
            (_ground, _groundSize) = (Game.Picture(pixels, w, h), size);
        }
        catch (Exception) { _groundSize = size; } // an unusual game version: the plain floor stays
        finally { _drawing = false; }
        InvalidateVisual();
    }

    void Words(DrawingContext ctx, string text, Point middle, double size, IBrush ink)
    {
        var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Look.Font), size, ink) { TextAlignment = TextAlignment.Center, MaxTextWidth = 200 };
        ctx.FillRectangle(new SolidColorBrush(Colors.Black, .45), new Rect(middle.X - t.Width / 2 - 4, middle.Y, t.Width + 8, t.Height), 3);
        ctx.DrawText(t, new Point(middle.X - 100, middle.Y));
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(new SolidColorBrush(Color.Parse("#1B2233")), new Rect(Bounds.Size));
        if (Bounds.Width < 1) return;
        Ground();
        var s = (double)Scale;
        if (_ground != null) ctx.DrawImage(_ground, new Rect(_groundSize));
        else
        {
            var floor = new StreamGeometry();
            using (var g = floor.Open())
            {
                g.BeginFigure(P(-16, 0, -16), true);
                foreach (var (x, z) in new[] { (16, -16), (16, 16), (-16, 16) }) g.LineTo(P(x, 0, z));
                g.EndFigure(true);
            }
            ctx.DrawGeometry(new SolidColorBrush(Color.Parse("#8A8F94")), null, floor);
        }
        var draft = _vm.Layout.Draft;
        var over = _held != null || _head != null ? SpotAt(_mouse) : -1;
        DrawWires(ctx);
        // Far spots first, so nearer portals stand in front of them.
        foreach (var i in Enumerable.Range(0, Core.Hub.Spots).OrderBy(i => Core.Hub.At(i).Z))
        {
            var (x, z) = Core.Hub.At(i);
            var floor = P(x, 0, z);
            var p = draft.FirstOrDefault(d => d.Spot == i);
            if (i == Selected || i == over) ctx.DrawEllipse(null, new Pen(Brushes.White, 2), floor, 1.7 * s, 1.7 * s * Math.Sin(Pitch));
            if (p == null)
            {
                ctx.DrawEllipse(new SolidColorBrush(Colors.White, .18), new Pen(new SolidColorBrush(Colors.White, .6), 1, DashStyle.Dash), floor, 1.2 * s, 1.2 * s * Math.Sin(Pitch));
                Words(ctx, $"Spot {i + 1}", floor + new Point(0, -s * .5), 11, Brushes.White);
                continue;
            }
            var server = _vm.Servers.FirstOrDefault(v => v.Entry.Id == p.ServerId);
            var (look, info) = server == null ? (PortalLook.Crashed, new List<string> { "This server was removed" }) : MainViewModel.PortalState(server, _vm.ShutNow(p.ServerId));
            var frame = look == PortalLook.Open && !Motion.Off ? _tick % HubArt.Frames : 0;
            var key = (p.Colour, p.Colour2, look, frame);
            if (!_frames.TryGetValue(key, out var picture))
            {
                if (_frames.Count > 600) _frames.Clear();
                var pixels = HubArt.Portal(p.Colour, p.Colour2, (double)frame / HubArt.Frames, look);
                _frames[key] = picture = Game.Picture(Bgra(pixels), pixels.W, pixels.H);
            }
            var middle = p.ServerId == _held ? _mouse : P(x, 1.8, z);
            ctx.DrawImage(picture, new Rect(middle.X - s, middle.Y - 1.5 * s, 2 * s, 3 * s));
            if (!_titles.TryGetValue(p, out var title))
            {
                var pixels = Title(p);
                _titles[p] = title = Game.Picture(Bgra(pixels), pixels.W, pixels.H);
            }
            var tw = Math.Min(5.5 * s, title.PixelSize.Width * s / 12);
            var th = tw * title.PixelSize.Height / title.PixelSize.Width;
            ctx.DrawImage(title, new Rect(middle.X - tw / 2, middle.Y - 1.6 * s - th, tw, th));
            Words(ctx, string.Join("\n", info), middle + new Point(0, 1.5 * s), 10, Brushes.White);
        }
        DrawHeads(ctx);
    }
}
