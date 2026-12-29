using System.Diagnostics;

namespace ServerManager.Core;

public enum ServerState { Stopped, Starting, Running, Stopping }

/// <summary>Runs one server: start, stop, console in/out and crash auto-restart.</summary>
public class ServerProcess
{
    public ServerEntry Entry { get; }
    public ServerState State { get; private set; }
    public event Action<string>? Output;
    public event Action? StateChanged;
    /// <summary>Raised after the process exits: exit code, and whether the user asked it to stop.</summary>
    public event Action<int, bool>? Exited;
    public DateTime StartedAt { get; private set; }

    /// <summary>Resolves the java executable; swappable for tests.</summary>
    public Func<ServerEntry, Task<string?>> ResolveJava { get; set; } = async e =>
        e.Type == ServerType.Calcite ? null : await JavaManager.EnsureJava(e.JavaMajor);

    public TimeSpan StopTimeout { get; set; } = TimeSpan.FromSeconds(60);
    public TimeSpan RestartDelay { get; set; } = TimeSpan.FromSeconds(5);

    Process? _proc;
    bool _userStopped;
    int _run; // goes up when a start is called off, so the abandoned one launches nothing
    readonly List<DateTime> _crashes = [];

    public ServerProcess(ServerEntry entry) => Entry = entry;

    bool _lowPriority;
    /// <summary>Gaming mode: the server waits its turn when something else needs the processor. Counts right away.</summary>
    public bool LowPriority { get => _lowPriority; set { _lowPriority = value; ApplyPriority(); } }

    /// <summary>The running server's process priority, or null when not running.</summary>
    public ProcessPriorityClass? Priority => _proc is { HasExited: false } p ? p.PriorityClass : null;

    void ApplyPriority()
    {
        try { if (_proc is { HasExited: false } p) p.PriorityClass = _lowPriority ? ProcessPriorityClass.BelowNormal : ProcessPriorityClass.Normal; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } // it just exited, or the system says no
    }

    /// <summary>Total CPU time used and memory in use right now, or null when not running.</summary>
    public (TimeSpan Cpu, long Ram)? Usage()
    {
        try
        {
            if (_proc is not { HasExited: false } p) return null;
            p.Refresh();
            return (p.TotalProcessorTime, p.WorkingSet64);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    void SetState(ServerState s) { State = s; StateChanged?.Invoke(); }
    void Emit(string line) => Output?.Invoke(line);

    public async Task Start()
    {
        if (State != ServerState.Stopped) return;
        _userStopped = false;
        SetState(ServerState.Starting);
        var run = ++_run;
        try
        {
            if (Entry.Type != ServerType.Calcite) Emit($"[Manager] Preparing Java {Entry.JavaMajor}...");
            var java = await ResolveJava(Entry);
            if (run != _run) return;
            var psi = Launch.Build(Entry, java);
            Emit($"[Manager] Starting: {Path.GetFileName(psi.FileName)} {string.Join(' ', psi.ArgumentList)}");
            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.OutputDataReceived += (_, d) => OnLine(d.Data);
            p.ErrorDataReceived += (_, d) => OnLine(d.Data);
            p.Exited += (_, _) => _ = OnExited(p);
            StartedAt = DateTime.Now;
            p.Start();
            Entry.NextStartArgs = ""; // one-time options are done once the server has launched
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            _proc = p;
            if (_lowPriority) ApplyPriority();
        }
        catch (Exception ex)
        {
            if (run != _run) return;
            Emit($"[Manager] Could not start: {ex.Message}");
            SetState(ServerState.Stopped);
        }
    }

    void OnLine(string? line)
    {
        if (line == null) return;
        Emit(line);
        // Vanilla/Fabric/NeoForge print 'Done (5.2s)! For help, type "help"'.
        if (State == ServerState.Starting && line.Contains("Done (") && line.Contains("help"))
            SetState(ServerState.Running);
    }

    async Task OnExited(Process p)
    {
        p.WaitForExit(); // flush remaining output
        var code = p.ExitCode;
        // Not disposed here: Stop()/Send() may still hold this Process and would throw on a disposed one.
        if (_proc == p) _proc = null;
        Emit($"[Manager] Server stopped (exit code {code}).");
        SetState(ServerState.Stopped);
        Exited?.Invoke(code, _userStopped);

        if (_userStopped || !Entry.AutoRestart || code == 0) return;
        _crashes.RemoveAll(t => DateTime.UtcNow - t > TimeSpan.FromMinutes(10));
        _crashes.Add(DateTime.UtcNow);
        if (_crashes.Count > 3)
        {
            Emit("[Manager] Crashed more than 3 times in 10 minutes, so auto-restart is paused. Check the log above.");
            return;
        }
        Emit($"[Manager] Server crashed. Restarting in {RestartDelay.TotalSeconds:0} seconds...");
        await Task.Delay(RestartDelay);
        if (!_userStopped) await Start();
    }

    public void Send(string command, bool echo = true)
    {
        if (_proc is { HasExited: false } p)
        {
            if (echo) Emit($"> {command}");
            p.StandardInput.WriteLine(command);
            p.StandardInput.Flush();
        }
    }

    /// <summary>Still loading, so nobody has played and there is nothing to save.
    /// Calcite and custom jars may never print "Done", so for them an open port means they're up.</summary>
    public bool CanCancelStart => State == ServerState.Starting &&
        (Entry.Type is not (ServerType.Calcite or ServerType.CustomJar) || Ports.IsFree(Ports.ServerPort(Entry)));

    /// <summary>Asks the server to save and stop (one that is still loading is closed at once); kills it if it hasn't stopped in time.</summary>
    public async Task Stop()
    {
        if (CanCancelStart) { Kill(); return; }
        _userStopped = true;
        var p = _proc;
        if (p == null || p.HasExited) return;
        SetState(ServerState.Stopping);
        try { p.StandardInput.WriteLine("stop"); p.StandardInput.Flush(); } catch (IOException) { }
        using var cts = new CancellationTokenSource(StopTimeout);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            Emit("[Manager] Server didn't stop in time, forcing it closed.");
            Kill();
        }
    }

    public void Kill()
    {
        _userStopped = true;
        if (_proc == null && State == ServerState.Starting) // Java is still being prepared
        {
            _run++;
            SetState(ServerState.Stopped);
            Exited?.Invoke(0, true);
            return;
        }
        try { _proc?.Kill(true); } catch (InvalidOperationException) { }
    }

    public async Task Restart()
    {
        await Stop();
        while (State != ServerState.Stopped) await Task.Delay(100);
        await Start();
    }
}
