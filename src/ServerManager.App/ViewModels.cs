using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ServerManager.Core;

namespace ServerManager.App;

public partial class MainViewModel : ObservableObject
{
    public ObservableCollection<ServerViewModel> Servers { get; } = [];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSelection))] private ServerViewModel? _selected;
    public bool HasSelection => Selected != null;

    public MainViewModel()
    {
        foreach (var e in ServerRegistry.Load()) Servers.Add(new ServerViewModel(e, Save));
        Selected = Servers.FirstOrDefault();
    }

    public void Save() => ServerRegistry.Save(Servers.Select(s => s.Entry));

    public void Add(ServerEntry e)
    {
        var vm = new ServerViewModel(e, Save);
        Servers.Add(vm);
        Selected = vm;
        Save();
    }

    public void Remove(ServerViewModel vm)
    {
        Servers.Remove(vm);
        Selected = Servers.FirstOrDefault();
        Save();
    }

    public bool IsRegistered(string folder) =>
        Servers.Any(s => Path.GetFullPath(s.Entry.Folder).TrimEnd('/', '\\')
            .Equals(Path.GetFullPath(folder).TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase));
}

public partial class ServerViewModel : ObservableObject
{
    const int MaxLines = 5000;
    public ServerEntry Entry { get; }
    public ServerProcess Process { get; }
    readonly Action _save;
    readonly List<string> _lines = [];
    readonly List<string> _pending = [];
    readonly DispatcherTimer _flush;

    public static int MaxMemoryMb { get; } =
        Math.Max(2048, (int)(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024 / 1024 / 512 * 512));

    public static double MaxMemorySlider => MaxMemoryMb;

    [ObservableProperty] private string _consoleText = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SendCommand))] private string _commandText = "";

    public ServerViewModel(ServerEntry entry, Action save)
    {
        Entry = entry;
        _save = save;
        Process = new ServerProcess(entry);
        Process.Output += line => { lock (_pending) _pending.Add(line); };
        Process.StateChanged += () => Dispatcher.UIThread.Post(() =>
        {
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(StatusBrush));
            OnPropertyChanged(nameof(IsStopped));
            OnPropertyChanged(nameof(IsActive));
            StartCommand.NotifyCanExecuteChanged();
            StopCommand.NotifyCanExecuteChanged();
            RestartCommand.NotifyCanExecuteChanged();
            KillCommand.NotifyCanExecuteChanged();
            SendCommand.NotifyCanExecuteChanged();
        });
        // Batch console updates so a chatty server doesn't freeze the window.
        _flush = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => Flush());
        _flush.Start();
    }

    void Flush()
    {
        lock (_pending)
        {
            if (_pending.Count == 0) return;
            _lines.AddRange(_pending);
            _pending.Clear();
        }
        if (_lines.Count > MaxLines) _lines.RemoveRange(0, _lines.Count - MaxLines);
        ConsoleText = string.Join('\n', _lines);
    }

    public void Refresh() => OnPropertyChanged(nameof(Summary));
    public bool CanChangeVersion => Entry.Type is ServerType.Vanilla or ServerType.Fabric or ServerType.NeoForge;
    public string Name => Entry.Name;
    public string Summary => Entry.Summary;
    public string Folder => Entry.Folder;
    public bool IsStopped => Process.State == ServerState.Stopped;
    public bool IsActive => !IsStopped;

    public string StatusText => Process.State switch
    {
        ServerState.Starting => "Starting",
        ServerState.Running => "Running",
        ServerState.Stopping => "Stopping",
        _ => "Stopped",
    };

    public IBrush StatusBrush => Process.State switch
    {
        ServerState.Running => Brushes.LimeGreen,
        ServerState.Starting or ServerState.Stopping => Brushes.Orange,
        _ => Brushes.Gray,
    };

    public int MemoryMb
    {
        get => Entry.MemoryMb;
        set
        {
            var v = Math.Clamp(value / 256 * 256, 512, MaxMemoryMb);
            if (v == Entry.MemoryMb) return;
            Entry.MemoryMb = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MemoryText));
            _save();
        }
    }

    public string MemoryText => Entry.MemoryMb >= 1024 ? $"{Entry.MemoryMb / 1024.0:0.##} GB" : $"{Entry.MemoryMb} MB";

    public bool AutoRestart
    {
        get => Entry.AutoRestart;
        set { Entry.AutoRestart = value; OnPropertyChanged(); _save(); }
    }

    public string ExtraJvmArgs
    {
        get => Entry.ExtraJvmArgs;
        set { Entry.ExtraJvmArgs = value; OnPropertyChanged(); _save(); }
    }

    public bool UsesJava => Entry.Type != ServerType.Calcite;

    [RelayCommand(CanExecute = nameof(IsStopped))]
    async Task Start()
    {
        if (!Installers.EulaAccepted(Entry.Folder))
        {
            lock (_pending) _pending.Add("[Manager] The Minecraft EULA hasn't been accepted for this server. Tick \"I accept\" in the bar above to continue.");
            EulaNeeded = true;
            return;
        }
        await Process.Start();
    }

    [ObservableProperty] private bool _eulaNeeded;

    [RelayCommand]
    async Task AcceptEula()
    {
        Installers.AcceptEula(Entry.Folder);
        EulaNeeded = false;
        await Start();
    }

    [RelayCommand(CanExecute = nameof(IsActive))] Task Stop() => Process.Stop();
    [RelayCommand(CanExecute = nameof(IsActive))] Task Restart() => Process.Restart();
    [RelayCommand(CanExecute = nameof(IsActive))] void Kill() => Process.Kill();

    bool CanSend() => Process.State is ServerState.Running or ServerState.Starting && !string.IsNullOrWhiteSpace(CommandText);

    [RelayCommand(CanExecute = nameof(CanSend))]
    void Send()
    {
        Process.Send(CommandText.TrimStart('/'));
        CommandText = "";
    }

    [RelayCommand]
    void OpenFolder() =>
        System.Diagnostics.Process.Start(new ProcessStartInfo(Entry.Folder) { UseShellExecute = true });

    [RelayCommand]
    void ClearConsole()
    {
        _lines.Clear();
        ConsoleText = "";
    }
}
