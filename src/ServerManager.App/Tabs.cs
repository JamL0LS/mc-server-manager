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

/// <summary>Every setting of the server and the app. A change saves right away.</summary>
public class SettingsTab : UserControl, IServerTab, IPick
{
    // On unless server.properties says otherwise, so a missing line must not look switched off.
    static readonly string[] OnByDefault = ["pvp", "online-mode", "generate-structures", "allow-nether"];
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
            new("white-list", "Whitelist", "Only players on the whitelist can join. Choose them on the Players page.", IsBool: true),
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

    static readonly Dictionary<string, string> Icons = new()
    {
        ["motd"] = "chat", ["max-players"] = "users", ["difficulty"] = "skull", ["hardcore"] = "skull", ["gamemode"] = "game", ["force-gamemode"] = "game", ["pvp"] = "bolt",
        ["online-mode"] = "globe", ["white-list"] = "check", ["enforce-whitelist"] = "check", ["server-port"] = "home", ["enable-command-block"] = "term",
        ["level-name"] = "folder", ["level-seed"] = "map", ["level-type"] = "map", ["allow-nether"] = "globe", ["view-distance"] = "globe", ["simulation-distance"] = "clock",
    };

    readonly TextBox _find = Look.Find("Find a setting", 300);
    readonly TextBlock _status = Ui.Muted("");
    readonly Panel _banner = new();
    readonly StackPanel _left = new() { Spacing = 8 }, _right = new() { Spacing = 8 };
    readonly Grid _columns = new() { ColumnSpacing = 20, Margin = new Thickness(0, 0, 14, 16) };
    readonly TextBlock _none = Look.Text("No setting matches that.", 16);
    ServerViewModel? _vm;

    public SettingsTab()
    {
        _find.TextChanged += (_, _) => Filter();
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 12), Children =
            { Ui.Row(Look.Title("Settings"), _status), Look.At(_find, 1) } };
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.Margin = new Thickness(14, 0);
        var head = new StackPanel { Children = { top, _banner } };
        DockPanel.SetDock(head, Dock.Top);
        _columns.Children.Add(_left);
        _columns.Children.Add(_right);
        Content = new DockPanel { Children = { head, new ScrollViewer { Content = new StackPanel { Children = { _none, _columns } } } } };
        SizeChanged += (_, e) => Arrange(e.NewSize.Width < 1000);
        Arrange(false);
    }

    /// <summary>Two columns, or one under the other in a narrow window.</summary>
    void Arrange(bool narrow)
    {
        _columns.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "*,*");
        _columns.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto");
        Look.At(_right, narrow ? 0 : 1, narrow ? 1 : 0);
        _right.Margin = new Thickness(0, narrow ? 8 : 0, 0, 0);
    }

    /// <summary>Opens the page with only the settings that match.</summary>
    public void Pick(string name) => _find.Text = name;

    public void Load(ServerViewModel vm)
    {
        if (_vm != null) _vm.PropertyChanged -= Changed;
        if (_vm != vm) _status.Text = "";
        _vm = vm;
        vm.PropertyChanged += Changed;
        var values = PropertiesFile.Load(Path.Combine(vm.Folder, "server.properties")).GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.Last().Value);
        _left.Children.Clear();
        _right.Children.Clear();
        if (values.Count == 0)
            _left.Children.Add(Ui.Muted("This server hasn't made its settings file yet. Start it once to see every setting, or set these now and they'll be used on first start."));
        RunSection(_left, vm);
        if (MainWindow.Open is { } w)
        {
            _right.Children.Add(Section("This app"));
            var app = w.AppSection();
            foreach (var c in app.Children.ToList()) { app.Children.Remove(c); _right.Children.Add(c); }
        }
        foreach (var (group, fields) in Known)
        {
            var side = group is "General" or "Access" ? _left : _right;
            side.Children.Add(Section(group));
            foreach (var f in fields) side.Children.Add(FieldRow(f, values.GetValueOrDefault(f.Key)));
        }
        if (vm.Entry.Type == ServerType.Calcite)
        {
            var calcite = new StackPanel { Spacing = 6 };
            CalciteSection(calcite, vm, values.Count == 0);
            _left.Children.Insert(0, Look.Card(calcite));
        }
        var known = Known.SelectMany(g => g.Fields).Select(f => f.Key).ToHashSet();
        var others = values.Keys.Where(k => !known.Contains(k)).OrderBy(k => k).ToList();
        if (others.Count > 0)
        {
            _right.Children.Add(Section("All other settings"));
            foreach (var k in others) _right.Children.Add(FieldRow(new Field(k, k, "", IsBool: values[k] is "true" or "false"), values[k]));
        }
        ShowBanner();
        Filter();
    }

    static TextBlock Section(string text) => new() { Text = text, FontSize = 16, Margin = new Thickness(0, 8, 0, 0) };

    void Changed(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ServerViewModel.StatusText) or nameof(ServerViewModel.PlayingText)) ShowBanner();
    }

    void ShowBanner()
    {
        var vm = _vm!;
        var n = vm.WaitingForRestart.Count;
        _banner.Children.Clear();
        if (n == 0 || !vm.IsActive) return;
        var restart = Ui.Btn("Restart now", () => vm.RestartCommand.Execute(null));
        restart.Paint(BackgroundProperty, "Card").Paint(ForegroundProperty, "Ink");
        var who = vm.OnlinePlayers.Count switch { 0 => "Nobody is playing right now.", 1 => "One person is playing right now.", var p => $"{p} people are playing right now." };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 14, Children =
            { Look.Icon("warn", 20), Look.At(new TextBlock { Text = $"{(n == 1 ? "1 change needs" : $"{n} changes need")} a restart. {who}", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }, 1), Look.At(restart, 2) } };
        var b = new Border { Child = row, Padding = new Thickness(16, 10), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 12) }.Paint(Border.BackgroundProperty, "Acc");
        Avalonia.Controls.Documents.TextElement.SetForeground(b, new SolidColorBrush(Color.Parse(Biome.All[Biome.Settings].AccInk)));
        _banner.Children.Add(b);
    }

    /// <summary>Notes that a change saved, and that a running server needs a restart for it.</summary>
    void Saved(string what)
    {
        if (_vm!.IsActive) _vm.WaitingForRestart.Add(what);
        _status.Text = $"{what} saved.";
        ShowBanner();
    }

    /// <summary>Shows only what matches the search. A group without a match hides its name too.</summary>
    void Filter()
    {
        var q = (_find.Text ?? "").Trim();
        var any = false;
        foreach (var side in new[] { _left, _right })
        {
            Control? title = null;
            var inTitle = false;
            foreach (var c in side.Children)
            {
                if (c is TextBlock { FontSize: 16 } t)
                {
                    title = t;
                    inTitle = q != "" && t.Text!.Contains(q, StringComparison.OrdinalIgnoreCase);
                    t.IsVisible = q == "" || inTitle;
                    continue;
                }
                c.IsVisible = q == "" || inTitle || Words(c).Any(w => w.Contains(q, StringComparison.OrdinalIgnoreCase));
                if (c.IsVisible) { any = true; if (title != null) title.IsVisible = true; }
            }
        }
        _none.IsVisible = !any;
    }

    static IEnumerable<string> Words(Control c) => (c.Tag as string is { } tag ? new[] { tag } : [])
        .Concat(Avalonia.LogicalTree.LogicalExtensions.GetSelfAndLogicalDescendants(c).Select(d => d switch { TextBlock t => t.Text, ContentControl { Content: string s } => s, _ => null }).OfType<string>());

    /// <summary>How the app runs this server.</summary>
    void RunSection(StackPanel stack, ServerViewModel vm)
    {
        stack.Children.Add(Section("Running this server"));
        if (vm.UsesJava)
        {
            var memText = new TextBlock { Text = vm.MemoryText, VerticalAlignment = VerticalAlignment.Center, Width = 56, TextAlignment = TextAlignment.Right };
            var mem = new Slider { Minimum = 512, Maximum = ServerViewModel.MaxMemoryMb, TickFrequency = 512, IsSnapToTickEnabled = true, Value = vm.MemoryMb, Width = 180, Margin = new Thickness(0, -8) };
            mem.ValueChanged += (_, e) => { vm.MemoryMb = (int)e.NewValue; memText.Text = vm.MemoryText; Saved("Memory"); };
            var java = new ComboBox { ItemsSource = ServerViewModel.JavaVersions, SelectedItem = vm.JavaMajor, MinWidth = 90 };
            java.SelectionChanged += (_, _) => { if (java.SelectedItem is int v) { vm.JavaMajor = v; Saved("Java version"); } };
            stack.Children.Add(Look.Row("bolt", "Memory", "RAM the server may use", mem, memText));
            stack.Children.Add(Look.Row("box", "Java version", vm.JavaHint, java));
            stack.Children.Add(Look.Row("term", "Extra Java arguments", "Only if you know you need them", Typed(vm.ExtraJvmArgs, "e.g. -XX:+UseG1GC", v => { vm.ExtraJvmArgs = v; Saved("Java arguments"); })));
        }
        stack.Children.Add(Look.Row("undo", "Restart after a crash", "The app starts the server again by itself", new Switch(vm.AutoRestart, "Restart after a crash", on => { vm.AutoRestart = on; _status.Text = "Restart after a crash saved."; })));
    }

    /// <summary>A text box that saves when you press Enter or leave it.</summary>
    static TextBox Typed(string value, string hint, Action<string> save)
    {
        var box = new TextBox { Text = value, Watermark = hint, Width = 210 };
        void Done() { var t = box.Text ?? ""; if (t == value) return; value = t; save(t); }
        box.LostFocus += (_, _) => Done();
        box.DetachedFromVisualTree += (_, _) => Done();
        box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Done(); };
        return box;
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
        stack.Children.Add(Ui.Muted("These run once, then switch themselves off. Back up first, on the World page."));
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
        var vm = _vm!;
        void Save(string v)
        {
            PropertiesFile.Save(Path.Combine(vm.Folder, "server.properties"), new Dictionary<string, string> { [f.Key] = v });
            if (_vm == vm) Saved(f.Label);
        }
        Control editor;
        if (f.IsBool) editor = new Switch(value == "true" || value == null && OnByDefault.Contains(f.Key), f.Label, on => Save(on ? "true" : "false"));
        else if (f.Choices != null)
        {
            var combo = new ComboBox { ItemsSource = value != null && !f.Choices.Contains(value) ? f.Choices.Append(value).ToArray() : f.Choices, SelectedItem = value, MinWidth = 130, PlaceholderText = "(default)" };
            combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string v) Save(v); };
            editor = combo;
        }
        else editor = Typed(value ?? "", value == null ? "(default)" : "", Save);
        var row = Look.Row(Icons.GetValueOrDefault(f.Key, "gear"), f.Label, f.Help, editor);
        row.Tag = f.Key; // the file's own name for it can be searched too
        return row;
    }
}

/// <summary>Mods (mods folder) or datapacks (world/datapacks): list, add, turn on/off, remove.</summary>
public class ContentTab : UserControl, IServerTab
{
    public bool IsModsTab { get; set; }
    /// <summary>With IsModsTab: the plugins folder of a Paper server instead of the mods folder.</summary>
    public bool Plugins { get; }
    readonly TextBox _find = Look.Find("", 220);
    readonly TextBlock _title = Look.Title(""), _sub = Ui.Muted("");
    readonly Button _browse, _choose;
    // Rows are made from a template, so only the ones on screen get built (big mod lists stay fast).
    readonly ItemsControl _list = new()
    {
        ItemsPanel = new Avalonia.Controls.Templates.FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
        Margin = new Thickness(0, 0, 14, 0),
    };
    ServerViewModel? _vm;
    string _dir = "";
    List<ContentItem> _items = [];
    bool _narrow;

    public ContentTab(bool plugins = false)
    {
        Plugins = plugins;
        _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ContentItem[]>((pair, _) =>
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions(_narrow ? "*" : "*,*"), ColumnSpacing = 12, Margin = new Thickness(0, 0, 0, 12) };
            for (int i = 0; i < (pair?.Length ?? 0); i++) g.Children.Add(Look.At(Card(pair![i]), i));
            return g;
        });
        _browse = Look.Btn("search", "Browse Modrinth", async () => { if (_vm is not { } vm) return; await ModBrowser.Show(Ui.Owner(this), vm.Entry, Plugins); Load(vm); }, true);
        _browse.Height = 40;
        _choose = Ui.Btn("Choose a file", () => _ = AddFiles());
        _find.TextChanged += (_, _) => Fill();

        var right = Ui.Row(_find, _browse);
        right.Spacing = 12;
        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 14, 14), Children =
            { new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { _title, Look.At(right, 1) } }, _sub } };
        var outline = new Avalonia.Controls.Shapes.Rectangle { StrokeThickness = 2, StrokeDashArray = [4, 3], RadiusX = 8, RadiusY = 8 }.Paint(Avalonia.Controls.Shapes.Shape.StrokeProperty, "Ink");
        var drop = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 14, Margin = new Thickness(14, 10), Children =
            { Look.Icon("file", 20), Look.At(new TextBlock { Text = "Have a file already? Drop it anywhere on this page.", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }, 1), Look.At(Ui.Row(_choose, Ui.Btn("Open folder", () => Ui.OpenFolder(_dir))), 2) } };
        var strip = new Panel { Margin = new Thickness(0, 8, 14, 0), Children = { new Border { CornerRadius = new CornerRadius(8), Opacity = .8 }.Paint(Border.BackgroundProperty, "Bg"), outline, drop } };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(strip, Dock.Bottom);
        Content = new DockPanel { Children = { top, strip, Look.Scope(plugins ? Biome.All[Biome.Plugins] : Biome.Day, new ScrollViewer { Content = _list }) } };
        Background = Brushes.Transparent; // so a file can be dropped on the empty parts too
        SizeChanged += (_, e) => { _find.Width = e.NewSize.Width < 760 ? 180 : 220; if (_narrow == (_narrow = e.NewSize.Width < 760)) return; Fill(); };

        Avalonia.Input.DragDrop.SetAllowDrop(this, true);
        AddHandler(Avalonia.Input.DragDrop.DropEvent, (_, e) =>
        {
            var paths = (Avalonia.Input.DataTransferExtensions.TryGetFiles(e.DataTransfer) ?? []).Select(f => f.TryGetLocalPath()).OfType<string>()
                .Where(p => p.EndsWith(IsModsTab ? ".jar" : ".zip", StringComparison.OrdinalIgnoreCase)).ToList();
            if (paths.Count > 0) Act(() => Content_.Add(_dir, paths));
            else _sub.Text = Plugins ? "Plugins are .jar files. Nothing was added." : IsModsTab ? "Mods are .jar files. Nothing was added." : "Datapacks are .zip files. Nothing was added.";
        });
    }

    public void Load(ServerViewModel vm)
    {
        _vm = vm;
        var e = vm.Entry;
        _dir = Plugins ? Content_.PluginsDir(e) : IsModsTab ? Content_.ModsDir(e) : Content_.DatapacksDir(e);
        _online = null;
        _items = IsModsTab ? Content_.ListMods(_dir) : Content_.ListDatapacks(_dir);
        var what = Plugins ? "plugin" : IsModsTab ? "mod" : "datapack";
        var off = _items.Count(i => !i.Enabled);
        _title.Text = _items.Count == 0 ? $"No {what}s yet" : $"{_items.Count} {what}{(_items.Count == 1 ? "" : "s")}{(off > 0 ? $", {off} off" : "")}";
        _sub.Text = Plugins ? $"Each one has to work with Paper {e.McVersion}. Changes count after a restart."
            : IsModsTab ? $"Each one has to be for {e.Type} {e.McVersion}. Changes count after a restart."
            : $"In the world \"{Path.GetFileName(Content_.WorldDir(e))}\". Type reload in the bar below, or restart, to use changes.";
        _browse.IsVisible = IsModsTab && Modrinth.Loader(Plugins ? ServerType.Paper : e.Type) != null;
        _find.Watermark = $"Search your {what}s";
        _find.IsVisible = _items.Count > 6;
        if (!_find.IsVisible) _find.Text = "";
        Fill();
    }

    void Fill() => _list.ItemsSource = _items.Where(i => i.Display.Contains((_find.Text ?? "").Trim(), StringComparison.OrdinalIgnoreCase)).Chunk(_narrow ? 1 : 2).ToList();

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task<Avalonia.Media.Imaging.Bitmap?>> Icons = new();
    Task<Dictionary<string, string>>? _online;

    /// <summary>A mod's own picture from its .jar, else the one it has on Modrinth.</summary>
    async Task ShowIcon(Border tile, ContentItem item)
    {
        var (dir, items) = (_dir, _items);
        var icon = await Icons.GetOrAdd($"{Path.Combine(dir, item.Name)}|{item.Version}", _ => Task.Run(() =>
        {
            try { return Content_.ModIcon(Path.Combine(dir, item.FileName)) is { } b ? Avalonia.Media.Imaging.Bitmap.DecodeToWidth(new MemoryStream(b), 96) : null; }
            catch (Exception) { return null; } // not a picture after all
        }));
        if (icon == null)
        {
            var urls = await (_online ??= Task.Run(() => Modrinth.Icons(items.Select(i => Path.Combine(dir, i.FileName)).Where(f => Content_.ModIcon(f) == null).ToList())));
            icon = await Images.Load(urls.GetValueOrDefault(Path.Combine(dir, item.FileName), ""), 96);
        }
        if (icon != null) tile.Child = new Image { Source = icon };
    }

    Border Card(ContentItem item)
    {
        var tile = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = Look.Icon(IsModsTab ? "box" : "file", 26) }.Paint(Border.BackgroundProperty, "Bg");
        if (IsModsTab) _ = ShowIcon(tile, item);
        var name = new TextBlock { Text = item.Name, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis };
        var file = new TextBlock { Text = item.Version != "" ? item.Version : item.FileName, Opacity = .7, TextTrimming = TextTrimming.CharacterEllipsis };
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Opacity = item.Enabled ? 1 : .55, Children = { name, file } };
        ToolTip.SetTip(text, item.FileName);
        var right = Ui.Row(Look.Small("x", $"Remove {item.Name}", () => _ = RemoveItem(item)), new Switch(item.Enabled, $"{item.Name} on", on => Act(() => Content_.SetEnabled(_dir, item, on))));
        right.Spacing = 12;
        right.VerticalAlignment = VerticalAlignment.Center;
        return Look.Card(new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 14, Children = { tile, Look.At(text, 1), Look.At(right, 2) } });
    }

    void Act(Action a)
    {
        try { a(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _ = Dialogs.Message(Ui.Owner(this), "Couldn't change that", $"{ex.Message}\n\nIf the server is running, stop it first."); }
        if (_vm != null) Load(_vm);
    }

    async Task AddFiles()
    {
        var types = IsModsTab
            ? new FilePickerFileType(Plugins ? "Plugin files" : "Mod files") { Patterns = ["*.jar"] }
            : new FilePickerFileType("Datapacks") { Patterns = ["*.zip"] };
        var files = await Ui.Owner(this).StorageProvider.OpenFilePickerAsync(new()
        { Title = Plugins ? "Choose plugin files" : IsModsTab ? "Choose mod files" : "Choose datapacks", AllowMultiple = true, FileTypeFilter = [types] });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0) Act(() => Content_.Add(_dir, paths));
    }

    async Task RemoveItem(ContentItem item)
    {
        var choice = await Dialogs.Choose(Ui.Owner(this), $"Remove {item.Name}?",
            $"This deletes {item.FileName} from the server. To keep it but stop it loading, switch it off instead.", "Delete", "Cancel");
        if (choice == 0) Act(() => Content_.Remove(_dir, item));
    }
}

/// <summary>Text editor for mod and server config files.</summary>
public class ConfigTab : UserControl, IServerTab
{
    ServerViewModel? _vm;
    string? _current;
    /// <summary>Show plugin settings files instead of mod ones.</summary>
    public bool Plugins { get; init; }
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
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("260,*") };
        grid.Children.Add(new Border { Child = _files, Margin = new Thickness(0, 0, 10, 0), CornerRadius = new CornerRadius(8), ClipToBounds = true });
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        Content = grid;
    }

    public async void Load(ServerViewModel vm)
    {
        if (_vm != vm && !await ConfirmLeave()) return;
        _vm = vm;
        // Paper keeps its own files in config/, so they sit with the plugin ones.
        var files = ConfigFiles.List(vm.Entry).Where(f => Plugins ? vm.Entry.Type == ServerType.Paper || f.StartsWith("plugins") : !f.StartsWith("plugins")).ToList();
        _switching = true;
        _files.ItemsSource = files;
        _files.SelectedItem = files.Contains(_current ?? "") ? _current : null;
        _switching = false;
        if (_files.SelectedItem == null) { _current = null; _editor.Text = ""; _saved = ""; _editor.IsEnabled = false; }
        _status.Text = files.Count == 0
            ? Plugins ? "No config files yet. Plugins create theirs the first time the server starts." : "No config files yet. Mods create theirs the first time the server starts."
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

/// <summary>Who is playing and who has been here, and what each of them may do.</summary>
public class PlayersTab : UserControl, IServerTab, IPick
{
    const string White = "whitelist.json", Ops = "ops.json", Banned = "banned-players.json";
    readonly StackPanel _people = new() { Spacing = 8, Margin = new Thickness(0, 0, 14, 0) };
    readonly Panel _detail = new();
    readonly TextBlock _status = Look.Text("");
    ServerViewModel? _vm;
    string? _picked;

    public PlayersTab()
    {
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("304,*"), ColumnSpacing = 6, Children = { new ScrollViewer { Content = _people }, Look.At(_detail, 1) } };
        Content = body;
        SizeChanged += (_, e) => body.ColumnDefinitions[0].Width = new GridLength(e.NewSize.Width < 1000 ? 230 : 304);
        DetachedFromVisualTree += (_, _) => Watch(null);
    }

    void Watch(ServerViewModel? vm)
    {
        if (_vm != null) { _vm.OnlinePlayers.CollectionChanged -= OnOnlineChanged; _vm.Waiting.CollectionChanged -= OnOnlineChanged; }
        if (vm != null) { vm.OnlinePlayers.CollectionChanged += OnOnlineChanged; vm.Waiting.CollectionChanged += OnOnlineChanged; }
    }

    void OnOnlineChanged(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => Show();

    public void Load(ServerViewModel vm)
    {
        Watch(vm);
        if (_vm != vm) { _picked = null; _status.Text = ""; }
        _vm = vm;
        Show();
    }

    /// <summary>Opens the page on one player.</summary>
    public void Pick(string name) { _picked = name; if (_vm != null) Show(); }

    void Show()
    {
        var vm = _vm!;
        var lists = PlayerLists.Files.ToDictionary(f => f, f => PlayerLists.Load(vm.Folder, f));
        bool On(string file, string name) => lists[file].Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var online = vm.OnlinePlayers.ToList();
        // Everyone on a list, and the last ones who joined (the server keeps those in usercache.json).
        var away = lists.Values.SelectMany(l => l).Concat(PlayerLists.Load(vm.Folder, "usercache.json").Take(30)).Select(p => p.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase).Where(n => !online.Contains(n, StringComparer.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        _picked ??= vm.Waiting.FirstOrDefault() ?? online.FirstOrDefault() ?? away.FirstOrDefault();

        string Role(string n) => On(Banned, n) ? "Banned" : (On(Ops, n), On(White, n)) switch
            { (true, true) => "Operator, on the whitelist", (true, _) => "Operator", (_, true) => "On the whitelist", _ => online.Contains(n) ? "Playing now" : "Has been here" };
        Button Person(string n)
        {
            var on = n.Equals(_picked, StringComparison.OrdinalIgnoreCase);
            var b = new Button { Padding = new Thickness(8), CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Classes = { "ownsound", on ? "accent" : "card" },
                Content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12, Children = { Players.Face(n, 40), Look.At(Look.Two(n, Role(n)), 1), Look.At(Look.Icon("right"), 2) } } };
            Avalonia.Automation.AutomationProperties.SetName(b, n);
            b.Click += (_, _) => { Sounds.Play("pick"); _status.Text = ""; Pick(n); };
            return b;
        }
        var props = PropertiesFile.Load(Path.Combine(vm.Folder, "server.properties"));
        _people.Children.Clear();
        var asking = vm.Waiting.Where(n => !On(White, n)).ToList();
        if (asking.Count > 0) _people.Children.Add(Look.Text("Wants to join", 16));
        foreach (var n in asking)
        {
            var let = Ui.Btn("Let in", () => { }, true);
            let.Click += async (_, _) =>
            {
                let.IsEnabled = false;
                var err = await AddPlayer(White, "whitelist add", n);
                if (_vm != vm) return;
                Show();
                _status.Text = err ?? $"{n} is on the whitelist and can join now.";
            };
            var no = Look.Small("x", $"Ignore {n}", () => vm.Waiting.Remove(n));
            var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { let, Look.At(no, 1) } };
            (let.HorizontalAlignment, let.HorizontalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Center);
            _people.Children.Add(Look.Card(new StackPanel { Spacing = 10, Children = {
                new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12, Children = { Players.Face(n, 40), Look.At(Look.Two(n, "Not on the whitelist"), 1) } }, buttons } }, 12, 12));
        }
        _people.Children.Add(Look.Text(vm.IsStopped ? "The server is stopped" : online.Count == 0 ? "Nobody is playing" : $"Playing, {online.Count} of {(props.LastOrDefault(p => p.Key == "max-players").Value is { Length: > 0 } max ? max : "20")}", 16));
        foreach (var n in online) _people.Children.Add(Person(n));
        var name = new TextBox { Watermark = "Player name", Height = 40 };
        void AddByName() { if ((name.Text ?? "").Trim() is { Length: > 0 } n) { _status.Text = ""; Pick(n); } }
        name.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) AddByName(); };
        var open = Ui.Btn("Open", AddByName, true);
        open.Height = 40;
        _people.Children.Add(new TextBlock { Text = "Someone new", FontSize = 16, Margin = new Thickness(0, 8, 0, 0) });
        _people.Children.Add(Look.Card(new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { name, Look.At(open, 1) } }, 12, 12));
        if (away.Count > 0) _people.Children.Add(new TextBlock { Text = "Away", FontSize = 16, Margin = new Thickness(0, 8, 0, 0) });
        foreach (var n in away) _people.Children.Add(Person(n));

        _detail.Children.Clear();
        Ui.Detach(_status);
        if (_picked is not { } who)
        {
            _detail.Children.Add(Look.Card(new StackPanel { Spacing = 8, Children = { Look.Title("Nobody has been here yet"), Look.Text("Type a player's name on the left to let them in, make them an operator or ban them.") } }, 20, 16));
            return;
        }
        var here = online.Contains(who, StringComparer.OrdinalIgnoreCase);
        Control face = Players.Best(who) != null ? new Hero(who) : Players.Face(who, 128);
        face.HorizontalAlignment = HorizontalAlignment.Center;
        var side = new StackPanel { Spacing = 14, Width = 190, Children = { new TextBlock { Text = who, FontSize = 24, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }, face,
            new TextBlock { Text = here ? "Playing now" : "Not here now", TextAlignment = TextAlignment.Center } } };
        if (here)
        {
            var kick = Ui.Btn("Kick", () => { vm.Process.Send($"kick {who}"); _status.Text = $"Kicked {who}."; });
            kick.Classes.Add("card");
            (kick.HorizontalAlignment, kick.HorizontalContentAlignment, kick.Height) = (HorizontalAlignment.Stretch, HorizontalAlignment.Center, 40);
            side.Children.Add(kick);
        }
        var left = new Border { Child = new ScrollViewer { Content = side }, Padding = new Thickness(20) }.Paint(Border.BackgroundProperty, "Acc");
        Avalonia.Controls.Documents.TextElement.SetForeground(left, Brushes.White);

        var facts = new StackPanel { Spacing = 10, Margin = new Thickness(20) };
        Border Can(string icon, string label, string help, string file, string add, string remove)
        {
            var row = Look.Row(icon, label, help, new Switch(On(file, who), label, async on =>
            {
                _status.Text = "Saving...";
                var err = on ? await AddPlayer(file, add, who) : await RemovePlayer(file, remove, who);
                if (_vm != vm) return;
                Show();
                _status.Text = err ?? "Saved.";
            }));
            return row.Paint(Border.BackgroundProperty, "Bg");
        }
        facts.Children.Add(new Inventory(vm, who, here));
        facts.Children.Add(new TextBlock { Text = $"What {who} may do", FontSize = 16, Margin = new Thickness(0, 8, 0, 0) });
        facts.Children.Add(Can("check", "Whitelist", props.LastOrDefault(p => p.Key == "white-list").Value == "true" ? "Can join while the whitelist is on" : "The whitelist is off, so anyone can join", White, "whitelist add", "whitelist remove"));
        facts.Children.Add(Can("bolt", "Operator", "Can use every command", Ops, "op", "deop"));
        facts.Children.Add(Can("x", "Banned", "Can't join until you switch this off", Banned, "ban", "pardon"));
        if (here)
        {
            var text = new TextBox { Watermark = $"Only {who} sees it", Height = 40 };
            void Tell()
            {
                if ((text.Text ?? "").Trim() is not { Length: > 0 } t) return;
                vm.Process.Send($"tell {who} {t}");
                text.Text = "";
                _status.Text = "Sent.";
            }
            text.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Tell(); };
            var send = Ui.Btn("Send", Tell, true);
            send.Height = 40;
            facts.Children.Add(new TextBlock { Text = "Send a message", FontSize = 16, Margin = new Thickness(0, 8, 0, 0) });
            facts.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { text, Look.At(send, 1) } });
        }
        facts.Children.Add(_status);
        facts.Children.Add(Ui.Muted(vm.IsStopped ? "New names are checked with Mojang to find the player's account." : "The server is running, so changes count right away."));
        DockPanel.SetDock(left, Dock.Left);
        _detail.Children.Add(new Border { CornerRadius = new CornerRadius(16), ClipToBounds = true, Child = new DockPanel { Children = { left, new ScrollViewer { Content = facts } } } }.Paint(Border.BackgroundProperty, "Card"));
    }

    async Task<string?> AddPlayer(string file, string cmd, string name)
    {
        var vm = _vm!;
        if (!vm.IsStopped)
        {
            vm.Process.Send(PlayerLists.Command(cmd, name));
            await Task.Delay(1500); // let the server write the file
            return null;
        }
        if (name.StartsWith('.')) return "That's a Bedrock player. Start the server, then try again.";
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

    async Task<string?> RemovePlayer(string file, string cmd, string name)
    {
        var vm = _vm!;
        if (!vm.IsStopped) { vm.Process.Send(PlayerLists.Command(cmd, name)); await Task.Delay(1500); }
        else if (PlayerLists.Load(vm.Folder, file).FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } p) PlayerLists.Remove(vm.Folder, file, p);
        return null;
    }
}

/// <summary>What a player carries, wears and has in the ender chest, as of the server's last save.</summary>
class Inventory : StackPanel
{
    const double Cell = 40;
    readonly ServerViewModel _vm;
    readonly string _who;
    readonly bool _here;

    public Inventory(ServerViewModel vm, string who, bool here)
    {
        (_vm, _who, _here, Spacing) = (vm, who, here, 10);
        _ = Fill();
    }

    async Task Fill()
    {
        var entry = _vm.Entry;
        var state = await Task.Run(() => Skins.Uuid(entry.Folder, _who) is { } id ? PlayerData.Load(Content_.WorldDir(entry), id) : null);
        var save = Ui.Btn("Save now", () => { }, false);
        save.Click += async (_, _) =>
        {
            save.IsEnabled = false;
            _vm.Process.Send("save-all");
            await Task.Delay(1500); // the server needs a moment to write the files
            await Fill();
        };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        head.Children.Add(Look.Two("What they're carrying", state == null ? "" : $"Saved {(state.Saved.Date == DateTime.Today ? $"at {state.Saved:t}" : $"on {state.Saved:d MMM}, {state.Saved:t}")}. The server does that every few minutes.", 16));
        if (_here && _vm.IsRunning) head.Children.Add(Look.At(save, 1));
        else if (!_here && state != null) head.Children.Add(Look.At(Ui.Btn("From a backup...", async () =>
        {
            if (Skins.Uuid(entry.Folder, _who) is not { } id) return;
            await WorldTools.RestorePlayer(Ui.Owner(this), _vm, _who, id);
            await Fill();
        }), 1));
        if (state == null)
        {
            Children.Clear();
            Children.Add(head);
            Children.Add(Ui.Muted($"{_who} hasn't been saved in this world yet."));
            return;
        }
        var pictures = await Items.Get(state.Items.Concat(state.Worn.Values).Concat(state.Ender).Select(i => i.Id), Content_.ModsDir(entry));

        Border Slot(ItemStack? i, string empty = "", bool held = false)
        {
            var slot = new Border { Width = Cell, Height = Cell, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(held ? 2 : 0) }.Paint(Border.BackgroundProperty, "Bg").Paint(Border.BorderBrushProperty, "Acc");
            if (i == null) { if (empty != "") ToolTip.SetTip(slot, empty); return slot; }
            var p = pictures[i.Id];
            var all = new Panel();
            if (p.Image != null)
            {
                var img = new Image { Source = p.Image, Width = 32, Height = 32 };
                RenderOptions.SetBitmapInterpolationMode(img, p.Flat ? Avalonia.Media.Imaging.BitmapInterpolationMode.None : Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
                all.Children.Add(img);
            }
            else all.Children.Add(new TextBlock { Text = p.Name[..Math.Min(4, p.Name.Length)], HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
            if (i.Count > 1)
            {
                TextBlock Number(IBrush ink, double off) => new() { Text = i.Count.ToString(), Foreground = ink, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 2 - off, 1 - off) };
                all.Children.Add(Number(Brushes.Black, 1)); // the game's own look: white with a shadow
                all.Children.Add(Number(Brushes.White, 0));
            }
            slot.Child = all;
            var name = i.Count > 1 ? $"{i.Count} {p.Name}" : p.Name;
            ToolTip.SetTip(slot, i.Id.StartsWith("minecraft:") ? name : $"{name}, from {i.Id.Split(':')[0]}");
            Avalonia.Automation.AutomationProperties.SetName(slot, name);
            return slot;
        }
        Grid Slots(int columns, int rows)
        {
            var g = new Grid { ColumnSpacing = 4, RowSpacing = 4, HorizontalAlignment = HorizontalAlignment.Left };
            for (int i = 0; i < columns; i++) g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            for (int i = 0; i < rows; i++) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            return g;
        }

        var bag = Slots(11, 4);
        foreach (var (key, empty, row) in new[] { ("head", "No helmet", 0), ("chest", "No chestplate", 1), ("legs", "No leggings", 2), ("feet", "No boots", 3) })
        {
            var s = Slot(state.Worn.GetValueOrDefault(key), empty);
            s.Margin = new Thickness(0, 0, 10, 0);
            bag.Children.Add(Look.At(s, 0, row));
        }
        var other = Slot(state.Worn.GetValueOrDefault("offhand"), "Nothing in the other hand");
        other.Margin = new Thickness(10, 0, 0, 0);
        bag.Children.Add(Look.At(other, 10, 3));
        for (int i = 0; i < 36; i++) // the first nine are the bar at the bottom
            bag.Children.Add(Look.At(Slot(state.Items.FirstOrDefault(q => q.Slot == i), held: i == state.Selected), 1 + i % 9, i < 9 ? 3 : i / 9 - 1));

        StackPanel Row(string full, string half, string none, float points)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = -2 };
            for (int i = 0; i < 10 && Game.Blocks is { } b; i++)
            {
                Avalonia.Media.Imaging.Bitmap? Sprite(string n) => b.Assets.Texture("gui/sprites/hud/" + n) is { } t ? Game.Flat(t) : null;
                var p = new Panel { Width = 18, Height = 18 };
                foreach (var n in new[] { none, points >= i * 2 + 2 ? full : points > i * 2 ? half : "" }.Where(n => n != ""))
                {
                    var img = new Image { Source = Sprite(n) };
                    RenderOptions.SetBitmapInterpolationMode(img, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
                    p.Children.Add(img);
                }
                row.Children.Add(p);
            }
            return row;
        }
        StackPanel Fact(string value, string what, Control? under = null)
        {
            var p = Look.Two(value, what, 16);
            p.VerticalAlignment = VerticalAlignment.Top;
            p.Margin = new Thickness(0, 0, 28, 6);
            if (under != null) p.Children.Add(under);
            return p;
        }
        var facts = new WrapPanel { Children =
        {
            Fact($"{Math.Ceiling(state.Health):0}", "Health", Row("heart/full", "heart/half", "heart/container", state.Health)),
            Fact($"{state.Food} of 20", "Food", Row("food_full", "food_half", "food_empty", state.Food)),
            Fact($"Level {state.Level}", "Experience"),
            Fact($"{state.At.X}, {state.At.Y}, {state.At.Z}", state.Dimension),
        } };

        Children.Clear();
        Children.Add(head);
        Children.Add(facts);
        Children.Add(new ScrollViewer { Content = bag, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        if (state.Ender.Count == 0) return;
        Children.Add(new TextBlock { Text = "Ender chest", FontSize = 16, Margin = new Thickness(0, 8, 0, 0) });
        var chest = Slots(9, 3);
        for (int i = 0; i < 27; i++) chest.Children.Add(Look.At(Slot(state.Ender.FirstOrDefault(q => q.Slot == i)), i % 9, i / 9));
        Children.Add(chest);
    }
}
