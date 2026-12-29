using ServerManager.Core;

namespace ServerManager.App;

/// <summary>The running side of the hub's extras: wires, game times, the stage's countdown and the trophy hall.</summary>
public partial class MainViewModel
{
    HubExtras? _extras;
    public HubExtras Extras => _extras ??= HubExtras.Load();

    readonly Dictionary<string, (int Spot, DateTime At)> _keys = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, DateTime> _opened = []; // server id -> until when its button holds it open
    readonly Dictionary<(string Player, string Game), DateTime> _starts = [];
    readonly HashSet<string> _fired = [];
    readonly Dictionary<string, string> _shownText = [];
    DateTime _trophiesAt;
    static readonly TimeSpan ButtonHolds = TimeSpan.FromMinutes(5);

    ServerViewModel? Server(string id) => Servers.FirstOrDefault(s => s.Entry.Id == id);
    bool Pressed(string serverId) => _opened.GetValueOrDefault(serverId) > DateTime.Now;

    /// <summary>Why a portal is shut for everyone right now, or "".</summary>
    public string ShutNow(string serverId)
    {
        var l = Extras.Locks.GetValueOrDefault(serverId);
        if (l != null && !l.OpenAt(DateTime.Now)) return $"Open {l.From} to {l.To}";
        return Extras.Waits(serverId, Hub?.OnlinePlayers.Count ?? 0, Pressed(serverId));
    }

    void Heard(string player, string what, string arg, DateTime at)
    {
        switch (what)
        {
            case "portal" when int.TryParse(arg, out var spot): Enter(player, spot); break;
            case "key" when int.TryParse(arg, out var spot): _keys[player] = (spot, DateTime.Now); break;
            case "button": Press(player, arg); break;
            case "start": _starts[(player, arg)] = at; break;
            case "done" when _starts.Remove((player, arg), out var from) && HubExtras.Games.Any(g => g.Id == arg):
                var seconds = (at - from).TotalSeconds;
                if (seconds < 1) break;
                var best = Extras.Score(arg, player, seconds);
                Extras.Save();
                Tell(player, $"{seconds:0.0} seconds. Your best is {best:0.0}.");
                break;
        }
    }

    void Press(string player, string wireId)
    {
        if (Extras.Wires.FirstOrDefault(w => w.Id == wireId && w.When == WireWhen.Button) is not { } w || Server(w.ServerId) is not { } s)
        {
            Tell(player, "That button isn't wired to anything now.");
            return;
        }
        if (!DoorRules.MayWake(s.Entry, player) || Extras.Locks.GetValueOrDefault(w.ServerId) is { Whitelist: true } && !DoorRules.Whitelisted(s.Entry, player))
        {
            Tell(player, "That button isn't for you.");
            return;
        }
        if (w.Then == WireThen.Open) { _opened[w.ServerId] = DateTime.Now + ButtonHolds; Tell(player, $"{s.Name}'s portal is open for 5 minutes."); }
        else Tell(player, Act(s, w.Then, $"{player} pressed a hub button"));
    }

    /// <summary>Starts or stops a server for a wire. A server with anyone on it is never stopped.</summary>
    string Act(ServerViewModel s, WireThen then, string why)
    {
        if (then == WireThen.Start)
        {
            if (!s.IsStopped) return $"{s.Name} is already on.";
            if (((IDoorServer)s).Busy || !s.StartCommand.CanExecute(null)) return $"{s.Name} can't start right now.";
            s.Log($"{why}, so the server is starting.");
            s.StartCommand.Execute(null);
            return $"Starting {s.Name}.";
        }
        if (s.IsStopped) return $"{s.Name} is already off.";
        if (s.OnlinePlayers.Count > 0 || Door.Playing(s.Entry.Id) > 0) return $"{s.Name} has players on it, so it stays on.";
        if (((IDoorServer)s).Busy || !s.StopCommand.CanExecute(null)) return $"{s.Name} can't stop right now.";
        s.Log($"{why}, so the server is stopping.");
        s.StopCommand.Execute(null);
        return $"Stopping {s.Name}.";
    }

    /// <summary>Sends a player in the hub where the owner dropped them. Locks don't apply to the owner's own choice.</summary>
    public string SendPlayer(string player, string serverId)
    {
        if (Hub is not { IsRunning: true } hub || !hub.OnlinePlayers.Contains(player)) return "That player isn't in the hub.";
        if (Server(serverId) is not { } s || s.Entry.DoorName == "") return "Publish first, so that server is connected.";
        if (!_knocks.ContainsKey(player)) return $"Ask {player} to rejoin, then try again.";
        Travel(player, s, s.Name);
        return $"Sending {player} to {s.Name}.";
    }

    void ResetExtras()
    {
        _shownText.Clear();
        _trophiesAt = default;
    }

    void Show(ServerViewModel hub, string tag, params IEnumerable<string> lines)
    {
        var text = string.Join('\n', lines);
        if (_shownText.GetValueOrDefault(tag) == text) return;
        _shownText[tag] = text;
        hub.Process.Send(Core.Hub.SetText(tag, lines), echo: false);
    }

    void TickExtras(ServerViewModel hub)
    {
        var now = DateTime.Now;
        foreach (var w in Extras.Wires.Where(w => w.When == WireWhen.Waiting && w.Then != WireThen.Open))
        {
            if (hub.OnlinePlayers.Count < w.Count) _fired.Remove(w.Id);
            else if (_fired.Add(w.Id) && Server(w.ServerId) is { } s) Act(s, w.Then, $"{w.Count} players are waiting in the hub");
        }
        foreach (var (id, name) in HubExtras.Games)
            if (Extras.On.Contains(id)) Show(hub, $"mcsm.board_{id}", Extras.Board(id));
        if (Extras.Stage) Show(hub, "mcsm.stage", StageText(now));
        if (Extras.Trophies && now - _trophiesAt > TimeSpan.FromMinutes(10))
        {
            _trophiesAt = now;
            _ = Trophies(hub);
        }
    }

    /// <summary>The next event on any server in the coming day, counted down.</summary>
    public string[] StageText(DateTime now)
    {
        if (Servers.FirstOrDefault(s => s.Event != null) is { } live) return [live.Event!.Event.Name, $"Now on {live.Name}!"];
        var next = Servers.Where(s => !s.Entry.IsHub)
            .SelectMany(s => s.Entry.Schedules.Where(t => t.Kind == "Event").Select(t => (Server: s, Task: t, At: t.NextRun(now))))
            .Where(x => x.At - now <= TimeSpan.FromDays(1)).OrderBy(x => x.At).FirstOrDefault();
        if (next.At is not { } at) return ["Event stage", "No events soon"];
        var left = at - now;
        var when = left.TotalMinutes >= 10 ? $"at {at:HH:mm}" : $"in {(int)left.TotalMinutes}:{left.Seconds:00}";
        return [PartyEvent.Find(next.Task.Text)?.Name ?? "Event", $"{when} on {next.Server.Name}"];
    }

    async Task Trophies(ServerViewModel hub)
    {
        var servers = Layout.Published.Select(p => Server(p.ServerId)).OfType<ServerViewModel>().Select(s => (s.Name, s.Entry)).ToList();
        var top = await Task.Run(() => servers.Select(s => (s.Name, Core.Hub.TopPlayers(s.Entry))).ToList());
        foreach (var c in Core.Hub.Statues(top)) hub.Process.Send(c, echo: false);
    }
}
