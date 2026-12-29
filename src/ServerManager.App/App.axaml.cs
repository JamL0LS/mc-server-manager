using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace ServerManager.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Show unexpected errors instead of closing the app, and keep a log of them for bug reports.
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            e.Handled = true;
            try
            {
                Directory.CreateDirectory(ServerManager.Core.AppPaths.DataDir);
                File.AppendAllText(Path.Combine(ServerManager.Core.AppPaths.DataDir, "errors.log"), $"{DateTime.Now:u}\n{e.Exception}\n\n");
            }
            catch (IOException) { }
            Tray.Show(); // the message needs the window on screen
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } w })
                _ = Dialogs.Message(w, "Something went wrong",
                    $"{e.Exception.Message}\n\nThe app kept running. Details were saved to errors.log in %LOCALAPPDATA%\\MCServerManager.");
        };
        Sounds.Attach();
        // At its small size the pixel font only stays readable with smooth edges.
        Avalonia.Controls.Control.LoadedEvent.AddClassHandler<Avalonia.Controls.TopLevel>((t, _) =>
            Avalonia.Media.RenderOptions.SetTextRenderingMode(t, Avalonia.Media.TextRenderingMode.Antialias));
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var hidden = desktop.Args?.Contains(ServerManager.Core.Autostart.TrayArg) == true;
            Tray.Start(this, desktop, new MainWindow { DataContext = new MainViewModel() }, hidden);
            Program.Listen(() => Avalonia.Threading.Dispatcher.UIThread.Post(Tray.Show));
        }
        base.OnFrameworkInitializationCompleted();
    }
}
