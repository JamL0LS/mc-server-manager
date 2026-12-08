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
        Opened += async (_, _) =>
        {
            AppUpdate.CleanUp();
            PhonePanel.Apply(Vm);
            try { if (await AppUpdate.Check() is { } r) ShowUpdate(r); } catch (Exception) { } // offline: stay quiet
        };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.Selected))
            {
                // Mods and Configs are hidden for Vanilla and Calcite; don't leave one of them open.
                if (Tabs.SelectedItem is TabItem { IsVisible: false }) Tabs.SelectedIndex = 0;
                ShowConsole(); LoadTab();
            } };
            foreach (var s in vm.Servers) s.Crashed += OnCrash;
            vm.Servers.CollectionChanged += (_, e) => { foreach (ServerViewModel s in e.NewItems ?? Array.Empty<ServerViewModel>()) s.Crashed += OnCrash; };
            ShowConsole();
        };
    }

    void PhonePanel_Click(object? sender, RoutedEventArgs e) => _ = PhonePanelWindow.Show(this, Vm);

    AppRelease? _release;

    void ShowUpdate(AppRelease r)
    {
        _release = r;
        UpdateButton.Content = $"Update to v{r.Version}";
        UpdateButton.Classes.Add("accent");
    }

    async void Update_Click(object? sender, RoutedEventArgs e)
    {
        UpdateStatus.IsVisible = true;
        UpdateButton.IsEnabled = false;
        try
        {
            if (_release == null)
            {
                UpdateStatus.Text = "Checking...";
                if (await AppUpdate.Check() is not { } r) { UpdateStatus.Text = $"You have the latest version (v{AppUpdate.Current})."; return; }
                ShowUpdate(r);
                UpdateStatus.Text = "";
            }
            var rel = _release!;
            var notes = rel.Notes.Length > 1500 ? rel.Notes[..1500] + "..." : rel.Notes;
            if (Vm.Servers.Any(s => !s.IsStopped))
                notes += "\n\nYour running servers will be stopped first.";
            if (await Dialogs.Choose(this, $"Update to v{rel.Version}?", notes, "Update now", "Not now") != 0) return;
            foreach (var s in Vm.Servers.Where(s => !s.IsStopped)) { UpdateStatus.Text = $"Stopping {s.Name}..."; await s.Process.Stop(); }
            await AppUpdate.Install(rel, new Progress<double>(p => UpdateStatus.Text = $"Downloading... {p:P0}"));
            _closingHandled = true;
            Close();
        }
        catch (Exception ex)
        {
            UpdateStatus.Text = $"Update failed: {ex.Message}";
        }
        finally { UpdateButton.IsEnabled = true; }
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
        if (choice == 1) { Vm.Selected = s; Tabs.SelectedItem = ModsItem; }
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
