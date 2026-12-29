namespace ServerManager.Core;

public enum ServerType { Vanilla, Fabric, NeoForge, Calcite, CustomJar }

public class ServerEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Folder { get; set; } = "";
    public ServerType Type { get; set; }
    public string McVersion { get; set; } = "";
    public string LoaderVersion { get; set; } = "";
    /// <summary>Jar to run for Vanilla/Fabric/CustomJar, relative to Folder.</summary>
    public string Jar { get; set; } = "";
    public int JavaMajor { get; set; } = 21;
    public int MemoryMb { get; set; } = 4096;
    public bool AutoRestart { get; set; } = true;
    public string ExtraJvmArgs { get; set; } = "";
    public bool Imported { get; set; }
    public List<ScheduledTask> Schedules { get; set; } = [];
    /// <summary>Extra arguments for the server program itself (e.g. --safeMode), used on every start.</summary>
    public string ServerArgs { get; set; } = "";
    /// <summary>Arguments for the next start only (e.g. --forceUpgrade), cleared once the server starts.</summary>
    public string NextStartArgs { get; set; } = "";
    /// <summary>Calcite only: leave out nogui so Calcite's own server window opens too.</summary>
    public bool ShowServerWindow { get; set; }
    /// <summary>Domain (or address) friends use to join, shared in invites instead of the public IP.</summary>
    public string Domain { get; set; } = "";
    public string DiscordWebhook { get; set; } = "";
    public bool DiscordJoins { get; set; } = true;
    public string DiscordBotToken { get; set; } = "";
    public string DiscordChannel { get; set; } = "";
    /// <summary>Pass chat between the game and the Discord channel (needs the bot).</summary>
    public bool DiscordChat { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasDiscordBot => DiscordBotToken != "" && DiscordChannel != "";
    /// <summary>An event was started and may have left things in the world.</summary>
    public bool EventLeftover { get; set; }

    public string Summary => Type switch
    {
        ServerType.Fabric or ServerType.NeoForge => $"{Type} {McVersion} ({LoaderVersion})",
        ServerType.CustomJar => $"Custom jar {McVersion}".TrimEnd(),
        _ => $"{Type} {McVersion}",
    };
}

public class ScheduledTask
{
    public string Kind { get; set; } = "Restart";   // Restart, Broadcast, Backup, Command, Event
    public bool Daily { get; set; } = true;          // daily at Time, otherwise every EveryMinutes
    public string Time { get; set; } = "04:00";
    public int EveryMinutes { get; set; } = 60;
    public string Text { get; set; } = "";           // broadcast message or command
    public bool Enabled { get; set; } = true;
    public DateTime LastRun { get; set; }
    /// <summary>Set for a task that runs one time only.</summary>
    public DateTime? Once { get; set; }
    /// <summary>For an event: where it happens, and how long it lasts.</summary>
    public string Spot { get; set; } = "";
    public int Minutes { get; set; }

    public string Describe() =>
        (Kind switch
        {
            "Broadcast" => $"Broadcast \"{Text}\"",
            "Command" => $"Run /{Text}",
            "Backup" => "Back up the server",
            "Event" => $"Run {PartyEvent.Find(Text)?.Name ?? "an event"}",
            _ => "Restart the server",
        }) + (Once is { } once ? $" once, {once:g}" : Daily ? $" every day at {Time}" : $" every {EveryMinutes} minutes");

    /// <summary>When the task runs next, or null if it's off or its time can't be read.</summary>
    public DateTime? NextRun(DateTime now)
    {
        if (!Enabled) return null;
        if (Once is { } once) return once > now ? once : null;
        if (!Daily) return (LastRun == default ? now : LastRun) + TimeSpan.FromMinutes(Math.Max(1, EveryMinutes));
        if (!TimeSpan.TryParse(Time, out var t)) return null;
        var today = now.Date + t;
        return today > now ? today : today.AddDays(1);
    }

    /// <summary>True when the task should run now. A new task waits for its next slot.</summary>
    public bool IsDue(DateTime now)
    {
        if (!Enabled) return false;
        // A one-time task that was missed by more than 10 minutes stays missed.
        if (Once is { } once) return now >= once && now - once < TimeSpan.FromMinutes(10) && LastRun < once;
        if (LastRun == default) { LastRun = now; return false; } // never fire the moment a task is created
        if (Daily)
        {
            if (!TimeSpan.TryParse(Time, out var t)) return false;
            var today = now.Date + t;
            return now >= today && LastRun < today;
        }
        return now - LastRun >= TimeSpan.FromMinutes(Math.Max(1, EveryMinutes));
    }
}
