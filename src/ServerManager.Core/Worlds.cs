using System.IO.Compression;

namespace ServerManager.Core;

/// <summary>World folders: list, switch, zip import/export, reset the Nether or End, and whole-server backup restore.</summary>
public static class Worlds
{
    static string Props(ServerEntry e) => Path.Combine(e.Folder, "server.properties");

    /// <summary>Folders in the server that hold a world (they have level.dat).</summary>
    public static List<string> List(ServerEntry e)
    {
        if (!Directory.Exists(e.Folder)) return [];
        var all = Directory.GetDirectories(e.Folder).Where(d => File.Exists(Path.Combine(d, "level.dat")))
            .Select(Path.GetFileName).OfType<string>().Order(StringComparer.OrdinalIgnoreCase).ToList();
        // Paper before 26.1 keeps a world's Nether and End beside it. They are part of that world, not worlds of their own.
        return all.Where(w => !PaperSides.Any(s => w.EndsWith(s.Suffix) && all.Contains(w[..^s.Suffix.Length]))).ToList();
    }

    static readonly (string Suffix, string Dim)[] PaperSides = [("_nether", "DIM-1"), ("_the_end", "DIM1")];

    public static string Current(ServerEntry e) => Path.GetFileName(Content.WorldDir(e));

    public static void Switch(ServerEntry e, string name) =>
        PropertiesFile.Save(Props(e), new Dictionary<string, string> { ["level-name"] = name });

    /// <summary>Zips a world so it can be opened in singleplayer (level.dat at the top of the zip).</summary>
    public static Task Export(ServerEntry e, string world, string zipPath, IProgress<double>? pct = null) => Task.Run(() =>
    {
        var dir = Path.Combine(e.Folder, world);
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        // Singleplayer wants the Nether and End inside the world, so Paper's side folders go in there.
        var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(f => (File: f, Rel: Path.GetRelativePath(dir, f)))
            .Concat(PaperSides.Select(s => (s.Dim, Path: Path.Combine(e.Folder, world + s.Suffix, s.Dim)))
                .Where(s => Directory.Exists(s.Path) && !Directory.Exists(Path.Combine(dir, s.Dim)))
                .SelectMany(s => Directory.GetFiles(s.Path, "*", SearchOption.AllDirectories).Select(f => (File: f, Rel: Path.Combine(s.Dim, Path.GetRelativePath(s.Path, f))))))
            .ToList();
        var total = Math.Max(1, files.Sum(f => Backups.SafeSize(f.File)));
        long done = 0;
        foreach (var (file, path) in files)
        {
            done += Backups.SafeSize(file);
            pct?.Report((double)done / total);
            var rel = path.Replace('\\', '/');
            if (rel == "session.lock") continue;
            using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var dst = zip.CreateEntry($"{world}/{rel}", CompressionLevel.Fastest).Open();
            src.CopyTo(dst);
        }
    });

    /// <summary>Unpacks a world zip (from singleplayer or a download) into a new world folder. Returns the folder name.</summary>
    public static Task<string> Import(ServerEntry e, string zipPath, string? name = null) => Task.Run(() =>
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var levelDat = zip.Entries.Where(x => x.Name == "level.dat").OrderBy(x => x.FullName.Length).FirstOrDefault()
            ?? throw new InvalidDataException("That zip has no level.dat, so it isn't a Minecraft world.");
        var prefix = levelDat.FullName[..^"level.dat".Length];
        var baseName = AppPaths.SafeName(name ?? (prefix == "" ? Path.GetFileNameWithoutExtension(zipPath) : Path.GetFileName(prefix.TrimEnd('/'))), "world");
        var target = baseName;
        for (int i = 2; Directory.Exists(Path.Combine(e.Folder, target)); i++) target = $"{baseName}-{i}";
        var dest = Path.Combine(e.Folder, target);
        foreach (var entry in zip.Entries.Where(x => x.FullName.StartsWith(prefix) && !x.FullName.EndsWith('/')))
        {
            var path = Modpacks.SafePath(dest, entry.FullName[prefix.Length..]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path, true);
        }
        return target;
    });

    /// <summary>Folders that hold a dimension: inside the world (vanilla) and Paper-style world_nether/world_the_end.</summary>
    public static List<string> DimensionDirs(ServerEntry e, string dim)
    {
        var world = Content.WorldDir(e);
        var paper = dim == "DIM-1" ? $"{world}_nether" : $"{world}_the_end";
        var modern = Path.Combine(world, "dimensions", "minecraft", dim == "DIM-1" ? "the_nether" : "the_end"); // 26.1+
        return new[] { Path.Combine(world, dim), paper, modern }.Where(Directory.Exists).ToList();
    }

    /// <summary>Zips the Nether (DIM-1) or End (DIM1) into backups/ and deletes it, so the server makes a fresh one.</summary>
    public static async Task<string?> ResetDimension(ServerEntry e, string dim)
    {
        var dirs = DimensionDirs(e, dim);
        if (dirs.Count == 0) return null;
        Trim.CheckClosed(e);
        Directory.CreateDirectory(Backups.Dir(e));
        var label = dim == "DIM-1" ? "nether" : "end";
        var zipPath = Path.Combine(Backups.Dir(e), $"reset-{label}-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.zip");
        await Task.Run(() =>
        {
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                foreach (var d in dirs)
                    foreach (var file in Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories))
                        zip.CreateEntryFromFile(file, Path.GetRelativePath(e.Folder, file).Replace('\\', '/'), CompressionLevel.Fastest);
            foreach (var d in dirs) Directory.Delete(d, true);
        });
        return zipPath;
    }
}

public static class BackupRestore
{
    public static List<FileInfo> List(ServerEntry e) =>
        !Directory.Exists(Backups.Dir(e)) ? [] :
            new DirectoryInfo(Backups.Dir(e)).GetFiles("*.zip").OrderByDescending(f => f.LastWriteTime).ToList();

    /// <summary>
    /// Puts the server folder back to how it was in the backup. A "before-restore" backup is made first,
    /// so a restore can itself be undone. The backups folder is never touched.
    /// </summary>
    public static async Task Restore(ServerEntry e, string zipPath, IProgress<string>? status = null, IProgress<double>? pct = null)
    {
        Trim.CheckClosed(e);
        // A backup from before (or after) the one address was turned on must not move the server's port.
        var door = e.DoorName == "" ? null : PropertiesFile.Load(Path.Combine(e.Folder, "server.properties"))
            .Where(p => p.Key is "server-port" or "server-ip" or "accepts-transfers").GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Last().Value);
        await Backups.Create(e, "before-restore", status, pct);
        pct?.Report(0);
        status?.Report("Restoring...");
        await Task.Run(() =>
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var backups = Path.GetFullPath(Backups.Dir(e));
            foreach (var f in Directory.EnumerateFiles(e.Folder, "*", SearchOption.AllDirectories).ToList())
                if (!Path.GetFullPath(f).StartsWith(backups + Path.DirectorySeparatorChar)) File.Delete(f);
            var entries = zip.Entries.Where(x => !x.FullName.EndsWith('/')).ToList();
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                pct?.Report((double)i / entries.Count);
                var path = Modpacks.SafePath(e.Folder, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entry.ExtractToFile(path, true);
            }
            if (door != null) PropertiesFile.Save(Path.Combine(e.Folder, "server.properties"), door);
        });
    }
}
