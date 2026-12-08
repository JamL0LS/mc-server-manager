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
    public static TextBlock Heading(string text) => new() { Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 12, 0, 4) };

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
    readonly TextBlock _status = Ui.Muted("");

    public void Load(ServerViewModel vm)
    {
        _vm = vm;
        _getters.Clear();
        var path = Path.Combine(vm.Folder, "server.properties");
        var values = PropertiesFile.Load(path).GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.Last().Value);

        var stack = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 16, 16) };
        stack.Children.Add(Ui.Row(Ui.Btn("Save settings", Save, true), Ui.Btn("Reload", () => Load(vm)), _status));
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.Text = vm.IsStopped ? "" : "Changes apply after you restart the server.";
        if (values.Count == 0)
            stack.Children.Add(Ui.Muted("This server hasn't made its settings file yet. Start it once to see every setting, or set these now and they'll be used on first start."));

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
        Content = new ScrollViewer { Content = stack };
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
        if (f.Help != "") label.Children.Add(new TextBlock { Text = f.Help, FontSize = 11, Opacity = 0.6, TextWrapping = TextWrapping.Wrap });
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

        var list = new StackPanel { Spacing = 2 };
        foreach (var item in items)
        {
            var cb = new CheckBox { IsChecked = item.Enabled, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(cb, item.Enabled ? "On. Untick to turn it off without deleting it." : "Off. Tick to turn it back on.");
            cb.IsCheckedChanged += (_, _) => Act(() => Content_.SetEnabled(_dir, item, cb.IsChecked == true));
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
            {
                new TextBlock { Text = item.Display, FontWeight = FontWeight.SemiBold, Opacity = item.Enabled ? 1 : 0.5 },
                new TextBlock { Text = item.FileName, FontSize = 11, Opacity = 0.55 },
            } };
            var remove = Ui.Btn("Remove", () => _ = RemoveItem(item));
            remove.HorizontalAlignment = HorizontalAlignment.Right;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 2) };
            row.Children.Add(cb);
            Grid.SetColumn(text, 1); row.Children.Add(text);
            Grid.SetColumn(remove, 2); row.Children.Add(remove);
            list.Children.Add(new Border { Child = row, Padding = new Thickness(8, 4), CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.Parse("#22FFFFFF")) });
        }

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
        if (items.Count == 0) list.Children.Add(Ui.Muted($"No {what} yet."));

        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);
        dock.Children.Add(new ScrollViewer { Content = list });
        Content = dock;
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

    public void Load(ServerViewModel vm)
    {
        _vm = vm;
        var stack = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 16, 16) };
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
                stack.Children.Add(Ui.Row(new TextBlock { Text = p.Name, Width = 220, VerticalAlignment = VerticalAlignment.Center },
                    Ui.Btn("Remove", () => _ = RemovePlayer(l.File, l.RemoveCmd, p))));
        }
        Content = new ScrollViewer { Content = stack };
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
