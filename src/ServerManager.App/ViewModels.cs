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
        foreach (var e in ServerRegistry.Load()) Servers.Add(new ServerViewModel(e, Save, () => Servers));
        foreach (var s in Servers) Watch(s);
        if (Servers.Count(s => Core.Hub.OpenUp(s.Entry)) > 0) Save();
        Selected = Servers.FirstOrDefault();
        // The front door asks from its own threads; the answers come from the window's.
        Door = new FrontDoor(
            k => Dispatcher.UIThread.InvokeAsync(() => Knocked(k)).GetTask(),
            id => Servers.FirstOrDefault(s => s.Entry.Id == id)?.Entry, Download);
        ApplyDoor();
        // Quick, so a game's time is close and a portal answers at once.
        new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => CollectReports()).Start();
        // Checks scheduled tasks every second, so times with seconds run on the dot.
        new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            ApplyDoor();
            TickHub();
            foreach (var s in Servers)
            {
                s.RunDueTasks(DateTime.Now);
                s.TickSleep(Door.Playing(s.Entry.Id), DateTime.Now);
            }
        }).Start();
    }

    public FrontDoor Door { get; }
    /// <summary>Why the front door isn't listening although a server is on it, or "".</summary>
    public string DoorError { get; private set; } = "";
    List<ServerViewModel> Connected => Servers.Where(s => s.Entry.DoorName != "").ToList();
    public bool IsDoorDefault(ServerViewModel vm) => DoorRules.Pick(Connected, "", AppSettings.Current.DoorDefault) == vm;

    /// <summary>Listens on the shared port only while some server is on it.</summary>
    public void ApplyDoor()
    {
        if (!Servers.Any(s => s.Entry.DoorName != "")) { Door.Dispose(); DoorError = ""; return; }
        try { Door.Start(); DoorError = ""; }
        catch (System.Net.Sockets.SocketException) { DoorError = "Port 25565 is in use by another program, so nobody can join through your one address. Close it, and the app takes over by itself."; }
    }

    public void ServePacks()
    {
        foreach (var s in Servers)
            try { PackHost.Register(s.Entry); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { s.Log($"Couldn't hand out the resource pack: {ex.Message}"); }
    }

    public void Save() => ServerRegistry.Save(Servers.Select(s => s.Entry));

    public void Add(ServerEntry e)
    {
        var vm = new ServerViewModel(e, Save, () => Servers);
        Watch(vm);
        Servers.Add(vm);
        Selected = vm;
        Save();
    }

    public void Remove(ServerViewModel vm)
    {
        DoorRules.Disconnect(vm.Entry); // an imported copy elsewhere must get its own port back
        Servers.Remove(vm);
        ApplyDoor();
        Selected = Servers.FirstOrDefault();
        Save();
    }

    public bool IsRegistered(string folder) =>
        Servers.Any(s => Path.GetFullPath(s.Entry.Folder).TrimEnd('/', '\\')
            .Equals(Path.GetFullPath(folder).TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase));
}

public partial class ServerViewModel : ObservableObject, IDoorServer
{
    const int MaxLines = 5000;
    public ServerEntry Entry { get; }
    public ServerProcess Process { get; }
    readonly Action _save;
    readonly List<string> _pending = [];
    readonly DispatcherTimer _flush;
    readonly Func<IEnumerable<ServerViewModel>> _all;
    DateTime _lastPoll;
    bool _tickSupported = true;
    DiscordChat? _chat;
    bool _polling, _chatWarned;
    /// <summary>The event running on this server, if any.</summary>
    public EventRun? Event { get; private set; }
    [ObservableProperty] private string _eventText = "";

    public ObservableCollection<LogLine> Lines { get; } = [];
    public ObservableCollection<double> MsptHistory { get; } = [];
    /// <summary>Names of players online now, from join/leave lines in the console.</summary>
    public ObservableCollection<string> OnlinePlayers { get; } = [];
    /// <summary>Players the whitelist kept out since the app started, newest first.</summary>
    public ObservableCollection<string> Waiting { get; } = [];
    [ObservableProperty] private string _tpsText = "";
    [ObservableProperty] private string _lagWarning = "";
    /// <summary>When the server last fell behind, and why it last crashed, for the Today page.</summary>
    public DateTime? LagAt { get; private set; }
    public string CrashText { get; private set; } = "";
    /// <summary>What the last "find the cause" run found, or why it found nothing.</summary>
    [ObservableProperty] private LagReport? _lagReport;
    [ObservableProperty] private string _lagStatus = "";
    public bool CheckingLag { get; private set; }

    /// <summary>Records ten seconds with Minecraft's own profiler and reads the result.</summary>
    public async Task FindLag()
    {
        if (CheckingLag || !IsRunning) return;
        CheckingLag = true;
        LagReport = null;
        LagStatus = "Watching the server for 10 seconds...";
        try
        {
            var since = DateTime.Now.AddSeconds(-1);
            Process.Send("perf start", echo: false);
            // The server stops by itself after 10 seconds, then writes the file.
            for (int i = 0; i < 40 && LagReport == null && IsRunning; i++)
            {
                await Task.Delay(1000);
                if (i >= 9) LagReport = LagProfile.Newest(Entry.Folder, since);
            }
            LagStatus = LagReport != null ? "" : IsRunning ? "The app got nothing it could read from the server. This needs Minecraft 1.17 or newer." : "The server stopped before it finished.";
        }
        finally { CheckingLag = false; OnPropertyChanged(nameof(CheckingLag)); }
    }

    /// <summary>The latest thing worth knowing, shown in the command bar.</summary>
    [ObservableProperty] private string _lastNote = "";
    /// <summary>What the server uses now: CPU in percent, memory in GB.</summary>
    public double Cpu { get; private set; }
    public double RamGb { get; private set; }
    [ObservableProperty] private string _usageText = "";
    /// <summary>Settings changed since the server started. They count once it restarts.</summary>
    public HashSet<string> WaitingForRestart { get; } = [];
    /// <summary>A long job (backup, restore, export) in progress, shown in the header from any tab.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsBusy))] private string _busyText = "";
    [ObservableProperty] private double _busyPercent;
    public bool IsBusy => BusyText != "";
    /// <summary>Progress reporter (0 to 1) that drives the header's progress bar. Create on the UI thread.</summary>
    public IProgress<double> BusyProgress() { BusyPercent = 0; return new Progress<double>(p => BusyPercent = p * 100); }

    public void Log(string msg) { lock (_pending) _pending.Add($"[Manager] {msg}"); }
    (TimeSpan Cpu, DateTime At)? _lastUsage;
    [ObservableProperty] private string _portConflict = "";
    int _suggestedPort;
    /// <summary>Raised on the UI thread when the server crashes, with the analysis.</summary>
    public event Action<ServerViewModel, CrashResult>? Crashed;

    public static int MaxMemoryMb { get; } =
        Math.Max(2048, (int)(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024 / 1024 / 512 * 512));

    public static double MaxMemorySlider => MaxMemoryMb;

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SendCommand))] private string _commandText = "";

    public ServerViewModel(ServerEntry entry, Action save, Func<IEnumerable<ServerViewModel>> all)
    {
        Entry = entry;
        _save = save;
        _all = all;
        Process = new ServerProcess(entry) { LowPriority = AppSettings.Current.GamingMode };
        Process.Output += line => { lock (_pending) _pending.Add(line); };
        Process.StateChanged += () => Dispatcher.UIThread.Post(() =>
        {
            if (Process.State == ServerState.Starting) _stayOff = false;
            if (Process.State is ServerState.Stopped or ServerState.Starting) WaitingForRestart.Clear();
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(PlayingText));
            OnPropertyChanged(nameof(StatusBrush));
            OnPropertyChanged(nameof(StatusBg));
            OnPropertyChanged(nameof(IsStopped));
            OnPropertyChanged(nameof(IsActive));
            StartCommand.NotifyCanExecuteChanged();
            StopCommand.NotifyCanExecuteChanged();
            RestartCommand.NotifyCanExecuteChanged();
            KillCommand.NotifyCanExecuteChanged();
            SendCommand.NotifyCanExecuteChanged();
            // Chunks an interrupted run left force loaded would cost speed for good.
            if (Process.State == ServerState.Running && PregenStop == null) Pregen.Release(Entry, c => Process.Send(c, echo: false));
            if (Process.State == ServerState.Running) Tell($"🟢 **{Entry.Name}** is online.");
            if (Process.State == ServerState.Running && Entry.EventLeftover) ClearEvent();
            if (Process.State is ServerState.Stopping or ServerState.Stopped) { Event = null; EventText = ""; _chat = null; }
            // Geyser writes its settings on its very first start, so point it at Floodgate then and have it read them again.
            if (Process.State == ServerState.Running && Entry.Crossplay && Crossplay.UseFloodgate(Entry)) Process.Send("geyser reload");
            if (Process.State == ServerState.Stopped) { TpsText = ""; MsptHistory.Clear(); OnlinePlayers.Clear(); LagReport = null; LagStatus = ""; }
        });
        Process.Exited += (code, byUser) => Dispatcher.UIThread.Post(() =>
        {
            // Only falling asleep leaves it wakeable: after a Stop, a crash or /stop it stays off.
            var slept = _sleeping;
            (_stayOff, _sleeping) = (!slept, false);
            Refresh();
            if (byUser || code == 0) { Tell(slept ? $"💤 **{Entry.Name}** is asleep. Join to wake it." : $"🔴 **{Entry.Name}** stopped."); return; }
            var r = CrashAnalyzer.Analyze(Entry, Process.StartedAt);
            CrashText = $"It crashed at {DateTime.Now:t}. {r.Summary}";
            Tray.Notify($"{Entry.Name} crashed", r.Summary, problem: true);
            Tell($"💥 **{Entry.Name}** crashed. {r.Summary}");
            Crashed?.Invoke(this, r);
        });
        OnlinePlayers.CollectionChanged += (_, _) => OnPropertyChanged(nameof(PlayingText));
        // Polls /tick query for the TPS graph; output is hidden from the console.
        new DispatcherTimer(TimeSpan.FromSeconds(10), DispatcherPriority.Background, (_, _) =>
        {
            if (Process.State != ServerState.Running || !_tickSupported) return;
            _lastPoll = DateTime.Now;
            Process.Send("tick query", echo: false);
        }).Start();
        // Live CPU and RAM for the header.
        new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => UpdateUsage()).Start();
        // Batch console updates so a chatty server doesn't freeze the window.
        _flush = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => Flush());
        _flush.Start();
        new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => TickEvent()).Start();
        new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background, (_, _) => _ = PollDiscord()).Start();
    }

    async void Tell(string message)
    {
        var problem = await DiscordChat.Tell(Entry, message);
        if (problem != "" && !_chatWarned) { _chatWarned = true; Log($"Discord: {problem}"); }
    }

    async void TellAs(string player, string message, string plain)
    {
        var problem = await DiscordChat.TellAs(Entry, player, message, plain);
        if (problem != "" && !_chatWarned) { _chatWarned = true; Log($"Discord: {problem}"); }
    }

    async Task PollDiscord()
    {
        if (_polling || !IsRunning || !Entry.DiscordChat || !Entry.HasDiscordBot) return;
        if (_chat?.Token != Entry.DiscordBotToken || _chat.Channel != Entry.DiscordChannel) (_chat, _chatWarned) = (new(Entry.DiscordBotToken, Entry.DiscordChannel), false);
        _polling = true;
        try
        {
            foreach (var m in await _chat.Poll())
            {
                if (m.FromBot || !IsRunning) continue;
                if (m.Text == "" && m.Pictures.Count == 0)
                {
                    if (!_chatWarned) { _chatWarned = true; Log("Discord: a message arrived without its text. Turn on Message Content Intent for your bot (Share page, Discord)."); }
                    continue;
                }
                Process.Send(DiscordChat.Tellraw(m), echo: false);
                foreach (var url in m.Pictures)
                    foreach (var row in await ChatPictures.Load(url)) Process.Send(row, echo: false);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            if (!_chatWarned) { _chatWarned = true; Log($"Discord: {ex.Message}"); }
        }
        finally { _polling = false; }
    }

    /// <summary>Starts an event. Returns why it can't, or "".</summary>
    public string StartEvent(PartyEvent e, int minutes, string spot)
    {
        if (!IsRunning) return "Start the server first.";
        if (Event != null) return $"{Event.Event.Name} is still running.";
        if (OnlinePlayers.Count == 0) return "Nobody is playing.";
        try { Event = new EventRun(e, minutes, spot, DateTime.Now, c => Process.Send(c, echo: false), () => OnlinePlayers.ToList()); }
        catch (ArgumentException ex) { return ex.Message; }
        Entry.EventLeftover = true;
        _save();
        EventText = Event.Status(DateTime.Now);
        Log($"Event started: {e.Name}");
        Tell($"🎉 **{e.Name}** is starting on **{Entry.Name}**!");
        return "";
    }

    public void StopEvent()
    {
        Event?.Stop();
        TickEvent();
    }

    void ClearEvent()
    {
        foreach (var c in PartyEvent.Cleanup) Process.Send(c, echo: false);
        Entry.EventLeftover = false;
        _save();
    }

    void TickEvent()
    {
        if (Event is not { } run || !IsRunning) return;
        run.Tick(DateTime.Now);
        if (!run.Done) { EventText = run.Status(DateTime.Now); return; }
        Event = null;
        EventText = "";
        Entry.EventLeftover = false;
        _save();
        Log($"Event over: {run.Event.Name}");
    }

    void UpdateUsage()
    {
        if (Process.Usage() is not { } u) { Cpu = RamGb = 0; UsageText = ""; _lastUsage = null; return; }
        var now = DateTime.Now;
        var cpu = _lastUsage is { } last
            ? (u.Cpu - last.Cpu).TotalMilliseconds / (now - last.At).TotalMilliseconds / Environment.ProcessorCount * 100
            : 0;
        _lastUsage = (u.Cpu, now);
        (Cpu, RamGb) = (Math.Clamp(cpu, 0, 100), u.Ram / 1073741824.0);
        UsageText = $"CPU {Cpu:0}%  ·  RAM {RamGb:0.0} GB";
    }

    void Flush()
    {
        List<string> batch;
        lock (_pending)
        {
            if (_pending.Count == 0) return;
            batch = [.. _pending];
            _pending.Clear();
        }
        var polling = DateTime.Now - _lastPoll < TimeSpan.FromSeconds(3);
        var toAdd = new List<LogLine>();
        foreach (var line in batch)
        {
            if (polling && MsptHistory.Count == 0 && (line.Contains("Unknown or incomplete command") || line.Contains("<--[HERE]")))
            {
                _tickSupported = false; // this Minecraft version has no /tick (before 1.20.3)
                continue;
            }
            if (LogParse.Mspt(line) is { } mspt)
            {
                MsptHistory.Add(mspt);
                if (MsptHistory.Count > 60) MsptHistory.RemoveAt(0);
                TpsText = $"TPS {Math.Min(20, 1000 / Math.Max(mspt, 0.01)):0.0}  ·  MSPT {mspt:0.0} ms";
                if (mspt > 50) LagAt = DateTime.Now;
                if (mspt > 50) LagWarning = $"⚠ Lagging at {DateTime.Now:t}: ticks take {mspt:0} ms (over 50 ms means the server can't keep up).";
                continue;
            }
            if (polling && LogParse.IsTickQueryOutput(line)) continue;
            if (Event is { } run)
            {
                run.OnLine(line);
                if (EventRun.IsNoise(LogParse.Message(line))) continue;
            }
            if (Entry.DiscordChat && Entry.HasDiscordBot && LogParse.Chat(line) is { } said)
                TellAs(said.Name, DiscordChat.Clean(said.Text), $"**{DiscordChat.Clean(said.Name)}**: {DiscordChat.Clean(said.Text)}");
            if (LogParse.IsCantKeepUp(line)) LagAt = DateTime.Now;
            if (LogParse.IsCantKeepUp(line)) LagWarning = $"⚠ Lag spike at {DateTime.Now:t}. The server fell behind.";
            if (LogParse.Joined(line) is { } j)
            {
                if (!OnlinePlayers.Contains(j)) OnlinePlayers.Add(j);
                Waiting.Remove(j);
                Tray.Notify(Entry.Name, $"{j} joined", problem: false);
                if (Entry.DiscordJoins) TellAs(j, $"➡️ joined **{Entry.Name}**", $"➡️ {j} joined **{Entry.Name}**");
            }
            else if (LogParse.Left(line) is { } l)
            {
                OnlinePlayers.Remove(l);
                if (Entry.DiscordJoins) TellAs(l, $"⬅️ left **{Entry.Name}**", $"⬅️ {l} left **{Entry.Name}**");
            }
            else if (LogParse.Refused(line) is { } r)
            {
                if (!Waiting.Contains(r)) Waiting.Insert(0, r);
                LastNote = $"{r} wants to join. Let them in on Players.";
            }
            var level = LogParse.Classify(line);
            toAdd.Add(new LogLine(line, level));
            if (level is LogLevel.Manager or LogLevel.Chat) LastNote = LogParse.Message(line);
        }
        // A huge burst (modded startup) replaces the console in one go instead of thousands of single removals.
        if (toAdd.Count >= MaxLines) { Lines.Clear(); toAdd = toAdd[^MaxLines..]; }
        foreach (var l in toAdd) Lines.Add(l);
        while (Lines.Count > MaxLines) Lines.RemoveAt(0);
    }

    bool _stayOff, _sleeping;
    readonly IdleClock _idle = new();

    ServerState IDoorServer.State => Process.State;
    public bool Asleep => Entry.SleepWhenEmpty && Entry.DoorName != "" && IsStopped && !_stayOff;
    bool IDoorServer.Busy => IsBusy;
    // Calcite and custom jars may never print the "Done" line, so for them the port decides.
    public bool Ready => Process.State == ServerState.Running || Process.State == ServerState.Starting && !Process.CanCancelStart;

    void IDoorServer.Wake(string player)
    {
        Log($"{player} is joining, so the server is waking up.");
        if (StartCommand.CanExecute(null)) StartCommand.Execute(null);
    }

    public void TickSleep(int connections, DateTime now)
    {
        if (!Entry.SleepWhenEmpty || Entry.DoorName == "") return;
        if (!_idle.Due(Ready && !IsBusy && PregenStop == null && Event == null, Math.Max(connections, OnlinePlayers.Count), Entry.SleepMinutes, now) || _sleeping) return;
        _sleeping = true;
        Log($"Nobody has been on for {Entry.SleepMinutes} minutes, so the server is going to sleep.");
        _ = Process.Stop();
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(PlayingText));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Icon));
        OnPropertyChanged(nameof(HasIcon));
    }

    public bool HasMods => Entry.Type is not (ServerType.Vanilla or ServerType.Calcite or ServerType.Paper);
    public bool HasPlugins => Entry.Type == ServerType.Paper || Entry.Type == ServerType.CustomJar && Directory.Exists(Content.PluginsDir(Entry));
    public string TypeLetter => Entry.Type switch { ServerType.CustomJar => "J", var t => t.ToString()[..1] };
    public IBrush TypeBrush => new SolidColorBrush(Color.Parse(Entry.Type switch
    {
        ServerType.Vanilla => "#6FAE4A", ServerType.Fabric => "#C9A26B", ServerType.NeoForge => "#D9773F",
        ServerType.Calcite => "#6FA8C9", ServerType.Paper => "#C9534F", _ => "#8C7462",
    }));

    /// <summary>The server's own server-icon.png, if it has one.</summary>
    public Avalonia.Media.Imaging.Bitmap? Icon
    {
        get
        {
            var p = Path.Combine(Entry.Folder, "server-icon.png");
            var stamp = File.Exists(p) ? File.GetLastWriteTimeUtc(p) : default;
            if (stamp == _iconStamp) return _icon; // decode once, not on every binding read
            _iconStamp = stamp;
            try { _icon = stamp == default ? null : new Avalonia.Media.Imaging.Bitmap(p); } catch (Exception) { _icon = null; }
            return _icon;
        }
    }
    Avalonia.Media.Imaging.Bitmap? _icon;
    DateTime _iconStamp;
    public bool HasIcon => File.Exists(Path.Combine(Entry.Folder, "server-icon.png"));
    public void SaveEntry() => _save();
    public bool CanChangeVersion => Entry.Type is ServerType.Vanilla or ServerType.Fabric or ServerType.NeoForge or ServerType.Paper;
    public string Name => Entry.Name;
    public string Summary => Entry.Summary;
    public string Folder => Entry.Folder;
    public bool IsStopped => Process.State == ServerState.Stopped;
    public bool IsActive => !IsStopped;
    public bool IsRunning => Process.State == ServerState.Running;

    public string StatusText => Process.State switch
    {
        ServerState.Starting => "Starting",
        ServerState.Running => "Running",
        ServerState.Stopping => "Stopping",
        _ => Asleep ? "Asleep" : "Stopped",
    };

    /// <summary>The line under the server's name.</summary>
    public string PlayingText => Process.State != ServerState.Running ? StatusText
        : OnlinePlayers.Count == 0 ? "Nobody playing" : $"{OnlinePlayers.Count} playing";

    public IBrush StatusBg => new SolidColorBrush(((ISolidColorBrush)StatusBrush).Color, 0.18);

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

    // Versions Adoptium publishes; picking one downloads it on next start.
    public static int[] JavaVersions { get; } = [8, 11, 17, 21, 25];
    public string JavaHint => $"Recommended for {Entry.McVersion}: Java {Versions.GuessJava(Entry.McVersion)}";

    public int JavaMajor
    {
        get => Entry.JavaMajor;
        set { if (value == 0 || value == Entry.JavaMajor) return; Entry.JavaMajor = value; OnPropertyChanged(); _save(); }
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
        if (IsBusy) { Log($"Not started yet. Wait for this to finish: {BusyText}"); return; } // a trim or restore is changing the files
        if (!Installers.EulaAccepted(Entry.Folder))
        {
            Log("The Minecraft EULA hasn't been accepted for this server. Tick \"I accept\" in the bar above to continue.");
            EulaNeeded = true;
            return;
        }
        var port = Ports.ServerPort(Entry);
        var other = _all().FirstOrDefault(s => s != this && !s.IsStopped && Ports.ServerPort(s.Entry) == port);
        var door = port == DoorRules.Port && _all().Any(s => s.Entry.DoorName != "");
        if (other != null || door || !Ports.IsFree(port))
        {
            var taken = _all().Where(s => s != this).Select(s => Ports.ServerPort(s.Entry));
            _suggestedPort = Ports.NextFree(port, taken);
            PortConflict = other != null
                ? $"Port {port} is already used by \"{other.Name}\". Two servers can't share a port."
                : door ? $"Port {port} is your one address. Give this server another port, or put it on the one address too."
                : $"Port {port} is already in use by another program.";
            return;
        }
        PortConflict = "";
        if (PackHost.IsHosting(Entry) && Entry.DoorName == "")
            Log("Players can't get your resource pack. Choose it again under Connect > Resource pack.");
        else if (PackHost.IsHosting(Entry) && await WorldTools.Host(Entry) is { } host) // the public IP may have changed
        {
            PackHost.Readdress(Entry, host);
            if (Process.State != ServerState.Stopped || IsBusy) return; // changed while we looked
        }
        _tickSupported = true;
        LagWarning = "";
        LagAt = null;
        CrashText = "";
        if (Entry.Crossplay) Crossplay.UseFloodgate(Entry);
        await Process.Start();
        _save(); // one-time start options were used up
    }

    [RelayCommand]
    async Task FixPort()
    {
        PropertiesFile.Save(Path.Combine(Entry.Folder, "server.properties"),
            new Dictionary<string, string> { ["server-port"] = _suggestedPort.ToString() });
        Log($"Changed this server's port to {_suggestedPort}. Friends connect with your-address:{_suggestedPort}.");
        PortConflict = "";
        await Start();
    }

    public string FixPortLabel => $"Use port {_suggestedPort} instead";
    partial void OnPortConflictChanged(string value) => OnPropertyChanged(nameof(FixPortLabel));

    /// <summary>Set while land is being made ahead of time.</summary>
    public CancellationTokenSource? PregenStop { get; private set; }
    public double PregenDone { get; private set; }
    public string PregenText { get; private set; } = "";

    public async Task Pregenerate(int x, int z, int radius)
    {
        if (PregenStop != null || !IsRunning) return;
        var stop = PregenStop = new CancellationTokenSource();
        (PregenDone, PregenText) = (0, "Starting...");
        void Send(string c) => Process.Send(c, echo: false);
        var kept = new List<(int X, int Z)>();
        void Hear(string line) { lock (kept) kept.AddRange(Pregen.Loaded(line)); }
        try
        {
            Pregen.Release(Entry, Send);
            // Note what is force loaded already, so it can stay that way.
            Process.Output += Hear;
            Send("forceload query");
            await Task.Delay(2000, stop.Token);
            Process.Output -= Hear;
            var told = -1;
            await new Pregen(Entry, Send, () => IsRunning).Run(x, z, radius, kept, new Progress<(int Done, int Total)>(p =>
            {
                if (PregenStop != stop) return; // reported after the end
                PregenDone = (double)p.Done / p.Total;
                PregenText = $"{PregenDone:P0} done ({p.Done * 256:N0} of {p.Total * 256:N0} chunks).";
                if ((int)(PregenDone * 10) is var tenth && tenth != told) { told = tenth; Log($"Making land: {PregenText}"); }
            }), stop.Token);
            PregenText = "Done. The land is made.";
        }
        catch (OperationCanceledException) { PregenText = "Stopped. Start again to carry on."; }
        catch (Exception ex) { PregenText = ex.Message; }
        finally
        {
            Process.Output -= Hear;
            PregenStop = null;
            Log($"Making land: {PregenText}");
        }
    }

    readonly HashSet<ScheduledTask> _runningTasks = [];

    public async void RunDueTasks(DateTime now)
    {
        foreach (var t in Entry.Schedules.Where(t => !_runningTasks.Contains(t) && t.IsDue(now)).ToList())
        {
            t.LastRun = now;
            _save();
            _runningTasks.Add(t);
            try { await RunTask(t); }
            catch (Exception ex) { Log($"Scheduled task failed: {ex.Message}"); }
            finally { _runningTasks.Remove(t); }
        }
    }

    async Task RunTask(ScheduledTask t)
    {
        var running = Process.State == ServerState.Running;
        Log($"Scheduled: {t.Describe()}");
        switch (t.Kind)
        {
            case "Broadcast" when running: Process.Send($"say {t.Text}"); break;
            case "Command" when running: Process.Send(t.Text.TrimStart('/')); break;
            case "Restart" when running:
                Process.Send("say Server restarting in 1 minute");
                await Task.Delay(TimeSpan.FromSeconds(50));
                Process.Send("say Restarting in 10 seconds...");
                await Task.Delay(TimeSpan.FromSeconds(10));
                await Process.Restart();
                break;
            case "Event" when running && PartyEvent.Find(t.Text) is { } party:
                if (StartEvent(party, t.Minutes > 0 ? t.Minutes : party.Minutes, t.Spot) is { Length: > 0 } why) Log($"{party.Name} didn't start. {why}");
                break;
            case "Backup" when IsBusy: Log($"Scheduled backup skipped: {BusyText}"); break;
            case "Backup":
                BusyText = "Scheduled backup...";
                string file;
                try { file = await Backup("scheduled"); }
                finally { BusyText = ""; }
                Log($"Backup saved: {Path.GetFileName(file)}");
                break;
        }
    }

    /// <summary>Backs up the server. A running server stops writing to disk while it's zipped, so no file is caught half-written.</summary>
    public async Task<string> Backup(string label)
    {
        var running = Process.State == ServerState.Running;
        if (running) { Process.Send("save-off", echo: false); Process.Send("save-all flush", echo: false); await Task.Delay(TimeSpan.FromSeconds(5)); }
        try
        {
            var file = await Backups.Create(Entry, label, pct: BusyProgress());
            foreach (var old in Backups.Prune(Entry)) Log($"Removed old backup: {old}");
            return file;
        }
        catch (Exception ex) { Tray.Notify($"{Entry.Name}: backup failed", ex.Message, problem: true); throw; }
        finally { if (running) Process.Send("save-on", echo: false); }
    }

    /// <summary>Backs up from the Today page; progress shows in the command bar.</summary>
    public async Task BackupNow()
    {
        if (IsBusy) return;
        BusyText = "Backing up...";
        try { Log($"Backup saved: {Path.GetFileName(await Backup("manual"))}"); }
        catch (Exception ex) { Log($"Backup failed: {ex.Message}"); }
        finally { BusyText = ""; }
    }

    [ObservableProperty] private bool _eulaNeeded;

    [RelayCommand]
    async Task AcceptEula()
    {
        Installers.AcceptEula(Entry.Folder);
        EulaNeeded = false;
        await Start();
    }

    [RelayCommand(CanExecute = nameof(IsActive))] Task Stop() { _sleeping = false; return Process.Stop(); }
    [RelayCommand(CanExecute = nameof(IsActive))] Task Restart() => Process.Restart();
    [RelayCommand(CanExecute = nameof(IsActive))] void Kill() { _sleeping = false; Process.Kill(); }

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
    void ClearConsole() => Lines.Clear();
}
