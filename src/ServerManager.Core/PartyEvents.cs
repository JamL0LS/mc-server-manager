using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ServerManager.Core;

public enum Spot { None, Marked, Finish }

/// <summary>
/// One ready-made event, written as console commands. {spot} stands for "at the marked place".
/// Nothing may outlast the event: effects run out by themselves and Cleanup removes the rest.
/// </summary>
public record PartyEvent(string Id, string Name, string Group, string About, int Minutes)
{
    public string[] Start { get; init; } = [];
    public int Every { get; init; } = 5;
    public string[] Repeat { get; init; } = [];
    public string[] End { get; init; } = [];
    /// <summary>Scoreboard rule that is counted, or "points" for points the Repeat commands add.</summary>
    public string Score { get; init; } = "";
    /// <summary>The fewest points win (deaths).</summary>
    public bool LowWins { get; init; }
    public Spot Spot { get; init; }
    /// <summary>The first player this execute clause matches wins, and the event is over.</summary>
    public string Win { get; init; } = "";

    const string AtSpot = "execute at @e[tag=mcsm_spot] run ";

    static string Effect(string name, int level = 0, int seconds = 15, string who = "@a") => $"effect give {who} minecraft:{name} {seconds} {level} true";
    static string Mob(string mob, int dx, int dz, string who = "@a") => $"execute at {who} run summon minecraft:{mob} ~{dx} ~1 ~{dz} {{Tags:[\"mcsm_mob\"]}}";
    static string Loot(string table) => $"execute at @r run loot spawn ~{Random.Shared.Next(-6, 7)} ~6 ~{Random.Shared.Next(-6, 7)} loot minecraft:chests/{table}";
    static string Near(int blocks) => $"at @e[tag=mcsm_spot] as @a[tag=!mcsm_host,distance=..{blocks},limit=1,sort=nearest]";

    public static readonly PartyEvent[] All =
    [
        new("bloodmoon", "Blood Moon", "Combat", "Night falls, a storm breaks and monsters come for everyone. Players can die.", 10)
            { Start = ["time set 18000", "weather thunder"], Every = 30, Repeat = [Mob("zombie", 6, 0), Mob("skeleton", -6, 2), Mob("spider", 0, 7)], End = ["time set 1000", "weather clear"] },
        new("waves", "Mob Waves", "Combat", "A new wave of monsters every minute. Players can die.", 10)
            { Start = ["time set 13000"], Every = 60, Repeat = ["title @a actionbar \"A new wave!\"", Mob("zombie", 7, 0), Mob("zombie", -7, 0), Mob("skeleton", 0, 7), Mob("husk", 0, -7)], End = ["time set 1000"] },
        new("boss", "Boss Rush", "Combat", "A ravager, an evoker and witches appear. Players can die and blocks like crops can break.", 10)
            { Start = [Effect("strength", 0, 600), Mob("ravager", 10, 0, "@r"), Mob("evoker", -10, 4, "@r"), Mob("witch", 0, 10, "@r"), Mob("witch", 0, -10, "@r")] },
        new("pvp", "PvP Tournament", "Combat", "Most player kills wins. PvP has to be on.", 10)
            { Start = [Effect("regeneration", 1, 10)], Score = "playerKillCount" },
        new("laststanding", "Last One Standing", "Combat", "Fewest deaths wins. PvP has to be on, and players can lose their items.", 10)
            { Start = [Effect("resistance", 4, 10)], Score = "deathCount", LowWins = true },
        new("hill", "King of the Hill", "Combat", "Stand near the hill to score. Most time on it wins.", 10)
            { Spot = Spot.Marked, Score = "points", Every = 2, Repeat = [AtSpot + "scoreboard players add @a[distance=..6] mcsm 1", AtSpot + "particle minecraft:end_rod ~ ~2 ~ 3 1 3 0.01 40"] },
        new("xp", "Bonus XP", "Rewards", "Everyone gets free experience every 30 seconds.", 15)
            { Every = 30, Repeat = ["xp add @a 25 points"] },
        new("treasure", "Treasure Hunt", "Rewards", "Treasure is hidden at your spot. A hot-and-cold hint leads players to it. Walk away once it has started.", 10)
            { Spot = Spot.Marked, Every = 2, Win = Near(3), Repeat = [AtSpot + "title @a[tag=!mcsm_won,distance=..15] actionbar \"Hot!\"", AtSpot + "title @a[distance=15.1..50] actionbar \"Warm\"", AtSpot + "title @a[distance=50.1..200] actionbar \"Cold\""] },
        new("supply", "Supply Drops", "Rewards", "Loot falls from the sky near a random player every minute.", 10)
            { Every = 60, Repeat = ["title @a actionbar \"Supply drop!\"", "@loot simple_dungeon"] },
        new("mining", "Mining Rush", "Rewards", "Everyone mines faster. Most stone mined wins.", 10)
            { Score = "minecraft.mined:minecraft.stone", Every = 10, Repeat = [Effect("haste", 1), Effect("night_vision")] },
        new("fishing", "Fishing Contest", "Rewards", "Everyone gets a rod. Most fish caught wins.", 10)
            { Start = ["give @a minecraft:fishing_rod"], Score = "minecraft.custom:minecraft.fish_caught" },
        new("harvest", "Harvest Festival", "Rewards", "Seeds, bone meal and a feast. Most wheat harvested wins.", 15)
            { Start = ["give @a minecraft:wheat_seeds 32", "give @a minecraft:bone_meal 32", "give @a minecraft:cooked_beef 8"], Score = "minecraft.mined:minecraft.wheat" },
        new("scavenger", "Scavenger Hunt", "Challenges", "First to carry an apple, a feather, a flint, a bone and a clay ball wins.", 20)
            { Every = 2, Win = "as @a if items entity @s container.* minecraft:apple if items entity @s container.* minecraft:feather if items entity @s container.* minecraft:flint if items entity @s container.* minecraft:bone if items entity @s container.* minecraft:clay_ball" },
        new("build", "Build Contest", "Challenges", "Build the theme before time runs out. You judge the winner.", 20)
            { Start = ["@theme"] },
        new("boat", "Boat Race", "Challenges", "Everyone gets a boat. First to your finish spot wins.", 10)
            { Spot = Spot.Finish, Every = 1, Win = Near(4), Start = ["give @a minecraft:oak_boat"], Repeat = [AtSpot + "particle minecraft:end_rod ~ ~2 ~ 1 2 1 0.01 30"] },
        new("elytra", "Elytra Race", "Challenges", "Everyone gets elytra and rockets (they keep them). First to your finish spot wins.", 10)
            { Spot = Spot.Finish, Every = 1, Win = Near(6), Start = ["give @a minecraft:elytra", "give @a minecraft:firework_rocket 32"], Repeat = [AtSpot + "particle minecraft:end_rod ~ ~2 ~ 1 4 1 0.01 40"] },
        new("speedrun", "Speedrun", "Challenges", "First to reach your finish spot wins, by any route.", 15)
            { Spot = Spot.Finish, Every = 1, Win = Near(4), Repeat = [AtSpot + "particle minecraft:end_rod ~ ~2 ~ 1 3 1 0.01 30"] },
        new("lowgravity", "Low Gravity", "Silly", "Huge jumps and soft landings.", 5)
            { Every = 5, Repeat = [Effect("jump_boost", 3, 8), Effect("slow_falling", 0, 8)] },
        new("frenzy", "Speed Frenzy", "Silly", "Everyone runs and digs very fast.", 5)
            { Every = 5, Repeat = [Effect("speed", 4, 8), Effect("haste", 2, 8)] },
        new("hideseek", "Hide and Seek", "Silly", "One random seeker waits blindfolded while the others hide. Name tags are hidden. Found players call it out.", 8)
            {
                Start = ["team add mcsm", "team modify mcsm nametagVisibility never", "team join mcsm @a", "tag @r add mcsm_seeker",
                    Effect("blindness", 0, 30, "@a[tag=mcsm_seeker]"), Effect("slowness", 5, 30, "@a[tag=mcsm_seeker]"), "title @a[tag=mcsm_seeker] subtitle \"Count to 30\"", "title @a[tag=mcsm_seeker] title \"You're the seeker\""],
                Every = 10, Repeat = [Effect("glowing", 0, 12, "@a[tag=mcsm_seeker]")],
            },
    ];

    public static PartyEvent? Find(string id) => All.FirstOrDefault(e => e.Id == id);

    public static readonly string[] Themes = ["a castle", "a dream house", "a giant animal", "a spaceship", "a treehouse", "an underwater base"];

    /// <summary>Removes everything an event leaves behind. Safe to run when there is nothing to remove.</summary>
    public static readonly string[] Cleanup =
    [
        "bossbar remove mcsm:event", "scoreboard objectives remove mcsm", "team remove mcsm",
        "tag @a remove mcsm_won", "tag @a remove mcsm_told", "tag @a remove mcsm_host", "tag @a remove mcsm_seeker",
        "kill @e[tag=mcsm_mob]", "kill @e[tag=mcsm_spot]",
    ];

    /// <summary>A player name, or "x y z". Anything else is refused, so it can't smuggle in commands.</summary>
    public static bool IsSpot(string s) => Regex.IsMatch(s.Trim(), @"^(\.?\w{2,16}|-?\d{1,8} -?\d{1,4} -?\d{1,8})$");

    internal static string Expand(string command) => command switch
    {
        _ when command.StartsWith("@loot ") => Loot(command[6..]),
        "@theme" => $"tellraw @a {Json($"Build theme: {Themes[Random.Shared.Next(Themes.Length)]}")}",
        _ => command,
    };

    internal static string Json(string text, string color = "gold") => new JsonObject { ["text"] = text, ["color"] = color }.ToJsonString();
}

/// <summary>Runs one event by sending commands. Tick it about once a second, and pass it the console lines.</summary>
public partial class EventRun
{
    public PartyEvent Event { get; }
    public bool Done { get; private set; }
    readonly Action<string> _send;
    readonly Func<IReadOnlyList<string>> _players;
    readonly string _spot;
    readonly DateTime _begin, _end;
    readonly Dictionary<string, int> _scores = [];
    DateTime _next, _bar, _result;
    bool _live, _scoring;
    int? _chunkX, _chunkZ;

    public const int LeadSeconds = 30;

    public EventRun(PartyEvent e, int minutes, string spot, DateTime now, Action<string> send, Func<IReadOnlyList<string>> players)
    {
        (Event, _send, _players, _spot) = (e, send, players, spot.Trim());
        if (e.Spot != Spot.None && !PartyEvent.IsSpot(_spot)) throw new ArgumentException("Type a player's name, or x y z.");
        _begin = now.AddSeconds(LeadSeconds);
        _end = _begin.AddMinutes(Math.Clamp(minutes, 1, 10080));
        foreach (var c in PartyEvent.Cleanup) _send(c); // whatever an earlier run left
        if (e.Spot != Spot.None && _spot.Split(' ') is [var x, _, var z])
        {
            (_chunkX, _chunkZ) = (int.Parse(x), int.Parse(z));
            _send($"forceload add {_chunkX} {_chunkZ}"); // a marker can only be placed in a loaded chunk
        }
        Title(e.Name, $"Starts in {LeadSeconds} seconds");
        _send($"tellraw @a {PartyEvent.Json($"{e.Name}: {e.About}")}");
    }

    /// <summary>What the app shows while it runs.</summary>
    public string Status(DateTime now) => now < _begin ? $"{Event.Name} starts in {(int)(_begin - now).TotalSeconds} s"
        : $"{Event.Name}: {Left(_end - now)} left";

    static string Left(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{Math.Max(0, (int)t.TotalMinutes)}:{Math.Max(0, t.Seconds):00}";

    public void Tick(DateTime now)
    {
        if (Done) return;
        if (_scoring) { if (now >= _result) Finish(Winner()); return; }
        if (now < _begin) return;
        if (!_live) Begin(now);
        if (now >= _end) { TimeUp(now); return; }
        if (now >= _bar)
        {
            _bar = now.AddSeconds(5);
            _send($"bossbar set mcsm:event value {(int)(_end - now).TotalSeconds}");
            _send("bossbar set mcsm:event players @a"); // picks up players who joined since
        }
        if (now < _next) return;
        _next = now.AddSeconds(Event.Every);
        foreach (var c in Event.Repeat) _send(PartyEvent.Expand(c));
        if (Event.Win == "") return;
        _send($"execute unless entity @a[tag=mcsm_won] {Event.Win} run tag @s add mcsm_won");
        _send($"execute as @a[tag=mcsm_won,tag=!mcsm_told] run say I won the {Event.Name}!");
        _send("give @a[tag=mcsm_won,tag=!mcsm_told] minecraft:diamond 5");
        _send("tag @a[tag=mcsm_won] add mcsm_told");
    }

    void Begin(DateTime now)
    {
        _live = true;
        _next = now;
        var total = (int)(_end - now).TotalSeconds;
        _send($"bossbar add mcsm:event {PartyEvent.Json(Event.Name)}");
        _send($"bossbar set mcsm:event max {total}");
        if (Event.Spot != Spot.None)
        {
            const string marker = "summon minecraft:marker";
            if (_chunkX != null) _send($"{marker} {_spot} {{Tags:[\"mcsm_spot\"]}}");
            else
            {
                _send($"execute at {_spot} run {marker} ~ ~ ~ {{Tags:[\"mcsm_spot\"]}}");
                _send($"tag {_spot} add mcsm_host"); // whoever set the spot is standing on it
            }
        }
        if (Event.Score != "")
        {
            _send($"scoreboard objectives add mcsm {(Event.Score == "points" ? "dummy" : Event.Score)} {PartyEvent.Json(Event.Name)}");
            _send("scoreboard players set @a mcsm 0");
            _send("scoreboard objectives setdisplay sidebar mcsm");
        }
        foreach (var c in Event.Start) _send(PartyEvent.Expand(c));
        Title("Go!", Event.Name);
    }

    void TimeUp(DateTime now)
    {
        if (Event.Score == "") { Finish(Event.Win != "" ? "Time's up. Nobody won." : "That's the end. Thanks for playing!"); return; }
        _scoring = true;
        _result = now.AddSeconds(3); // time for the server to answer
        foreach (var p in _players()) _send($"scoreboard players get {p} mcsm");
    }

    public void OnLine(string line)
    {
        if (Done) return;
        if (_scoring && ScoreRx().Match(line) is { Success: true } s) _scores[s.Groups[1].Value] = int.Parse(s.Groups[2].Value);
        else if (Event.Win != "" && WonRx().Match(line) is { Success: true } w && line.EndsWith($"I won the {Event.Name}!"))
            Finish($"{w.Groups[1].Value} won the {Event.Name}!");
    }

    string Winner()
    {
        if (_scores.Count == 0) return "No scores, so no winner.";
        var best = Event.LowWins ? _scores.Values.Min() : _scores.Values.Max();
        if (best == 0 && !Event.LowWins) return "Nobody scored.";
        var names = _scores.Where(s => s.Value == best).Select(s => s.Key).ToList();
        return $"{string.Join(" and ", names)} {(names.Count == 1 ? "wins" : "win")} the {Event.Name} with {best}!";
    }

    void Finish(string message)
    {
        _send($"tellraw @a {PartyEvent.Json(message)}");
        Title(Event.Name, message);
        Stop();
    }

    /// <summary>Ends it now and cleans up.</summary>
    public void Stop()
    {
        if (Done) return;
        Done = true;
        if (_live) foreach (var c in Event.End) _send(c);
        foreach (var c in PartyEvent.Cleanup) _send(c);
        if (_chunkX != null) _send($"forceload remove {_chunkX} {_chunkZ}");
    }

    void Title(string title, string sub)
    {
        _send($"title @a subtitle {PartyEvent.Json(sub, "white")}");
        _send($"title @a title {PartyEvent.Json(title)}");
    }

    /// <summary>The server's answers to event commands, which would otherwise flood the console.</summary>
    public static bool IsNoise(string message) => NoiseRx().IsMatch(message);

    [GeneratedRegex(@"^(?:\[[^\]]*\] ?)+: (?:System chat: )?(\.?\w{2,16}) has (-?\d+) \[")] private static partial Regex ScoreRx();
    [GeneratedRegex(@"^(?:\[[^\]]*\] ?)+: (?:System chat: )?(?:\[Not Secure\] )?\[(\.?\w{2,16})\] I won ")] private static partial Regex WonRx();
    [GeneratedRegex(@"^(No (entity|player) was found|(Created|Removed) custom bossbar|Custom bossbar |(No|A) bossbar |Displaying particle|Showing new (title|subtitle|actionbar)|Summoned new|Applied effect|Unable to apply this effect|Gave \d|Added tag|Added \d+ to|Removed tag|Target (either )?(already has|does not have) th|Test failed)")]
    private static partial Regex NoiseRx();
}
