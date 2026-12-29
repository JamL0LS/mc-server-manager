using System.IO.Compression;

namespace ServerManager.Core;

public static class Backups
{
    public static string Dir(ServerEntry e) => Path.Combine(e.Folder, "backups");

    /// <summary>Zips the whole server folder (minus old backups) into backups/label-date.zip.</summary>
    public static async Task<string> Create(ServerEntry e, string label, IProgress<string>? status = null, IProgress<double>? pct = null)
    {
        Directory.CreateDirectory(Dir(e));
        var dest = Path.Combine(Dir(e), $"{label}-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.zip");
        status?.Report("Backing up the server...");
        try { await Task.Run(() =>
        {
            var files = Directory.EnumerateFiles(e.Folder, "*", SearchOption.AllDirectories)
                .Select(f => (Path: f, Rel: Path.GetRelativePath(e.Folder, f)))
                .Where(f => !f.Rel.StartsWith("backups" + Path.DirectorySeparatorChar) && f.Rel != "session.lock" && !f.Rel.EndsWith(Path.DirectorySeparatorChar + "session.lock"))
                .Select(f => (f.Path, f.Rel, Size: SafeSize(f.Path))).ToList();
            var total = Math.Max(1, files.Sum(f => f.Size));
            long done = 0;
            using var zip = ZipFile.Open(dest + ".part", ZipArchiveMode.Create);
            foreach (var (file, rel, size) in files)
            {
                try
                {
                    using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var dst = zip.CreateEntry(rel.Replace('\\', '/'), CompressionLevel.Fastest).Open();
                    src.CopyTo(dst);
                }
                catch (IOException) { } // a file the running server holds locked; the rest still gets saved
                done += size;
                pct?.Report((double)done / total);
            }
        }); }
        catch { File.Delete(dest + ".part"); throw; } // don't leave a hidden half zip in backups/
        File.Move(dest + ".part", dest);
        return dest;
    }

    /// <summary>
    /// Deletes the oldest automatic backups past e.KeepBackups, counted per kind, and returns their names.
    /// Backups you made yourself and the copies from a Nether or End reset are never touched.
    /// </summary>
    public static List<string> Prune(ServerEntry e)
    {
        var removed = new List<string>();
        if (e.KeepBackups <= 0 || !Directory.Exists(Dir(e))) return removed;
        foreach (var kind in new[] { "scheduled", "before-update", "before-restore", "before-trim", "before-rollback" })
            foreach (var old in Directory.GetFiles(Dir(e), $"{kind}-*.zip").OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(e.KeepBackups))
            {
                try { File.Delete(old); removed.Add(Path.GetFileName(old)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // tried again next time
            }
        return removed;
    }

    public static long SafeSize(string f) { try { return new FileInfo(f).Length; } catch (IOException) { return 0; } }
}

public record ModCheck(ContentItem Mod, string Status, ModVersion? Target, bool Works);

/// <summary>Moves a server to another Minecraft version and checks its mods against it.</summary>
public static class Updater
{
    public static async Task<List<ModCheck>> CheckMods(ServerEntry e, string newMc)
    {
        var loader = Modrinth.Loader(e.Type);
        var dir = Content.AddonsDir(e);
        var mods = Content.ListMods(dir).Where(m => m.Enabled).ToList();
        if (loader == null || mods.Count == 0) return [];
        var hashes = mods.ToDictionary(m => m, m => Modrinth.Sha1(Path.Combine(dir, m.FileName)));
        var current = await Modrinth.ByHashes(hashes.Values);
        var updates = await Modrinth.Updates(hashes.Values, loader, newMc);
        return mods.Select(m =>
        {
            var h = hashes[m];
            if (!current.TryGetValue(h, out var cur))
                return new ModCheck(m, "Not on Modrinth, so it can't be checked. Update it yourself if needed.", null, true);
            if (!updates.TryGetValue(h, out var up))
                return new ModCheck(m, $"No version for {newMc} yet. It won't work.", null, false);
            return up.Id == cur.Id
                ? new ModCheck(m, "Already works with this version.", null, true)
                : new ModCheck(m, $"Will update to {up.Number}.", up, true);
        }).ToList();
    }

    public static async Task Update(ServerEntry e, string newMc, string newLoader, List<ModCheck> checks, bool disableBroken,
        IProgress<string> status, IProgress<double> pct, Action<string> log)
    {
        var backup = await Backups.Create(e, "before-update", status);
        log($"Backup saved: {backup}");

        var oldMc = e.McVersion; var oldLoader = e.LoaderVersion;
        e.McVersion = newMc;
        e.LoaderVersion = newLoader;
        try { await Installers.Install(e, status, pct, log); }
        catch { e.McVersion = oldMc; e.LoaderVersion = oldLoader; throw; }

        var dir = Content.AddonsDir(e);
        foreach (var c in checks)
        {
            if (c.Target != null)
            {
                status.Report($"Updating {c.Mod.Name}...");
                var f = c.Target.PrimaryFile;
                await Http.Download(f.Url, Path.Combine(dir, Modrinth.SafeName(f.Filename)), hash: f.Sha1);
                if (!string.Equals(Modrinth.SafeName(f.Filename), c.Mod.FileName, StringComparison.OrdinalIgnoreCase))
                    File.Delete(Path.Combine(dir, c.Mod.FileName));
            }
            else if (!c.Works && disableBroken) Content.SetEnabled(dir, c.Mod, false);
        }
        status.Report("Done");
    }
}
