using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>The icon by the clock: the app stays there while servers run, sends pop-ups and holds gaming mode.</summary>
static class Tray
{
    static IClassicDesktopStyleApplicationLifetime? _desktop;
    static MainWindow? _window;
    static NativeMenuItem? _gaming;
    static TrayIcon? _icon;
    static bool _quitting, _saidHidden;

    static MainViewModel Vm => (MainViewModel)_window!.DataContext!;

    public static void Start(Application app, IClassicDesktopStyleApplicationLifetime desktop, MainWindow window, bool hidden)
    {
        (_desktop, _window) = (desktop, window);
        desktop.ShutdownMode = ShutdownMode.OnMainWindowClose; // hiding the window keeps the app running
        if (!hidden) desktop.MainWindow = window;
        else { PhonePanel.Apply(Vm); Vm.ServePacks(); } // the window isn't opened, so it can't do these itself

        var open = new NativeMenuItem("Open");
        open.Click += (_, _) => Show();
        _gaming = new NativeMenuItem("Gaming mode") { ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = AppSettings.Current.GamingMode };
        _gaming.Click += (_, _) => Gaming(!AppSettings.Current.GamingMode);
        var quit = new NativeMenuItem("Quit");
        quit.Click += (_, _) => _ = Quit(ask: true);
        using var picture = AssetLoader.Open(new Uri("avares://MCServerManager/Assets/app.ico"));
        _icon = new TrayIcon { Icon = new WindowIcon(picture), ToolTipText = "MC Server Manager", Menu = new NativeMenu { open, _gaming, new NativeMenuItemSeparator(), quit } };
        _icon.Clicked += (_, _) => Show();
        TrayIcon.SetIcons(app, [_icon]);

        // Windows is shutting down or signing out: save and stop the servers first.
        desktop.ShutdownRequested += (_, e) =>
        {
            if (Vm.Servers.All(s => s.IsStopped)) return;
            e.Cancel = true;
            _ = Quit(ask: false);
        };

        try { Autostart.Refresh(); } catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
    }

    public static void Show()
    {
        if (_desktop == null || _window == null) return;
        _desktop.MainWindow ??= _window;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <summary>True when closing the window only hid it.</summary>
    public static bool Hide(bool running)
    {
        // With nothing running there's nothing to stay for, unless the app is meant to be there all the time.
        if (_quitting || _window == null || _icon == null || !AppSettings.Current.Tray || !(running || Autostart.Enabled)) return false;
        _window.Hide();
        if (!_saidHidden) Notify("Still running", "MC Server Manager is by the clock. Right-click its icon to quit.", problem: false);
        _saidHidden = true;
        return true;
    }

    static async Task Quit(bool ask)
    {
        if (_quitting) return;
        if (ask && Vm.Servers.FirstOrDefault(s => s.IsBusy) is { } busy)
        {
            Show();
            await Dialogs.Message(_window!, "Wait a moment", $"{busy.Name} is still busy ({busy.BusyText}). Quit when that has finished.");
            return;
        }
        var running = Vm.Servers.Where(s => !s.IsStopped).ToList();
        if (ask && running.Count > 0)
        {
            Show();
            if (await Dialogs.Choose(_window!, "Servers are still running", $"{running.Count} server(s) are running. Quitting will save and stop them first.", "Stop servers and quit", "Cancel") != 0) return;
        }
        _quitting = true;
        await Task.WhenAll(running.Select(s => s.Process.Stop()));
        _desktop!.Shutdown();
    }

    /// <summary>A Windows pop-up, unless the user is already looking at the app.</summary>
    public static void Notify(string title, string text, bool problem)
    {
        var wanted = AppSettings.Current.Notifications;
        if (_window is null or { IsVisible: true, IsActive: true } || wanted == "Off" || (wanted == "Problems only" && !problem)) return;
        Toast.Show(title, text);
    }

    public static void Gaming(bool on)
    {
        AppSettings.Current.GamingMode = on;
        AppSettings.Current.Save();
        if (_gaming != null) _gaming.IsChecked = on;
        if (_window != null) foreach (var s in Vm.Servers) s.Process.LowPriority = on;
    }

    /// <summary>The rows this adds to the app's own settings.</summary>
    public static IEnumerable<Control> Rows()
    {
        var keep = new Switch(AppSettings.Current.Tray, "Keep running in the tray", on => { AppSettings.Current.Tray = on; AppSettings.Current.Save(); });
        yield return Look.Row("home", "Keep running in the tray", "Closing the window leaves your servers on", keep);
        if (OperatingSystem.IsWindows())
            yield return Look.Row("sun", "Start with Windows", "Opens in the tray when you sign in", new Switch(Autostart.Enabled, "Start with Windows", on => Autostart.Enabled = on));
        yield return Look.Row("game", "Gaming mode", "Your game gets the processor before your servers do", new Switch(AppSettings.Current.GamingMode, "Gaming mode", Gaming));
        string[] kinds = ["Everything", "Problems only", "Off"];
        var pick = new ComboBox { ItemsSource = kinds, SelectedIndex = Math.Max(0, Array.IndexOf(kinds, AppSettings.Current.Notifications)), MinWidth = 100 };
        pick.SelectionChanged += (_, _) => { AppSettings.Current.Notifications = kinds[pick.SelectedIndex]; AppSettings.Current.Save(); };
        yield return Look.Row("chat", "Windows notifications", "Crashes, failed backups and who joins", pick);
    }
}
