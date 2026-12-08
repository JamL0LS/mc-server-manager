using System.IO.Compression;

namespace ServerManager.Core;

public static class Backups
{
    public static string Dir(ServerEntry e) => Path.Combine(e.Folder, "backups");

    /// <summary>Zips the whole server folder (minus old backups) into backups/label-date.zip.</summary>
    public static async Task<string> Create(ServerEntry e, string label, IProgress<string>? status = null)
    {
        Directory.CreateDirectory(Dir(e));
        var dest = Path.Combine(Dir(e), $"{label}-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.zip");
        status?.Report("Backing up the server...");
        await Task.Run(() =>
        {
            using var zip = ZipFile.Open(dest + ".part", ZipArchiveMode.Create);
            foreach (var file in Directory.EnumerateFiles(e.Folder, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(e.Folder, file);
                if (rel.StartsWith("backups" + Path.DirectorySeparatorChar) || rel == "session.lock" || rel.EndsWith(Path.DirectorySeparatorChar + "session.lock")) continue;
                try
                {
                    using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var dst = zip.CreateEntry(rel.Replace('\\', '/'), CompressionLevel.Fastest).Open();
                    src.CopyTo(dst);
                }
                catch (IOException) { } // a file the running server holds locked; the rest still gets saved
            }
        });
        File.Move(dest + ".part", dest);
        return dest;
    }
}

public record ModCheck(ContentItem Mod, string Status, ModVersion? Target, bool Works);

/// <summary>Moves a server to another Minecraft version and checks its mods against it.</summary>
public static class Updater
{
    public static async Task<List<ModCheck>> CheckMods(ServerEntry e, string newMc)
    {
        var loader = Modrinth.Loader(e.Type);
        var dir = Content.ModsDir(e);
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

        var dir = Content.ModsDir(e);
        foreach (var c in checks)
        {
            if (c.Target != null)
            {
                status.Report($"Updating {c.Mod.Name}...");
                var f = c.Target.PrimaryFile;
                await Http.Download(f.Url, Path.Combine(dir, Modrinth.SafeName(f.Filename)), sha1: f.Sha1);
                if (!string.Equals(Modrinth.SafeName(f.Filename), c.Mod.FileName, StringComparison.OrdinalIgnoreCase))
                    File.Delete(Path.Combine(dir, c.Mod.FileName));
            }
            else if (!c.Works && disableBroken) Content.SetEnabled(dir, c.Mod, false);
        }
        status.Report("Done");
    }
}
