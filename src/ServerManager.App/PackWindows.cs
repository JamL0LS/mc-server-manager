using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>Status line, progress bar and log shared by the install windows.</summary>
class ProgressArea : StackPanel
{
    public readonly TextBlock Status = new() { TextWrapping = TextWrapping.Wrap };
    public readonly ProgressBar Bar = new() { Minimum = 0, Maximum = 1, IsVisible = false };
    readonly TextBox _log = new() { Height = 110, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, IsVisible = false, Classes = { "console" } };

    public ProgressArea()
    {
        Spacing = 6;
        Children.Add(Status); Children.Add(Bar); Children.Add(_log);
    }

    public IProgress<string> StatusP => new Progress<string>(t => Status.Text = t);
    public IProgress<double> PctP => new Progress<double>(p => { Bar.IsVisible = true; Bar.IsIndeterminate = p < 0; if (p >= 0) Bar.Value = p; });

    public void Log(string line) => Dispatcher.UIThread.Post(() =>
    {
        _log.IsVisible = true;
        _log.Text += line + "\n";
        _log.CaretIndex = _log.Text.Length;
    });

    public void Error(string msg) { Status.Text = msg; Status.Paint(TextBlock.ForegroundProperty, "Bad"); }
    public void Reset() { Status.Foreground = null; Status.ClearValue(TextBlock.ForegroundProperty); }
}

static class Win
{
    public static Window Make(string title, int width, Control content)
    {
        var w = new Window
        {
            Title = title, Width = width, Height = 640, MinHeight = 400,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new Border { Padding = new Thickness(20), Child = content },
        };
        Biome.Current.Dress(w);
        return w;
    }

    /// <summary>A small window, as tall as what's in it.</summary>
    public static Window Small(string title, Control content, int width = 480)
    {
        var w = Make(title, width, content);
        (w.Height, w.MinHeight, w.SizeToContent, w.CanResize) = (double.NaN, 0, SizeToContent.Height, false);
        return w;
    }

    public static StackPanel Buttons(params Control[] buttons)
    {
        var p = Ui.Row(buttons);
        (p.HorizontalAlignment, p.Spacing) = (HorizontalAlignment.Right, 8);
        return p;
    }

    public static string Downloads(long n) => n >= 1_000_000 ? $"{n / 1_000_000.0:0.#}M" : n >= 1000 ? $"{n / 1000.0:0.#}k" : n.ToString();

    public static Border Card(Control child) => new Border
    {
        Child = child, Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(6),
        Margin = new Thickness(0, 0, 0, 6),
    }.Paint(Border.BackgroundProperty, "Card");
}

/// <summary>Search Modrinth for mods that fit this server and install them with their dependencies.</summary>
public class ModBrowser
{
    public static async Task Show(Window owner, ServerEntry e, bool plugins = false)
    {
        var loader = plugins ? "paper" : Modrinth.Loader(e.Type)!;
        var dir = plugins ? Content.PluginsDir(e) : Content.ModsDir(e);
        var (what, type) = plugins ? ("plugin", "Paper") : ("mod", e.Type.ToString());
        var query = new TextBox { Watermark = plugins ? "Search plugins, e.g. essentials, coreprotect, chunky" : "Search mods, e.g. lithium, chunky, voice chat" };
        var results = new StackPanel();
        var progress = new ProgressArea();
        HashSet<string>? installed = null;

        async Task Search()
        {
            progress.Reset();
            progress.Status.Text = "Searching...";
            try
            {
                var hits = await Modrinth.Search(query.Text ?? "", what, loader, e.McVersion);
                results.Children.Clear();
                foreach (var h in hits) results.Children.Add(Row(h));
                progress.Status.Text = hits.Count == 0 ? $"No server {what}s found for {type} {e.McVersion}." : $"Showing {what}s for {type} {e.McVersion}.";
            }
            catch (Exception ex) { progress.Error($"Search failed: {ex.Message}"); }
        }

        Control Row(ModHit h)
        {
            var btn = new Button { Content = "Install", VerticalAlignment = VerticalAlignment.Center };
            btn.Classes.Add("accent");
            btn.Click += async (_, _) =>
            {
                btn.IsEnabled = false;
                progress.Reset();
                try
                {
                    installed ??= await Modrinth.InstalledProjects(dir);
                    var added = await Modrinth.InstallWithDeps(dir, h.Id, loader, e.McVersion, installed, progress.Log);
                    progress.Status.Text = added.Count == 0 ? $"{h.Title} is already installed." : $"Installed {string.Join(", ", added)}. Restart the server to load it.";
                    btn.Content = "Installed";
                }
                catch (Exception ex) { progress.Error($"Couldn't install {h.Title}: {ex.Message}"); btn.IsEnabled = true; }
            };
            return new ProjectCard(h, btn);
        }

        query.KeyDown += (_, k) => { if (k.Key == Avalonia.Input.Key.Enter) _ = Search(); };
        var top = new StackPanel { Spacing = 8, Children =
        {
            new TextBlock { Text = $"Add {what}s from Modrinth", Classes = { "h1" } },
            new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { query, Pad(Ui.Btn("Search", () => _ = Search(), true)) } },
            progress,
        } };
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        top.Margin = new Thickness(0, 0, 0, 10);
        dock.Children.Add(top);
        dock.Children.Add(new ScrollViewer { Content = results });
        var win = Win.Make($"Browse {what}s", 720, dock);
        win.Opened += (_, _) => _ = Search();
        await win.ShowDialog(owner);
    }

    static Control Pad(Button b) { Grid.SetColumn(b, 1); b.Margin = new Thickness(8, 0, 0, 0); return b; }
}

/// <summary>Creates a new server from a Modrinth modpack, a .mrpack file or a CurseForge server pack zip.</summary>
public class ModpackWindow
{
    public static async Task<ServerEntry?> Show(Window owner)
    {
        ServerEntry? result = null;
        var source = new ComboBox { ItemsSource = new[] { "Modrinth", "CurseForge server pack (.zip)", ".mrpack file on this PC" }, SelectedIndex = 0, Width = 260 };
        var query = new TextBox { Watermark = "Search modpacks" };
        var results = new StackPanel();
        var versions = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Choose a modpack above" };
        var nameBox = new TextBox { Text = "Modpack Server" };
        var eula = new CheckBox { Content = "I accept the Minecraft EULA (aka.ms/MinecraftEULA)" };
        var progress = new ProgressArea();
        var installBtn = new Button { Content = "Install modpack", IsEnabled = false };
        installBtn.Classes.Add("accent");
        // Server pack zip details (editable, since packs don't always say)
        var packType = new ComboBox { ItemsSource = new[] { "Fabric", "NeoForge" }, Width = 130 };
        var packMc = new TextBox { Watermark = "Minecraft version", Width = 150 };
        var packLoader = new TextBox { Watermark = "Loader version", Width = 150 };
        var packRow = new StackPanel { Spacing = 6, IsVisible = false };
        string? file = null; // chosen .mrpack or server pack zip
        bool busy = false;

        bool ZipReady() => packType.SelectedIndex >= 0 && !string.IsNullOrWhiteSpace(packMc.Text) && !string.IsNullOrWhiteSpace(packLoader.Text);
        void Refresh() => installBtn.IsEnabled = !busy && eula.IsChecked == true && source.SelectedIndex switch
        {
            0 => versions.SelectedItem != null,
            1 => file != null && ZipReady(),
            _ => file != null,
        };
        eula.IsCheckedChanged += (_, _) => Refresh();
        versions.SelectionChanged += (_, _) => Refresh();
        packType.SelectionChanged += (_, _) => Refresh();
        packMc.TextChanged += (_, _) => Refresh();
        packLoader.TextChanged += (_, _) => Refresh();

        async Task Search()
        {
            progress.Reset();
            results.Children.Clear();
            progress.Status.Text = "Searching...";
            try
            {
                // Only Fabric and NeoForge packs can be run.
                var hits = (await Modrinth.Search(query.Text ?? "", "modpack", "fabric", null, 15))
                    .Concat(await Modrinth.Search(query.Text ?? "", "modpack", "neoforge", null, 15))
                    .DistinctBy(h => h.Id).OrderByDescending(h => h.Downloads);
                foreach (var h in hits)
                {
                    var choose = new Button { Content = "Choose" };
                    choose.Click += async (_, _) =>
                    {
                        nameBox.Text = h.Title;
                        versions.ItemsSource = null;
                        versions.PlaceholderText = "Loading versions...";
                        try { versions.ItemsSource = await Modrinth.Versions(h.Id, null, null); versions.SelectedIndex = 0; versions.PlaceholderText = ""; }
                        catch (Exception ex) { progress.Error($"Couldn't load versions: {ex.Message}"); }
                        progress.Status.Text = $"Selected {h.Title}. Pick a version below.";
                        Refresh();
                    };
                    results.Children.Add(new ProjectCard(h, choose));
                }
                progress.Status.Text = results.Children.Count == 0 ? "Nothing found." : "Click a modpack for details, then Choose.";
            }
            catch (Exception ex) { progress.Error($"Search failed: {ex.Message}"); }
        }

        Window win = null!;
        async Task Browse()
        {
            var zip = source.SelectedIndex == 1;
            var files = await win.StorageProvider.OpenFilePickerAsync(new()
            {
                Title = zip ? "Choose the CurseForge server pack .zip" : "Choose a .mrpack file",
                FileTypeFilter = [zip ? new("Server pack") { Patterns = ["*.zip"] } : new("Modrinth modpack") { Patterns = ["*.mrpack"] }],
            });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } p) return;
            progress.Reset();
            try
            {
                if (zip)
                {
                    var g = Modpacks.GuessServerPack(p);
                    packType.SelectedIndex = g.Type switch { ServerType.Fabric => 0, ServerType.NeoForge => 1, _ => -1 };
                    packMc.Text = g.Mc; packLoader.Text = g.Loader;
                    packRow.IsVisible = true;
                    nameBox.Text = Path.GetFileNameWithoutExtension(p);
                    progress.Status.Text = g.Note != "" ? g.Note : "Found the pack's loader and versions. Check them, then install.";
                }
                else
                {
                    var (name, ver) = Modpacks.ReadMrpack(p, new ServerEntry());
                    nameBox.Text = name;
                    progress.Status.Text = $"{name} {ver} is ready to install.";
                }
                file = p;
            }
            catch (Exception ex) { progress.Error(ex.Message); file = null; }
            Refresh();
        }

        async Task Install()
        {
            busy = true; Refresh();
            progress.Reset();
            var name = AppPaths.SafeName(nameBox.Text ?? "", "Modpack");
            var folder = Path.Combine(AppPaths.ServersDir, name);
            for (int i = 2; Directory.Exists(folder); i++) folder = Path.Combine(AppPaths.ServersDir, $"{name} ({i})");
            var e = new ServerEntry { Name = (nameBox.Text ?? "Modpack").Trim(), Folder = folder, MemoryMb = Math.Min(6144, ServerViewModel.MaxMemoryMb) };
            try
            {
                if (source.SelectedIndex == 1 && file != null)
                {
                    e.Type = packType.SelectedIndex == 0 ? ServerType.Fabric : ServerType.NeoForge;
                    e.McVersion = packMc.Text!.Trim(); e.LoaderVersion = packLoader.Text!.Trim();
                    await Modpacks.InstallServerPack(file, e, progress.StatusP, progress.PctP, progress.Log);
                }
                else if (source.SelectedIndex == 2 && file != null) await Modpacks.InstallMrpack(file, e, progress.StatusP, progress.PctP, progress.Log);
                else if (versions.SelectedItem is ModVersion mv)
                {
                    var tmp = Path.Combine(Path.GetTempPath(), Modrinth.SafeName(mv.PrimaryFile.Filename));
                    progress.Status.Text = "Downloading modpack...";
                    await Http.Download(mv.PrimaryFile.Url, tmp, progress.PctP, mv.PrimaryFile.Sha1);
                    try { await Modpacks.InstallMrpack(tmp, e, progress.StatusP, progress.PctP, progress.Log); }
                    finally { File.Delete(tmp); }
                }
                await JavaManager.EnsureJava(e.JavaMajor, progress.StatusP, progress.PctP);
                Installers.AcceptEula(folder);
                result = e;
                busy = false;
                win.Close();
            }
            catch (Exception ex)
            {
                progress.Error($"Install failed: {ex.Message}");
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (IOException) { } // our own new folder
                busy = false; Refresh();
            }
        }

        var searchBtn = Ui.Btn("Search", () => _ = Search(), true);
        var browseBtn = Ui.Btn("Choose file...", () => _ = Browse(), true);
        browseBtn.IsVisible = false;
        var searchRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        searchRow.Children.Add(query);
        Grid.SetColumn(searchBtn, 1); searchBtn.Margin = new Thickness(8, 0, 0, 0); searchRow.Children.Add(searchBtn);
        var zipHelp = Ui.Muted("On the pack's CurseForge page, open Files, click the version you want, and download its Server Pack (a separate download from the main file). Then choose that .zip here.");
        zipHelp.IsVisible = false;
        packRow.Children.Add(Ui.Row(new TextBlock { Text = "Loader", VerticalAlignment = VerticalAlignment.Center }, packType, packMc, packLoader));
        var versionRow = Labeled("Version", versions);
        source.SelectionChanged += (_, _) =>
        {
            var i = source.SelectedIndex;
            searchRow.IsVisible = versionRow.IsVisible = i == 0;
            browseBtn.IsVisible = i != 0;
            zipHelp.IsVisible = i == 1;
            packRow.IsVisible = false;
            results.Children.Clear();
            file = null;
            progress.Reset(); progress.Status.Text = "";
            if (i == 0) _ = Search();
            Refresh();
        };
        query.KeyDown += (_, k) => { if (k.Key == Avalonia.Input.Key.Enter) _ = Search(); };
        installBtn.Click += (_, _) => _ = Install();

        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 10), Children =
        {
            new TextBlock { Text = "Install a modpack", Classes = { "h1" } },
            Ui.Row(source, browseBtn), zipHelp, searchRow, packRow,
        } };
        var bottom = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 0, 0), Children =
        {
            versionRow, Labeled("Server name", nameBox), eula, progress,
            new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
                Children = { Ui.Btn("Cancel", () => { if (!busy) win.Close(); }), installBtn } },
        } };
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(top); dock.Children.Add(bottom);
        dock.Children.Add(new ScrollViewer { Content = results });
        win = Win.Make("Install modpack", 820, dock);
        win.Height = 820;
        win.Opened += (_, _) => _ = Search(); // show popular packs straight away
        win.Closing += (_, c) => { if (busy) c.Cancel = true; };
        await win.ShowDialog(owner);
        return result;
    }

    static Control Labeled(string label, Control c)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("120,*") };
        g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(c, 1); g.Children.Add(c);
        return g;
    }
}

/// <summary>Moves a server to another Minecraft version, checking mods first.</summary>
public class UpdateWindow
{
    public static async Task<bool> Show(Window owner, ServerEntry e)
    {
        bool done = false, busy = false;
        var what = e.Type == ServerType.Paper ? "plugin" : "mod";
        var mc = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Loading..." };
        var loader = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = e.Type is ServerType.Fabric or ServerType.NeoForge };
        var checksPanel = new StackPanel();
        var disable = new CheckBox { Content = $"Turn off {what}s that won't work (you can turn them back on in the {(what == "mod" ? "Mods" : "Plugins")} tab)", IsChecked = true };
        var progress = new ProgressArea();
        var updateBtn = new Button { Content = "Back up and update", IsEnabled = false };
        updateBtn.Classes.Add("accent");
        List<ModCheck>? checks = null;
        Window win = null!;

        async Task Check()
        {
            checks = null; updateBtn.IsEnabled = false; checksPanel.Children.Clear();
            if (mc.SelectedItem is not string v) return;
            if (loader.IsVisible)
            {
                loader.ItemsSource = null;
                try { var l = await Installers.LoaderVersions(e.Type, v, false); loader.ItemsSource = l; loader.SelectedIndex = l.Count > 0 ? 0 : -1; }
                catch (Exception ex) { progress.Error(ex.Message); return; }
                if (loader.SelectedItem == null) { progress.Error($"{e.Type} isn't available for {v} yet."); return; }
            }
            progress.Reset();
            progress.Status.Text = $"Checking your {what}s...";
            try
            {
                checks = await Updater.CheckMods(e, v);
                foreach (var c in checks)
                    checksPanel.Children.Add(Win.Card(new StackPanel { Children =
                    {
                        new TextBlock { Text = (c.Works ? "✓ " : "✗ ") + c.Mod.Name }.Paint(TextBlock.ForegroundProperty, c.Works ? "Ink" : "Bad"),
                        new TextBlock { Text = c.Status, Opacity = 0.75, TextWrapping = TextWrapping.Wrap },
                    } }));
                var broken = checks.Count(c => !c.Works);
                progress.Status.Text = checks.Count == 0 ? $"No {what}s to check." : broken == 0 ? $"All your {what}s work with this version." : $"{broken} {what}(s) won't work with {v}.";
                updateBtn.IsEnabled = true;
            }
            catch (Exception ex) { progress.Error($"Couldn't check {what}s: {ex.Message}"); }
        }

        mc.SelectionChanged += (_, _) => _ = Check();
        updateBtn.Click += async (_, _) =>
        {
            if (checks == null || mc.SelectedItem is not string v) return;
            busy = true; updateBtn.IsEnabled = false;
            try
            {
                await Updater.Update(e, v, loader.SelectedItem as string ?? e.LoaderVersion, checks, disable.IsChecked == true, progress.StatusP, progress.PctP, progress.Log);
                await JavaManager.EnsureJava(e.JavaMajor, progress.StatusP, progress.PctP);
                done = true; busy = false;
                win.Close();
            }
            catch (Exception ex) { progress.Error($"Update failed: {ex.Message} Your backup is in the server's backups folder."); busy = false; updateBtn.IsEnabled = true; }
        };

        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 10), Children =
        {
            new TextBlock { Text = "Change Minecraft version", Classes = { "h1" } },
            Ui.Muted($"Currently {e.Summary}. A full backup is made first, in the server's backups folder. Going to an older version can break worlds."),
            mc, loader,
        } };
        var bottom = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 0, 0), Children =
        {
            disable, progress,
            new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
                Children = { Ui.Btn("Cancel", () => { if (!busy) win.Close(); }), updateBtn } },
        } };
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(top); dock.Children.Add(bottom);
        dock.Children.Add(new ScrollViewer { Content = checksPanel });
        win = Win.Make("Change version", 620, dock);
        win.Closing += (_, c) => { if (busy) c.Cancel = true; };
        win.Opened += async (_, _) =>
        {
            try { var list = await Installers.GameVersions(e.Type, false); mc.ItemsSource = list; mc.PlaceholderText = "Pick a version"; }
            catch (Exception ex) { progress.Error($"Couldn't load versions: {ex.Message}"); }
        };
        await win.ShowDialog(owner);
        return done;
    }
}
