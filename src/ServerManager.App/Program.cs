using Avalonia;
using ServerManager.Core;

namespace ServerManager.App;

static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        _instance = SingleInstance.Claim(SingleInstance.DefaultName, quiet: args.Contains(Autostart.TrayArg));
        if (_instance == null) return; // already running: that copy shows its window
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        Release();
    }

    static SingleInstance? _instance;

    public static void Listen(Action opened) { if (_instance != null) _instance.Opened += opened; }

    public static void Release() { _instance?.Dispose(); _instance = null; }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
