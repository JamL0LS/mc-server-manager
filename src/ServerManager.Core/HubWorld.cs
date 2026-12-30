using System.Text.Json;
using System.Text.RegularExpressions;

namespace ServerManager.Core;

/// <summary>
/// The extras' part of the hub datapack. Blocks are only placed with "keep", into empty air well away from the plaza,
/// so nothing anyone built is replaced. Everything else is entities, which publishing clears and makes again.
/// </summary>
public static partial class Hub
{
    // The player's name is read from the start of the line, so typing the same words into chat does nothing.
    const string Head = @"^(?:\[[^\]]*\] ?)+: (?:System chat: )?(?:\[Not Secure\] )?";
    [GeneratedRegex(Head + @"\[(\.?\w{2,16})\] mcsm:(portal|key|button|start|done):(\w{1,12})\s*$")] private static partial Regex SaidRx();

    // The same report as the app takes it back off the player: only the console sees that, not the chat.
    [GeneratedRegex(Head + @"Removed tag 'mcsm\.say\.(portal|key|button|start|done)\.(\w{1,12})' from (\.?\w{2,16})\s*$")] private static partial Regex TookRx();

    /// <summary>What the datapack reported a player did. Hubs published before 0.9.14 say it in chat.</summary>
    public static (string Player, string What, string Arg)? Said(string line) =>
        TookRx().Match(line) is { Success: true } t ? (t.Groups[3].Value, t.Groups[1].Value, t.Groups[2].Value)
        : SaidRx().Match(line) is { Success: true } m ? (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value) : null;

    static string Report(string what, object arg) => $"tag @s add mcsm.say.{what}.{arg}";

    /// <summary>Commands that collect the reports, a key before its portal and a start before its finish.</summary>
    public static List<string> Collect(IReadOnlyList<Portal> portals, HubExtras x)
    {
        var tags = portals.Select(p => $"key.{p.Spot}").Concat(portals.Select(p => $"portal.{p.Spot}"))
            .Concat(x.Wires.Where(w => w.When == WireWhen.Button).Select(w => $"button.{w.Id}"))
            .Concat(x.On.Select(g => $"start.{g}")).Concat(x.On.Select(g => $"done.{g}"));
        return [.. tags.Select(t => $"execute as @a[tag=mcsm.say.{t}] run tag @s remove mcsm.say.{t}")];
    }

    public static string KeyItem(string serverId, string title) =>
        $"minecraft:tripwire_hook[minecraft:custom_data={{mcsm_key:\"{serverId}\"}},minecraft:item_name={Quote("Key to " + title)},minecraft:enchantment_glint_override=true]";

    public static string SetText(string tag, IEnumerable<string> lines) =>
        // Quoted line by line, or the line breaks are stripped with the other control characters.
        $"data modify entity @e[type=text_display,tag={tag},limit=1] text set value {{text:\"{string.Join("\\n", lines.Select(l => Quote(l)[1..^1]))}\"}}";

    static string Label(double x, double y, double z, double scale, string tag, string text) =>
        $"summon minecraft:text_display {N(x)} {N(y)} {N(z)} {{Tags:[\"mcsm\",\"{tag}\"],{Display(scale)},text:{{text:{Quote(text)}}}}}";

    static void AddExtras(Dictionary<string, string> f, IReadOnlyList<Portal> portals, HubExtras x)
    {
        static string Path(string name) => $"data/mcsm/function/{name}.mcfunction";
        void Append(string name, params IEnumerable<string> lines) => f[Path(name)] = f.GetValueOrDefault(Path(name), "") + string.Concat(lines.Select(l => l + "\n"));

        Append("load", "forceload add -48 -64 47 63", "scoreboard objectives add mcsm.hits minecraft.custom:minecraft.target_hit");

        // Keys: said just before the portal line, so the app knows the player carries it.
        foreach (var p in portals.Where(p => x.Locks.GetValueOrDefault(p.ServerId) is { Key: true }))
        {
            var say = Report("portal", p.Spot);
            f[Path($"enter_{p.Spot}")] = f[Path($"enter_{p.Spot}")].Replace(say,
                $"execute if items entity @s container.* *[minecraft:custom_data~{{mcsm_key:\"{p.ServerId}\"}}] run {Report("key", p.Spot)}\n{say}");
        }

        // Buttons, in a row behind where players arrive.
        int i = 0;
        foreach (var w in x.Wires.Where(w => w.When == WireWhen.Button).Take(HubExtras.MaxButtons))
        {
            double bx = -6 + 2 * i + .5, bz = 6.5;
            var title = portals.FirstOrDefault(p => p.ServerId == w.ServerId)?.Title ?? "server";
            Append("portals",
                $"summon minecraft:block_display {N(bx - .25)} {FloorY} {N(bz - .25)} {{Tags:[\"mcsm\"],block_state:{{Name:\"minecraft:redstone_block\"}},transformation:{{translation:[0f,0f,0f],left_rotation:[0f,0f,0f,1f],right_rotation:[0f,0f,0f,1f],scale:[0.5f,1f,0.5f]}}}}",
                $"summon minecraft:interaction {N(bx)} {FloorY} {N(bz)} {{Tags:[\"mcsm\",\"mcsm.b_{w.Id}\"],width:0.8f,height:1.3f,response:1b}}",
                Label(bx, FloorY + 1.4 + .5 * (i % 2), bz, .8, "mcsm.label", $"{w.Then} {title}"));
            Append("tick",
                $"execute as @e[type=minecraft:interaction,tag=mcsm.b_{w.Id}] if data entity @s interaction on target run {Report("button", w.Id)}",
                $"execute as @e[type=minecraft:interaction,tag=mcsm.b_{w.Id}] run data remove entity @s interaction");
            i++;
        }

        if (x.Stage) Append("portals", Label(.5, FloorY + 8, -19.5, 4, "mcsm.stage", "Event stage"));

        string Vol(int x1, int y1, int z1, int x2, int y2, int z2) => $"x={x1},y={y1},z={z1},dx={x2 - x1},dy={y2 - y1},dz={z2 - z1}";
        // Enter(g) runs once each time a player steps into the volume.
        void Pad(string game, string vol)
        {
            Append("tick", $"execute as @a[{vol},tag=!mcsm.on_{game}] run function mcsm:{game}_enter",
                $"execute as @a[tag=mcsm.on_{game}] unless entity @s[{vol}] run function mcsm:{game}_leave");
            Append($"{game}_enter", $"tag @s add mcsm.on_{game}");
            Append($"{game}_leave", $"tag @s remove mcsm.on_{game}");
            Append("arrive", $"tag @s remove mcsm.on_{game}", $"tag @s remove mcsm.run_{game}");
        }
        string[] Begin(string game) => [$"tag @s add mcsm.run_{game}", Report("start", game)];
        string[] Finish(string game) => [$"tag @s remove mcsm.run_{game}", Report("done", game)];
        void Board(string game, double bx, double bz) => Append("portals", Label(bx, FloorY + 2.5, bz, 1.2, $"mcsm.board_{game}", HubExtras.Games.First(g => g.Id == game).Name));

        if (x.On.Contains("parkour"))
        {
            var build = new List<string> { $"fill 20 {FloorY} -1 22 {FloorY} 1 minecraft:yellow_carpet keep" };
            int px = 0, py = 0, pz = 0;
            for (int k = 0; k < 10; k++)
            {
                (px, py, pz) = (25 + 3 * k, FloorY + (k + 1) / 2, k % 2);
                build.Add($"setblock {px} {py} {pz} minecraft:{(k == 9 ? "emerald_block" : "stone_bricks")} keep");
            }
            Append("games", build);
            Pad("parkour", Vol(20, FloorY, -1, 22, FloorY + 1, 1));
            Append("parkour_leave", Begin("parkour")); // the clock starts on leaving the pad
            Append("tick", $"execute as @a[{Vol(px, py + 1, pz, px, py + 1, pz)},tag=mcsm.run_parkour] run function mcsm:parkour_done");
            Append("parkour_done", Finish("parkour"));
            Board("parkour", 21.5, -2.5);
        }
        if (x.On.Contains("boat"))
        {
            Append("games",
                $"fill -16 {FloorY} -54 15 {FloorY} -50 minecraft:blue_ice keep", $"fill -16 {FloorY} -32 15 {FloorY} -28 minecraft:blue_ice keep",
                $"fill -16 {FloorY} -49 -12 {FloorY} -33 minecraft:blue_ice keep", $"fill 11 {FloorY} -49 15 {FloorY} -33 minecraft:blue_ice keep");
            var line = Vol(0, FloorY, -32, 3, FloorY + 3, -28);
            Append("tick", $"execute as @a[{line},tag=mcsm.run_boat,tag=mcsm.cp] run function mcsm:boat_done",
                $"tag @a[{Vol(0, FloorY, -54, 3, FloorY + 3, -50)},tag=mcsm.run_boat] add mcsm.cp");
            Append("boat_done", ["tag @s remove mcsm.cp", .. Finish("boat")]);
            Pad("boat", line);
            Append("boat_enter", ["tag @s remove mcsm.cp", .. Begin("boat")]);
            // One boat always waits at the line; empty ones left around the track are cleared.
            var dock = $"x=-2.5,y={FloorY + 1},z=-29.5,distance=..2";
            Append("care", $"execute as @e[type=minecraft:oak_boat,tag=mcsm.boat] unless data entity @s Passengers[0] unless entity @s[{dock}] run kill @s",
                $"execute unless entity @e[type=minecraft:oak_boat,tag=mcsm.boat,{dock}] run summon minecraft:oak_boat -2.5 {FloorY + 1} -29.5 {{Tags:[\"mcsm.boat\"],Rotation:[-90f,0f]}}");
            Board("boat", 1.5, -26.5);
        }
        if (x.On.Contains("targets"))
        {
            var build = new List<string> { $"fill -23 {FloorY} -1 -21 {FloorY} 1 minecraft:red_carpet keep" };
            for (int z = -4; z <= 4; z += 2) build.Add($"setblock -36 {FloorY + 1 + Math.Abs(z) / 2} {z} minecraft:target keep");
            Append("games", build);
            const string bow = "*[minecraft:custom_data~{mcsm_bow:1b}]";
            Pad("targets", Vol(-23, FloorY, -1, -21, FloorY + 1, 1));
            Append("targets_enter", [$"clear @s {bow}", "give @s minecraft:bow[minecraft:custom_data={mcsm_bow:1b}]",
                "give @s minecraft:arrow[minecraft:custom_data={mcsm_bow:1b}] 32", "scoreboard players set @s mcsm.hits 0", .. Begin("targets")]);
            Append("tick", "execute as @a[tag=mcsm.run_targets,scores={mcsm.hits=5..}] run function mcsm:targets_done",
                $"execute as @a[tag=mcsm.run_targets] at @s unless entity @s[x=-22,y={FloorY},z=0,distance=..8] run function mcsm:targets_quit");
            Append("targets_done", [.. Finish("targets"), $"clear @s {bow}"]);
            Append("targets_quit", "tag @s remove mcsm.run_targets", $"clear @s {bow}");
            Board("targets", -21.5, -2.5);
        }
        if (f.ContainsKey(Path("games"))) Append("load", "schedule function mcsm:games 2s"); // after the chunks are loaded
    }

    // ---------------- trophy hall ----------------

    /// <summary>The players who have spent longest on a server, from the statistics Minecraft saves.</summary>
    public static List<(string Name, double Hours)> TopPlayers(ServerEntry e, int count = 3)
    {
        var world = Content.WorldDir(e);
        var dir = new[] { Path.Combine(world, "players", "stats"), Path.Combine(world, "stats") }.FirstOrDefault(Directory.Exists);
        if (dir == null) return [];
        var names = PlayerLists.Load(e.Folder, "usercache.json");
        var all = new List<(string Name, double Hours)>();
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (names.FirstOrDefault(p => p.Uuid.Equals(id, StringComparison.OrdinalIgnoreCase)) is not { } p || !Regex.IsMatch(p.Name, @"^\.?\w{2,16}$")) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                if (!doc.RootElement.TryGetProperty("stats", out var s) || !s.TryGetProperty("minecraft:custom", out var c)) continue;
                if (c.TryGetProperty("minecraft:play_time", out var t) || c.TryGetProperty("minecraft:play_one_minute", out t))
                    all.Add((p.Name, t.GetDouble() / 72000)); // ticks
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException) { } // being saved right now, or damaged
        }
        return all.OrderByDescending(p => p.Hours).Take(count).ToList();
    }

    /// <summary>Commands that stand the statues behind the spawn point, one row for each server.</summary>
    public static List<string> Statues(IEnumerable<(string Server, List<(string Name, double Hours)> Top)> servers)
    {
        var o = new List<string> { "kill @e[tag=mcsm.trophy]" };
        int row = 0;
        foreach (var (server, top) in servers.Where(s => s.Top.Count > 0).Take(8))
        {
            var z = 20.5 + 4 * row++;
            o.Add($"summon minecraft:text_display -7.5 {FloorY + 1.5} {N(z)} {{Tags:[\"mcsm\",\"mcsm.trophy\"],{Display(1.2)},text:{{text:{Quote(server)}}}}}");
            for (int i = 0; i < top.Count; i++)
                o.Add($"summon minecraft:mannequin {N(-3.5 + 4 * i)} {FloorY} {N(z)} {{Tags:[\"mcsm\",\"mcsm.trophy\"],Rotation:[180f,0f],immovable:1b,Invulnerable:1b,profile:{{name:{Quote(top[i].Name)}}},CustomName:{Quote(top[i].Name)},CustomNameVisible:1b,description:{Quote($"#{i + 1}  {top[i].Hours:0} h")}}}");
        }
        return o;
    }
}
