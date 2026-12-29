using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ServerManager.Core;
using Content_ = ServerManager.Core.Content;

namespace ServerManager.App;

/// <summary>A page that links from other pages can open at a certain part.</summary>
interface IPick { void Pick(string name); }

/// <summary>A list of choices down the side, where the highlight slides to the picked one, with the picked view next to it.</summary>
class Views : UserControl, IServerTab, IPick
{
    readonly (string Name, Control View, Func<ServerViewModel, bool>? When)[] _views;
    readonly Border _pill = new() { CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Top };
    readonly StackPanel _row = new() { Spacing = 4 };
    readonly Panel _body = new();
    ServerViewModel? _vm;
    int _at = -1;

    public Views(params (string Name, Control View, Func<ServerViewModel, bool>? When)[] views)
    {
        _views = views;
        _pill.Paint(Border.BackgroundProperty, "Ink");
        for (int i = 0; i < views.Length; i++)
        {
            var at = i;
            var b = new Button { Content = views[i].Name, Classes = { "flat", "ownsound" }, Height = 40, Padding = new Thickness(12, 0), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center };
            b.Click += (_, _) => { Sounds.Play(at == _at ? "tap" : "pick"); Pick(at); };
            _row.Children.Add(b);
        }
        var side = new Panel { Width = 160, VerticalAlignment = VerticalAlignment.Top, Children = { _pill, _row } };
        Content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 24, Children = { side, Look.At(_body, 1) } };
        _row.LayoutUpdated += (_, _) => MovePill(false);
    }

    /// <summary>Opens a view by name, for links from other pages.</summary>
    public void Pick(string name) => Pick(Array.FindIndex(_views, v => v.Name == name));

    void Pick(int i)
    {
        if (i < 0 || i == _at) return;
        _at = i;
        for (int k = 0; k < _views.Length; k++) ((Button)_row.Children[k]).Paint(ForegroundProperty, k == i ? "Bg" : "Ink");
        var v = _views[i].View;
        _body.Children.Clear();
        _body.Children.Add(v);
        if (_vm != null) (v as IServerTab)?.Load(_vm);
        MovePill(true);
        var slide = new TranslateTransform(0, 10);
        v.RenderTransform = slide;
        v.Opacity = 0;
        Motion.To(this, slide, TranslateTransform.YProperty, 0, 280);
        Motion.To(this, v, OpacityProperty, 1, 180);
    }

    Rect _pillAt;

    void MovePill(bool slide)
    {
        if (_at < 0) return;
        var to = _row.Children[_at].Bounds;
        if (to.Height == 0 || to == _pillAt) return;
        var from = _pillAt.Height == 0 || !slide ? to : _pillAt;
        _pillAt = to;
        Motion.Run(this, _pill, "slide", 280, 0, Motion.Out, t =>
        {
            _pill.Margin = new Thickness(0, from.Y + (to.Y - from.Y) * t, 0, 0);
            _pill.Height = to.Height;
        });
    }

    public void Load(ServerViewModel vm)
    {
        _vm = vm;
        for (int i = 0; i < _views.Length; i++) _row.Children[i].IsVisible = _views[i].When?.Invoke(vm) ?? true;
        if (_at < 0 || !_row.Children[_at].IsVisible) Pick(Enumerable.Range(0, _views.Length).First(i => _row.Children[i].IsVisible));
        else (_views[_at].View as IServerTab)?.Load(vm);
    }
}

/// <summary>The live console, how hard the server is working, and the older logs.</summary>
class ConsoleView : UserControl, IServerTab, IPick
{
    const string LiveName = "Now";
    readonly LogView _log = new();
    readonly TextBlock _name = new(), _showing = new(), _up = Ui.Muted(""), _found = Look.Text("");
    readonly Border _foundBox;
    readonly WrapPanel _commands = new() { Margin = new Thickness(8, 4) };
    readonly Button _find, _clear;
    readonly ListBox _files = new() { Background = Brushes.Transparent };
    readonly Dictionary<string, (Meter Bar, TextBlock Text)> _meters = [];
    ServerViewModel? _vm;
    string? _file; // the log file that's open, or null for the live console
    bool _filling;

    public ConsoleView()
    {
        _foundBox = new Border { Child = _found, Padding = new Thickness(12), Margin = new Thickness(8), BorderThickness = new Thickness(1), IsVisible = false }.Paint(Border.BorderBrushProperty, "Bad");
        _find = Ui.Btn("Find the cause", FindCause, true);
        _clear = Ui.Btn("Clear", () => _vm?.ClearConsoleCommand.Execute(null));
        var tools = Ui.Row(_find, _clear);
        (tools.HorizontalAlignment, tools.VerticalAlignment, tools.Margin) = (HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(8));
        DockPanel.SetDock(_foundBox, Dock.Top);
        DockPanel.SetDock(_commands, Dock.Bottom);
        var console = Pane(_name, _showing, new DockPanel { Children = { _foundBox, _commands, new Panel { Children = { _log, tools } } } }, lit: true);
        ShowCommands();

        var load = new StackPanel { Spacing = 10, Margin = new Thickness(12) };
        foreach (var (key, color) in new[] { ("ticks", "#3FD8C6"), ("tick", "#3FD8C6"), ("cpu", "#3FD8C6"), ("memory", "#7FB8F0"), ("disk", "#E8C45A") })
        {
            var (bar, text) = _meters[key] = (new Meter(color), new TextBlock { HorizontalAlignment = HorizontalAlignment.Right });
            load.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("66,*,92"), Children = { new TextBlock { Text = key }, Look.At(bar, 1), Look.At(text, 2) } });
        }
        _files.SelectionChanged += (_, _) => { if (!_filling) Open(_files.SelectedItem as string); };
        var folder = Ui.Btn("Open folder", () => { if (_vm != null) Ui.OpenFolder(Path.Combine(_vm.Folder, "logs")); });
        folder.Classes.Add("flat");
        folder.Padding = new Thickness(0);
        var side = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 10, Children =
        {
            Pane(new TextBlock { Text = "load" }, _up, load), Look.At(Pane(new TextBlock { Text = "older logs" }, folder, _files), 0, 1),
        } };
        var all = new Grid { ColumnDefinitions = new ColumnDefinitions("*,400"), ColumnSpacing = 10, Children = { console, Look.At(side, 1) } };
        SizeChanged += (_, e) => all.ColumnDefinitions[1].Width = new GridLength(e.NewSize.Width < 1000 ? 280 : 400);
        Content = all;
        _log.Changed += ShowName;
        // Ctrl+F goes to the search box.
        KeyDown += (_, e) => { if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { _log.Search(); e.Handled = true; } };
    }

    static Border Pane(Control left, Control right, Control body, bool lit = false)
    {
        right.HorizontalAlignment = HorizontalAlignment.Right;
        var top = new Border { Padding = new Thickness(12, 6), Child = new Panel { Children = { left, right } } };
        if (lit)
        {
            top.Paint(Border.BackgroundProperty, "Acc");
            foreach (var t in new[] { left, right }) t.Paint(TextBlock.ForegroundProperty, "AccInk");
        }
        DockPanel.SetDock(top, Dock.Top);
        return new Border { BorderThickness = new Thickness(1), Child = new DockPanel { Children = { top, body } } }.Paint(Border.BorderBrushProperty, lit ? "Acc" : "Line");
    }

    void ShowCommands()
    {
        _commands.Children.Clear();
        foreach (var c in AppSettings.Current.CommandButtons)
        {
            var b = Ui.Btn(c.Name, () => _vm?.Process.Send(c.Command));
            b.Margin = new Thickness(0, 4, 6, 0);
            b.IsEnabled = _vm?.IsRunning == true;
            ToolTip.SetTip(b, "/" + c.Command);
            _commands.Children.Add(b);
        }
        var edit = Ui.Btn("Edit buttons", () => _ = EditCommands());
        edit.Classes.Add("flat");
        edit.Margin = new Thickness(0, 4, 0, 0);
        _commands.Children.Add(edit);
    }

    async Task EditCommands()
    {
        var list = AppSettings.Current.CommandButtons;
        var rows = new StackPanel { Spacing = 8 };
        var name = new TextBox { Watermark = "Button name" };
        var command = new TextBox { Watermark = "Command, like time set 1000" };
        var error = Ui.Muted("");
        void Save() { AppSettings.Current.Save(); ShowCommands(); Rows(); }
        void Rows()
        {
            rows.Children.Clear();
            foreach (var c in list.ToList())
                rows.Children.Add(Look.Row("term", c.Name, "/" + c.Command, Look.Small("x", $"Remove {c.Name}", () => { list.Remove(c); Save(); })));
        }
        Rows();
        var add = Ui.Btn("Add button", () =>
        {
            var (n, c) = ((name.Text ?? "").Trim(), (command.Text ?? "").Trim().TrimStart('/'));
            if (n == "" || c == "" || c.Contains('\n')) { error.Text = "Type a name and one command."; return; }
            list.Add(new(n, c));
            (name.Text, command.Text, error.Text) = ("", "", "");
            Save();
        }, true);
        var all = new StackPanel { Spacing = 10, Children = { Look.Title("Command buttons"), rows, name, command, add, error } };
        await Win.Make("Command buttons", 520, new ScrollViewer { Content = all }).ShowDialog(Ui.Owner(this));
    }

    public void Load(ServerViewModel vm)
    {
        if (_vm != vm)
        {
            if (_vm != null) _vm.PropertyChanged -= Changed;
            _vm = vm;
            vm.PropertyChanged += Changed;
            ShowCommands();
            _file = "";
            Open(LiveName);
        }
        ListFiles();
        ShowLoad();
    }

    void ListFiles()
    {
        var files = LogFiles(_vm!.Folder);
        _filling = true;
        _files.ItemsSource = new[] { LiveName }.Concat(files).ToList();
        _files.SelectedItem = _file ?? LiveName;
        _filling = false;
    }

    /// <summary>Logs and crash reports, newest first.</summary>
    static List<string> LogFiles(string folder) => new[] { ("logs", ""), ("crash-reports", ".txt") }
        .Select(d => (Dir: Path.Combine(folder, d.Item1), End: d.Item2)).Where(d => Directory.Exists(d.Dir))
        .SelectMany(d => Directory.GetFiles(d.Dir).Where(f => d.End != "" ? f.EndsWith(d.End) : f.EndsWith(".log") || f.EndsWith(".log.gz")))
        .OrderByDescending(File.GetLastWriteTime).Select(f => Path.GetRelativePath(folder, f)).ToList();

    void Open(string? file)
    {
        file = file == LiveName ? null : file;
        if (_vm == null || file == _file) return;
        _file = file;
        _foundBox.IsVisible = false;
        _find.IsVisible = file != null;
        _clear.IsVisible = file == null;
        _log.Live = file == null;
        if (file == null) _log.SetSource(_vm.Lines);
        else
            try { _log.SetLines(LogParse.ReadLogFile(Path.Combine(_vm.Folder, file))); }
            catch (IOException ex) { _log.SetLines([]); Found($"Couldn't read the file: {ex.Message}"); }
        ShowName();
    }

    /// <summary>"Logs" opens the newest crash report, or the newest log.</summary>
    public void Pick(string name)
    {
        if (_vm == null) return;
        var files = LogFiles(_vm.Folder);
        Open(name == "Logs" ? files.FirstOrDefault(f => f.StartsWith("crash-reports")) ?? files.FirstOrDefault() : LiveName);
        ListFiles();
    }

    void FindCause()
    {
        if (_vm == null || _file == null) return;
        try { Found(CrashAnalyzer.AnalyzeText(string.Join('\n', LogParse.ReadLogFile(Path.Combine(_vm.Folder, _file))), Content_.ModsDir(_vm.Entry), _file).Summary); }
        catch (IOException ex) { Found($"Couldn't read the file: {ex.Message}"); }
    }

    void Found(string text) { _found.Text = text; _foundBox.IsVisible = true; }

    void ShowName() => (_name.Text, _showing.Text) = (_file ?? "console", _log.Showing);

    void Changed(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ServerViewModel.UsageText) or nameof(ServerViewModel.TpsText) or nameof(ServerViewModel.StatusText)) ShowLoad();
        if (e.PropertyName == nameof(ServerViewModel.StatusText)) ShowCommands();
    }

    void ShowLoad()
    {
        var vm = _vm!;
        void Set(string key, double part, string text) => (_meters[key].Bar.Value, _meters[key].Text.Text) = (part, text);
        var up = DateTime.Now - vm.Process.StartedAt;
        _up.Text = !vm.IsRunning ? vm.StatusText.ToLowerInvariant() : up.TotalHours >= 1 ? $"up {(int)up.TotalHours} h {up.Minutes} min" : $"up {up.Minutes} min";
        if (vm.MsptHistory.Count > 0)
        {
            var ms = vm.MsptHistory[^1];
            var tps = Math.Min(20, 1000 / Math.Max(ms, .01));
            Set("ticks", tps / 20, $"{tps:0.0} tps");
            Set("tick", ms / 50, $"{ms:0.#} ms");
        }
        else { Set("ticks", 0, "-"); Set("tick", 0, "-"); }
        Set("cpu", vm.Cpu / 100, vm.IsActive ? $"{vm.Cpu:0}%" : "-");
        Set("memory", vm.UsesJava ? vm.RamGb / (vm.MemoryMb / 1024.0) : 0, vm.UsesJava ? $"{vm.RamGb:0.0}/{vm.MemoryMb / 1024.0:0.#} GB" : $"{vm.RamGb:0.0} GB");
        try
        {
            var d = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(vm.Folder))!);
            Set("disk", 1 - (double)d.AvailableFreeSpace / d.TotalSize, $"{(d.TotalSize - d.AvailableFreeSpace) / 1e9:0}/{d.TotalSize / 1e9:0} GB");
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { Set("disk", 0, "-"); } // a network folder has no drive to ask
    }
}

/// <summary>Twenty little blocks that fill up.</summary>
class Meter : Control
{
    static readonly IBrush Off = new SolidColorBrush(Color.Parse("#1C444C"));
    readonly IBrush _on;
    double _value;

    public Meter(string color) { _on = new SolidColorBrush(Color.Parse(color)); Height = 12; Margin = new Thickness(0, 0, 10, 0); }

    public double Value { set { if (_value == value) return; _value = value; InvalidateVisual(); } }

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width / 20;
        var full = _value <= 0 ? 0 : Math.Clamp((int)Math.Round(_value * 20), 1, 20);
        for (int i = 0; i < 20; i++) ctx.FillRectangle(i < full ? _on : Off, new Rect(i * w, 0, w - 2, Bounds.Height));
    }
}

/// <summary>Whether the server keeps up, in plain words, with its tick times.</summary>
class LagPage : UserControl, IServerTab
{
    // The card turns orange when the server falls behind.
    static readonly Biome Hot = Biome.All[Biome.Lag] with { Dark = false, Bg = "#FF7A1A", Ink = "#1A0506", Mut = "#1A0506" };
    readonly TextBlock _title = Look.Title(""), _sub = Ui.Muted("");
    readonly Border _main = new() { CornerRadius = new CornerRadius(12) };
    readonly StackPanel _side = new() { Spacing = 10 };
    ServerViewModel? _vm;
    string _shown = "";

    public LagPage()
    {
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 16, Children = { _main, Look.At(new ScrollViewer { Content = _side }, 1) } };
        SizeChanged += (_, e) => _side.Width = e.NewSize.Width < 1000 ? 320 : 480;
        var top = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 14), Children = { _title, _sub } };
        DockPanel.SetDock(top, Dock.Top);
        Content = new DockPanel { Children = { top, body } };
    }

    public void Load(ServerViewModel vm)
    {
        if (_vm != null) _vm.PropertyChanged -= Changed;
        _vm = vm;
        vm.PropertyChanged += Changed;
        _shown = "";
        Show();
    }

    void Changed(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ServerViewModel.TpsText) or nameof(ServerViewModel.LagWarning) or nameof(ServerViewModel.StatusText)
            or nameof(ServerViewModel.LagReport) or nameof(ServerViewModel.LagStatus) or nameof(ServerViewModel.CheckingLag)) Show();
    }

    void Show()
    {
        var vm = _vm!;
        var ms = vm.MsptHistory.LastOrDefault();
        var known = vm.IsRunning && vm.MsptHistory.Count > 0;
        var behind = known && ms > 50;
        _title.Text = !vm.IsRunning ? "The server isn't running" : behind ? "The server is falling behind" : vm.LagAt != null ? "The server is keeping up again" : "Nothing is slowing the server";
        _sub.Text = !vm.IsRunning ? "Start it to see how hard it works." : vm.LagAt is { } at ? $"It last fell behind at {at:t}." : "It hasn't fallen behind since it started.";

        var key = $"{vm.IsRunning} {known} {ms} {vm.LagAt} {vm.LagReport} {vm.LagStatus} {vm.CheckingLag} {string.Join(',', vm.WaitingForRestart)}";
        if (key == _shown) return;
        _shown = key;

        var graph = new Sparkline { MinHeight = 60, Margin = new Thickness(0, 16), HorizontalAlignment = HorizontalAlignment.Stretch };
        graph.SetSource(vm.MsptHistory);
        var words = new StackPanel { Spacing = 4, Children =
        {
            Look.Text(known ? $"One tick takes {ms:0.#} ms" : vm.IsRunning ? "Measuring" : "No numbers yet", 24),
            Look.Text(known ? behind ? "It should take less than 50 ms, so players notice lag." : "It can take up to 50 ms before players notice lag."
                : vm.IsRunning ? "The first numbers take about 10 seconds. Minecraft versions before 1.20.3 can't report them." : "They show here while the server runs."),
        } };
        if (vm.IsRunning) AddCause(words, vm);
        var foot = Look.Text("The last 10 minutes. The dashed line is 50 ms.");
        DockPanel.SetDock(words, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        // The card scrolls in a small window, and the graph fills what's left in a tall one.
        var inside = new DockPanel { Margin = new Thickness(0, 0, 10, 0), Children = { words, foot, graph } };
        var scroll = new ScrollViewer { Content = inside };
        scroll.SizeChanged += (_, e) => inside.MinHeight = e.NewSize.Height;
        var card = new Border { Padding = new Thickness(20), Child = scroll };
        _main.Child = behind ? Look.Scope(Hot, card) : card;
        _main.Paint(Border.BackgroundProperty, "Card");
        if (behind) _main.Background = new SolidColorBrush(Color.Parse(Hot.Bg));

        _side.Children.Clear();
        _side.Children.Add(Look.Text(behind ? "What you can do" : "Room to spare", 16));
        var props = PropertiesFile.Load(Path.Combine(vm.Folder, "server.properties"));
        string Prop(string k, string or) => props.LastOrDefault(p => p.Key == k).Value is { Length: > 0 } v ? v : or;
        void Setting(string icon, string name, string under, string find) => _side.Children.Add(Look.Row(icon, name, under, Ui.Btn("Change", () => MainWindow.Open!.Go(Biome.Settings, find))));
        Setting("globe", $"View distance is {Prop("view-distance", "10")} chunks", "Less land to send to each player", "View distance");
        Setting("clock", $"Simulation distance is {Prop("simulation-distance", "10")} chunks", "Fewer animals and crops kept busy", "Simulation distance");
        if (vm.UsesJava) Setting("bolt", $"Memory is {vm.MemoryText}", vm.IsActive ? $"{vm.RamGb:0.0} GB in use now" : "More helps with many players or mods", "Memory");
        if (known)
        {
            var slow = vm.MsptHistory.Count(v => v > 50);
            _side.Children.Add(Look.Row(slow == 0 ? "check" : "warn", slow == 0 ? "Every check was fine" : $"{slow} of the last {vm.MsptHistory.Count} checks were slow", $"{Math.Min(20, 1000 / Math.Max(ms, .01)):0.0} of 20 ticks a second right now"));
        }
    }

    /// <summary>One main cause in plain words, one button that eases it, and the smaller jobs by name.</summary>
    void AddCause(StackPanel to, ServerViewModel vm)
    {
        void Add(Control c) { c.Margin = new Thickness(0, 8, 0, 0); c.HorizontalAlignment = HorizontalAlignment.Left; to.Children.Add(c); }
        if (vm.Entry.Type == ServerType.Calcite) { Add(Look.Text("Calcite can't record what it spends its time on, so the cause can't be named. The settings on the right are the ones that help.")); return; }

        if (vm.LagReport is { } r)
        {
            Add(Look.Text(LagProfile.Title(r.Main, r.Worst), 24));
            var file = Path.Combine(vm.Folder, "server.properties");
            var props = PropertiesFile.Load(file);
            int Prop(string k) => int.TryParse(props.LastOrDefault(p => p.Key == k).Value, out var v) ? v : 10;
            var fix = LagProfile.Fix(r.Main, Prop("view-distance"), Prop("simulation-distance"));
            if (vm.WaitingForRestart.Overlaps(["view-distance", "simulation-distance"]))
                Add(Look.Text("Changed. It counts once you restart the server."));
            else
            {
                Add(Look.Text(LagProfile.Advice(r.Main)));
                if (fix is var (key, value))
                    Add(Ui.Btn($"Set {key.Replace('-', ' ')} to {value}", () =>
                    {
                        PropertiesFile.Save(file, new Dictionary<string, string> { [key] = value.ToString() });
                        vm.WaitingForRestart.Add(key);
                        Show();
                    }, true));
                else if (r.Main == LagCause.Commands)
                    Add(Ui.Btn("Open datapacks", () => MainWindow.Open!.Go(Biome.Mods, "Datapacks"), true));
            }
            if (r.Also.Count > 0) Add(Look.Text($"These add a little: {string.Join(", ", r.Also.Select(LagProfile.Short))}."));
        }
        if (vm.LagStatus != "") Add(Look.Text(vm.LagStatus));
        var find = Ui.Btn(vm.LagReport == null ? "Find the cause" : "Check again", () => _ = vm.FindLag(), vm.LagReport == null);
        find.IsEnabled = !vm.CheckingLag;
        Add(find);
    }
}
