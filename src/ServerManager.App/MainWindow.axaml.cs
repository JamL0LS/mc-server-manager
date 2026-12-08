using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ServerManager.Core;

namespace ServerManager.App;

public partial class MainWindow : Window
{
    bool _closingHandled;
    MainViewModel Vm => (MainViewModel)DataContext!;

    public MainWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.Selected)) { ShowConsole(); LoadTab(); } };
            foreach (var s in vm.Servers) s.Crashed += OnCrash;
            vm.Servers.CollectionChanged += (_, e) => { foreach (ServerViewModel s in e.NewItems ?? Array.Empty<ServerViewModel>()) s.Crashed += OnCrash; };
            ShowConsole();
        };
    }

    void Tabs_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.Source == Tabs) LoadTab();
    }

    void ShowConsole()
    {
        ConsoleLog.SetSource(Vm.Selected?.Lines);
        Spark.SetSource(Vm.Selected?.MsptHistory);
    }

    async void OnCrash(ServerViewModel s, CrashResult r)
    {
        var willRestart = s.Entry.AutoRestart ? "\n\nAuto-restart will try to start it again." : "";
        var choice = await Dialogs.Choose(this, $"{s.Name} crashed", r.Summary + willRestart, "OK", "Show me the mods");
        if (choice == 1) { Vm.Selected = s; Tabs.SelectedIndex = 2; }
    }

    // Tabs read files from disk, so they reload whenever they're shown.
    void LoadTab()
    {
        if (Vm.Selected is { } s && (Tabs.SelectedItem as TabItem)?.Content is IServerTab tab) tab.Load(s);
    }

    async void NewServer_Click(object? sender, RoutedEventArgs e)
    {
        var entry = await new NewServerWindow().ShowDialog<ServerEntry?>(this);
        if (entry != null) Vm.Add(entry);
    }

    async void Modpack_Click(object? sender, RoutedEventArgs e)
    {
        if (await ModpackWindow.Show(this) is { } entry) Vm.Add(entry);
    }

    async void ChangeVersion_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm.Selected is not { } s) return;
        if (await UpdateWindow.Show(this, s.Entry)) { Vm.Save(); s.Refresh(); LoadTab(); }
    }

    async void Import_Click(object? sender, RoutedEventArgs e)
    {
        var entry = await new ImportWindow(Vm).ShowDialog<ServerEntry?>(this);
        if (entry != null) Vm.Add(entry);
    }

    async void Remove_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm.Selected is not { } s) return;
        if (!s.IsStopped)
        {
            await Dialogs.Message(this, "Stop the server first", "Stop the server before removing it.");
            return;
        }
        var choice = await Dialogs.Choose(this, $"Remove \"{s.Name}\"?",
            "Removing only takes it off this list. The server's files stay where they are, so you can import it again later.",
            "Remove from list", "Cancel");
        if (choice == 0) Vm.Remove(s);
    }

    void Command_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Vm.Selected?.SendCommand.CanExecute(null) == true)
            Vm.Selected.SendCommand.Execute(null);
    }

    async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        var running = Vm.Servers.Where(s => !s.IsStopped).ToList();
        if (_closingHandled || running.Count == 0) return;
        e.Cancel = true;
        var choice = await Dialogs.Choose(this, "Servers are still running",
            $"{running.Count} server(s) are running. Closing will save and stop them first.",
            "Stop servers and close", "Cancel");
        if (choice != 0) return;
        Title = "MC Server Manager - stopping servers...";
        await Task.WhenAll(running.Select(s => s.Process.Stop()));
        _closingHandled = true;
        Close();
    }
}

static class Dialogs
{
    public static Task Message(Window owner, string title, string text) => Choose(owner, title, text, "OK");

    /// <summary>Small modal with buttons; returns the index of the clicked button, or -1 if closed.</summary>
    public static async Task<int> Choose(Window owner, string title, string text, params string[] buttons)
    {
        var result = -1;
        var win = new Window
        {
            Title = title, Width = 440, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        for (int i = 0; i < buttons.Length; i++)
        {
            int idx = i;
            var b = new Button { Content = buttons[i] };
            if (i == 0) b.Classes.Add("accent");
            b.Click += (_, _) => { result = idx; win.Close(); };
            row.Children.Add(b);
        }
        win.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(20), Spacing = 16,
            Children =
            {
                new TextBlock { Text = title, FontSize = 16, FontWeight = Avalonia.Media.FontWeight.SemiBold },
                new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                row,
            },
        };
        await win.ShowDialog(owner);
        return result;
    }
}
