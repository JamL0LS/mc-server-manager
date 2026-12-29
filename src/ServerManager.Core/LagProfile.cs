using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace ServerManager.Core;

public enum LagCause { Mobs, Machines, Spawning, Growth, Redstone, Land, Commands, Network, Saving }

/// <summary>The biggest job in a server's tick, the smaller ones worth naming, and the most costly kind of mob or block.</summary>
public record LagReport(LagCause Main, List<LagCause> Also, string Worst);

/// <summary>Reads what Minecraft's own "/perf start" records (1.17 and newer). Nothing has to be installed on the server.</summary>
public static partial class LagProfile
{
    // Section names in the profiler's tree. A section belongs to the nearest name above it that is listed here.
    // shortcut: land is mostly made off the main thread, so exploring shows up smaller than it feels.
    static readonly Dictionary<string, LagCause> Sections = new()
    {
        ["entities"] = LagCause.Mobs, ["tracker"] = LagCause.Network, ["connection"] = LagCause.Network,
        ["blockEntities"] = LagCause.Machines,
        ["mobSpawner"] = LagCause.Spawning, ["spawner"] = LagCause.Spawning, ["naturalSpawnCount"] = LagCause.Spawning,
        ["randomTick"] = LagCause.Growth, ["tickBlocks"] = LagCause.Growth,
        ["chunks"] = LagCause.Growth, ["tickChunk"] = LagCause.Growth, ["tickingChunks"] = LagCause.Growth, // ticking loaded chunks, not loading them
        ["blockTicks"] = LagCause.Redstone, ["fluidTicks"] = LagCause.Redstone, ["blockEvents"] = LagCause.Redstone, ["tickPending"] = LagCause.Redstone,
        ["chunkMap"] = LagCause.Land, ["chunkSource"] = LagCause.Land, ["purge"] = LagCause.Land, ["unload"] = LagCause.Land,
        ["commandFunctions"] = LagCause.Commands, ["save"] = LagCause.Saving,
    };

    /// <summary>The report from the newest profile in the server's debug folder made at or after since, or null.</summary>
    public static LagReport? Newest(string folder, DateTime since)
    {
        var dir = new DirectoryInfo(Path.Combine(folder, "debug", "profiling"));
        var file = dir.Exists ? dir.GetFiles("*.zip").Where(f => f.LastWriteTime >= since).OrderByDescending(f => f.LastWriteTime).FirstOrDefault() : null;
        if (file == null) return null;
        try
        {
            using var zip = ZipFile.OpenRead(file.FullName);
            var entry = zip.Entries.FirstOrDefault(e => e.Name == "profiling.txt");
            if (entry == null) return null;
            using var r = new StreamReader(entry.Open());
            return Parse(r.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { return null; } // still being written
    }

    public static LagReport? Parse(string text)
    {
        var time = new Dictionary<LagCause, double>();
        var things = new Dictionary<(LagCause, string), double>();
        var path = new List<(string Name, double Total, double Children)>();

        // A section's own time is its total minus its children's, known once the next section at its level starts.
        void Close(int depth)
        {
            while (path.Count > depth)
            {
                var (name, total, children) = path[^1];
                var own = Math.Max(0, total - children);
                var at = path.FindLastIndex(p => Sections.ContainsKey(p.Name));
                if (at >= 0 && !path.Any(p => p.Name is "nextTickWait" or "tickLimitWait"))
                {
                    var cause = Sections[path[at].Name];
                    time[cause] = time.GetValueOrDefault(cause) + own;
                    if (path.Skip(at + 1).FirstOrDefault(p => p.Name.Contains(':')).Name is { } thing)
                        things[(cause, thing)] = things.GetValueOrDefault((cause, thing)) + own;
                }
                path.RemoveAt(path.Count - 1);
            }
        }

        foreach (Match m in LineRx().Matches(text))
        {
            var depth = int.Parse(m.Groups[1].Value);
            var total = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            Close(depth);
            if (path.Count != depth) continue; // a cut-off file
            if (depth > 0) path[^1] = path[^1] with { Children = path[^1].Children + total };
            path.Add((m.Groups[2].Value, total, 0));
        }
        Close(0);

        var ranked = time.Where(t => t.Value > 0).OrderByDescending(t => t.Value).ToList();
        if (ranked.Count == 0) return null;
        var main = ranked[0].Key;
        var also = ranked.Skip(1).Where(t => t.Value >= ranked[0].Value / 5).Take(3).Select(t => t.Key).ToList();
        var worst = things.Where(t => t.Key.Item1 == main).OrderByDescending(t => t.Value).Select(t => t.Key.Item2).FirstOrDefault() ?? "";
        return new(main, also, worst[(worst.IndexOf(':') + 1)..].Replace('_', ' '));
    }

    // "[03] |   |   |   entities(200/1) - 38.20%/23.56%": depth, name, and the share of the whole.
    [GeneratedRegex(@"^\[(\d+)\] (?:\|\s+)*([^#\r\n][^\r\n]*?)(?:\(\d+/\d+\))? - [\d.]+%/([\d.]+)%", RegexOptions.Multiline)] private static partial Regex LineRx();

    public static string Title(LagCause c, string worst) => c switch
    {
        LagCause.Mobs => worst == "" ? "Mobs and animals are the biggest job" : $"Mobs are the biggest job (mostly {worst})",
        LagCause.Machines => worst == "" ? "Hoppers, furnaces and chests are the biggest job" : $"Machine blocks are the biggest job (mostly {worst})",
        LagCause.Spawning => "Spawning new mobs is the biggest job",
        LagCause.Growth => "Crops and spreading blocks are the biggest job",
        LagCause.Redstone => "Redstone, water and lava are the biggest job",
        LagCause.Land => "Loading land is the biggest job",
        LagCause.Commands => "Datapack commands are the biggest job",
        LagCause.Network => "Sending the world to players is the biggest job",
        _ => "Saving the world is the biggest job",
    };

    public static string Advice(LagCause c) => c switch
    {
        LagCause.Mobs => "Fewer chunks kept busy means fewer mobs to move. Big animal farms are the usual reason.",
        LagCause.Machines => "Fewer chunks kept busy means fewer machines running. Long hopper lines are the usual reason.",
        LagCause.Spawning or LagCause.Growth => "Keeping fewer chunks busy around each player cuts this down.",
        LagCause.Redstone => "Fewer chunks kept busy stops far-off contraptions and flowing water.",
        LagCause.Land => "A shorter view distance means less land to load when players explore.",
        LagCause.Commands => "A datapack is running commands every tick. Remove the ones you don't need.",
        LagCause.Network => "A shorter view distance means less to send to each player.",
        _ => "Saving only takes a moment every few minutes. There's nothing to change.",
    };

    public static string Short(LagCause c) => c switch
    {
        LagCause.Mobs => "mobs", LagCause.Machines => "hoppers and furnaces", LagCause.Spawning => "mob spawning", LagCause.Growth => "crops",
        LagCause.Redstone => "redstone and water", LagCause.Land => "loading land", LagCause.Commands => "datapack commands",
        LagCause.Network => "sending to players", _ => "saving",
    };

    /// <summary>The one setting that eases a cause, and its lower value. Null when a setting won't help or is already low.</summary>
    public static (string Key, int Value)? Fix(LagCause c, int view, int simulation) => c switch
    {
        LagCause.Mobs or LagCause.Machines or LagCause.Spawning or LagCause.Growth or LagCause.Redstone =>
            simulation > 5 ? ("simulation-distance", Math.Max(5, simulation - 3)) : null,
        LagCause.Land or LagCause.Network => view > 6 ? ("view-distance", Math.Max(6, view - 3)) : null,
        _ => null,
    };
}
