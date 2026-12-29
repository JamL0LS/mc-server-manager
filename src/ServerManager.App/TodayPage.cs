using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>What's going on, in plain sentences. The underlined words open the page they're about.</summary>
class TodayPage : UserControl, IServerTab
{
    record Link(string Text, int Page, string? View = null);

    readonly StackPanel _stack = new() { Spacing = 10, Margin = new Thickness(56, 14, 24, 16) };
    ServerViewModel? _vm;
    string _shown = "";

    public TodayPage()
    {
        Content = new ScrollViewer { Content = _stack };
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => { if (IsEffectivelyVisible) Refresh(); });
        AttachedToVisualTree += (_, _) => timer.Start();
        DetachedFromVisualTree += (_, _) => timer.Stop();
        timer.Stop();
    }

    public void Load(ServerViewModel vm)
    {
        _vm = vm;
        _lastBackup = BackupRestore.List(vm.Entry).FirstOrDefault()?.LastWriteTime;
        Refresh();
    }

    DateTime? _lastBackup;

    void Refresh()
    {
        if (_vm is not { } vm) return;
        var (title, lines) = Say(vm);
        var key = title + "\n" + string.Join("\n", lines.Select(l => string.Concat(l.Select(p => p is Link k ? $"[{k.Text}]" : p)))) + vm.IsStopped + vm.IsBusy + MainWindow.Open?.UpdateReady + vm.Name;
        if (key == _shown) return; // nothing new to say, so nothing moves
        _shown = key;
        _stack.Children.Clear();
        _stack.Children.Add(new TextBlock { Text = title.Replace(", and ", ",\nand "), FontSize = 32, LineHeight = 40, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left });
        foreach (var l in lines) _stack.Children.Add(Sentence(l));

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        void Add(string text, Action a, bool accent = false, bool enabled = true)
        {
            var b = Ui.Btn(text, a, accent);
            b.Classes.Add("round");
            if (!accent) b.Classes.Add("card");
            b.IsEnabled = enabled;
            b.Margin = new Thickness(0, 0, 10, 10);
            buttons.Children.Add(b);
        }
        if (vm.IsStopped) Add("Start the server", () => _ = MainWindow.Open!.Power(), true);
        if (vm.IsRunning && vm.Waiting.FirstOrDefault() is { } asks)
            Add($"Let {asks} in", () => { vm.Process.Send(PlayerLists.Command("whitelist add", asks)); vm.Waiting.Remove(asks); vm.LastNote = $"{asks} can join now."; Refresh(); }, true);
        Add("Copy invite", async () =>
        {
            var host = vm.Entry.Domain;
            if (host == "") try { host = await Task.Run(Reach.PublicIp); } catch (Exception) { host = null; }
            await TopLevel.GetTopLevel(this)!.Clipboard!.SetTextAsync(ShareTab.Invite(vm.Entry, host));
            vm.LastNote = "Invite copied. Paste it to your friends.";
        });
        Add("Back up now", async () => { await vm.BackupNow(); if (_vm == vm) Load(vm); }, enabled: !vm.IsBusy);
        if (MainWindow.Open?.UpdateReady is { } v) Add($"Update the app to v{v}", () => _ = MainWindow.Open.UpdateApp());
        _stack.Children.Add(buttons);
    }

    (string Title, List<object[]> Lines) Say(ServerViewModel vm)
    {
        var on = vm.OnlinePlayers.ToList();
        var behind = vm.IsRunning && vm.MsptHistory.LastOrDefault() > 50;
        var title = vm.Process.State switch
        {
            ServerState.Running => (behind ? "Your server is falling behind, and " : "Your server is running well, and ") + on.Count switch
            {
                0 => "nobody is on it right now.",
                1 => "one person is on it.",
                var n => $"{Number(n)} people are on it.",
            },
            ServerState.Starting => "Your server is starting.",
            ServerState.Stopping => "Your server is saving the world and stopping.",
            _ => vm.CrashText != "" ? "Your server crashed." : "Your server is stopped. Nobody can join right now.",
        };

        var lines = new List<object[]>();
        if (vm.CrashText != "") lines.Add([vm.CrashText + " The", new Link("logs", Biome.Console, "Logs"), "have the details."]);
        if (vm.Waiting.FirstOrDefault() is { } asks) lines.Add([new Link(asks, Biome.Players, asks), "tried to join but isn't on the whitelist."]);
        if (on.Count > 0)
        {
            var parts = new List<object>();
            foreach (var (n, i) in on.Take(6).Select((n, i) => (n, i)))
            {
                if (i > 0) parts.Add(i == on.Count - 1 ? "and" : ",");
                parts.Add(new Link(n, Biome.Players, n));
            }
            if (on.Count > 6) parts.Add($"and {on.Count - 6} more");
            parts.Add(on.Count == 1 ? "is playing." : "are playing.");
            lines.Add([.. parts]);
        }
        if (vm.LagAt is { } lag) lines.Add(["It", new Link("fell behind", Biome.Lag), $"at {lag:t}."]);
        var now = DateTime.Now;
        if (vm.Entry.Schedules.Select(t => (Task: t, At: t.NextRun(now))).Where(t => t.At != null).OrderBy(t => t.At).FirstOrDefault() is { At: { } at } next)
            lines.Add(["The next", new Link(next.Task.Kind switch { "Backup" => "backup", "Restart" => "restart", "Broadcast" => "message", "Event" => "party event", _ => "command" }, Biome.Events), $"is {When(at, now)}."]);
        lines.Add(_lastBackup is { } b ? ["The last", new Link("backup", Biome.World), $"was made {When(b, now)}."] : ["There is no", new Link("backup", Biome.World), "yet."]);
        lines.Add(["See how", new Link("friends can join", Biome.Connect), "."]);
        return (title, lines);
    }

    static string When(DateTime t, DateTime now) => (t.Date - now.Date).Days switch
    {
        0 => $"today at {t:t}", 1 => $"tomorrow at {t:t}", -1 => $"yesterday at {t:t}", _ => $"on {t:d MMMM} at {t:t}",
    };

    static string Number(int n) => n < 10 ? new[] { "", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" }[n] : n.ToString();

    static WrapPanel Sentence(object[] parts)
    {
        var p = new WrapPanel { MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
        for (int i = 0; i < parts.Length; i++)
        {
            // No space before "," or "."
            var tight = i + 1 < parts.Length && parts[i + 1] is "," or ".";
            if (parts[i] is Link k)
            {
                var b = new Button { Content = k.Text, Classes = { "link", "ownsound" }, Margin = new Thickness(0, 0, tight ? 0 : 6, 4),
                    BorderBrush = new ImmutableSolidColorBrush(Color.Parse(Biome.All[k.Page].Tile.Split(' ')[k.Page == Biome.Mods ? 1 : 0])) };
                b.Click += (_, _) => MainWindow.Open!.Go(k.Page, k.View);
                p.Children.Add(b);
                continue;
            }
            var words = ((string)parts[i]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var w in words)
                p.Children.Add(new TextBlock { Text = w, FontSize = 16, Margin = new Thickness(0, 2, 6, 4) });
        }
        return p;
    }
}

/// <summary>The first screen, before there is a server.</summary>
class WelcomePage : UserControl
{
    public WelcomePage(MainWindow w)
    {
        var buttons = Ui.Row(Ui.Btn("New server", () => _ = w.NewServer(), true), Ui.Btn("Install a modpack", () => _ = w.NewModpack()), Ui.Btn("Import a server folder", () => _ = w.Import()));
        foreach (var b in buttons.Children) b.Classes.Add("round");
        foreach (var b in buttons.Children.Skip(1)) b.Classes.Add("card");
        Content = new StackPanel { Spacing = 16, Margin = new Thickness(56, 20, 24, 16), Children =
        {
            new TextBlock { Text = "You don't have a server yet.", FontSize = 32, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = "Make a new one, or add a server folder you already have.", FontSize = 16, TextWrapping = TextWrapping.Wrap },
            buttons,
        } };
    }
}
