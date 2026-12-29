using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ServerManager.Core;

public enum WireWhen { Button, Waiting }
public enum WireThen { Start, Stop, Open }

/// <summary>A rule: when a hub button is pressed, or enough players wait in the hub, something happens to a server.</summary>
public record Wire
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public WireWhen When { get; init; }
    public int Count { get; init; } = 2;
    public WireThen Then { get; init; }
    public string ServerId { get; init; } = "";
}

/// <summary>Who may walk into a server's portal. It guards the portal only, not the server.</summary>
public record PortalLock
{
    public bool Whitelist { get; init; }
    public bool Key { get; init; }
    public string From { get; init; } = "";
    public string To { get; init; } = "";

    public bool OpenAt(DateTime now)
    {
        if (!TimeSpan.TryParse(From, CultureInfo.InvariantCulture, out var a) || !TimeSpan.TryParse(To, CultureInfo.InvariantCulture, out var b) || a == b) return true;
        var t = now.TimeOfDay;
        return a < b ? t >= a && t < b : t >= a || t < b; // past midnight
    }
}

/// <summary>Everything in the hub beyond the portals: wires, locks, games, the event stage and the trophy hall.</summary>
public class HubExtras
{
    public const int MaxButtons = 7;
    public static readonly (string Id, string Name)[] Games = [("parkour", "Parkour"), ("boat", "Boat race"), ("targets", "Target practice")];

    public List<Wire> Wires { get; set; } = [];
    public Dictionary<string, PortalLock> Locks { get; set; } = [];
    public HashSet<string> On { get; set; } = [];
    public bool Stage { get; set; }
    public bool Trophies { get; set; }
    /// <summary>Something that is built into the world changed since the last publish.</summary>
    public bool Unpublished { get; set; }
    /// <summary>Game id, then player, then their best time in seconds.</summary>
    public Dictionary<string, Dictionary<string, double>> Scores { get; set; } = [];

    static string FilePath => Path.Combine(AppPaths.DataDir, "hub-extras.json");

    public static HubExtras Load()
    {
        if (!File.Exists(FilePath)) return new();
        try { return JsonSerializer.Deserialize(File.ReadAllText(FilePath), ExtrasJson.Default.HubExtras) ?? new(); }
        catch (JsonException) { File.Copy(FilePath, FilePath + ".broken", true); return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.DataDir);
        File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(this, ExtrasJson.Default.HubExtras));
        File.Move(FilePath + ".tmp", FilePath, true);
    }

    /// <summary>Why this player can't use the portal right now, or "".</summary>
    public string Shut(string serverId, bool listed, bool hasKey, int waiting, bool pressed, DateTime now)
    {
        if (Locks.GetValueOrDefault(serverId) is { } l)
        {
            if (l.Whitelist && !listed) return "Only whitelisted players can use this portal.";
            if (!l.OpenAt(now)) return $"This portal is open from {l.From} to {l.To}.";
            if (l.Key && !hasKey) return "You need the key for this portal.";
        }
        return Waits(serverId, waiting, pressed);
    }

    /// <summary>What an "open the portal" wire is still waiting for, or "". Any one of them opens it.</summary>
    public string Waits(string serverId, int waiting, bool pressed)
    {
        var open = Wires.Where(w => w.ServerId == serverId && w.Then == WireThen.Open).ToList();
        if (open.Count == 0 || open.Any(w => w.When == WireWhen.Button ? pressed : waiting >= w.Count)) return "";
        return open.FirstOrDefault(w => w.When == WireWhen.Waiting) is { } n ? $"Opens when {n.Count} players are waiting." : "Press its button to open it.";
    }

    /// <summary>Records a time. Returns the player's best.</summary>
    public double Score(string game, string player, double seconds)
    {
        if (!Scores.TryGetValue(game, out var board)) Scores[game] = board = [];
        return board[player] = Math.Min(seconds, board.GetValueOrDefault(player, double.MaxValue));
    }

    public List<string> Board(string game)
    {
        var lines = new List<string> { Games.First(g => g.Id == game).Name };
        lines.AddRange(Scores.GetValueOrDefault(game, []).OrderBy(s => s.Value).Take(5)
            .Select((s, i) => $"{i + 1}. {s.Key}  {s.Value.ToString("0.0", CultureInfo.InvariantCulture)} s"));
        if (lines.Count == 1) lines.Add("No times yet");
        return lines;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(HubExtras))]
internal partial class ExtrasJson : JsonSerializerContext;
