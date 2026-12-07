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

    public string Summary => Type switch
    {
        ServerType.Fabric or ServerType.NeoForge => $"{Type} {McVersion} ({LoaderVersion})",
        ServerType.CustomJar => $"Custom jar {McVersion}".TrimEnd(),
        _ => $"{Type} {McVersion}",
    };
}
