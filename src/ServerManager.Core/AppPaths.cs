using System.Text.Json;
using System.Text.Json.Serialization;

namespace ServerManager.Core;

public static class AppPaths
{
    // Overridable so tests never touch the real profile.
    public static string DataDir { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MCServerManager");

    static string? _serversDir;

    /// <summary>Where new servers are created. The user's choice is remembered in servers-folder.txt.</summary>
    public static string ServersDir
    {
        get => _serversDir ??= File.Exists(ServersDirFile) && File.ReadAllText(ServersDirFile).Trim() is { Length: > 0 } saved
            ? saved
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Minecraft Servers");
        set => _serversDir = value;
    }

    static string ServersDirFile => Path.Combine(DataDir, "servers-folder.txt");

    public static void RememberServersDir(string path)
    {
        Directory.CreateDirectory(DataDir);
        File.WriteAllText(ServersDirFile, path);
        _serversDir = path;
    }

    /// <summary>s made safe as a Windows folder name (bad characters become _), or fallback if nothing is left.</summary>
    public static string SafeName(string s, string fallback)
    {
        var bad = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var clean = new string(s.Trim().Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        return clean == "" ? fallback : clean;
    }

    public static string JavaDir => Path.Combine(DataDir, "java");
    public static string RegistryFile => Path.Combine(DataDir, "servers.json");
}

/// <summary>Choices for the app itself (not for one server), kept in settings.json.</summary>
public class AppSettings
{
    /// <summary>0 off, 1 quiet, 2 normal, 3 loud.</summary>
    public int Volume { get; set; } = 2;
    /// <summary>False keeps the app's own drawn pictures even when Minecraft is on this PC.</summary>
    public bool GameTextures { get; set; } = true;
    /// <summary>Where the user says Minecraft is, if the app can't find it by itself.</summary>
    public string GameFolder { get; set; } = "";
    /// <summary>Blurred, Scenery, Block wall or Plain.</summary>
    public string Background { get; set; } = "Blurred";
    /// <summary>Closing the window keeps the app by the clock while servers run.</summary>
    public bool Tray { get; set; } = true;
    /// <summary>Everything, Problems only or Off.</summary>
    public string Notifications { get; set; } = "Everything";
    /// <summary>Servers run at a lower priority, so a game on the same PC comes first.</summary>
    public bool GamingMode { get; set; }
    /// <summary>Offer nightly builds. Null until chosen: a nightly copy stays on them.</summary>
    public bool? Nightly { get; set; }

    /// <summary>Where players download hosted resource packs from.</summary>
    public int PackPort { get; set; } = 8765;

    /// <summary>Id of the server that gets people who type just the shared address.</summary>
    public string DoorDefault { get; set; } = "";

    /// <summary>Set once the user turns on the 3D map, which needs them to accept Mojang's EULA.</summary>
    public bool Map3dAccepted { get; set; }

    /// <summary>One-click commands on the Console page, the same for every server.</summary>
    public List<CommandButton> CommandButtons { get; set; } =
    [
        new("Make it day", "time set 1000"), new("Clear weather", "weather clear"), new("Save now", "save-all"), new("Who's on", "list"),
    ];

    static string FilePath => Path.Combine(AppPaths.DataDir, "settings.json");
    static AppSettings? _current;
    public static AppSettings Current => _current ??= Load();

    public static AppSettings Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize(File.ReadAllText(FilePath), RegistryJson.Default.AppSettings) ?? new() : new(); }
        catch (Exception e) when (e is JsonException or IOException) { return new(); } // only preferences: fall back to the defaults
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.DataDir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, RegistryJson.Default.AppSettings));
    }
}

public record CommandButton(string Name, string Command);

public static class ServerRegistry
{
    public static List<ServerEntry> Load()
    {
        if (!File.Exists(AppPaths.RegistryFile)) return [];
        try { return JsonSerializer.Deserialize(File.ReadAllText(AppPaths.RegistryFile), RegistryJson.Default.ListServerEntry) ?? []; }
        catch (JsonException)
        {
            // Keep the broken file instead of overwriting it on next save.
            File.Copy(AppPaths.RegistryFile, AppPaths.RegistryFile + ".broken", true);
            return [];
        }
    }

    public static void Save(IEnumerable<ServerEntry> servers)
    {
        Directory.CreateDirectory(AppPaths.DataDir);
        var tmp = AppPaths.RegistryFile + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(servers.ToList(), RegistryJson.Default.ListServerEntry));
        File.Move(tmp, AppPaths.RegistryFile, true);
    }
}

// Source-generated so the trimmed .exe can still read and write the server list.
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<ServerEntry>))]
[JsonSerializable(typeof(PanelSettings))]
[JsonSerializable(typeof(AppSettings))]
internal partial class RegistryJson : JsonSerializerContext;
