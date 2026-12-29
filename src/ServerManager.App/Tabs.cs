using Content_ = ServerManager.Core.Content;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>A tab that shows one server's files. Load is called when the server or tab changes.</summary>
public interface IServerTab
{
    void Load(ServerViewModel vm);
}

static class Ui
{
    public static TextBlock Muted(string text) => new() { Text = text, Opacity = 0.7, TextWrapping = TextWrapping.Wrap };
    /// <summary>Colours a control with one of its page's own colours (see Biome.Dress), e.g. "Card".</summary>
    public static T Paint<T>(this T c, AvaloniaProperty p, string color) where T : Control
    {
        c[!p] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(color);
        return c;
    }

    public static TextBlock Heading(string text) => new()
    { Text = text, FontSize = 16, Margin = new Thickness(0, 18, 0, 2) };

    public static Button Btn(string text, Action onClick, bool accent = false)
    {
        var b = new Button { Content = text };
        if (accent) b.Classes.Add("accent");
        b.Click += (_, _) => onClick();
        return b;
    }

    public static StackPanel Row(params Control[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    public static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public static Window Owner(Control c) => (Window)TopLevel.GetTopLevel(c)!;

    /// <summary>
    /// A page scroller that keeps the previous page's scroll position, so reloading after a click doesn't jump to the top.
    /// A long StackPanel page is shown through a virtualizing list, so rows off screen aren't laid out until you scroll to them.
    /// </summary>
    public static ScrollViewer Scroll(Control owner, Control content)
    {
        var old = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(owner).OfType<ScrollViewer>().FirstOrDefault(v => Equals(v.Tag, PageTag));
        if (content is StackPanel { Orientation: Orientation.Vertical } sp && sp.Children.Count > 40) // small pages are faster without it
        {
            var rows = sp.Children.ToList();
            sp.Children.Clear();
            var list = new ItemsControl
            {
                Margin = sp.Margin,
                ItemsPanel = new Avalonia.Controls.Templates.FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            };
            foreach (var r in rows)
            {
                r.Margin = new Thickness(r.Margin.Left, r.Margin.Top, r.Margin.Right, r.Margin.Bottom + sp.Spacing);
                list.Items.Add(r);
            }
            content = list;
        }
        // Cap the width so long rows stay readable on wide windows.
        var page = new Border { Child = content, HorizontalAlignment = HorizontalAlignment.Left };
        var sv = new ScrollViewer { Content = page, Tag = PageTag };
        sv.SizeChanged += (_, e) => page.Width = Math.Max(0, Math.Min(980, e.NewSize.Width - 18)); // fill the width, up to 980, leaving room for the scrollbar
        if (old is { Offset.Y: > 0 })
        {
            var offset = old.Offset;
            void Restore(object? s, EventArgs e)
            {
                if (sv.Extent.Height <= 0) return;
                sv.LayoutUpdated -= Restore;
                sv.Offset = offset;
            }
            sv.LayoutUpdated += Restore;
        }
        return sv;
    }

    /// <summary>Takes a reused control out of its old page (a panel, or a virtualized page list).</summary>
    public static void Detach(Control c)
    {
        if (c.Parent is Panel p) p.Children.Remove(c);
        else if (c.Parent is ItemsControl ic) ic.Items.Remove(c);
    }

    const string PageTag = "page";
}

/// <summary>Form for server.properties: friendly controls for common settings, text boxes for the rest.</summary>
public class SettingsTab : UserControl, IServerTab
{
    record Field(string Key, string Label, string Help, string[]? Choices = null, bool IsBool = false);

    static readonly (string Group, Field[] Fields)[] Known =
    [
        ("General", [
            new("motd", "Server description (MOTD)", "Shown under the server name in the multiplayer list."),
            new("max-players", "Max players", ""),
            new("gamemode", "Game mode", "", ["survival", "creative", "adventure", "spectator"]),
            new("force-gamemode", "Force game mode", "Put players back in the default game mode when they join.", IsBool: true),
            new("difficulty", "Difficulty", "", ["peaceful", "easy", "normal", "hard"]),
            new("hardcore", "Hardcore", "One life. Players are banned to spectator on death.", IsBool: true),
            new("pvp", "PvP", "Players can hurt each other.", IsBool: true),
        ]),
        ("Access", [
            new("online-mode", "Online mode", "Only allow real Minecraft accounts. Turn off only for LAN/offline play.", IsBool: true),
            new("white-list", "Whitelist", "Only players on the whitelist (Players tab) can join.", IsBool: true),
            new("enforce-whitelist", "Enforce whitelist", "Kick online players who aren't on the whitelist when it reloads.", IsBool: true),
            new("server-port", "Port", "Default is 25565."),
            new("spawn-protection", "Spawn protection radius", "Non-ops can't build this many blocks around spawn. 0 turns it off."),
            new("allow-flight", "Allow flight", "Stops players being kicked for flying (needed by some mods).", IsBool: true),
            new("enable-command-block", "Command blocks", "", IsBool: true),
        ]),
        ("World", [
            new("level-name", "World folder name", "Change to switch worlds. A new world is made if the folder doesn't exist."),
            new("level-seed", "Seed", "Only used when a new world is created."),
            new("level-type", "World type", "Only used when a new world is created.",
                ["minecraft:normal", "minecraft:flat", "minecraft:large_biomes", "minecraft:amplified", "minecraft:single_biome_surface"]),
            new("generate-structures", "Generate structures", "", IsBool: true),
            new("allow-nether", "Allow the Nether", "", IsBool: true),
            new("view-distance", "View distance (chunks)", "Lower this if the server lags."),
            new("simulation-distance", "Simulation distance (chunks)", "How far away mobs and crops keep working."),
        ]),
        ("Resource pack", [
            new("resource-pack", "Resource pack URL", "A direct download link to a .zip players get when they join."),
            new("resource-pack-sha1", "Resource pack SHA-1", "Optional checksum so players re-download when the pack changes."),
            new("require-resource-pack", "Require resource pack", "Players who decline it are kicked.", IsBool: true),
            new("resource-pack-prompt", "Resource pack message", "Shown when players are asked to download it."),
        ]),
    ];

    readonly Dictionary<string, Func<string>> _getters = [];
    ServerViewModel? _vm;
    TextBlock _status = Ui.Muted("");

    public void Load(ServerViewModel vm)
    {
        _vm = vm;
        _getters.Clear();
        _status = Ui.Muted(""); // a control can only sit in one panel, and Load rebuilds the panel
        var path = Path.Combine(vm.Folder, "server.properties");
        var values = PropertiesFile.Load(path).GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.Last().Value);

        var stack = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 16, 16) };
        stack.Children.Add(Ui.Row(Ui.Btn("Save settings", Save, true), Ui.Btn("Reload", () => Load(vm)), _status));
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.Text = vm.IsStopped ? "" : "Changes apply after you restart the server.";
        if (values.Count == 0)
            stack.Children.Add(Ui.Muted("This server hasn't made its settings file yet. Start it once to see every setting, or set these now and they'll be used on first start."));
        RunSection(stack, vm);
        if (vm.Entry.Type == ServerType.Calcite) CalciteSection(stack, vm, values.Count == 0);

        foreach (var (group, fields) in Known)
        {
            stack.Children.Add(Ui.Heading(group));
            foreach (var f in fields) stack.Children.Add(FieldRow(f, values.GetValueOrDefault(f.Key)));
        }

        var known = Known.SelectMany(g => g.Fields).Select(f => f.Key).ToHashSet();
        var others = values.Keys.Where(k => !known.Contains(k)).OrderBy(k => k).ToList();
        if (others.Count > 0)
        {
            stack.Children.Add(Ui.Heading("All other settings"));
            foreach (var k in others)
                stack.Children.Add(FieldRow(new Field(k, k, "", IsBool: values[k] is "true" or "false"), values[k]));
        }
        if (MainWindow.Open is { } w) stack.Children.Add(w.AppSection());
        Content = Ui.Scroll(this, stack);
    }

    /// <summary>How the app runs this server. These save as soon as they change.</summary>
    static void RunSection(StackPanel stack, ServerViewModel vm)
    {
        stack.Children.Add(Ui.Heading("Running this server"));
        static StackPanel Line(string label, params Control[] c) =>
            Ui.Row([new TextBlock { Text = label, Width = 230, VerticalAlignment = VerticalAlignment.Center }, .. c]);
        if (vm.UsesJava)
        {
            var memText = new TextBlock { Text = vm.MemoryText, VerticalAlignment = VerticalAlignment.Center };
            var mem = new Slider { Minimum = 512, Maximum = ServerViewModel.MaxMemoryMb, TickFrequency = 512, IsSnapToTickEnabled = true, Value = vm.MemoryMb, Width = 320 };
            mem.ValueChanged += (_, e) => { vm.MemoryMb = (int)e.NewValue; memText.Text = vm.MemoryText; };
            var java = new ComboBox { ItemsSource = ServerViewModel.JavaVersions, SelectedItem = vm.JavaMajor, Width = 100 };
            java.SelectionChanged += (_, _) => { if (java.SelectedItem is int v) vm.JavaMajor = v; };
            var args = new TextBox { Text = vm.ExtraJvmArgs, Watermark = "Optional, e.g. -XX:+UseG1GC", Width = 420 };
            args.TextChanged += (_, _) => vm.ExtraJvmArgs = args.Text ?? "";
            var hint = Ui.Muted(vm.JavaHint);
            hint.VerticalAlignment = VerticalAlignment.Center;
            stack.Children.Add(Line("Memory (RAM)", mem, memText));
            stack.Children.Add(Line("Java version", java, hint));
            stack.Children.Add(Line("Extra Java arguments", args));
        }
        var restart = new CheckBox { Content = "Restart automatically if the server crashes", IsChecked = vm.AutoRestart };
        restart.IsCheckedChanged += (_, _) => vm.AutoRestart = restart.IsChecked == true;
        stack.Children.Add(restart);
    }

    /// <summary>Everything Calcite's docs list beyond vanilla: eula.txt opt-ins, its startup options and its server window.</summary>
    void CalciteSection(StackPanel stack, ServerViewModel vm, bool noSettingsYet)
    {
        var e = vm.Entry;
        stack.Children.Add(Ui.Heading("Calcite"));
        stack.Children.Add(Ui.Muted("Calcite uses vanilla's settings (below) with the same defaults. It has no memory setting because it uses what it needs."));

        // eula.txt opt-ins
        var eula = Path.Combine(e.Folder, "eula.txt");
        var eulaVals = PropertiesFile.Load(eula).ToDictionary(kv => kv.Key, kv => kv.Value);
        CheckBox Opt(string key, string label)
        {
            var cb = new CheckBox { Content = label, IsChecked = eulaVals.GetValueOrDefault(key) == "true" };
            cb.IsCheckedChanged += (_, _) => PropertiesFile.Save(eula, new Dictionary<string, string> { [key] = cb.IsChecked == true ? "true" : "false" });
            return cb;
        }
        stack.Children.Add(Opt("calcite-usage-stats", "Send Calcite anonymous usage numbers"));
        stack.Children.Add(Opt("calcite-crash-reports", "Send Calcite anonymous crash reports"));
        stack.Children.Add(new HyperlinkButton { Content = "What these send (Calcite privacy page)", NavigateUri = new Uri("https://calcite.commonpowered.com/privacy.html"), Padding = new Thickness(0) });

        var window = new CheckBox { Content = "Also open Calcite's own server window when starting", IsChecked = e.ShowServerWindow };
        window.IsCheckedChanged += (_, _) => { e.ShowServerWindow = window.IsChecked == true; vm.SaveEntry(); };
        stack.Children.Add(window);

        // Startup options (command-line flags)
        string? Arg(string args, string flag)
        {
            var t = args.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            var i = t.IndexOf(flag);
            return i < 0 ? null : i + 1 < t.Count && !t[i + 1].StartsWith("--") ? t[i + 1] : "";
        }
        var safe = new CheckBox { Content = "Safe mode: load the world with only the vanilla datapack", IsChecked = Arg(e.ServerArgs, "--safeMode") != null };
        var demo = new CheckBox { Content = "Demo world", IsChecked = Arg(e.ServerArgs, "--demo") != null };
        var world = new TextBox { Text = Arg(e.ServerArgs, "--world") ?? "", Watermark = "(uses level-name below)", Width = 220 };
        var universe = new TextBox { Text = Arg(e.ServerArgs, "--universe") ?? "", Watermark = "(the server folder)", Width = 220 };
        var upgrade = new CheckBox { Content = "Upgrade every chunk of an old world before starting", IsChecked = Arg(e.NextStartArgs, "--forceUpgrade") != null };
        var cache = new CheckBox { Content = "…and rebuild cached data too", IsChecked = Arg(e.NextStartArgs, "--eraseCache") != null, Margin = new Thickness(24, 0, 0, 0) };
        var regions = new CheckBox { Content = "Rewrite every region file (can shrink the world on disk)", IsChecked = Arg(e.NextStartArgs, "--recreateRegionFiles") != null };
        var bonus = new CheckBox { Content = "Bonus chest at spawn (new worlds only)", IsChecked = Arg(e.NextStartArgs, "--bonusChest") != null };
        cache.IsEnabled = upgrade.IsChecked == true;

        void SaveArgs()
        {
            cache.IsEnabled = upgrade.IsChecked == true;
            if (upgrade.IsChecked != true) cache.IsChecked = false;
            var always = new List<string>();
            if (safe.IsChecked == true) always.Add("--safeMode");
            if (demo.IsChecked == true) always.Add("--demo");
            if (world.Text?.Trim() is { Length: > 0 } w) always.Add($"--world {w.Replace(' ', '_')}");
            if (universe.Text?.Trim() is { Length: > 0 } u) always.Add($"--universe {u.Replace(' ', '_')}");
            var once = new List<string>();
            if (upgrade.IsChecked == true) once.Add("--forceUpgrade");
            if (cache.IsChecked == true) once.Add("--eraseCache");
            if (regions.IsChecked == true) once.Add("--recreateRegionFiles");
            if (bonus.IsChecked == true) once.Add("--bonusChest");
            e.ServerArgs = string.Join(' ', always);
            e.NextStartArgs = string.Join(' ', once);
            vm.SaveEntry();
        }
        foreach (var cb in new[] { safe, demo, upgrade, cache, regions, bonus }) cb.IsCheckedChanged += (_, _) => SaveArgs();
        world.LostFocus += (_, _) => SaveArgs();
        universe.LostFocus += (_, _) => SaveArgs();

        stack.Children.Add(new TextBlock { Text = "Every start", Margin = new Thickness(0, 6, 0, 0) });
        stack.Children.Add(safe);
        stack.Children.Add(demo);
        stack.Children.Add(Ui.Row(new TextBlock { Text = "World folder to load", Width = 160, VerticalAlignment = VerticalAlignment.Center }, world));
        stack.Children.Add(Ui.Row(new TextBlock { Text = "Folder the worlds are in", Width = 160, VerticalAlignment = VerticalAlignment.Center }, universe));
        stack.Children.Add(new TextBlock { Text = "Next start only", Margin = new Thickness(0, 6, 0, 0) });
        stack.Children.Add(Ui.Muted("These run once, then switch themselves off. Back up first (Automation tab or Open folder)."));
        stack.Children.Add(upgrade);
        stack.Children.Add(cache);
        stack.Children.Add(regions);
        stack.Children.Add(bonus);

        if (noSettingsYet && vm.IsStopped)
            stack.Children.Add(Ui.Btn("Create Calcite's settings files now", async () =>
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(e.Folder, OperatingSystem.IsWindows() ? "calcite-server.exe" : "calcite-server"), "--initSettings")
                { WorkingDirectory = e.Folder, CreateNoWindow = true, UseShellExecute = false };
                System.Diagnostics.Process? p = null;
                try
                {
                    p = System.Diagnostics.Process.Start(psi)!;
                    using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                    await p.WaitForExitAsync(cts.Token);
                }
                catch (Exception ex)
                {
                    try { p?.Kill(true); } catch (InvalidOperationException) { } // don't leave a hidden Calcite running
                    _status.Text = $"Couldn't run Calcite: {ex.Message}";
                    return;
                }
                finally { p?.Dispose(); }
                Load(vm);
            }));

        // From the docs' "Moving a world": Paper/Spigot keep the Nether and End in separate folders.
        var moves = Content_.SplitDimensions(e);
        if (moves.Count > 0)
        {
            stack.Children.Add(Ui.Muted("This world came from Paper or Spigot, which keep the Nether and the End in separate folders. Calcite needs them inside the world folder."));
            var move = Ui.Btn("Move the Nether and End into the world", () =>
            {
                if (!vm.IsStopped) { _status.Text = "Stop the server first."; return; }
                foreach (var (from, to) in moves) Directory.Move(from, to);
                Load(vm);
            }, true);
            stack.Children.Add(move);
        }
    }

    Control FieldRow(Field f, string? value)
    {
        Control editor;
        if (f.IsBool)
        {
            var cb = new CheckBox { IsChecked = value == "true" };
            var orig = value;
            _getters[f.Key] = () => cb.IsChecked == true ? "true" : orig == null && cb.IsChecked != true ? "" : "false";
            editor = cb;
        }
        else if (f.Choices != null)
        {
            var items = value != null && !f.Choices.Contains(value) ? f.Choices.Append(value).ToArray() : f.Choices;
            var combo = new ComboBox { ItemsSource = items, SelectedItem = value, MinWidth = 260, PlaceholderText = "(default)" };
            _getters[f.Key] = () => combo.SelectedItem as string ?? "";
            editor = combo;
        }
        else
        {
            var tb = new TextBox { Text = value ?? "", MinWidth = 260, Watermark = value == null ? "(default)" : "" };
            _getters[f.Key] = () => tb.Text ?? "";
            editor = tb;
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("260,*") };
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        label.Children.Add(new TextBlock { Text = f.Label, TextWrapping = TextWrapping.Wrap });
        if (f.Help != "") label.Children.Add(new TextBlock { Text = f.Help, FontSize = 12, Opacity = 0.6, TextWrapping = TextWrapping.Wrap });
        grid.Children.Add(label);
        Grid.SetColumn(editor, 1);
        editor.HorizontalAlignment = HorizontalAlignment.Left;
        grid.Children.Add(editor);
        return grid;
    }

    void Save()
    {
        if (_vm == null) return;
        var path = Path.Combine(_vm.Folder, "server.properties");
        var existing = PropertiesFile.Load(path).Select(kv => kv.Key).ToHashSet();
        // Only write keys that already exist or that the user filled in, so untouched defaults stay Minecraft's.
        var values = _getters.Select(g => (g.Key, Value: g.Value()))
            .Where(kv => existing.Contains(kv.Key) || kv.Value != "")
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        PropertiesFile.Save(path, values);
        _status.Text = _vm.IsStopped ? $"Saved at {DateTime.Now:t}." : $"Saved at {DateTime.Now:t}. Restart the server to apply.";
    }
}

/// <summary>Mods (mods folder) or datapacks (world/datapacks): list, add, turn on/off, remove.</summary>
public class ContentTab : UserControl, IServerTab
{
    public bool IsModsTab { get; set; }
    ServerViewModel? _vm;
    string _dir = "";

    public void Load(ServerViewModel vm)
    {
        _vm = vm;
        var e = vm.Entry;
        if (IsModsTab && e.Type is not (ServerType.Fabric or ServerType.NeoForge or ServerType.CustomJar))
        {
            Content = new StackPanel { Margin = new Thickness(0, 8), Children = { Ui.Muted(
                $"{e.Type} servers can't run mods. Create a Fabric or NeoForge server to use mods. Datapacks work on every server type.") } };
            return;
        }
        _dir = IsModsTab ? Content_.ModsDir(e) : Content_.DatapacksDir(e);
        var items = IsModsTab ? Content_.ListMods(_dir) : Content_.ListDatapacks(_dir);

        // Rows are made from a template, so only the ones on screen get built (big mod lists stay fast).
        var list = new ItemsControl
        {
            ItemsSource = items,
            ItemsPanel = new Avalonia.Controls.Templates.FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ContentItem>((item, _) => item == null ? new Panel() : Row(item)),
        };
        var what = IsModsTab ? "mods" : "datapacks";
        var top = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 8), Children =
        {
            Ui.Row(IsModsTab && Modrinth.Loader(e.Type) != null
                    ? Ui.Btn("Browse Modrinth...", async () => { await ModBrowser.Show(Ui.Owner(this), e); Load(vm); }, true)
                    : new Panel(),
                Ui.Btn(IsModsTab ? "Add mod files (.jar)..." : "Add datapacks (.zip)...", () => _ = AddFiles(), !IsModsTab),
                Ui.Btn("Open folder", () => Ui.OpenFolder(_dir)), Ui.Btn("Refresh", () => Load(vm))),
            Ui.Muted(IsModsTab
                ? $"{items.Count} mod(s). Changes apply after a restart. Make sure each mod is for {e.Type} {e.McVersion}. "
                : $"{items.Count} datapack(s) in the \"{Path.GetFileName(Content_.WorldDir(e))}\" world. Run /reload or restart to apply."),
        } };

        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);
        if (items.Count == 0) top.Children.Add(Ui.Muted($"No {what} yet."));
        dock.Children.Add(Ui.Scroll(this, list));
        Content = dock;
    }

    Control Row(ContentItem item)
    {
        var cb = new CheckBox { IsChecked = item.Enabled, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(cb, item.Enabled ? "On. Untick to turn it off without deleting it." : "Off. Tick to turn it back on.");
        cb.IsCheckedChanged += (_, _) => Act(() => Content_.SetEnabled(_dir, item, cb.IsChecked == true));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
        {
            new TextBlock { Text = item.Display, Opacity = item.Enabled ? 1 : 0.5 },
            new TextBlock { Text = item.FileName, FontSize = 12, Opacity = 0.55 },
        } };
        var remove = Ui.Btn("Remove", () => _ = RemoveItem(item));
        remove.HorizontalAlignment = HorizontalAlignment.Right;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 2) };
        row.Children.Add(cb);
        Grid.SetColumn(text, 1); row.Children.Add(text);
        Grid.SetColumn(remove, 2); row.Children.Add(remove);
        return new Border { Child = row, Padding = new Thickness(8, 4), Margin = new Thickness(0, 0, 0, 2), CornerRadius = new CornerRadius(4) }.Paint(Border.BackgroundProperty, "Card");
    }

    void Act(Action a)
    {
        try { a(); }
        catch (IOException ex) { _ = Dialogs.Message(Ui.Owner(this), "Couldn't change that", $"{ex.Message}\n\nIf the server is running, stop it first."); }
        if (_vm != null) Load(_vm);
    }

    async Task AddFiles()
    {
        var types = IsModsTab
            ? new FilePickerFileType("Mod files") { Patterns = ["*.jar"] }
            : new FilePickerFileType("Datapacks") { Patterns = ["*.zip"] };
        var files = await Ui.Owner(this).StorageProvider.OpenFilePickerAsync(new()
        { Title = IsModsTab ? "Choose mod files" : "Choose datapacks", AllowMultiple = true, FileTypeFilter = [types] });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0) Act(() => Content_.Add(_dir, paths));
    }

    async Task RemoveItem(ContentItem item)
    {
        var choice = await Dialogs.Choose(Ui.Owner(this), $"Remove {item.Name}?",
            $"This deletes {item.FileName} from the server. To keep it but stop it loading, untick it instead.", "Delete", "Cancel");
        if (choice == 0) Act(() => Content_.Remove(_dir, item));
    }
}

/// <summary>Text editor for mod and server config files.</summary>
public class ConfigTab : UserControl, IServerTab
{
    ServerViewModel? _vm;
    string? _current;
    string _saved = "";
    readonly ListBox _files = new();
    readonly TextBox _editor = new() { AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.NoWrap, Classes = { "console" } };
    readonly TextBlock _status = Ui.Muted("");
    bool _switching;

    public ConfigTab()
    {
        _files.SelectionChanged += async (_, _) =>
        {
            if (_switching || _files.SelectedItem is not string rel || rel == _current) return;
            if (!await ConfirmLeave()) { _switching = true; _files.SelectedItem = _current; _switching = false; return; }
            Open(rel);
        };
        var save = Ui.Btn("Save", Save, true);
        var top = Ui.Row(save, Ui.Btn("Refresh list", () => { if (_vm != null) Load(_vm); }), _status);
        _status.VerticalAlignment = VerticalAlignment.Center;
        var right = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        top.Margin = new Thickness(0, 0, 0, 6);
        right.Children.Add(top);
        right.Children.Add(_editor);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("300,*") };
        grid.Children.Add(new Border { Child = _files, Margin = new Thickness(0, 0, 10, 0) });
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        Content = grid;
    }

    public async void Load(ServerViewModel vm)
    {
        if (_vm != vm && !await ConfirmLeave()) return;
        _vm = vm;
        var files = ConfigFiles.List(vm.Entry);
        _switching = true;
        _files.ItemsSource = files;
        _files.SelectedItem = files.Contains(_current ?? "") ? _current : null;
        _switching = false;
        if (_files.SelectedItem == null) { _current = null; _editor.Text = ""; _saved = ""; _editor.IsEnabled = false; }
        _status.Text = files.Count == 0
            ? "No config files yet. Mods create theirs the first time the server starts."
            : "Pick a file on the left. Most changes need a restart.";
    }

    void Open(string rel)
    {
        _current = rel;
        _saved = File.ReadAllText(Path.Combine(_vm!.Folder, rel));
        _editor.Text = _saved;
        _editor.IsEnabled = true;
        _status.Text = rel;
    }

    void Save()
    {
        if (_vm == null || _current == null) return;
        File.WriteAllText(Path.Combine(_vm.Folder, _current), _editor.Text ?? "");
        _saved = _editor.Text ?? "";
        _status.Text = $"Saved {Path.GetFileName(_current)} at {DateTime.Now:t}." + (_vm.IsStopped ? "" : " Restart to apply.");
    }

    async Task<bool> ConfirmLeave()
    {
        if (_current == null || (_editor.Text ?? "") == _saved) return true;
        var c = await Dialogs.Choose(Ui.Owner(this), "Save changes?", $"You changed {Path.GetFileName(_current)}.", "Save", "Discard", "Cancel");
        if (c == 0) Save();
        return c is 0 or 1;
    }
}

/// <summary>Whitelist, operators and bans.</summary>
public class PlayersTab : UserControl, IServerTab
{
    static readonly (string File, string Title, string Help, string AddCmd, string RemoveCmd)[] Lists =
    [
        ("whitelist.json", "Whitelist", "Only these players can join when the whitelist is on (Settings tab).", "whitelist add", "whitelist remove"),
        ("ops.json", "Operators", "Ops can use every command.", "op", "deop"),
        ("banned-players.json", "Banned players", "", "ban", "pardon"),
    ];

    ServerViewModel? _vm;
    readonly StackPanel _online = new() { Spacing = 6 };

    public PlayersTab()
    {
        DetachedFromVisualTree += (_, _) => Watch(null);
    }

    void Watch(ServerViewModel? vm)
    {
        if (_vm != null) _vm.OnlinePlayers.CollectionChanged -= OnOnlineChanged;
        if (vm != null) vm.OnlinePlayers.CollectionChanged += OnOnlineChanged;
    }

    void OnOnlineChanged(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => ShowOnline();

    /// <summary>Skin face from mc-heads.net (works by name, so offline-mode players get a default face).</summary>
    static Image Face(string name, double size = 24)
    {
        var img = Images.Async($"https://mc-heads.net/avatar/{Uri.EscapeDataString(name)}/{(int)size * 2}", size, size);
        RenderOptions.SetBitmapInterpolationMode(img, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
        img.VerticalAlignment = VerticalAlignment.Center;
        return img;
    }

    static StackPanel PlayerRow(string name, params Control[] buttons) =>
        Ui.Row([Face(name), new TextBlock { Text = name, Width = 190, VerticalAlignment = VerticalAlignment.Center }, .. buttons]);

    void ShowOnline()
    {
        var vm = _vm!;
        _online.Children.Clear();
        _online.Children.Add(Ui.Heading($"Online now ({vm.OnlinePlayers.Count})"));
        if (vm.IsStopped) { _online.Children.Add(Ui.Muted("The server is stopped.")); return; }
        if (vm.OnlinePlayers.Count == 0) { _online.Children.Add(Ui.Muted("Nobody is online.")); return; }
        var ops = PlayerLists.Load(vm.Folder, "ops.json").Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var n in vm.OnlinePlayers.ToList())
        {
            var isOp = ops.Contains(n);
            _online.Children.Add(PlayerRow(n,
                Ui.Btn("Kick", () => vm.Process.Send($"kick {n}")),
                Ui.Btn("Ban", () => { vm.Process.Send($"ban {n}"); _ = ReloadSoon(); }),
                Ui.Btn(isOp ? "Remove op" : "Make op", () => { vm.Process.Send($"{(isOp ? "deop" : "op")} {n}"); _ = ReloadSoon(); })));
        }
    }

    async Task ReloadSoon()
    {
        await Task.Delay(1500); // let the server write ops.json / banned-players.json
        if (_vm != null) Load(_vm);
    }

    public void Load(ServerViewModel vm)
    {
        Watch(vm);
        _vm = vm;
        Ui.Detach(_online);
        var stack = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 16, 16) };
        ShowOnline();
        stack.Children.Add(_online);
        stack.Children.Add(Ui.Muted(vm.IsStopped
            ? "Names are checked with Mojang to find the player's account."
            : "The server is running, so changes are sent as commands and apply right away."));
        foreach (var l in Lists)
        {
            stack.Children.Add(Ui.Heading(l.Title));
            if (l.Help != "") stack.Children.Add(Ui.Muted(l.Help));
            var name = new TextBox { Watermark = "Player name", Width = 220 };
            var status = Ui.Muted("");
            status.VerticalAlignment = VerticalAlignment.Center;
            async void Add()
            {
                var n = (name.Text ?? "").Trim();
                if (n == "") return;
                status.Text = "Adding...";
                if (await AddPlayer(l.File, l.AddCmd, n) is { } err) { status.Text = err; return; }
                Load(vm);
            }
            name.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Add(); };
            stack.Children.Add(Ui.Row(name, Ui.Btn("Add", Add, true), status));
            var players = PlayerLists.Load(vm.Folder, l.File);
            if (players.Count == 0) stack.Children.Add(Ui.Muted("Nobody yet."));
            foreach (var p in players)
                stack.Children.Add(PlayerRow(p.Name, Ui.Btn("Remove", () => _ = RemovePlayer(l.File, l.RemoveCmd, p))));
        }
        Content = Ui.Scroll(this, stack);
    }

    async Task<string?> AddPlayer(string file, string cmd, string name)
    {
        var vm = _vm!;
        if (!vm.IsStopped)
        {
            vm.Process.Send($"{cmd} {name}");
            await Task.Delay(1500); // let the server write the file
            return null;
        }
        try
        {
            var p = await PlayerLists.Lookup(name);
            if (p == null) return $"No Minecraft account is called \"{name}\".";
            PlayerLists.Add(vm.Folder, file, p);
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return "Couldn't reach Mojang to look up that name. Start the server and try again.";
        }
    }

    async Task RemovePlayer(string file, string cmd, PlayerRef p)
    {
        var vm = _vm!;
        if (!vm.IsStopped) { vm.Process.Send($"{cmd} {p.Name}"); await Task.Delay(1500); }
        else PlayerLists.Remove(vm.Folder, file, p);
        Load(vm);
    }
}

/// <summary>Old log files and crash reports, with the same filters as the console.</summary>
public class LogsTab : UserControl, IServerTab
{
    readonly ComboBox _files = new() { MinWidth = 320 };
    readonly LogView _view = new();
    readonly TextBlock _analysis = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6) };
    ServerViewModel? _vm;

    public LogsTab()
    {
        _files.SelectionChanged += (_, _) => Show();
        var analyse = Ui.Btn("Find crash cause", () =>
        {
            if (_vm == null || _files.SelectedItem is not string rel) return;
            var text = string.Join('\n', LogParse.ReadLogFile(Path.Combine(_vm.Folder, rel)));
            var r = CrashAnalyzer.AnalyzeText(text, Content_.ModsDir(_vm.Entry), rel);
            _analysis.Text = "🔍 " + r.Summary;
        }, true);
        var top = new StackPanel { Children =
        {
            Ui.Row(_files, analyse, Ui.Btn("Open logs folder", () => { if (_vm != null) Ui.OpenFolder(Path.Combine(_vm.Folder, "logs")); })),
            _analysis,
        } };
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);
        dock.Children.Add(_view);
        Content = dock;
    }

    public void Load(ServerViewModel vm)
    {
        _vm = vm;
        _analysis.Text = "";
        var logs = Path.Combine(vm.Folder, "logs");
        var crashes = Path.Combine(vm.Folder, "crash-reports");
        var files = new List<string>();
        if (Directory.Exists(crashes))
            files.AddRange(Directory.GetFiles(crashes, "*.txt").OrderByDescending(File.GetLastWriteTime).Select(f => Path.GetRelativePath(vm.Folder, f)));
        if (Directory.Exists(logs))
            files.InsertRange(0, Directory.GetFiles(logs).Where(f => f.EndsWith(".log") || f.EndsWith(".log.gz"))
                .OrderByDescending(File.GetLastWriteTime).Select(f => Path.GetRelativePath(vm.Folder, f)));
        _files.ItemsSource = files;
        _files.PlaceholderText = files.Count == 0 ? "No logs yet. Start the server once." : "";
        _files.SelectedIndex = files.Count > 0 ? 0 : -1;
        if (files.Count == 0) _view.SetSource(null);
    }

    void Show()
    {
        if (_vm == null || _files.SelectedItem is not string rel) return;
        try { _view.SetLines(LogParse.ReadLogFile(Path.Combine(_vm.Folder, rel))); }
        catch (IOException ex) { _analysis.Text = $"Couldn't read the file: {ex.Message}"; }
    }
}

/// <summary>Scheduled tasks.</summary>
public class AutomationTab : UserControl, IServerTab
{
    ServerViewModel? _vm;
    Action? _save;

    public void Load(ServerViewModel vm)
    {
        _vm = vm;
        var e = vm.Entry;
        _save = () => vm.SaveEntry();
        var stack = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 16, 16) };

        stack.Children.Add(Ui.Heading("Scheduled tasks"));
        stack.Children.Add(Ui.Muted("Restarts warn players a minute before. Backups go in the server's backups folder and only the newest 10 are kept. Times use this PC's clock, and the app must be open."));
        if (e.Schedules.Count == 0) stack.Children.Add(Ui.Muted("No scheduled tasks yet."));
        foreach (var t in e.Schedules.ToList())
        {
            var on = new CheckBox { IsChecked = t.Enabled, VerticalAlignment = VerticalAlignment.Center };
            on.IsCheckedChanged += (_, _) => { t.Enabled = on.IsChecked == true; _save(); };
            var text = new TextBlock { Text = t.Describe(), VerticalAlignment = VerticalAlignment.Center, Width = 420, TextWrapping = TextWrapping.Wrap };
            stack.Children.Add(Ui.Row(on, text, Ui.Btn("Remove", () => { e.Schedules.Remove(t); _save(); Load(vm); })));
        }

        var kind = new ComboBox { ItemsSource = new[] { "Restart", "Broadcast", "Backup", "Command" }, SelectedIndex = 0, Width = 130 };
        var when = new ComboBox { ItemsSource = new[] { "Every day at", "Every (minutes)" }, SelectedIndex = 0, Width = 150 };
        var time = new TextBox { Text = "04:00", Width = 90 };
        ToolTip.SetTip(time, "24-hour time (18:30 or 18:30:15 with seconds), or 6:30 PM");
        var text2 = new TextBox { Watermark = "Message or command", Width = 260, IsVisible = false };
        var err = Ui.Muted("");
        kind.SelectionChanged += (_, _) => text2.IsVisible = kind.SelectedIndex is 1 or 3;
        var unit = new TextBlock { Text = "(24-hour)", Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center };
        when.SelectionChanged += (_, _) => { time.Text = when.SelectedIndex == 0 ? "04:00" : "60"; unit.Text = when.SelectedIndex == 0 ? "(24-hour)" : "minutes"; };
        stack.Children.Add(Ui.Row(kind, when, time, unit, text2, Ui.Btn("Add", () =>
        {
            var t = new ScheduledTask { Kind = (string)kind.SelectedItem!, Daily = when.SelectedIndex == 0, Text = text2.Text?.Trim() ?? "" };
            if (t.Daily)
            {
                // 24-hour first; "6:30 PM" style also works.
                var input = (time.Text ?? "").Trim();
                if (TimeSpan.TryParse(input, out var ts) && ts.TotalHours < 24) t.Time = ts.ToString(ts.Seconds > 0 ? @"hh\:mm\:ss" : @"hh\:mm");
                else if (DateTime.TryParse(input, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.NoCurrentDateDefault, out var dt)) t.Time = dt.ToString(dt.Second > 0 ? "HH:mm:ss" : "HH:mm");
                else { err.Text = "Use a time like 18:30 or 18:30:15 (24-hour), or 6:30 PM."; return; }
            }
            else if (!int.TryParse(time.Text, out var m) || m < 1) { err.Text = "Enter how many minutes between runs."; return; }
            else t.EveryMinutes = m;
            if (t.Kind is "Broadcast" or "Command" && t.Text == "") { err.Text = "Type the message or command."; return; }
            e.Schedules.Add(t); _save(); Load(vm);
        }, true)));
        stack.Children.Add(err);
        Content = Ui.Scroll(this, stack);
    }
}
