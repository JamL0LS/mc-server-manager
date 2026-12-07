using System.Text.Json;
using System.Text.Json.Serialization;

namespace ServerManager.Core;

public static class AppPaths
{
    // Overridable so tests never touch the real profile.
    public static string DataDir { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MCServerManager");

    public static string ServersDir { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Minecraft Servers");

    public static string JavaDir => Path.Combine(DataDir, "java");
    public static string RegistryFile => Path.Combine(DataDir, "servers.json");
}

public static class ServerRegistry
{
    static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static List<ServerEntry> Load()
    {
        if (!File.Exists(AppPaths.RegistryFile)) return [];
        try { return JsonSerializer.Deserialize<List<ServerEntry>>(File.ReadAllText(AppPaths.RegistryFile), Opts) ?? []; }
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
        File.WriteAllText(tmp, JsonSerializer.Serialize(servers.ToList(), Opts));
        File.Move(tmp, AppPaths.RegistryFile, true);
    }
}
