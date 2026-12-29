using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ServerManager.App;

/// <summary>A row of choices where the highlight slides to the picked one, with the picked view below.</summary>
class Views : UserControl, IServerTab
{
    readonly (string Name, Control View, Func<ServerViewModel, bool>? When)[] _views;
    readonly Border _pill = new() { CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left };
    readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    readonly Panel _body = new();
    ServerViewModel? _vm;
    int _at = -1;

    public Views(params (string Name, Control View, Func<ServerViewModel, bool>? When)[] views)
    {
        _views = views;
        _pill.Paint(Border.BackgroundProperty, "Acc");
        for (int i = 0; i < views.Length; i++)
        {
            var at = i;
            var b = new Button { Content = views[i].Name, Classes = { "flat", "ownsound" } };
            b.Click += (_, _) => { Sounds.Play(at == _at ? "tap" : "pick"); Pick(at); };
            _row.Children.Add(b);
        }
        var top = new Panel { Margin = new Thickness(0, 0, 0, 12), Children = { _pill, _row } };
        DockPanel.SetDock(top, Dock.Top);
        Content = new DockPanel { Children = { top, _body } };
        _row.LayoutUpdated += (_, _) => MovePill(false);
    }

    /// <summary>Opens a view by name, for links from other pages.</summary>
    public void Pick(string name) => Pick(Array.FindIndex(_views, v => v.Name == name));

    void Pick(int i)
    {
        if (i < 0 || i == _at) return;
        _at = i;
        for (int k = 0; k < _views.Length; k++) ((Button)_row.Children[k]).Paint(ForegroundProperty, k == i ? "AccInk" : "Ink");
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
        if (to.Width == 0 || to == _pillAt) return;
        var from = _pillAt.Width == 0 || !slide ? to : _pillAt;
        _pillAt = to;
        Motion.Run(this, _pill, "slide", 280, 0, Motion.Out, t =>
        {
            _pill.Margin = new Thickness(from.X + (to.X - from.X) * t, 0, 0, 0);
            _pill.Width = from.Width + (to.Width - from.Width) * t;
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

/// <summary>The live console with how hard the server is working.</summary>
class ConsoleView : UserControl, IServerTab
{
    readonly LogView _log = new();
    readonly TextBlock _load = new() { VerticalAlignment = VerticalAlignment.Center };
    ServerViewModel? _vm;

    public ConsoleView()
    {
        var clear = Ui.Btn("Clear", () => _vm?.ClearConsoleCommand.Execute(null));
        DockPanel.SetDock(clear, Dock.Right);
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { clear, _load } };
        DockPanel.SetDock(top, Dock.Top);
        Content = new DockPanel { Children = { top, _log } };
    }

    public void Load(ServerViewModel vm)
    {
        if (_vm == vm) return;
        if (_vm != null) _vm.PropertyChanged -= Changed;
        _vm = vm;
        vm.PropertyChanged += Changed;
        _log.SetSource(vm.Lines);
        ShowLoad();
    }

    void Changed(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ServerViewModel.UsageText) or nameof(ServerViewModel.TpsText) or nameof(ServerViewModel.StatusText)) ShowLoad();
    }

    void ShowLoad() => _load.Text = string.Join("  ·  ", new[] { _vm!.StatusText, _vm.UsageText, _vm.TpsText }.Where(t => t != ""));
}

/// <summary>How long each tick takes, and when the server fell behind.</summary>
class LagPage : UserControl, IServerTab
{
    readonly TextBlock _title = new() { Classes = { "h1" }, TextWrapping = TextWrapping.Wrap }, _now = new() { TextWrapping = TextWrapping.Wrap }, _warning = new() { TextWrapping = TextWrapping.Wrap };
    readonly Sparkline _graph = new() { Height = 220 };
    ServerViewModel? _vm;

    public LagPage()
    {
        _graph.HorizontalAlignment = HorizontalAlignment.Stretch;
        _warning.Paint(TextBlock.ForegroundProperty, "Bad");
        Content = new ScrollViewer { Content = new StackPanel { Spacing = 14, Children =
        {
            _title, _now, _graph,
            Ui.Muted("Each point is 10 seconds and shows how long one tick takes. A tick has 50 ms (the dashed line). Above it, the server falls behind and players notice lag."),
            _warning,
        } } };
    }

    public void Load(ServerViewModel vm)
    {
        if (_vm != null) _vm.PropertyChanged -= Changed;
        _vm = vm;
        vm.PropertyChanged += Changed;
        _graph.SetSource(vm.MsptHistory);
        Show();
    }

    void Changed(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ServerViewModel.TpsText) or nameof(ServerViewModel.LagWarning) or nameof(ServerViewModel.StatusText)) Show();
    }

    void Show()
    {
        var vm = _vm!;
        var last = vm.MsptHistory.LastOrDefault();
        _title.Text = !vm.IsRunning ? "The server isn't running" : vm.MsptHistory.Count == 0 ? "Measuring..." : last > 50 ? "The server is falling behind" : "The server is keeping up";
        _now.Text = !vm.IsRunning ? "Start it to see how hard it works." : vm.MsptHistory.Count == 0 ? "The first numbers take about 10 seconds. Minecraft versions before 1.20.3 can't report them." : vm.TpsText;
        _warning.Text = vm.LagWarning;
    }
}
