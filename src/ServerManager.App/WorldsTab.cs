using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using ServerManager.Core;
using Content_ = ServerManager.Core.Content;

namespace ServerManager.App;

/// <summary>Worlds: switch, zip import/export, reset Nether/End, backups and restore, map preview.</summary>
public class WorldsTab : UserControl, IServerTab
{
    ServerViewModel? _vm;
    readonly TextBlock _status = Ui.Muted("");

    public void Load(ServerViewModel vm)
    {
        _vm = vm;
        var e = vm.Entry;
        var stack = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 16, 16) };
        var stopped = vm.IsStopped;
        if (!stopped) stack.Children.Add(Ui.Muted("Stop the server to switch, import, reset or restore. Backups and exports work while it runs."));
        _status.Text = vm.BusyText;
        IsEnabled = vm.BusyText == "";
        (_status.Parent as Panel)?.Children.Remove(_status); // reused across reloads so messages survive them
        stack.Children.Add(_status);

        // Worlds
        stack.Children.Add(Ui.Heading("Worlds"));
        var current = Worlds.Current(e);
        var worlds = Worlds.List(e);
        if (worlds.Count == 0) stack.Children.Add(Ui.Muted($"No world yet. \"{current}\" is made the first time the server starts."));
        foreach (var w in worlds)
        {
            var isCurrent = string.Equals(w, current, StringComparison.OrdinalIgnoreCase);
            var name = new TextBlock { Text = isCurrent ? $"{w}  (in use)" : w, Width = 240, VerticalAlignment = VerticalAlignment.Center };
            var row = Ui.Row(name, Ui.Btn("Download as zip", () => _ = Export(w)));
            if (!isCurrent) row.Children.Insert(1, Btn("Use this world", () => { Worlds.Switch(e, w); Load(vm); }, stopped));
            stack.Children.Add(row);
        }
        var newName = new TextBox { Watermark = "New world name", Width = 240 };
        stack.Children.Add(Ui.Row(newName, Btn("Make a new world", () =>
        {
            var n = (newName.Text ?? "").Trim();
            if (n == "" || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { _status.Text = "Type a folder name without \\ / : * ? \" < > |"; return; }
            Worlds.Switch(e, n);
            Load(vm);
            _status.Text = $"\"{n}\" will be generated when the server next starts. Set the seed and world type in Settings first if you want.";
        }, stopped), Btn("Upload a world zip", () => _ = Import(), stopped)));
        stack.Children.Add(Ui.Muted("Uploaded worlds can come from singleplayer (zip the folder in .minecraft/saves) or a map download."));

        // Dimensions
        stack.Children.Add(Ui.Heading("Reset the Nether or End"));
        stack.Children.Add(Ui.Muted("Deletes just that dimension so it generates fresh, keeping the Overworld. A zip of it goes into backups first."));
        stack.Children.Add(Ui.Row(
            Btn("Reset the Nether", () => _ = Reset("DIM-1", "Nether"), stopped && Worlds.DimensionDirs(e, "DIM-1").Count > 0),
            Btn("Reset the End", () => _ = Reset("DIM1", "End"), stopped && Worlds.DimensionDirs(e, "DIM1").Count > 0)));

        // Backups
        stack.Children.Add(Ui.Heading("Backups"));
        stack.Children.Add(Ui.Row(Ui.Btn("Back up now", () => _ = BackupNow(), true), Ui.Btn("Open backups folder", () => Ui.OpenFolder(Backups.Dir(e)))));
        var backups = BackupRestore.List(e);
        if (backups.Count == 0) stack.Children.Add(Ui.Muted("No backups yet."));
        foreach (var b in backups.Take(30))
            stack.Children.Add(Ui.Row(
                new TextBlock { Text = b.Name, Width = 330, VerticalAlignment = VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis },
                new TextBlock { Text = $"{b.Length / 1048576.0:0} MB", Width = 70, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 },
                Btn("Restore", () => _ = Restore(b), stopped && !b.Name.StartsWith("reset-")),
                Ui.Btn("Delete", () => _ = Delete(b))));

        // Map
        stack.Children.Add(Ui.Heading("Map"));
        stack.Children.Add(MapSection(e));

        Content = Ui.Scroll(this, stack);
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
        vm.BusyText = "⏳ " + doing;
        vm.Log(doing);
        _status.Text = doing;
        IsEnabled = false;
        string msg;
        try { msg = await work(); }
        catch (Exception ex) { msg = $"Failed: {ex.Message}"; }
        vm.BusyText = "";
        vm.Log(msg);
        if (_vm != vm) return; // user moved to another server; its page is already showing
        Load(vm);
        _status.Text = msg;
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
        await Run($"Resetting the {label}...", async () => !_vm!.IsStopped ? "Stop the server first." :
            await Worlds.ResetDimension(_vm!.Entry, dim) is { } zip ? $"The {label} was reset. Old copy: {Path.GetFileName(zip)}" : "Nothing to reset.");
    }

    Task BackupNow() => Run("Backing up...", async () =>
        $"Saved {Path.GetFileName(await _vm!.Backup("manual"))}.");

    async Task Restore(FileInfo b)
    {
        if (await Dialogs.Choose(Ui.Owner(this), "Restore this backup?",
                $"The server folder goes back to how it was in {b.Name}. A backup of how it is now is made first, so you can undo this.",
                "Restore", "Cancel") != 0) return;
        await Run("Restoring...", async () =>
        {
            var vm = _vm!;
            if (!vm.IsStopped) return "Stop the server first."; // the tab may have loaded before the server started
            await BackupRestore.Restore(vm.Entry, b.FullName, new Progress<string>(s => { _status.Text = s; vm.BusyText = "⏳ " + s; }), vm.BusyProgress());
            return $"Restored {b.Name}.";
        });
    }

    async Task Delete(FileInfo b)
    {
        if (await Dialogs.Choose(Ui.Owner(this), "Delete this backup?", $"{b.Name} is deleted for good.", "Delete", "Cancel") != 0) return;
        b.Delete();
        Load(_vm!);
    }

    Control MapSection(ServerEntry e)
    {
        var panel = new StackPanel { Spacing = 6 };
        var size = new ComboBox { ItemsSource = new[] { "512 blocks", "1,024 blocks", "2,048 blocks", "4,096 blocks" }, SelectedIndex = 1, Width = 140 };
        var info = Ui.Muted("Top-down view of the Overworld around 0, 0. North is up. Black is land nobody has explored yet.");
        var img = new Image { MaxWidth = 640, MaxHeight = 640, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Avalonia.Media.Stretch.Uniform };
        Avalonia.Media.RenderOptions.SetBitmapInterpolationMode(img, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
        var frame = new Border { Background = Avalonia.Media.Brushes.Black, HorizontalAlignment = HorizontalAlignment.Left, Child = img, IsVisible = false };
        Button? draw = null;
        draw = Ui.Btn("Draw map", async () =>
        {
            var radius = new[] { 256, 512, 1024, 2048 }[Math.Max(size.SelectedIndex, 0)];
            draw!.IsEnabled = false;
            info.Text = "Drawing...";
            try
            {
                if (_vm!.Process.State == ServerState.Running)
                {
                    info.Text = "Saving the world first...";
                    _vm.Process.Send("save-all flush", echo: false); // chunks only reach the disk on save
                    await Task.Delay(3000);
                    info.Text = "Drawing...";
                }
                var world = Content_.WorldDir(e);
                var r = await Task.Run(() => WorldMap.Render(world, radius));
                if (r.Chunks == 0)
                {
                    info.Text = r.Regions == 0
                        ? $"No map data in {WorldMap.RegionDir(world)} yet. Minecraft writes it when the world saves (every 5 minutes, or when the server stops)."
                        : $"Found {r.Regions} region file(s) but couldn't draw any chunks" + (r.Skipped != "" ? $": {r.Skipped}." : ". Try a bigger size.");
                    return;
                }
                var bmp = new Avalonia.Media.Imaging.WriteableBitmap(new PixelSize(r.Size, r.Size), new Vector(96, 96),
                    Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
                using (var fb = bmp.Lock())
                    for (int y = 0; y < r.Size; y++)
                        System.Runtime.InteropServices.Marshal.Copy((int[])(object)r.Pixels, y * r.Size, fb.Address + y * fb.RowBytes, r.Size);
                img.Source = bmp;
                frame.IsVisible = true;
                info.Text = $"{r.Chunks:N0} chunks, from {r.MinX:N0}, {r.MinZ:N0} to {-r.MinX:N0}, {-r.MinZ:N0}. North is up." +
                            (r.Skipped != "" ? $" Skipped: {r.Skipped}." : "");
            }
            catch (Exception ex) { info.Text = $"Couldn't draw the map: {ex.Message}"; }
            finally { draw!.IsEnabled = true; }
        }, true);
        panel.Children.Add(Ui.Row(size, draw));
        panel.Children.Add(info);
        panel.Children.Add(frame);
        return panel;
    }
}
