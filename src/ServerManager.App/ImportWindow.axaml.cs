using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ServerManager.Core;

namespace ServerManager.App;

public partial class ImportWindow : Window
{
    static readonly ServerType[] Types = Enum.GetValues<ServerType>();
    readonly MainViewModel _vm;
    string? _folder;

    public ImportWindow() : this(new MainViewModel()) { } // designer only
    public ImportWindow(MainViewModel vm)
    {
        _vm = vm;
        InitializeComponent();
        Biome.Current.Dress(this);
        TypeBox.ItemsSource = new[] { "Vanilla", "Fabric", "NeoForge", "Calcite", "Other (custom jar, e.g. Spigot)", "Paper" };
    }

    ServerType Type => Types[Math.Max(0, TypeBox.SelectedIndex)];

    void Type_Changed(object? s, SelectionChangedEventArgs e)
    {
        LoaderLabel.IsVisible = LoaderBox.IsVisible = Type is ServerType.Fabric or ServerType.NeoForge;
        JarLabel.IsVisible = JarBox.IsVisible = Type is ServerType.Vanilla or ServerType.Fabric or ServerType.CustomJar or ServerType.Paper;
    }

    async void Browse_Click(object? sender, RoutedEventArgs e)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose a server folder" });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } folder) return;
        ShowError(null);
        ImportButton.IsEnabled = false;
        DetailsGrid.IsVisible = DetectText.IsVisible = EulaRow.IsVisible = false;
        FolderBox.Text = folder;

        if (_vm.IsRegistered(folder)) { ShowError("This folder is already in your server list."); return; }

        DetectResult r;
        try { r = Detector.Detect(folder); }
        catch (Exception ex) { ShowError(ex.Message); return; }

        _folder = folder;
        NameBox.Text = Path.GetFileName(folder.TrimEnd('/', '\\'));
        TypeBox.SelectedIndex = Array.IndexOf(Types, r.Type);
        VersionBox.Text = r.McVersion;
        LoaderBox.Text = r.LoaderVersion;
        JarBox.Text = r.Jar;
        DetectText.Text = r.Type == ServerType.CustomJar
            ? "This looks like a server type the app doesn't fully support yet (for example Spigot or Forge). It can still run the jar."
            : $"Detected a {r.Type} server{(r.McVersion != "" ? $" for Minecraft {r.McVersion}" : "")}. Fix anything that's wrong below.";
        DetailsGrid.IsVisible = DetectText.IsVisible = true;
        EulaRow.IsVisible = !Installers.EulaAccepted(folder);
        ImportButton.IsEnabled = true;
    }

    async void Import_Click(object? sender, RoutedEventArgs e)
    {
        if (_folder == null) return;
        var jar = (JarBox.Text ?? "").Trim();
        if (JarBox.IsVisible && !File.Exists(Path.Combine(_folder, jar))) { ShowError($"\"{jar}\" wasn't found in the folder."); return; }
        if (Type == ServerType.NeoForge && !Directory.Exists(Path.Combine(_folder, "libraries", "net", "neoforged", "neoforge", (LoaderBox.Text ?? "").Trim())))
        { ShowError("That NeoForge version isn't installed in this folder."); return; }

        ImportButton.IsEnabled = false;
        var mc = (VersionBox.Text ?? "").Trim();
        var entry = new ServerEntry
        {
            Name = (NameBox.Text ?? "").Trim() is { Length: > 0 } n ? n : "Server",
            Folder = _folder,
            Type = Type,
            McVersion = mc,
            LoaderVersion = (LoaderBox.Text ?? "").Trim(),
            Jar = jar,
            Imported = true,
            JavaMajor = Type == ServerType.Calcite ? 0 : mc == "" ? 21 : await Installers.JavaFor(mc),
        };
        if (EulaRow.IsVisible && EulaBox.IsChecked == true) Installers.AcceptEula(_folder);
        Close(entry);
    }

    void ShowError(string? msg)
    {
        ErrorText.Text = msg;
        ErrorText.IsVisible = msg != null;
    }

    void Cancel_Click(object? sender, RoutedEventArgs e) => Close(null);
}
