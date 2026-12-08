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

    public void Error(string msg) { Status.Text = msg; Status.Foreground = Brushes.Salmon; }
    public void Reset() { Status.Foreground = null; Status.ClearValue(TextBlock.ForegroundProperty); }
}

static class Win
{
    public static Window Make(string title, int width, Control content) => new()
    {
        Title = title, Width = width, Height = 640, MinHeight = 400,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Content = new Border { Padding = new Thickness(20), Child = content },
    };

    public static string Downloads(long n) => n >= 1_000_000 ? $"{n / 1_000_000.0:0.#}M" : n >= 1000 ? $"{n / 1000.0:0.#}k" : n.ToString();

    public static Border Card(Control child) => new()
    {
        Child = child, Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(6),
        Background = new SolidColorBrush(Color.Parse("#22FFFFFF")), Margin = new Thickness(0, 0, 0, 6),
    };
}

/// <summary>Search Modrinth for mods that fit this server and install them with their dependencies.</summary>
public class ModBrowser
{
    public static async Task Show(Window owner, ServerEntry e)
    {
        var loader = Modrinth.Loader(e.Type)!;
        var dir = Content.ModsDir(e);
        var query = new TextBox { Watermark = "Search mods, e.g. lithium, chunky, voice chat" };
        var results = new StackPanel();
        var progress = new ProgressArea();
        HashSet<string>? installed = null;

        async Task Search()
        {
            progress.Reset();
            progress.Status.Text = "Searching...";
            try
            {
                var hits = await Modrinth.Search(query.Text ?? "", "mod", loader, e.McVersion);
                results.Children.Clear();
                foreach (var h in hits) results.Children.Add(Row(h));
                progress.Status.Text = hits.Count == 0 ? $"No server mods found for {e.Type} {e.McVersion}." : $"Showing mods for {e.Type} {e.McVersion}.";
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
            var text = new StackPanel { Children =
            {
                new TextBlock { Text = h.Title, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = $"by {h.Author} · {Win.Downloads(h.Downloads)} downloads" + (h.ServerSide == "optional" ? " · optional on servers" : ""), FontSize = 11, Opacity = 0.6 },
                new TextBlock { Text = h.Description, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 },
            } };
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            g.Children.Add(text);
            Grid.SetColumn(btn, 1); g.Children.Add(btn);
            return Win.Card(g);
        }

        query.KeyDown += (_, k) => { if (k.Key == Avalonia.Input.Key.Enter) _ = Search(); };
        var top = new StackPanel { Spacing = 8, Children =
        {
            new TextBlock { Text = "Add mods from Modrinth", Classes = { "h1" } },
            new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { query, Pad(Ui.Btn("Search", () => _ = Search(), true)) } },
            progress,
        } };
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        top.Margin = new Thickness(0, 0, 0, 10);
        dock.Children.Add(top);
        dock.Children.Add(new ScrollViewer { Content = results });
        var win = Win.Make("Browse mods", 720, dock);
        win.Opened += (_, _) => _ = Search();
        await win.ShowDialog(owner);
    }

    static Control Pad(Button b) { Grid.SetColumn(b, 1); b.Margin = new Thickness(8, 0, 0, 0); return b; }
}

/// <summary>Creates a new server from a Modrinth or CurseForge modpack, or a .mrpack file.</summary>
public class ModpackWindow
{
    public static async Task<ServerEntry?> Show(Window owner)
    {
        ServerEntry? result = null;
        var source = new ComboBox { ItemsSource = new[] { "Modrinth", "CurseForge", ".mrpack file on this PC" }, SelectedIndex = 0, Width = 220 };
        var query = new TextBox { Watermark = "Search modpacks" };
        var keyBox = new TextBox { Watermark = "CurseForge API key (from console.curseforge.com)", Text = Modpacks.CurseForgeKey, PasswordChar = '•' };
        var keyRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), IsVisible = false };
        var results = new StackPanel();
        var versions = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Pick a modpack above" };
        var nameBox = new TextBox { Text = "Modpack Server" };
        var eula = new CheckBox { Content = "I accept the Minecraft EULA (aka.ms/MinecraftEULA)" };
        var progress = new ProgressArea();
        var installBtn = new Button { Content = "Install modpack", IsEnabled = false };
        installBtn.Classes.Add("accent");
        string? mrpackFile = null;
        ModHit? mrHit = null; CfHit? cfHit = null;
        bool busy = false;

        void Refresh() => installBtn.IsEnabled = !busy && eula.IsChecked == true && (mrpackFile != null || versions.SelectedItem != null);
        eula.IsCheckedChanged += (_, _) => Refresh();
        versions.SelectionChanged += (_, _) => Refresh();

        async Task Pick(string title, Func<Task<System.Collections.IEnumerable>> load)
        {
            nameBox.Text = title;
            versions.ItemsSource = null;
            versions.PlaceholderText = "Loading versions...";
            try { versions.ItemsSource = await load(); versions.SelectedIndex = 0; versions.PlaceholderText = ""; }
            catch (Exception ex) { progress.Error($"Couldn't load versions: {ex.Message}"); }
            Refresh();
        }

        Control Row(string title, string sub, string desc, Func<Task> onPick)
        {
            var b = new Button { Content = "Choose", VerticalAlignment = VerticalAlignment.Center };
            b.Click += (_, _) => _ = onPick();
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            g.Children.Add(new StackPanel { Children =
            {
                new TextBlock { Text = title, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = sub, FontSize = 11, Opacity = 0.6 },
                new TextBlock { Text = desc, TextWrapping = TextWrapping.Wrap, Opacity = 0.85, MaxLines = 2 },
            } });
            Grid.SetColumn(b, 1); g.Children.Add(b);
            return Win.Card(g);
        }

        async Task Search()
        {
            progress.Reset();
            results.Children.Clear();
            progress.Status.Text = "Searching...";
            try
            {
                if (source.SelectedIndex == 0)
                {
                    // Only Fabric and NeoForge packs can be run.
                    var hits = (await Modrinth.Search(query.Text ?? "", "modpack", "fabric", null, 15))
                        .Concat(await Modrinth.Search(query.Text ?? "", "modpack", "neoforge", null, 15))
                        .DistinctBy(h => h.Id).OrderByDescending(h => h.Downloads);
                    foreach (var h in hits)
                        results.Children.Add(Row(h.Title, $"by {h.Author} · {Win.Downloads(h.Downloads)} downloads", h.Description, () =>
                        { mrHit = h; cfHit = null; mrpackFile = null; return Pick(h.Title, async () => await Modrinth.Versions(h.Id, null, null)); }));
                }
                else
                {
                    Modpacks.CurseForgeKey = keyBox.Text ?? "";
                    foreach (var h in await Modpacks.CfSearch(query.Text ?? ""))
                        results.Children.Add(Row(h.Name, $"{Win.Downloads(h.Downloads)} downloads", h.Summary, () =>
                        { cfHit = h; mrHit = null; mrpackFile = null; return Pick(h.Name, async () => await Modpacks.CfFiles(h.Id)); }));
                }
                progress.Status.Text = results.Children.Count == 0 ? "Nothing found." : "Choose a modpack, then a version below.";
            }
            catch (Exception ex) { progress.Error($"Search failed: {ex.Message}"); }
        }

        Window win = null!;
        async Task Browse()
        {
            var files = await win.StorageProvider.OpenFilePickerAsync(new()
            { Title = "Choose a .mrpack file", FileTypeFilter = [new("Modrinth modpack") { Patterns = ["*.mrpack"] }] });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } p) return;
            try
            {
                var (name, ver) = Modpacks.ReadMrpack(p, new ServerEntry());
                mrpackFile = p; mrHit = null; cfHit = null;
                nameBox.Text = name;
                progress.Reset();
                progress.Status.Text = $"{name} {ver} is ready to install.";
            }
            catch (Exception ex) { progress.Error(ex.Message); }
            Refresh();
        }

        async Task Install()
        {
            busy = true; Refresh();
            progress.Reset();
            var name = string.Concat((nameBox.Text ?? "Modpack").Trim().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var folder = Path.Combine(AppPaths.ServersDir, name);
            for (int i = 2; Directory.Exists(folder); i++) folder = Path.Combine(AppPaths.ServersDir, $"{name} ({i})");
            var e = new ServerEntry { Name = (nameBox.Text ?? "Modpack").Trim(), Folder = folder, MemoryMb = Math.Min(6144, ServerViewModel.MaxMemoryMb) };
            var manual = new List<string>();
            try
            {
                if (mrpackFile != null) await Modpacks.InstallMrpack(mrpackFile, e, progress.StatusP, progress.PctP, progress.Log);
                else if (versions.SelectedItem is ModVersion mv)
                {
                    var tmp = Path.Combine(Path.GetTempPath(), Modrinth.SafeName(mv.PrimaryFile.Filename));
                    progress.Status.Text = "Downloading modpack...";
                    await Http.Download(mv.PrimaryFile.Url, tmp, progress.PctP, mv.PrimaryFile.Sha1);
                    try { await Modpacks.InstallMrpack(tmp, e, progress.StatusP, progress.PctP, progress.Log); }
                    finally { File.Delete(tmp); }
                }
                else if (versions.SelectedItem is CfFile cf && cfHit != null)
                    manual = await Modpacks.InstallCurseForge(cfHit.Id, cf.Id, e, progress.StatusP, progress.PctP, progress.Log);

                await JavaManager.EnsureJava(e.JavaMajor, progress.StatusP, progress.PctP);
                Installers.AcceptEula(folder);
                if (manual.Count > 0)
                    await Dialogs.Message(win, "A few mods need downloading by hand",
                        $"The authors of these mods don't allow other apps to download them. Get them from CurseForge and put them in the server's mods folder:\n\n{string.Join("\n", manual)}");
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
        var searchRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        searchRow.Children.Add(query);
        Grid.SetColumn(searchBtn, 1); searchBtn.Margin = new Thickness(8, 0, 0, 0); searchRow.Children.Add(searchBtn);
        keyRow.Children.Add(keyBox);
        var keyLink = new HyperlinkButton { Content = "Get a key", NavigateUri = new Uri("https://console.curseforge.com/") };
        Grid.SetColumn(keyLink, 1); keyRow.Children.Add(keyLink);
        browseBtn.IsVisible = false;
        source.SelectionChanged += (_, _) =>
        {
            keyRow.IsVisible = source.SelectedIndex == 1;
            searchRow.IsVisible = versions.IsVisible = source.SelectedIndex != 2;
            browseBtn.IsVisible = source.SelectedIndex == 2;
            results.Children.Clear();
            mrpackFile = null; Refresh();
        };
        query.KeyDown += (_, k) => { if (k.Key == Avalonia.Input.Key.Enter) _ = Search(); };
        installBtn.Click += (_, _) => _ = Install();

        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 10), Children =
        {
            new TextBlock { Text = "Install a modpack", Classes = { "h1" } },
            Ui.Row(source, browseBtn), keyRow, searchRow,
        } };
        var bottom = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 0, 0), Children =
        {
            Labeled("Version", versions), Labeled("Server name", nameBox), eula, progress,
            new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
                Children = { Ui.Btn("Cancel", () => { if (!busy) win.Close(); }), installBtn } },
        } };
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(top); dock.Children.Add(bottom);
        dock.Children.Add(new ScrollViewer { Content = results });
        win = Win.Make("Install modpack", 720, dock);
        win.Height = 760;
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
        var mc = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Loading..." };
        var loader = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = e.Type is ServerType.Fabric or ServerType.NeoForge };
        var checksPanel = new StackPanel();
        var disable = new CheckBox { Content = "Turn off mods that won't work (you can turn them back on in the Mods tab)", IsChecked = true };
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
            progress.Status.Text = "Checking your mods...";
            try
            {
                checks = await Updater.CheckMods(e, v);
                foreach (var c in checks)
                    checksPanel.Children.Add(Win.Card(new StackPanel { Children =
                    {
                        new TextBlock { Text = (c.Works ? "✓ " : "✗ ") + c.Mod.Name, FontWeight = FontWeight.SemiBold, Foreground = c.Works ? null : Brushes.Salmon },
                        new TextBlock { Text = c.Status, Opacity = 0.75, TextWrapping = TextWrapping.Wrap },
                    } }));
                var broken = checks.Count(c => !c.Works);
                progress.Status.Text = checks.Count == 0 ? "No mods to check." : broken == 0 ? "All your mods work with this version." : $"{broken} mod(s) won't work with {v}.";
                updateBtn.IsEnabled = true;
            }
            catch (Exception ex) { progress.Error($"Couldn't check mods: {ex.Message}"); }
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
