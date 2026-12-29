using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ServerManager.Core;

namespace ServerManager.App;

public partial class NewServerWindow : Window
{
    static readonly ServerType[] Types = [ServerType.Vanilla, ServerType.Fabric, ServerType.NeoForge, ServerType.Paper, ServerType.Calcite];
    bool _busy;
    int _loadId;

    public NewServerWindow()
    {
        InitializeComponent();
        Biome.Current.Dress(this);
        TypeBox.ItemsSource = new[] { "Vanilla", "Fabric (mods)", "NeoForge (mods)", "Paper (plugins)", "Calcite (vanilla, no Java needed)" };
        NameBox.TextChanged += (_, _) => UpdateFolder();
        TypeBox.SelectedIndex = 0;
        UpdateFolder();
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
    }

    ServerType Type => Types[Math.Max(0, TypeBox.SelectedIndex)];
    bool HasLoader => Type is ServerType.Fabric or ServerType.NeoForge;

    string TargetFolder()
    {
        var name = AppPaths.SafeName(NameBox.Text ?? "", "Server");
        var folder = Path.Combine(AppPaths.ServersDir, name);
        for (int i = 2; Directory.Exists(folder); i++) folder = Path.Combine(AppPaths.ServersDir, $"{name} ({i})");
        return folder;
    }

    void UpdateFolder() => FolderText.Text = TargetFolder();

    void Type_Changed(object? s, SelectionChangedEventArgs e)
    {
        LoaderLabel.IsVisible = LoaderBox.IsVisible = HasLoader;
        RamLabel.IsVisible = RamRow.IsVisible = Type != ServerType.Calcite;
        SnapshotsBox.IsVisible = Type != ServerType.Calcite;
        TypeNote.Text = Type switch
        {
            ServerType.Fabric => "Lightweight mod loader. Most performance mods (Lithium, etc.) are Fabric.",
            ServerType.NeoForge => "Mod loader for big content mods. Installing takes a few minutes the first time.",
            ServerType.Paper => "A faster server that runs plugins. Phones and consoles can join it too, on the Connect page.",
            ServerType.Calcite => "A from-scratch server that plays like vanilla. Beta, latest Minecraft only, no mods. Datapacks and resource packs work.",
            _ => "The official Minecraft server, no mods.",
        };
        _ = LoadVersions();
    }

    void Snapshots_Changed(object? s, RoutedEventArgs e) => _ = LoadVersions();
    void Version_Changed(object? s, SelectionChangedEventArgs e) => _ = LoadLoaders();
    void Eula_Changed(object? s, RoutedEventArgs e) => UpdateCanCreate();
    void Ram_Changed(object? s, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e) =>
        RamText.Text = RamSlider.Value >= 1024 ? $"{RamSlider.Value / 1024:0.##} GB" : $"{RamSlider.Value} MB";

    void UpdateCanCreate() =>
        CreateButton.IsEnabled = !_busy && EulaBox.IsChecked == true && VersionBox.SelectedItem != null
            && (!HasLoader || LoaderBox.SelectedItem != null);

    async Task LoadVersions()
    {
        var id = ++_loadId;
        ShowError(null);
        VersionBox.ItemsSource = null;
        LoaderBox.ItemsSource = null;
        VersionBox.PlaceholderText = "Loading...";
        try
        {
            var list = await Installers.GameVersions(Type, SnapshotsBox.IsChecked == true);
            if (id != _loadId) return;
            VersionBox.ItemsSource = list;
            VersionBox.SelectedIndex = list.Count > 0 ? 0 : -1;
            VersionBox.PlaceholderText = list.Count > 0 ? "" : "No versions found";
        }
        catch (Exception ex)
        {
            if (id != _loadId) return;
            VersionBox.PlaceholderText = "Couldn't load";
            ShowError(ex is InvalidOperationException ? ex.Message : $"Couldn't load versions. Check your internet connection. ({ex.Message})");
        }
        UpdateCanCreate();
    }

    async Task LoadLoaders()
    {
        var id = _loadId;
        LoaderBox.ItemsSource = null;
        if (!HasLoader || VersionBox.SelectedItem is not string mc) { UpdateCanCreate(); return; }
        LoaderBox.PlaceholderText = "Loading...";
        try
        {
            var list = await Installers.LoaderVersions(Type, mc, SnapshotsBox.IsChecked == true);
            if (id != _loadId || VersionBox.SelectedItem as string != mc) return;
            LoaderBox.ItemsSource = list;
            LoaderBox.SelectedIndex = list.Count > 0 ? 0 : -1;
            LoaderBox.PlaceholderText = list.Count > 0 ? "" : "None for this version";
        }
        catch (Exception ex)
        {
            LoaderBox.PlaceholderText = "Couldn't load";
            ShowError($"Couldn't load loader versions. ({ex.Message})");
        }
        LoaderBox.SelectionChanged -= LoaderSel;
        LoaderBox.SelectionChanged += LoaderSel;
        UpdateCanCreate();
    }

    void LoaderSel(object? s, SelectionChangedEventArgs e) => UpdateCanCreate();

    void ShowError(string? msg)
    {
        ErrorText.Text = msg;
        ErrorText.IsVisible = msg != null;
    }

    async void Create_Click(object? sender, RoutedEventArgs e)
    {
        var folder = TargetFolder();
        var entry = new ServerEntry
        {
            Name = (NameBox.Text ?? "").Trim() is { Length: > 0 } n ? n : "Server",
            Folder = folder,
            Type = Type,
            McVersion = (string)VersionBox.SelectedItem!,
            LoaderVersion = HasLoader ? (string)LoaderBox.SelectedItem! : "",
            MemoryMb = (int)RamSlider.Value,
        };

        SetBusy(true);
        ShowError(null);
        var status = new Progress<string>(t => StatusText.Text = t);
        var pct = new Progress<double>(p => { Progress.IsIndeterminate = p < 0; if (p >= 0) Progress.Value = p; });
        void Log(string line) => Dispatcher.UIThread.Post(() =>
        {
            LogBox.IsVisible = true;
            LogBox.Text += line + "\n";
            LogBox.CaretIndex = LogBox.Text.Length;
        });

        try
        {
            await Installers.Install(entry, status, pct, Log);
            // Fetch Java now so the first start is quick.
            if (entry.Type != ServerType.Calcite) await JavaManager.EnsureJava(entry.JavaMajor, status, pct);
            Installers.AcceptEula(folder);
            _busy = false; // otherwise the Closing guard cancels this Close and the dialog hangs on "Done"
            Close(entry);
        }
        catch (Exception ex)
        {
            ShowError($"Setup failed: {ex.Message}");
            // We created this folder ourselves moments ago, so it's safe to remove the partial install.
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (IOException) { }
            SetBusy(false);
        }
    }

    void SetBusy(bool busy)
    {
        _busy = busy;
        ProgressPanel.IsVisible = busy || LogBox.IsVisible;
        NameBox.IsEnabled = TypeBox.IsEnabled = VersionBox.IsEnabled = LoaderBox.IsEnabled = SnapshotsBox.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        UpdateCanCreate();
    }

    async void ChangeFolder_Click(object? sender, RoutedEventArgs e)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Where should new servers be saved?" });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;
        AppPaths.RememberServersDir(path);
        UpdateFolder();
    }

    void Cancel_Click(object? sender, RoutedEventArgs e) => Close(null);
}
