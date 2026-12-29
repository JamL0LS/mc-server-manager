using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>Scheduled tasks as redstone lines: when on the left, what happens on the right.</summary>
public class EventsPage : UserControl, IServerTab
{
    static readonly string[] Kinds = ["Restart", "Broadcast", "Backup", "Command"], KindNames = ["Restart the server", "Tell everyone", "Back up", "Run a command"];
    readonly StackPanel _lines = new() { Spacing = 24, Margin = new Thickness(24, 16, 24, 24) }, _today = new() { Spacing = 10 };
    readonly TextBlock _error = Look.Text("").Paint(TextBlock.ForegroundProperty, "Bad");
    ServerViewModel? _vm;

    public EventsPage()
    {
        Margin = new Thickness(-24, -14, -24, -26); // the stone wall fills the page
        var side = new Border { Width = 280, Padding = new Thickness(16, 16, 6, 6), BorderThickness = new Thickness(3, 0, 0, 0), Child = new ScrollViewer { Content = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 10, 0), Children = { _today, AddForm() } } } }
            .Paint(Border.BackgroundProperty, "Card").Paint(Border.BorderBrushProperty, "Ink");
        Content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { new StoneWall(), new ScrollViewer { Content = _lines }, Look.At(side, 1) } };
    }

    public void Load(ServerViewModel vm)
    {
        _vm = vm;
        Show();
    }

    void Show()
    {
        var vm = _vm!;
        var now = DateTime.Now;
        _lines.Children.Clear();
        if (vm.Entry.Schedules.Count == 0)
            _lines.Children.Add(new StackPanel { Spacing = 6, Children = { Look.Title("Nothing is planned"), Look.Text("Add a backup, restart, message or command on the right.") } });
        foreach (var t in vm.Entry.Schedules.ToList()) _lines.Children.Add(Line(vm, t, now));
        if (vm.Entry.Schedules.Count > 0) _lines.Children.Add(Look.Card(Look.Text($"Players get a warning a minute before a restart. {(vm.Entry.KeepBackups > 0 ? $"The newest {vm.Entry.KeepBackups} planned backups are kept." : "Every backup is kept.")} The app has to be open for all of this."), 10, 0));

        _today.Children.Clear();
        _today.Children.Add(Look.Text("Later today", 16));
        var soon = vm.Entry.Schedules.Select(t => (Task: t, At: t.NextRun(now))).Where(t => t.At?.Date == now.Date).OrderBy(t => t.At).Take(6).ToList();
        foreach (var (t, at) in soon)
            _today.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("72,*"), Children = { new TextBlock { Text = $"{at:t}" }, Look.At(new TextBlock { Text = What(t).Title, TextTrimming = TextTrimming.CharacterEllipsis }, 1) } });
        if (soon.Count == 0) _today.Children.Add(Ui.Muted("Nothing more today."));
    }

    static (string Icon, string Title, string Text) What(ScheduledTask t) => t.Kind switch
    {
        "Backup" => ("save", "Back up the server", "Goes in the backups folder"),
        "Restart" => ("undo", "Restart the server", "Only if it's running"),
        "Broadcast" => ("chat", "Tell everyone", $"\"{t.Text}\""),
        _ => ("term", "Run a command", t.Text),
    };

    Control Line(ServerViewModel vm, ScheduledTask t, DateTime now)
    {
        var (icon, title, text) = What(t);
        var chip = new Panel { VerticalAlignment = VerticalAlignment.Center };
        var wire = new Wire { On = t.Enabled, Height = 12, VerticalAlignment = VerticalAlignment.Center };
        void Chip()
        {
            chip.Children.Clear();
            chip.Children.Add(t.NextRun(DateTime.Now) is { } at ? Look.Chip($"On, next {(at.Date == now.Date ? "today" : at.Date == now.Date.AddDays(1) ? "tomorrow" : $"{at:d MMM}")} at {at:t}", "Acc", "AccInk") : Look.Chip("Off", "Card", "Ink"));
        }
        Chip();
        var on = new Switch(t.Enabled, $"{title} on", v => { t.Enabled = v; vm.SaveEntry(); wire.On = v; Show(); });
        var top = Ui.Row(new TextBlock { Text = title, FontSize = 16, VerticalAlignment = VerticalAlignment.Center }, chip);
        top.Spacing = 12;
        var right = Ui.Row(on, Look.Small("x", $"Remove {title}", () => { vm.Entry.Schedules.Remove(t); vm.SaveEntry(); Show(); }));
        right.Spacing = 10;
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 10), Children = { top, Look.At(right, 1) } };
        var run = new Grid { ColumnDefinitions = new ColumnDefinitions("5*,3*,5*"), Children =
        {
            Look.At(wire, 1), Block("clock", "When", t.Daily ? $"Every day at {t.Time}" : t.EveryMinutes == 1 ? "Every minute" : $"Every {t.EveryMinutes} minutes", ""), Look.At(Block(icon, "Then", title, text), 2),
        } };
        return new StackPanel { Children = { head, run } };
    }

    static Border Block(string icon, string step, string title, string text)
    {
        var name = Ui.Row(Look.Icon(icon, 16), Ui.Muted(step));
        var p = new StackPanel { Spacing = 4, Children = { name, Look.Text(title) } };
        if (text != "") p.Children.Add(new TextBlock { Text = text, Opacity = .7, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 });
        return new Border { Child = p, Padding = new Thickness(14, 12), BorderThickness = new Thickness(3), MinHeight = 82 }.Paint(Border.BackgroundProperty, "Card").Paint(Border.BorderBrushProperty, "Ink");
    }

    Control AddForm()
    {
        var kind = new ComboBox { ItemsSource = KindNames, SelectedIndex = 2, HorizontalAlignment = HorizontalAlignment.Stretch };
        var when = new ComboBox { ItemsSource = new[] { "Every day at", "Every so many minutes" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var time = new TextBox { Text = "04:00" };
        var text = new TextBox { Watermark = "Message", IsVisible = false };
        ToolTip.SetTip(time, "24-hour time (18:30 or 18:30:15 with seconds), or 6:30 PM");
        kind.SelectionChanged += (_, _) => { text.IsVisible = kind.SelectedIndex is 1 or 3; text.Watermark = kind.SelectedIndex == 1 ? "Message" : "Command"; };
        when.SelectionChanged += (_, _) => time.Text = when.SelectedIndex == 0 ? "04:00" : "60";
        var add = Ui.Btn("Add it", () =>
        {
            if (_vm is not { } vm) return;
            var t = new ScheduledTask { Kind = Kinds[kind.SelectedIndex], Daily = when.SelectedIndex == 0, Text = text.Text?.Trim() ?? "" };
            if (t.Daily)
            {
                // 24-hour first; "6:30 PM" style also works.
                var input = (time.Text ?? "").Trim();
                if (TimeSpan.TryParse(input, out var ts) && ts >= TimeSpan.Zero && ts.TotalHours < 24) t.Time = ts.ToString(ts.Seconds > 0 ? @"hh\:mm\:ss" : @"hh\:mm");
                else if (DateTime.TryParse(input, CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out var dt)) t.Time = dt.ToString(dt.Second > 0 ? "HH:mm:ss" : "HH:mm");
                else { _error.Text = "Use a time like 18:30 or 18:30:15 (24-hour), or 6:30 PM."; return; }
            }
            else if (!int.TryParse(time.Text, out var m) || m < 1) { _error.Text = "Enter how many minutes between runs."; return; }
            else t.EveryMinutes = m;
            if (t.Kind is "Broadcast" or "Command" && t.Text == "") { _error.Text = "Type the message or command."; return; }
            _error.Text = "";
            vm.Entry.Schedules.Add(t);
            vm.SaveEntry();
            Show();
        }, true);
        (add.HorizontalAlignment, add.HorizontalContentAlignment, add.Height, add.CornerRadius) = (HorizontalAlignment.Stretch, HorizontalAlignment.Center, 40, new CornerRadius(0));
        return new StackPanel { Spacing = 8, Margin = new Thickness(0, 12, 0, 0), Children = { Look.Text("Plan something", 16), kind, when, time, text, _error, add } };
    }
}

/// <summary>A line of redstone. Lit when it's on; switching it on sends the light along it.</summary>
class Wire : Control
{
    static readonly IBrush Base = Brush("#5A0D08"), Dark = Brush("#7A130C"), Lit = Brush("#FF2A17"), LitBase = Brush("#A3140A");
    static IBrush Brush(string c) => new SolidColorBrush(Color.Parse(c));
    bool _on;
    double _reach = 1;

    public bool On
    {
        get => _on;
        set { if (_on == value) return; _on = value; Motion.Run(this, this, "light", 400, 0, Motion.Out, t => { _reach = t; InvalidateVisual(); }); }
    }

    public override void Render(DrawingContext ctx)
    {
        var lit = Bounds.Width * (_on ? _reach : 1 - _reach);
        ctx.FillRectangle(Base, new Rect(Bounds.Size));
        ctx.FillRectangle(LitBase, new Rect(0, 0, lit, Bounds.Height));
        for (double x = 2; x < Bounds.Width; x += 12) ctx.FillRectangle(x < lit ? Lit : Dark, new Rect(x, 3, Math.Min(8, Bounds.Width - x), Bounds.Height - 6));
    }
}

/// <summary>The lines between the stone blocks behind the events.</summary>
class StoneWall : Control
{
    static readonly IBrush Gap = new SolidColorBrush(Color.Parse("#A9A9A9"));

    public override void Render(DrawingContext ctx)
    {
        for (double x = 48; x < Bounds.Width; x += 48) ctx.FillRectangle(Gap, new Rect(x, 0, 2, Bounds.Height));
        for (double y = 48; y < Bounds.Height; y += 48) ctx.FillRectangle(Gap, new Rect(0, y, Bounds.Width, 2));
    }
}
