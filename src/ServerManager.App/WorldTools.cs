using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ServerManager.Core;
using Content_ = ServerManager.Core.Content;

namespace ServerManager.App;

/// <summary>The Overworld around spawn, to pick places on. Drag for an area, click for a point.</summary>
class MapPicker : Border
{
    const double Side = 400;
    readonly Image _image = new() { Width = Side, Height = Side };
    readonly Rectangle _box = new() { Stroke = Brushes.White, StrokeThickness = 2, Fill = new SolidColorBrush(Colors.White, 0.2), IsVisible = false, IsHitTestVisible = false };
    readonly TextBlock _note = Look.Text("Drawing the map...");
    WorldMap.Result? _map;
    Point? _down;
    (int X1, int Z1, int X2, int Z2)? _shown;

    /// <summary>Block corners of what was dragged; a click gives the same point twice.</summary>
    public event Action<int, int, int, int>? Picked;

    public MapPicker()
    {
        (Width, Height, ClipToBounds, HorizontalAlignment) = (Side, Side, true, HorizontalAlignment.Center);
        RenderOptions.SetBitmapInterpolationMode(_image, BitmapInterpolationMode.None);
        var canvas = new Canvas { Background = Brushes.Transparent, Children = { _image, _box } };
        Child = new Panel { Children = { canvas, _note } };
        canvas.PointerPressed += (_, e) => _down = e.GetPosition(canvas);
        canvas.PointerMoved += (_, e) => { if (_down is { } from) Pick(from, e.GetPosition(canvas)); };
        canvas.PointerReleased += (_, e) => { if (_down is { } from) Pick(from, e.GetPosition(canvas)); _down = null; };
    }

    void Pick(Point a, Point b)
    {
        if (_map == null) return;
        int X(Point p) => _map.MinX + (int)(Math.Clamp(p.X, 0, Side - 1) / Side * _map.Size);
        int Z(Point p) => _map.MinZ + (int)(Math.Clamp(p.Y, 0, Side - 1) / Side * _map.Size);
        Picked?.Invoke(X(a), Z(a), X(b), Z(b));
    }

    /// <summary>Outlines a block rectangle.</summary>
    public void Show(int x1, int z1, int x2, int z2)
    {
        _shown = (x1, z1, x2, z2);
        if (_map == null) return;
        double At(int block, int min) => (block - min) * Side / _map.Size;
        _box.IsVisible = true;
        Canvas.SetLeft(_box, At(Math.Min(x1, x2), _map.MinX));
        Canvas.SetTop(_box, At(Math.Min(z1, z2), _map.MinZ));
        (_box.Width, _box.Height) = (Math.Abs(x2 - x1) * Side / _map.Size, Math.Abs(z2 - z1) * Side / _map.Size);
    }

    public async Task Draw(ServerEntry e, int radius)
    {
        (_map, _box.IsVisible, _image.Source, _note.Text) = (null, false, null, "Drawing the map...");
        try
        {
            var world = Content_.WorldDir(e);
            var r = await Task.Run(() => { var (x, z) = WorldMap.Spawn(world); return WorldMap.Render(world, radius, x, z); });
            if (r.Chunks == 0) { _note.Text = "No map yet. It shows once the world has been saved."; return; }
            _map = r;
            _image.Source = WorldsTab.Picture(r);
            _note.Text = "";
            if (_shown is { } s) Show(s.X1, s.Z1, s.X2, s.Z2);
        }
        catch (Exception x) { _note.Text = $"Couldn't draw the map: {x.Message}"; }
    }
}

static class WorldTools
{
    static TextBox Number(string name, int value)
    {
        var t = new TextBox { Text = value.ToString(), Width = 90 };
        Avalonia.Automation.AutomationProperties.SetName(t, name);
        return t;
    }
    static bool Read(TextBox t, out int v) => int.TryParse(t.Text, out v) && Math.Abs((long)v) <= 30_000_000;
    static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };
    static StackPanel Page(params Control[] rows)
    {
        var p = new StackPanel { Spacing = 10 };
        p.Children.AddRange(rows);
        return p;
    }

    // ---- roll back one area

    public static async Task Rollback(Window owner, ServerViewModel vm, Action changed)
    {
        var e = vm.Entry;
        var backups = BackupRestore.List(e).Where(f => !f.Name.StartsWith("reset-")).ToList();
        var from = new ComboBox { ItemsSource = backups.Select(b => $"{b.LastWriteTime:d MMM}, {b.LastWriteTime:t}  ({WorldsTab.Kind(b.Name).ToLowerInvariant()})").ToList(), SelectedIndex = backups.Count > 0 ? 0 : -1, Width = 260 };
        string[] dims = ["overworld", "DIM-1", "DIM1"];
        var dim = new ComboBox { ItemsSource = new[] { "Overworld", "Nether", "End" }, SelectedIndex = 0 };
        var (sx, sz) = WorldMap.Spawn(Content_.WorldDir(e));
        TextBox x1 = Number("From X", sx - 32), z1 = Number("From Z", sz - 32), x2 = Number("To X", sx + 31), z2 = Number("To Z", sz + 31);
        var map = new MapPicker();
        var status = Look.Text(backups.Count == 0 ? "There are no backups yet. Make one on the World page first." : "");
        var go = Ui.Btn("Roll back this area", () => { }, true);
        go.IsEnabled = backups.Count > 0;
        var busy = false;

        // Whole chunks only, so show what will really change.
        void Outline()
        {
            if (Read(x1, out var a) && Read(z1, out var b) && Read(x2, out var c) && Read(z2, out var d))
                map.Show(Math.Min(a, c) >> 4 << 4, Math.Min(b, d) >> 4 << 4, ((Math.Max(a, c) >> 4) + 1) << 4, ((Math.Max(b, d) >> 4) + 1) << 4);
        }
        foreach (var t in new[] { x1, z1, x2, z2 }) t.TextChanged += (_, _) => Outline();
        map.Picked += (a, b, c, d) => (x1.Text, z1.Text, x2.Text, z2.Text) = ($"{Math.Min(a, c)}", $"{Math.Min(b, d)}", $"{Math.Max(a, c)}", $"{Math.Max(b, d)}");
        dim.SelectionChanged += (_, _) => map.IsVisible = dim.SelectedIndex == 0;
        Outline();

        Window win = null!;
        go.Click += async (_, _) =>
        {
            if (!(Read(x1, out var a) && Read(z1, out var b) && Read(x2, out var c) && Read(z2, out var d))) { status.Text = "Type whole block numbers."; return; }
            if (!vm.IsStopped) { status.Text = "Stop the server first."; return; }
            if (vm.IsBusy) { status.Text = "Wait for the current job to finish."; return; }
            var zip = backups[from.SelectedIndex];
            long chunks = (long)(Math.Abs((c >> 4) - (a >> 4)) + 1) * (Math.Abs((d >> 4) - (b >> 4)) + 1);
            if (chunks > 10_000) { status.Text = "That is very large. Bring back the whole backup on the World page instead."; return; }
            if (await Dialogs.Choose(win, "Roll back this area?",
                    $"{chunks:N0} chunks in the {dim.SelectedItem} go back to how they were on {zip.LastWriteTime:d MMM}, {zip.LastWriteTime:t}: blocks, chests and animals there. " +
                    "What players carry is not changed. A backup is made first, so you can undo this.", "Roll it back", "Cancel") != 0) return;
            if (!vm.IsStopped || vm.IsBusy) { status.Text = "The server or another job started. Nothing was changed."; return; }
            (busy, go.IsEnabled, vm.BusyText, status.Text) = (true, false, "Backing up...", "Backing up...");
            string msg;
            try
            {
                var r = await AreaRollback.Apply(e, zip.FullName, dims[dim.SelectedIndex], a, b, c, d,
                    new Progress<string>(s => { if (vm.BusyText != "") status.Text = vm.BusyText = s; }), vm.BusyProgress());
                msg = $"Rolled back {r.Rolled:N0} chunks." +
                    (r.NotInBackup > 0 ? $" {r.NotInBackup:N0} weren't in that backup and stay as they are." : "") +
                    (r.Skipped > 0 ? $" {r.Skipped:N0} were too big or damaged to move." : "") +
                    $" To undo, roll back the same area from {System.IO.Path.GetFileName(r.Backup)}.";
            }
            catch (Exception x) { msg = $"Failed: {x.Message}"; }
            (busy, go.IsEnabled, vm.BusyText, status.Text) = (false, true, "", msg);
            vm.Log(msg);
            _ = map.Draw(e, 256);
            changed();
        };

        var size = new ComboBox { ItemsSource = new[] { "512 blocks", "1,024 blocks", "2,048 blocks", "4,096 blocks" }, SelectedIndex = 0 };
        size.SelectionChanged += (_, _) => _ = map.Draw(e, 256 << size.SelectedIndex);
        win = Win.Small("Roll back an area", Page(
            Look.Title("Roll back one area"),
            Ui.Row(Label("From backup"), from, dim),
            map,
            Ui.Row(Label("Map shows"), size, Ui.Muted("Drag on the map, or type below.")),
            Ui.Row(Label("X"), x1, Label("Z"), z1, Label("to X"), x2, Label("Z"), z2),
            status,
            Win.Buttons(go, Ui.Btn("Close", () => win.Close()))), 560);
        win.Closing += (_, a) => a.Cancel = busy;
        _ = map.Draw(e, 256);
        await win.ShowDialog(owner);
    }

    // ---- world border

    public static async Task WorldBorder(Window owner, ServerViewModel vm)
    {
        var e = vm.Entry;
        var (sx, sz) = WorldMap.Spawn(Content_.WorldDir(e));
        TextBox cx = Number("Middle X", sx), cz = Number("Middle Z", sz), size = Number("Width in blocks", 1000), minutes = Number("Minutes to shrink or grow", 0);
        var map = new MapPicker();
        var status = Look.Text("");
        void Outline()
        {
            if (Read(cx, out var x) && Read(cz, out var z) && Read(size, out var s)) map.Show(x - s / 2, z - s / 2, x + s / 2, z + s / 2);
        }
        foreach (var t in new[] { cx, cz, size }) t.TextChanged += (_, _) => Outline();
        map.Picked += (x, z, _, _) => (cx.Text, cz.Text) = ($"{x}", $"{z}");
        Outline();

        void Send(params string[] commands)
        {
            if (!vm.IsRunning) { status.Text = "Start the server first. It sets the border itself."; return; }
            foreach (var c in commands) vm.Process.Send(c);
            status.Text = "Sent. The server's answer shows in the console.";
        }
        void Apply()
        {
            if (!(Read(cx, out var x) && Read(cz, out var z) && Read(size, out var s) && s > 0 && int.TryParse(minutes.Text, out var m) && m is >= 0 and <= 100_000))
                status.Text = "Type whole numbers. The width must be above 0.";
            else Send(BorderCommands.For(e.McVersion, x, z, s, m * 60));
        }

        var zoom = new ComboBox { ItemsSource = new[] { "512 blocks", "1,024 blocks", "2,048 blocks", "4,096 blocks" }, SelectedIndex = 2 };
        zoom.SelectionChanged += (_, _) => _ = map.Draw(e, 256 << zoom.SelectedIndex);
        Window win = null!;
        win = Win.Small("World border", Page(
            Look.Title("World border"),
            Ui.Muted("Players can't go past it. This sets the Overworld's border."),
            map,
            Ui.Row(Label("Map shows"), zoom, Ui.Muted("Click the map to set the middle.")),
            Ui.Row(Label("Middle X"), cx, Label("Z"), cz),
            Ui.Row(Label("Width"), size, Label("blocks, over"), minutes, Label("minutes (0 is at once)")),
            status,
            Win.Buttons(Ui.Btn("Set the border", Apply, true), Ui.Btn("Remove the border", () => Send("worldborder set 59999968")), Ui.Btn("Close", () => win.Close()))), 560);
        _ = map.Draw(e, 1024);
        await win.ShowDialog(owner);
    }

    // ---- make land ahead of time

    static readonly int[] Radii = [500, 1000, 2000, 3000, 5000];

    public static async Task Pregenerate(Window owner, ServerViewModel vm)
    {
        var e = vm.Entry;
        var (sx, sz) = WorldMap.Spawn(Content_.WorldDir(e));
        var radius = new ComboBox { ItemsSource = Radii.Select(r => $"{r:N0} blocks each way").ToList(), SelectedIndex = 1 };
        TextBox cx = Number("Middle X", sx), cz = Number("Middle Z", sz);
        var status = Look.Text("");
        var note = Ui.Muted("");
        var pausing = new StackPanel { Spacing = 6 };
        var bar = new ProgressBar { Maximum = 1 };
        var start = Ui.Btn("Start", () => { }, true);
        var stop = Ui.Btn("Stop", () => vm.PregenStop?.Cancel());

        void Estimate()
        {
            var r = Radii[radius.SelectedIndex];
            // shortcut: a rough 8 KB per chunk; measure the world's own region files if this misleads.
            var chunks = (long)Pregen.Batches(0, 0, r).Count * 256;
            note.Text = $"About {chunks:N0} chunks and {DiskSpace.Size(chunks * 8192)} of disk. It runs for minutes to hours, and the server lags while it does.";
        }
        radius.SelectionChanged += (_, _) => Estimate();
        Estimate();

        var props = System.IO.Path.Combine(e.Folder, "server.properties");
        if (int.TryParse(PropertiesFile.Load(props).LastOrDefault(p => p.Key == "pause-when-empty-seconds").Value, out var pause) && pause > 0)
        {
            pausing.Children.Add(Look.Text("This server pauses when nobody is on, which also stops this."));
            pausing.Children.Add(Ui.Btn("Turn pausing off", () =>
            {
                PropertiesFile.Save(props, new Dictionary<string, string> { ["pause-when-empty-seconds"] = "-1" });
                pausing.Children.Clear();
                pausing.Children.Add(Look.Text(vm.IsStopped ? "Pausing is off." : "Pausing is off. Restart the server before you start this."));
            }));
        }

        void Show()
        {
            var on = vm.PregenStop != null;
            start.IsEnabled = !on && vm.IsRunning;
            stop.IsVisible = on;
            (bar.Value, bar.IsVisible) = (vm.PregenDone, on);
            status.Text = vm.PregenText != "" ? vm.PregenText : vm.IsRunning ? "" : "Start the server first.";
        }
        start.Click += (_, _) =>
        {
            if (!(Read(cx, out var x) && Read(cz, out var z))) { status.Text = "Type whole block numbers."; return; }
            _ = vm.Pregenerate(x, z, Radii[radius.SelectedIndex]);
            Show();
        };
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Show());
        timer.Start();
        Show();

        Window win = null!;
        win = Win.Small("Make land ahead of time", Page(
            Look.Title("Make land ahead of time"),
            Ui.Muted("The server makes the Overworld now, so exploring lags less later. You can close this window; it carries on while the server and app run. Starting again skips what is done."),
            Ui.Row(radius, Label("around X"), cx, Label("Z"), cz),
            note, pausing, bar, status,
            Win.Buttons(start, stop, Ui.Btn("Close", () => win.Close()))), 560);
        await win.ShowDialog(owner);
        timer.Stop();
    }

    // ---- a player's items from a backup

    public static async Task RestorePlayer(Window owner, ServerViewModel vm, string who, string uuid)
    {
        var e = vm.Entry;
        var list = new StackPanel { Spacing = 6 };
        var status = Look.Text("Looking through the backups...");
        List<PlayerRestore.Source> sources = [];
        Window win = null!;

        bool Online() => vm.OnlinePlayers.Contains(who, StringComparer.OrdinalIgnoreCase);

        async Task Fill()
        {
            sources = await Task.Run(() => PlayerRestore.Sources(e, uuid));
            var pictures = await Items.Get(sources.SelectMany(s => s.State.Items.Concat(s.State.Worn.Values)).Select(i => i.Id), Content_.ModsDir(e));
            list.Children.Clear();
            status.Text = sources.Count == 0 ? $"No backup has {who} in it yet." : "";
            foreach (var s in sources)
            {
                var items = s.State.Items.Concat(s.State.Worn.Values).ToList();
                var icons = new WrapPanel { MaxWidth = 340 };
                foreach (var i in items.Take(20))
                {
                    var p = pictures[i.Id];
                    Control c = p.Image != null ? new Image { Source = p.Image, Width = 22, Height = 22 } : new TextBlock { Text = p.Name, Margin = new Thickness(0, 0, 6, 0) };
                    c.Margin = new Thickness(0, 0, 2, 2);
                    ToolTip.SetTip(c, i.Count > 1 ? $"{i.Count} {p.Name}" : p.Name);
                    icons.Children.Add(c);
                }
                var text = Look.Two($"{s.When:d MMM}, {s.When:t}" + (s.Copy ? "  (before a restore)" : ""), $"{items.Count} stacks, level {s.State.Level}");
                var use = Ui.Btn("Bring back", () => _ = Use(s));
                list.Children.Add(Look.Card(new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8,
                    Children = { new StackPanel { Spacing = 4, Children = { text, icons } }, Look.At(use, 1) } }, 10, 8));
            }
        }

        async Task Use(PlayerRestore.Source s)
        {
            if (vm.IsBusy) { status.Text = "Wait for the current job to finish."; return; }
            if (await Dialogs.Choose(win, $"Give {who} these items back?",
                    $"What {who} carries, wears, has in the ender chest and their experience go back to {s.When:d MMM}, {s.When:t}. What they have now is replaced, and is kept so you can undo this. " +
                    "Items they dropped that are still on the ground stay there.", "Bring them back", "Cancel") != 0) return;
            if (Online()) { status.Text = $"{who} is in the game. They have to leave first, or the server writes over it."; return; }
            if (!vm.IsStopped && !vm.IsRunning) { status.Text = "Wait for the server to finish starting or stopping."; return; }
            if (vm.IsBusy) { status.Text = "Wait for the current job to finish."; return; }
            vm.BusyText = "Bringing items back..."; // also stops a joining player waking the server halfway
            try
            {
                if (vm.IsStopped) Trim.CheckClosed(e); // started outside the app
                var whole = await Task.Run(() => PlayerRestore.Restore(e, uuid, s));
                var msg = $"{who} has the items from {s.When:d MMM}, {s.When:t} when they next join." +
                    (whole ? " That backup is from another Minecraft version, so their place and health went back too." : "");
                vm.Log(msg);
                await Fill();
                status.Text = msg;
            }
            catch (Exception x) { status.Text = $"Failed: {x.Message}"; }
            finally { vm.BusyText = ""; }
        }

        win = Win.Small($"{who}'s items", Page(
            Look.Title($"Bring back {who}'s items"),
            Ui.Muted($"{who} must be out of the game. The server can keep running."),
            status, new ScrollViewer { Content = list, MaxHeight = 420 },
            Win.Buttons(Ui.Btn("Close", () => win.Close()))), 560);
        _ = Fill().ContinueWith(t => { if (t.Exception != null) status.Text = $"Couldn't read the backups: {t.Exception.InnerException!.Message}"; }, TaskScheduler.FromCurrentSynchronizationContext());
        await win.ShowDialog(owner);
    }

    // ---- hand out a resource pack

    public static async Task ResourcePack(Window owner, ServerViewModel vm)
    {
        var e = vm.Entry;
        var status = Look.Text("");
        var state = Look.Text("");
        var remove = Ui.Btn("Stop handing it out", () => { });
        Button choose = null!;
        Window win = null!;

        void Show()
        {
            var url = PropertiesFile.Load(System.IO.Path.Combine(e.Folder, "server.properties")).LastOrDefault(p => p.Key == "resource-pack").Value ?? "";
            remove.IsVisible = url != "";
            state.Text = url == "" ? "No pack yet."
                : PackHost.IsHosting(e) ? (e.DoorName != "" ? "This app sends your pack to players." : "Players can't get your pack any more. Choose it again.")
                : url.StartsWith("https://cdn.modrinth.com/") ? "Players download your pack from Modrinth."
                : $"Players get the pack at {url}. Choosing a file replaces that.";
        }

        async Task Choose()
        {
            var files = await win.StorageProvider.OpenFilePickerAsync(new()
            { Title = "Choose a resource pack", FileTypeFilter = [new FilePickerFileType("Resource pack") { Patterns = ["*.zip"] }] });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            status.Text = "Preparing...";
            choose.IsEnabled = false;
            try { status.Text = await Hand(win, vm, path); }
            catch (Exception x) { status.Text = $"Failed: {x.Message}"; }
            choose.IsEnabled = true;
            Show();
        }

        choose = Ui.Btn("Choose a pack...", () => _ = Choose(), true);
        remove.Click += (_, _) => { PackHost.SetLink(e, "", ""); status.Text = vm.IsStopped ? "Stopped." : "Stopped. Restart the server so it stops asking players."; Show(); };
        Show();
        win = Win.Small("Resource pack", Page(
            Look.Title("Resource pack"),
            Ui.Muted("Pick a .zip and players are offered it when they join. They have nothing to set up."),
            state,
            Ui.Row(choose, remove),
            status,
            Win.Buttons(Ui.Btn("Close", () => win.Close()))), 560);
        await win.ShowDialog(owner);
    }

    /// <summary>Gets the chosen pack to players in whichever way needs the least, and says what happened.</summary>
    static async Task<string> Hand(Window win, ServerViewModel vm, string path)
    {
        var e = vm.Entry;
        var restart = () => vm.IsStopped ? "Ready." : "Ready. Restart the server so it tells players.";
        var sha = await Task.Run(() => PackHost.Check(path));
        try
        {
            var known = await Modrinth.ByHashes([sha]).WaitAsync(TimeSpan.FromSeconds(10));
            if (known.Values.SelectMany(v => v.Files).FirstOrDefault(f => f.Sha1 == sha) is { } file)
            {
                PackHost.SetLink(e, file.Url, sha);
                return restart() + " This pack is on Modrinth, so players download it from there.";
            }
        }
        catch (Exception x) when (x is HttpRequestException or TaskCanceledException or TimeoutException or System.Text.Json.JsonException) { } // send it ourselves

        var host = await Host(e) ?? throw new IOException("Couldn't find your public address. Set your own address on the Connect page.");
        var main = (MainViewModel)MainWindow.Open!.DataContext!;
        if (e.DoorName == "")
        {
            if (!vm.IsStopped) return "Stop the server, then choose the pack again.";
            var lead = main.Servers.FirstOrDefault(s => s.Entry.DoorName != "" && main.IsDoorDefault(s));
            var name = DoorRules.ShortName(vm.Name) is { Length: > 0 } n ? n : "server";
            for (int i = 2; main.Servers.Any(o => o.Entry.DoorName == name); i++) name = $"{DoorRules.ShortName(vm.Name)}-{i}";
            if (await Dialogs.Choose(win, "Send it through the game's port?",
                    "This pack isn't on Modrinth, so the app sends it. It uses the port you already forwarded, by turning on One address for this server. " +
                    "Friends can then only join while this app is open (or in the tray)." +
                    (lead == null ? " Your address stays the same." : $" Your plain address already leads to {lead.Name}, so friends reach this one at {name}.your-domain."),
                    "Turn it on", "Cancel") != 0) return "Nothing was changed.";
            if (!vm.IsStopped) return "The server started. Nothing was changed.";
            DoorRules.Connect(e, name, main.Servers.Select(s => s.Entry));
            if (lead == null) { AppSettings.Current.DoorDefault = e.Id; AppSettings.Current.Save(); }
            vm.SaveEntry();
            vm.Refresh();
        }
        await Task.Run(() => PackHost.Set(e, path, host));
        main.ApplyDoor();
        return main.DoorError != "" ? main.DoorError : restart();
    }

    /// <summary>The address friends use: the server's own, else the public IP.</summary>
    public static async Task<string?> Host(ServerEntry e)
    {
        if (e.Domain != "") return e.Domain;
        try { return await Reach.PublicIp().WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (Exception x) when (x is HttpRequestException or TaskCanceledException or TimeoutException) { return null; }
    }
}
