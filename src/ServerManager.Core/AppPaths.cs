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
internal partial class RegistryJson : JsonSerializerContext;
