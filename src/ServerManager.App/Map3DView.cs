using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using ServerManager.Core;
using Content_ = ServerManager.Core.Content;

namespace ServerManager.App;

/// <summary>
/// BlueMap's 3D map, shown inside the World page. It keeps running when you look elsewhere, so it stays
/// up to date, until it's turned off, another world is picked or the app closes.
/// </summary>
class Map3DView : UserControl
{
    // One map at a time for the whole app; pages are rebuilt, this stays.
    // shortcut: if the app is killed from Task Manager, BlueMap's Java keeps running; tie it to a Windows job object if that happens.
    static BlueMap? _run;
    static bool _starting, _ready;
    static int _generation;
    static string _progress = "", _error = "", _errorWorld = "";

    readonly NativeWebView _web = new() { IsVisible = false };
    readonly TextBlock _text = Look.Text("");
    readonly Button _button;
    readonly Border _card;
    readonly DispatcherTimer _timer;
    ServerViewModel? _vm;
    bool _asking;

    static Map3DView() => AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();

    public Map3DView(Biome colours)
    {
        _button = Ui.Btn("", Press, true);
        _button.HorizontalAlignment = HorizontalAlignment.Center;
        _text.TextAlignment = TextAlignment.Center;
        _card = new Border
        {
            Child = new StackPanel { Spacing = 12, Children = { _text, _button } }, Padding = new Thickness(16), CornerRadius = new CornerRadius(10),
            MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        }.Paint(Border.BackgroundProperty, "Bg");
        _web.EnvironmentRequested += (_, e) =>
        {
            // Without this the browser part makes a folder next to the .exe.
            if (e is WindowsWebView2EnvironmentRequestedEventArgs w) w.UserDataFolder = Path.Combine(AppPaths.DataDir, "webview");
        };
        Content = new Panel { Children = { Look.Scope(colours, _card), _web } };
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => _ = Tick());
        _timer.Stop();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    public void Open(ServerViewModel vm)
    {
        _vm = vm;
        _timer.Start();
        _ = Tick();
    }

    public void Close()
    {
        _timer.Stop();
        _web.IsVisible = false;
    }

    public void Reload() { if (_web.IsVisible) _web.Refresh(); }

    /// <summary>Opens the same map in the normal web browser.</summary>
    public static void OpenInBrowser()
    {
        if (_run is { Running: true } r && _ready)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(r.Address) { UseShellExecute = true });
    }

    /// <summary>Ends BlueMap, which also lets go of the world's files.</summary>
    public static void Stop()
    {
        _generation++; // a start that's still under way is thrown away when it finishes
        _run?.Dispose();
        (_run, _ready, _starting, _error) = (null, false, false, "");
    }

    async Task Tick()
    {
        if (_vm is not { } vm || !IsEffectivelyVisible) return;
        var world = Content_.WorldDir(vm.Entry);
        if (!AppSettings.Current.Map3dAccepted)
        {
            Say("The 3D map is made by BlueMap. Turning it on downloads BlueMap, Java 25 if it's missing, and Minecraft's game file from Mojang. " +
                "By turning it on you accept Mojang's EULA and confirm that you own Minecraft: Java Edition.", "Turn on the 3D map");
            _asking = true;
            return;
        }
        if (_run != null && _run.World != world) Stop();
        if (_run is { Running: false } dead)
        {
            var why = dead.LastLine;
            Stop();
            (_error, _errorWorld) = ($"BlueMap stopped. {why}", world);
        }
        if (_error != "" && _errorWorld == world) { Say(_error, "Try again"); return; }
        if (_run == null)
        {
            if (vm.BusyText != "") { Say("The 3D map starts when the current job is done."); return; } // a restore or reset may be replacing files
            if (!_starting) _ = Begin(vm.Entry, world);
            Say(_progress);
            return;
        }
        var run = _run;
        if (!_ready)
        {
            Say($"Getting the 3D map ready. The first time takes a few minutes.\n{run.LastLine}");
            var ready = await run.Ready();
            if (run != _run || !ready) return;
            _ready = true;
        }
        if (_web.Source?.ToString() != run.Address) _web.Source = new Uri(run.Address);
        (_card.IsVisible, _web.IsVisible) = (false, true);
    }

    static async Task Begin(ServerEntry e, string world)
    {
        var generation = _generation;
        (_starting, _progress, _error) = (true, "Starting the 3D map...", "");
        try
        {
            var run = await BlueMap.Start(e, new Progress<string>(s => _progress = s));
            if (generation != _generation) { run.Dispose(); return; }
            _run = run;
        }
        catch (Exception ex) { if (generation == _generation) (_error, _errorWorld) = ($"Couldn't start the 3D map: {ex.Message}", world); }
        finally { if (generation == _generation) _starting = false; }
    }

    void Say(string text, string button = "")
    {
        _asking = false;
        (_card.IsVisible, _web.IsVisible) = (true, false);
        _text.Text = text;
        _button.Content = button;
        _button.IsVisible = button != "";
    }

    void Press()
    {
        if (_asking)
        {
            AppSettings.Current.Map3dAccepted = true;
            AppSettings.Current.Save();
        }
        else _error = "";
        _ = Tick();
    }
}
