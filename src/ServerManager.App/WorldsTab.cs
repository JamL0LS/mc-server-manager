using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using ServerManager.Core;
using Content_ = ServerManager.Core.Content;

namespace ServerManager.App;

/// <summary>The world as a map, with its worlds, resets and backups on panels over it.</summary>
public class WorldsTab : UserControl, IServerTab
{
    static readonly Biome Paper = Biome.All[Biome.World] with { Dark = false, Bg = "#F7F6E4", Ink = "#1F2E14", Mut = "#536044", Card = "#DCE5BF", Acc = "#3B7A24", AccInk = "#FFFFFF", Line = "#C9D3A9" };
    static readonly int[] Radius = [256, 512, 1024, 2048];
    // Drawn maps, so coming back to the page shows them at once.
    static readonly Dictionary<string, (Bitmap Map, string Text)> Maps = [];

    readonly Image _map = new() { Stretch = Stretch.UniformToFill };
    readonly TextBlock _status = Look.Text(""), _mapText = Look.Text("");
    readonly StackPanel _left = new() { Spacing = 6 }, _right = new() { Spacing = 8 };
    readonly StackPanel _sizes = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    readonly Border _note;
    readonly Map3DView _three = new(Paper) { IsVisible = false };
    static bool _show3d; // stays picked when the page is rebuilt
    ServerViewModel? _vm;
    int _size = 1;
    bool _drawing;
    Button? _redraw;

    public WorldsTab()
    {
        Margin = new Thickness(-24, -14, -24, -154); // the map fills the page, also behind the land
        RenderOptions.SetBitmapInterpolationMode(_map, BitmapInterpolationMode.None);
        ThemeVariantScope Panel(Control c, double width) => Look.Scope(Paper, new Border { Child = new ScrollViewer { Content = c }, Width = width, Padding = new Thickness(12), CornerRadius = new CornerRadius(10) }.Paint(Border.BackgroundProperty, "Bg"));
        var left = Panel(_left, 212);
        var right = Panel(_right, 316);
        var middle = Look.Scope(Paper, new Border { Child = _sizes, Padding = new Thickness(6), CornerRadius = new CornerRadius(10) }.Paint(Border.BackgroundProperty, "Bg"));
        (left.HorizontalAlignment, left.VerticalAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
        (right.HorizontalAlignment, right.VerticalAlignment) = (HorizontalAlignment.Right, VerticalAlignment.Top);
        (middle.HorizontalAlignment, middle.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Top);
        _note = new Border { Child = _mapText, Background = new SolidColorBrush(Color.Parse("#CC0D1624")), Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 360 };
        _three.Margin = new Thickness(10, 58, 10, 0); // below the size picker
        var over = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(24, 14, 24, 164), Children = { left, Look.At(new Panel { Children = { _three, middle, _note } }, 1), Look.At(right, 2) } };
        SizeChanged += (_, e) =>
        {
            _narrow = e.NewSize.Width < 1100;
            FitPanels();
            ((Border)left.Child!).Width = e.NewSize.Width < 1000 ? 172 : 212;
            ((Border)right.Child!).Width = e.NewSize.Width < 1000 ? 266 : 316;
        };
        Content = new Panel { Children = { _map, over } };
        _sides = [left, right];
    }

    readonly Control[] _sides;
    bool _narrow;

    // In a narrow window the 3D map gets the room of the side panels.
    void FitPanels() { foreach (var c in _sides) c.IsVisible = !(_show3d && _narrow); }

    public void Load(ServerViewModel vm)
    {
        if (_vm != vm) _status.Text = "";
        _vm = vm;
        var e = vm.Entry;
        var free = vm.BusyText == ""; // one job at a time
        var stopped = vm.IsStopped && free;
        if (!free) _status.Text = vm.BusyText;

        // Worlds
        _left.Children.Clear();
        var current = Worlds.Current(e);
        var worlds = Worlds.List(e);
        _left.Children.Add(Look.Text("Worlds", 16));
        if (worlds.Count == 0) _left.Children.Add(Ui.Muted($"\"{current}\" is made the first time the server starts."));
        foreach (var w in worlds)
        {
            var on = string.Equals(w, current, StringComparison.OrdinalIgnoreCase);
            var b = Btn(w, () => { if (!on) { Worlds.Switch(e, w); Load(vm); _status.Text = $"\"{w}\" is used from the next start."; } }, stopped || on);
            if (on) b.Classes.Add("accent");
            Avalonia.Automation.AutomationProperties.SetName(b, on ? $"{w}, in use" : $"Use {w}");
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            _left.Children.Add(b);
        }
        void Tool(string icon, string text, Action a, bool enabled)
        {
            var b = Look.Btn(icon, text, a);
            (b.HorizontalAlignment, b.IsEnabled, b.Height) = (HorizontalAlignment.Stretch, enabled, 36);
            b.Classes.Add("flat");
            _left.Children.Add(b);
        }
        _left.Children.Add(new Border { Height = 2, Margin = new Thickness(0, 4) }.Paint(Border.BackgroundProperty, "Card"));
        Tool("plus", "New world", () => _ = NewWorld(), stopped);
        Tool("folder", "Upload a zip", () => _ = Import(), stopped);
        Tool("save", "Save as a zip", () => _ = Export(current), free && worlds.Count > 0);
        Tool("undo", "Reset the Nether", () => _ = Reset("DIM-1", "Nether"), stopped && Worlds.DimensionDirs(e, "DIM-1").Count > 0);
        Tool("undo", "Reset the End", () => _ = Reset("DIM1", "End"), stopped && Worlds.DimensionDirs(e, "DIM1").Count > 0);
        Tool("folder", "Disk space", () => _ = DiskWindow.Show(Ui.Owner(this), vm, () => Load(vm)), true);
        Tool("undo", "Roll back an area", () => _ = WorldTools.Rollback(Ui.Owner(this), vm, () => Load(vm)), free);
        // Both are Java server commands; Calcite isn't known to have them.
        if (e.Type != ServerType.Calcite)
        {
            Tool("map", "World border", () => _ = WorldTools.WorldBorder(Ui.Owner(this), vm), true);
            Tool("plus", "Make land early", () => _ = WorldTools.Pregenerate(Ui.Owner(this), vm), true);
        }
        if (!vm.IsStopped) _left.Children.Add(Ui.Muted("Stop the server to change worlds or bring back a backup."));

        // Backups
        _right.Children.Clear();
        var now = Ui.Btn("Back up now", () => _ = BackupNow(), true);
        now.IsEnabled = free;
        _right.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { new TextBlock { Text = "Backups", FontSize = 16, VerticalAlignment = VerticalAlignment.Center }, Look.At(now, 1) } });
        Ui.Detach(_status); // reused across reloads so messages survive them
        _status.IsVisible = _status.Text != "";
        _right.Children.Add(_status);
        static Grid Fact(string a, string b) => new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { new TextBlock { Text = a }, Look.At(new TextBlock { Text = b }, 1) } };
        var next = e.Schedules.Where(t => t.Kind == "Backup").Select(t => t.NextRun(DateTime.Now)).Where(t => t != null).Min();
        _right.Children.Add(Fact("Next one", next is { } n ? n.Date == DateTime.Today ? $"{n:t}" : $"{n:d MMM}, {n:t}" : "Not planned"));
        var backups = BackupRestore.List(e);
        _right.Children.Add(Fact("All together", backups.Sum(b => b.Length) is var all && all >= 1L << 30 ? $"{all / 1073741824.0:0.0} GB" : $"{all / 1048576.0:0} MB"));
        if (backups.Count == 0) _right.Children.Add(Ui.Muted("No backups yet."));
        foreach (var b in backups.Take(30))
        {
            var kind = Kind(b.Name);
            var text = Look.Two(b.LastWriteTime.Date == DateTime.Today ? $"Today, {b.LastWriteTime:t}" : $"{b.LastWriteTime:d MMM}, {b.LastWriteTime:t}", $"{kind}, {b.Length / 1048576.0:0} MB");
            ToolTip.SetTip(text, b.Name);
            var back = Btn("Use", () => _ = Restore(b), stopped && !b.Name.StartsWith("reset-"));
            back.Classes.Add("accent");
            ToolTip.SetTip(back, "Bring back this backup");
            _right.Children.Add(Look.Card(new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 6, Children = { text, Look.At(back, 1), Look.At(Look.Small("x", $"Delete {b.Name}", () => _ = Delete(b)), 2) } }, 8, 6));
        }
        var folder = Look.Btn("folder", "Open backups folder", () => Ui.OpenFolder(Backups.Dir(e)));
        folder.Classes.Add("flat");
        _right.Children.Add(folder);
        ShowMap();
    }

    public static string Kind(string name) => name.StartsWith("reset-") ? "Before a reset" : name.StartsWith("before-trim") ? "Before a trim" : name.StartsWith("before-rollback") ? "Before a rollback" : name.StartsWith("scheduled") ? "Planned" : name.StartsWith("manual") ? "Made by you" : "Made by the app";

    async Task NewWorld()
    {
        var vm = _vm!;
        var name = new TextBox { Watermark = "Name, like survival2" };
        var err = Look.Text("").Paint(TextBlock.ForegroundProperty, "Bad");
        Window win = null!;
        void Make()
        {
            var n = (name.Text ?? "").Trim();
            if (n is "" or "." or ".." || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { err.Text = "Type a folder name without \\ / : * ? \" < > |"; return; }
            if (!vm.IsStopped) { err.Text = "Stop the server first."; return; }
            Worlds.Switch(vm.Entry, n);
            win.Close();
            Load(vm);
            _status.Text = $"\"{n}\" is made when the server next starts. Set its seed and type in Settings first if you want.";
            _status.IsVisible = true;
        }
        name.KeyDown += (_, k) => { if (k.Key == Avalonia.Input.Key.Enter) Make(); };
        win = Win.Small("New world", new StackPanel { Spacing = 12, Children = { Look.Title("New world"), Look.Text("The world you use now stays in its folder, and you can go back to it."), name, err,
            Win.Buttons(Ui.Btn("Make it", Make, true), Ui.Btn("Cancel", () => win.Close())) } });
        await win.ShowDialog(Ui.Owner(this));
    }

    static Button Btn(string text, Action a, bool enabled)
    {
        var b = Ui.Btn(text, a);
        b.IsEnabled = enabled;
        return b;
    }

    // The job keeps running if you switch tabs or servers; the header and console show its progress.
    async Task Run(string doing, Func<Task<string>> work)
    {
        var vm = _vm!;
        if (vm.IsBusy) { _status.Text = "Wait for the current job to finish."; _status.IsVisible = true; return; }
        vm.BusyText = doing;
        vm.Log(doing);
        _status.Text = doing;
        Load(vm); // greys out what can't run meanwhile
        string msg;
        try { msg = await work(); }
        catch (Exception ex) { msg = $"Failed: {ex.Message}"; }
        vm.BusyText = "";
        vm.Log(msg);
        if (_vm != vm) return; // user moved to another server; its page is already showing
        _status.Text = msg;
        Load(vm);
    }

    async Task Export(string world)
    {
        var file = await Ui.Owner(this).StorageProvider.SaveFilePickerAsync(new()
        { Title = "Save world zip", SuggestedFileName = $"{world}.zip", DefaultExtension = "zip" });
        if (file?.TryGetLocalPath() is not { } path) return;
        await Run("Zipping the world...", async () => { await Worlds.Export(_vm!.Entry, world, path, _vm.BusyProgress()); return $"Saved {Path.GetFileName(path)}."; });
    }

    async Task Import()
    {
        var files = await Ui.Owner(this).StorageProvider.OpenFilePickerAsync(new()
        { Title = "Choose a world zip", FileTypeFilter = [new FilePickerFileType("World zip") { Patterns = ["*.zip"] }] });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
        await Run("Unpacking the world...", async () =>
        {
            if (!_vm!.IsStopped) return "Stop the server first.";
            var name = await Worlds.Import(_vm!.Entry, path);
            Worlds.Switch(_vm.Entry, name);
            return $"Added \"{name}\" and set it as the world in use.";
        });
    }

    async Task Reset(string dim, string label)
    {
        if (await Dialogs.Choose(Ui.Owner(this), $"Reset the {label}?",
                $"Everything built in the {label} is removed and it generates fresh next start. A zip of the old one is saved in backups.",
                $"Reset the {label}", "Cancel") != 0) return;
        Map3DView.Stop();
        await Run($"Resetting the {label}...", async () => !_vm!.IsStopped ? "Stop the server first." :
            await Worlds.ResetDimension(_vm!.Entry, dim) is { } zip ? $"The {label} was reset. Old copy: {Path.GetFileName(zip)}" : "Nothing to reset.");
    }

    Task BackupNow() => Run("Backing up...", async () =>
        $"Saved {Path.GetFileName(await _vm!.Backup("manual"))}.");

    async Task Restore(FileInfo b)
    {
        if (await Dialogs.Choose(Ui.Owner(this), "Bring back this backup?",
                $"The server folder goes back to how it was in {b.Name}. A backup of how it is now is made first, so you can undo this.",
                "Bring it back", "Cancel") != 0) return;
        Map3DView.Stop();
        await Run("Restoring...", async () =>
        {
            var vm = _vm!;
            if (!vm.IsStopped) return "Stop the server first."; // the tab may have loaded before the server started
            await BackupRestore.Restore(vm.Entry, b.FullName, new Progress<string>(s => { if (vm.BusyText == "") return; _status.Text = s; vm.BusyText = s; }), vm.BusyProgress());
            return $"Restored {b.Name}.";
        });
    }

    async Task Delete(FileInfo b)
    {
        if (await Dialogs.Choose(Ui.Owner(this), "Delete this backup?", $"{b.Name} is deleted for good.", "Delete", "Cancel") != 0) return;
        try { b.Delete(); _status.Text = ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = $"Couldn't delete it: {ex.Message}"; }
        Load(_vm!);
    }

    // ---- the map

    string MapKey => $"{Content_.WorldDir(_vm!.Entry)}|{Radius[_size]}";

    void ShowMap()
    {
        _sizes.Children.Clear();
        _map.IsVisible = _note.IsVisible = !_show3d;
        _three.IsVisible = _show3d;
        FitPanels();
        if (_show3d)
        {
            Button Flat(string text, string tip, Action a)
            {
                var button = Ui.Btn(text, a);
                button.Classes.Add("flat");
                ToolTip.SetTip(button, tip);
                _sizes.Children.Add(button);
                return button;
            }
            Flat("Flat map", "Back to the quick map from above", () => { _show3d = false; _three.Close(); ShowMap(); });
            Flat("Reload", "Load the 3D map again", _three.Reload);
            Flat("Browser", "Open the 3D map in your web browser", Map3DView.OpenInBrowser);
            Flat("Turn off", "Stop drawing the 3D map", () => { Map3DView.Stop(); _show3d = false; _three.Close(); ShowMap(); });
            _three.Open(_vm!);
            return;
        }
        for (int i = 0; i < Radius.Length; i++)
        {
            var at = i;
            var b = Ui.Btn($"{Radius[i] * 2:N0}", () => { _size = at; ShowMap(); }, i == _size);
            if (i != _size) b.Classes.Add("flat");
            ToolTip.SetTip(b, $"Show {Radius[i] * 2:N0} blocks around the spawn point");
            _sizes.Children.Add(b);
        }
        var draw = _redraw = Look.Small("undo", "Draw the map again", () => _ = Draw(fresh: true));
        draw.IsEnabled = !_drawing;
        _sizes.Children.Add(draw);
        var three = Ui.Btn("3D", () => { _show3d = true; ShowMap(); });
        three.Classes.Add("flat");
        ToolTip.SetTip(three, "A 3D map you can fly around, made by BlueMap");
        _sizes.Children.Add(three);
        if (Maps.TryGetValue(MapKey, out var m)) { _map.Source = m.Map; _mapText.Text = m.Text; }
        else if (!_drawing) { _map.Source = null; _ = Draw(fresh: false); }
    }

    /// <summary>Draws from the files on disk. Fresh asks a running server to save its newest land first.</summary>
    async Task Draw(bool fresh)
    {
        if (_drawing) return;
        _drawing = true;
        var (vm, key, radius) = (_vm!, MapKey, Radius[_size]);
        _mapText.Text = "Drawing the map...";
        try
        {
            if (fresh && vm.IsRunning)
            {
                vm.Process.Send("save-all flush", echo: false); // chunks only reach the disk on save
                await Task.Delay(3000);
            }
            var world = Content_.WorldDir(vm.Entry);
            var (x, z, r) = await Task.Run(() => { var (sx, sz) = WorldMap.Spawn(world); return (sx, sz, WorldMap.Render(world, radius, sx, sz)); });
            if (r.Chunks == 0)
            {
                _mapText.Text = r.Regions == 0 ? "The map shows here once the world has been saved. Minecraft does that every 5 minutes and when the server stops."
                    : $"Found {r.Regions} region file(s) but couldn't draw them" + (r.Skipped != "" ? $": {r.Skipped}." : ". Try a bigger size.");
                return;
            }
            var bmp = Picture(r);
            Maps[key] = (bmp, $"The Overworld around spawn ({x}, {z}) at {DateTime.Now:t}. North is up." + (r.Skipped != "" ? $" Skipped: {r.Skipped}." : ""));
        }
        catch (Exception ex) { _mapText.Text = $"Couldn't draw the map: {ex.Message}"; return; }
        finally { _drawing = false; if (_redraw != null) _redraw.IsEnabled = true; }
        if (_vm != null) ShowMap(); // also draws the size or server picked meanwhile
    }

    public static WriteableBitmap Picture(WorldMap.Result r)
    {
        var bmp = new WriteableBitmap(new PixelSize(r.Size, r.Size), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
        using var fb = bmp.Lock();
        for (int y = 0; y < r.Size; y++)
            System.Runtime.InteropServices.Marshal.Copy((int[])(object)r.Pixels, y * r.Size, fb.Address + y * fb.RowBytes, r.Size);
        return bmp;
    }
}
