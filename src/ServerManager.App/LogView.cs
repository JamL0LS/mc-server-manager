using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>Colour-coded log list with a search box and level filter. Works on a live or a fixed set of lines.</summary>
public class LogView : UserControl
{
    static readonly IBrush Info = Brush("#E9DCC9"), Warn = Brush("#F0B35A"), Error = Brush("#FF7B6B"), Chat = Brush("#9BD39B"), Mgr = Brush("#D9A26E");
    static IBrush Brush(string c) => new SolidColorBrush(Color.Parse(c));

    readonly ObservableCollection<LogLine> _shown = [];
    readonly TextBox _search = new() { Watermark = "Search the log", MinWidth = 220 };
    readonly ComboBox _level = new() { ItemsSource = new[] { "Everything", "Warnings and errors", "Errors only", "Chat and joins" }, SelectedIndex = 0 };
    readonly CheckBox _follow = new() { Content = "Follow new lines", IsChecked = true };
    readonly ListBox _list;
    ObservableCollection<LogLine>? _source;

    public LogView()
    {
        _list = new ListBox
        {
            ItemsSource = _shown,
            SelectionMode = SelectionMode.Multiple,
            Background = Brush("#1C130E"),
            ItemTemplate = new FuncDataTemplate<LogLine>((l, _) => new TextBlock
            {
                Text = l?.Text, TextWrapping = TextWrapping.Wrap, FontSize = 12,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace"),
                Foreground = l?.Level switch { LogLevel.Warn => Warn, LogLevel.Error => Error, LogLevel.Chat => Chat, LogLevel.Manager => Mgr, _ => Info },
            }),
        };
        // Tight rows, like a terminal.
        _list.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.OfType(x, typeof(ListBoxItem)))
        {
            Setters = { new Avalonia.Styling.Setter(ListBoxItem.PaddingProperty, new Thickness(8, 1)), new Avalonia.Styling.Setter(MinHeightProperty, 0.0) },
        });
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.C && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { _ = Copy(_list.SelectedItems!.Cast<LogLine>()); e.Handled = true; }
        };
        var copySel = new MenuItem { Header = "Copy selected lines" };
        copySel.Click += (_, _) => _ = Copy(_list.SelectedItems!.Cast<LogLine>());
        var copyAll = new MenuItem { Header = "Copy all shown lines" };
        copyAll.Click += (_, _) => _ = Copy(_shown);
        _list.ContextMenu = new ContextMenu { ItemsSource = new[] { copySel, copyAll } };

        _search.TextChanged += (_, _) => Rebuild();
        _level.SelectionChanged += (_, _) => Rebuild();
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 6), Children = { _search, _level, _follow } };
        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(_list);
        Content = dock;
    }

    public void SetSource(ObservableCollection<LogLine>? source)
    {
        if (_source != null) _source.CollectionChanged -= OnChanged;
        _source = source;
        if (_source != null) _source.CollectionChanged += OnChanged;
        Rebuild();
    }

    public void SetLines(IEnumerable<string> lines) =>
        SetSource(new ObservableCollection<LogLine>(lines.Select(l => new LogLine(l, LogParse.Classify(l)))));

    bool Matches(LogLine l)
    {
        var q = _search.Text;
        if (!string.IsNullOrEmpty(q) && !l.Text.Contains(q, StringComparison.OrdinalIgnoreCase)) return false;
        return _level.SelectedIndex switch
        {
            1 => l.Level is LogLevel.Warn or LogLevel.Error,
            2 => l.Level == LogLevel.Error,
            3 => l.Level == LogLevel.Chat,
            _ => true,
        };
    }

    void Rebuild()
    {
        _shown.Clear();
        foreach (var l in _source ?? []) if (Matches(l)) _shown.Add(l);
        ScrollEnd();
    }

    void OnChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                foreach (LogLine l in e.NewItems!) if (Matches(l)) _shown.Add(l);
                ScrollEnd();
                break;
            case NotifyCollectionChangedAction.Remove:
                foreach (LogLine l in e.OldItems!) _shown.Remove(l);
                break;
            default: Rebuild(); break;
        }
    }

    void ScrollEnd()
    {
        if (_follow.IsChecked == true && _shown.Count > 0) _list.ScrollIntoView(_shown.Count - 1);
    }

    async Task Copy(IEnumerable<LogLine> lines)
    {
        var text = string.Join(Environment.NewLine, lines.Select(l => l.Text));
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb && text != "") await cb.SetTextAsync(text);
    }
}

/// <summary>Tiny MSPT graph: the last values as a line, with the 50 ms "can't keep up" mark.</summary>
public class Sparkline : Control
{
    ObservableCollection<double>? _values;

    public void SetSource(ObservableCollection<double>? values)
    {
        if (_values != null) _values.CollectionChanged -= Redraw;
        _values = values;
        if (_values != null) _values.CollectionChanged += Redraw;
        InvalidateVisual();
    }

    void Redraw(object? s, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width; var h = Bounds.Height;
        ctx.FillRectangle(new SolidColorBrush(Color.Parse("#1C130E")), new Rect(0, 0, w, h), 4);
        var vals = _values?.ToList() ?? [];
        var max = Math.Max(60, vals.DefaultIfEmpty(0).Max() * 1.1);
        double Y(double v) => h - 2 - (v / max) * (h - 4);
        ctx.DrawLine(new Pen(new SolidColorBrush(Color.Parse("#66FF7B6B")), 1, DashStyle.Dash), new Point(0, Y(50)), new Point(w, Y(50)));
        if (vals.Count < 2) return;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            for (int i = 0; i < vals.Count; i++)
            {
                var p = new Point(w * i / 59.0, Y(vals[i]));
                if (i == 0) g.BeginFigure(p, false); else g.LineTo(p);
            }
        }
        var color = vals[^1] > 50 ? "#FF7B6B" : "#C08552";
        ctx.DrawGeometry(null, new Pen(new SolidColorBrush(Color.Parse(color)), 2), geo);
    }
}
