using System.Text.RegularExpressions;
using Avalonia.Threading;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>The hub while the app runs: portals that send players on, and that show how their server is doing.</summary>
public partial class MainViewModel
{
    HubLayout? _layout;
    public HubLayout Layout => _layout ??= HubLayout.Load();
    public ServerViewModel? Hub => Servers.FirstOrDefault(s => s.Entry.IsHub);

    // How each player last came in, where they're headed, and who is waiting for a server to wake.
    readonly Dictionary<string, Knock> _knocks = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (string Door, DateTime Until)> _picks = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (string ServerId, DateTime Until)> _waiting = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<int, (PortalLook Look, string Info)> _shownPortals = [];
    readonly HashSet<string> _asked = [];
    DateTime _hubUp;

    Answer? Knocked(Knock k)
    {
        if (k.Joining && k.Player != "")
        {
            if (_knocks.Count > 500) _knocks.Clear(); // names aren't checked yet, so don't keep any number of them
            // Names aren't checked at the door, so a stranger must not change where someone already playing gets sent.
            if (!Servers.Any(s => s.OnlinePlayers.Contains(k.Player, StringComparer.OrdinalIgnoreCase))) _knocks[k.Player] = k;
            if (_picks.Remove(k.Player, out var pick) && pick.Until > DateTime.Now) return DoorRules.Decide(k with { Host = pick.Door }, Connected, AppSettings.Current.DoorDefault);
        }
        return DoorRules.Decide(k, Connected, AppSettings.Current.DoorDefault);
    }

    static string? Download(string path)
    {
        if (Regex.IsMatch(path, "^/mcsm/[0-9a-f]{40}\\.zip$")) return System.IO.Path.Combine(Core.Hub.Folder, "pack.zip");
        return Regex.Match(path, "^/mcsm/([0-9a-f]{32})\\.mrpack$") is { Success: true } m ? System.IO.Path.Combine(Core.Hub.Folder, m.Groups[1].Value + ".mrpack") : PackHost.Find(path);
    }

    void Watch(ServerViewModel s) => s.Process.Output += line =>
    {
        if (s.Entry.IsHub)
        {
            var at = DateTime.Now; // for game times, taken before waiting for the window
            if (Core.Hub.Said(line) is var (player, what, arg)) Dispatcher.UIThread.Post(() => Heard(player, what, arg, at));
        }
        else if (s.Entry.DoorName != "" && Core.Hub.AsksForHub(line) is { } back) Dispatcher.UIThread.Post(() => { if (Hub is { } hub) Send(back, s, hub); });
    };

    void CollectReports()
    {
        if (Hub is not { Ready: true } hub) return;
        foreach (var command in Core.Hub.Collect(Layout.Published, Extras)) hub.Process.Send(command, echo: false);
    }

    /// <summary>Moves a player with the game's own /transfer, back through the front door, which remembers where to.</summary>
    void Send(string player, ServerViewModel from, ServerViewModel to)
    {
        // Without a record of how they came in, the hub's own address is the best guess.
        var (address, port) = _knocks.TryGetValue(player, out var k) ? (k.Host, k.Port) : (Hub?.Entry.Domain ?? "", DoorRules.Port);
        var host = address.Split('\0')[0].TrimEnd('.');
        // The address is whatever the player's game sent, and it goes into a console command.
        if (!Regex.IsMatch(host, @"^[A-Za-z0-9._:\-]{1,253}$"))
        {
            Note($"Couldn't send {player}: no usable address for them.");
            Tell(player, "Couldn't send you over. Join again and retry.");
            return;
        }
        _picks[player] = (to.Entry.DoorName, DateTime.Now.AddMinutes(2));
        Note($"Sending {player} to {to.Name}.");
        from.Process.Send($"transfer {host} {port} {player}");
    }

    /// <summary>A line in the hub's console, so a portal that does nothing can be traced.</summary>
    void Note(string text) => Hub?.Log(text);

    void Tell(string player, string text, string? link = null) => Hub?.Process.Send(Core.Hub.Tell(player, text, link), echo: false);

    void Enter(string player, int spot)
    {
        if (Hub == null || Layout.Published.FirstOrDefault(p => p.Spot == spot) is not { } portal) { Note($"{player} used portal {spot}, which isn't published."); return; }
        Note($"{player} walked into {portal.Title}'s portal.");
        if (Server(portal.ServerId) is not { } s || s.Entry.DoorName == "") { Tell(player, "That portal isn't connected yet."); return; }
        var key = _keys.Remove(player, out var k) && k.Spot == spot && DateTime.Now - k.At < TimeSpan.FromSeconds(10);
        var shut = Extras.Shut(s.Entry.Id, DoorRules.Whitelisted(s.Entry, player), key, Hub.OnlinePlayers.Count, Pressed(s.Entry.Id), DateTime.Now);
        if (shut != "") Tell(player, shut);
        else Travel(player, s, portal.Title);
    }

    /// <summary>Takes a player in the hub to a server, waking it or saying what's in the way.</summary>
    void Travel(string player, ServerViewModel s, string title)
    {
        if (Hub is not { } hub) return;
        var known = _knocks.TryGetValue(player, out var k);
        k ??= new Knock(hub.Entry.Domain, 0, true, player, System.Net.IPAddress.Loopback);
        if (known && s.Entry.Protocol != 0 && k.Protocol != s.Entry.Protocol)
        {
            _picks[player] = (s.Entry.DoorName, DateTime.Now.AddMinutes(30)); // coming back with the right version lands there
            Tell(player, $"{title} needs Minecraft {s.Entry.McVersion}. Join this address again with that version and you'll land there.");
            if (s.HasMods) _ = OfferMods(player, s);
            return;
        }
        if (DoorRules.Decide(k with { Host = s.Entry.DoorName }, Connected, "") is not { } answer) { Note($"{s.Name} isn't on your one address."); return; }
        if (answer.Port != null) { Send(player, hub, s); return; }
        Tell(player, answer.Kick.Replace("Join again", "Stay here and you'll be sent over"));
        if (!s.IsStopped || s.Asleep) _waiting[player] = (s.Entry.Id, DateTime.Now.AddMinutes(5));
    }

    /// <summary>The setup helper: a link to the server's mods for someone who doesn't have them.</summary>
    async Task OfferMods(string player, ServerViewModel s)
    {
        try
        {
            var missing = await Core.Hub.ModPack(s.Entry, System.IO.Path.Combine(Core.Hub.Folder, s.Entry.Id + ".mrpack"));
            if (Hub?.Entry.Domain is { Length: > 0 } address)
                Tell(player, "Click to get its mods (open the file in the Modrinth app or Prism Launcher)", $"http://{address}:{DoorRules.Port}/mcsm/{s.Entry.Id}.mrpack");
            if (missing.Count > 0) Tell(player, "Ask the owner for these too: " + string.Join(", ", missing.Take(8)));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException) { Tell(player, "Ask the owner which mods you need."); }
    }

    public static (PortalLook Look, List<string> Info) PortalState(ServerViewModel s, string shut = "")
    {
        var crashed = s.IsStopped && s.CrashText != "";
        var look = crashed ? PortalLook.Crashed : s.IsStopped ? PortalLook.Asleep : PortalLook.Open;
        var info = new List<string> { crashed ? "Crashed" : s.IsStopped ? s.Asleep ? "Asleep. Walk in to wake it" : "Turned off" : s.PlayingText, $"Minecraft {s.Entry.McVersion}" };
        if (s.HasMods && Directory.Exists(Content.ModsDir(s.Entry)) && Directory.GetFiles(Content.ModsDir(s.Entry), "*.jar").Length is > 0 and var n) info.Add($"+ {n} mods");
        if (shut == "") return (look, info);
        info.Insert(0, shut);
        return (look == PortalLook.Open ? PortalLook.Asleep : look, info); // a shut portal is dark
    }

    void TickHub()
    {
        foreach (var s in Connected)
        {
            if (!s.Ready) { _asked.Remove(s.Entry.Id); continue; }
            if (!s.Entry.IsHub && _asked.Add(s.Entry.Id)) _ = Learn(s);
        }
        if (Hub is not { IsRunning: true } hub) { _hubUp = default; _shownPortals.Clear(); ResetExtras(); return; }
        if (_hubUp == default) _hubUp = DateTime.Now;

        foreach (var (player, w) in _waiting.ToList())
        {
            var s = Servers.FirstOrDefault(x => x.Entry.Id == w.ServerId);
            if (s == null || w.Until < DateTime.Now || !hub.OnlinePlayers.Contains(player)) _waiting.Remove(player);
            else if (s.Ready) { _waiting.Remove(player); Send(player, hub, s); }
        }

        if (DateTime.Now - _hubUp < TimeSpan.FromSeconds(8)) return; // the datapack puts the portals in a few seconds after the start
        foreach (var p in Layout.Published)
        {
            if (Servers.FirstOrDefault(s => s.Entry.Id == p.ServerId) is not { } s) continue;
            var (look, info) = PortalState(s, ShutNow(s.Entry.Id));
            var now = (look, string.Join("\n", info));
            if (_shownPortals.GetValueOrDefault(p.Spot) == now && _shownPortals.ContainsKey(p.Spot)) continue;
            _shownPortals[p.Spot] = now;
            hub.Process.Send(Core.Hub.SetLook(p.Spot, look), echo: false);
            hub.Process.Send(Core.Hub.SetInfo(p.Spot, info), echo: false);
            foreach (var command in Core.Hub.SetGlow(p.Spot, look)) hub.Process.Send(command, echo: false);
        }
        TickExtras(hub);
    }

    async Task Learn(ServerViewModel s)
    {
        await Task.Delay(TimeSpan.FromSeconds(3));
        if (await FrontDoor.ProtocolOf(Ports.ServerPort(s.Entry)) is var p and > 0 && p != s.Entry.Protocol) { s.Entry.Protocol = p; Save(); }
        else if (s.Entry.Protocol == 0) _asked.Remove(s.Entry.Id);
    }

    /// <summary>Downloads Paper and the plugins that let other versions in, and puts the hub on the one address.</summary>
    public async Task CreateHub(IProgress<string> status, IProgress<double> pct)
    {
        var folder = System.IO.Path.Combine(AppPaths.ServersDir, "Hub");
        for (int i = 2; Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any(); i++) folder = System.IO.Path.Combine(AppPaths.ServersDir, $"Hub {i}");
        status.Report("Looking up the newest Paper...");
        var version = (await Installers.GameVersions(ServerType.Paper, false)).First();
        var e = new ServerEntry { Name = "Hub", Folder = folder, Type = ServerType.Paper, McVersion = version, MemoryMb = 2048, IsHub = true };
        await Installers.Install(e, status, pct, _ => { });
        Core.Hub.Configure(e);
        await Core.Hub.InstallPlugins(e, status.Report);
        DoorRules.Connect(e, Servers.Any(s => s.Entry.DoorName == "hub") ? "hub-world" : "hub", Servers.Select(s => s.Entry));
        AppSettings.Current.DoorDefault = e.Id; // everyone arrives in the hub
        AppSettings.Current.Save();
        var shown = Selected;
        Add(e);
        Selected = shown ?? Selected;
        ApplyDoor();
    }

    /// <summary>Puts the draft into the game. Returns what the person should know.</summary>
    public async Task<string> PublishHub(Func<Portal, Pixels> title)
    {
        if (Hub is not { } hub) return "Make a hub first.";
        var notes = new List<string>();
        foreach (var p in Layout.Draft)
        {
            if (Servers.FirstOrDefault(s => s.Entry.Id == p.ServerId) is not { } s || s.Entry.DoorName != "") continue;
            if (!s.IsStopped) { notes.Add($"Stop {s.Name} and publish again to connect it."); continue; }
            var name = DoorRules.ShortName(s.Name) is { Length: > 0 } n ? n : "server";
            for (int i = 2; Servers.Any(o => o.Entry.DoorName == name); i++) name = $"{DoorRules.ShortName(s.Name)}-{i}";
            DoorRules.Connect(s.Entry, name, Servers.Select(o => o.Entry));
            s.Refresh();
        }
        if (hub.Entry.Domain == "")
        {
            try { hub.Entry.Domain = await Reach.PublicIp(); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { notes.Add("Couldn't find your public address, so players won't get the pictures yet. Type the address and publish again."); }
        }
        var changed = Core.Hub.Write(hub.Entry, Layout.Draft, title, hub.Entry.Domain, Extras);
        Layout.Publish(); // only once it's really written
        Layout.Save();
        Extras.Unpublished = false;
        Extras.Save();
        Save();
        ApplyDoor();
        _shownPortals.Clear();
        ResetExtras();
        _hubUp = DateTime.Now;
        if (!hub.IsStopped)
        {
            hub.Process.Send("minecraft:reload");
            if (changed) notes.Add("Restart the hub so players get the new pictures.");
        }
        notes.Insert(0, "Published.");
        return string.Join(" ", notes);
    }
}
