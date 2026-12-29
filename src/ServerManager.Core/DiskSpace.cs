namespace ServerManager.Core;

/// <summary>What takes up room in a server folder, and clearing old logs.</summary>
public static class DiskSpace
{
    public static List<(string Name, long Bytes)> Measure(ServerEntry e)
    {
        long worlds = 0, backups = 0, logs = 0, mods = 0, other = 0;
        if (Directory.Exists(e.Folder))
        {
            var worldNames = Worlds.List(e).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var current = Worlds.Current(e);
            foreach (var n in new[] { current, $"{current}_nether", $"{current}_the_end" }) worldNames.Add(n);
            foreach (var file in Directory.EnumerateFiles(e.Folder, "*", SearchOption.AllDirectories))
            {
                var size = Backups.SafeSize(file);
                var parts = Path.GetRelativePath(e.Folder, file).Split(Path.DirectorySeparatorChar);
                var top = parts.Length > 1 ? parts[0] : "";
                if (worldNames.Contains(top)) worlds += size;
                else if (top == "backups") backups += size;
                else if (top is "logs" or "crash-reports") logs += size;
                else if (top == "mods") mods += size;
                else other += size;
            }
        }
        return [("Worlds", worlds), ("Backups", backups), ("Logs and crash reports", logs), ("Mods", mods), ("Everything else", other)];
    }

    /// <summary>Zipped old logs, and every crash report but the newest. The log being written is left alone.</summary>
    public static List<FileInfo> OldLogs(ServerEntry e)
    {
        static FileInfo[] In(string dir, string pattern) => Directory.Exists(dir) ? new DirectoryInfo(dir).GetFiles(pattern) : [];
        return [.. In(Path.Combine(e.Folder, "logs"), "*.gz"),
            .. In(Path.Combine(e.Folder, "crash-reports"), "*.txt").OrderByDescending(f => f.LastWriteTimeUtc).Skip(1)];
    }

    /// <summary>Deletes OldLogs and returns the bytes freed.</summary>
    public static long ClearOldLogs(ServerEntry e)
    {
        long freed = 0;
        foreach (var f in OldLogs(e))
        {
            try { var n = f.Length; f.Delete(); freed += n; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // in use; left for next time
        }
        return freed;
    }

    public static string Size(long n) => n >= 1L << 30 ? $"{n / 1073741824.0:0.0} GB" : $"{n / 1048576.0:0.#} MB";
}
