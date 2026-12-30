using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ServerManager.Core;

/// <summary>One portal: where it stands, which server it leads to, and how it looks.</summary>
public record Portal
{
    public int Spot { get; init; }
    public string ServerId { get; init; } = "";
    public string Title { get; init; } = "";
    /// <summary>A .png the user chose for above the portal, or "" for the app's own lettering.</summary>
    public string TitlePicture { get; init; } = "";
    public uint Colour { get; init; }
    public uint Colour2 { get; init; }
}

/// <summary>The hub's portals: what's being arranged, what's in the game, and what was in the game before.</summary>
public class HubLayout
{
    public const int MaxHistory = 10;
    public List<Portal> Draft { get; set; } = [];
    public List<Portal> Published { get; set; } = [];
    public List<List<Portal>> History { get; set; } = [];

    static string FilePath => Path.Combine(AppPaths.DataDir, "hub.json");

    public bool Changed => !Draft.SequenceEqual(Published);

    /// <summary>Puts a portal on a spot. A portal already there swaps to where the new one came from.</summary>
    public void Place(Portal p, int spot)
    {
        var from = Draft.FirstOrDefault(d => d.ServerId == p.ServerId);
        var there = Draft.FirstOrDefault(d => d.Spot == spot && d.ServerId != p.ServerId);
        Draft.RemoveAll(d => d.ServerId == p.ServerId || d.Spot == spot);
        Draft.Add((from ?? p) with { Spot = spot });
        if (there != null && from != null) Draft.Add(there with { Spot = from.Spot });
    }

    public void Publish()
    {
        if (!Changed) return;
        History.Add([.. Published]);
        if (History.Count > MaxHistory) History.RemoveAt(0);
        Published = [.. Draft];
    }

    /// <summary>Brings the layout before the last publish back as the draft. Publish again to put it in the game.</summary>
    public void GoBack()
    {
        if (History.Count == 0) return;
        Draft = History[^1];
        History.RemoveAt(History.Count - 1);
    }

    public static HubLayout Load()
    {
        if (!File.Exists(FilePath)) return new();
        try { return JsonSerializer.Deserialize(File.ReadAllText(FilePath), HubJson.Default.HubLayout) ?? new(); }
        catch (JsonException) { File.Copy(FilePath, FilePath + ".broken", true); return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.DataDir);
        File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(this, HubJson.Default.HubLayout));
        File.Move(FilePath + ".tmp", FilePath, true);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(HubLayout))]
internal partial class HubJson : JsonSerializerContext;

/// <summary>
/// The hub world itself: a flat Paper world with a plaza and eight portal spots. Portals are floating display entities made
/// by a datapack, so publishing never touches a block anyone built.
/// </summary>
public static partial class Hub
{
    public const int Spots = 8, FloorY = -60;
    const int Radius = 13;
    static readonly int[] Angles = [0, -40, 40, -80, 80, 180, -140, 140];
    static readonly string[] Plugins = ["viaversion", "viabackwards", "viarewind"]; // other Minecraft versions can come in

    /// <summary>Where a spot is, in blocks from the spawn point. -Z is straight ahead of someone arriving.</summary>
    public static (double X, double Z) At(int spot)
    {
        var a = Angles[spot] * Math.PI / 180;
        return (Math.Round(Radius * Math.Sin(a)) + .5, Math.Round(-Radius * Math.Cos(a)) + .5);
    }

    public static string Folder => Path.Combine(AppPaths.DataDir, "hub");

    // ---------------- making the server ----------------

    public static void Configure(ServerEntry e)
    {
        Directory.CreateDirectory(e.Folder);
        PropertiesFile.Save(Path.Combine(e.Folder, "server.properties"), new Dictionary<string, string>
        {
            ["level-type"] = "minecraft:flat", ["generate-structures"] = "false", ["gamemode"] = "adventure", ["force-gamemode"] = "true",
            ["difficulty"] = "peaceful", ["pvp"] = "false", ["view-distance"] = "8", ["motd"] = "Hub", ["require-resource-pack"] = "false",
        });
        OpenUp(e);
    }

    /// <summary>Once per hub: anyone may come in (new Minecraft starts with the whitelist on), and ops don't see the app's commands.</summary>
    public static bool OpenUp(ServerEntry e)
    {
        if (!e.IsHub || e.HubOpened || !Directory.Exists(e.Folder)) return false;
        PropertiesFile.Save(Path.Combine(e.Folder, "server.properties"), new Dictionary<string, string> { ["white-list"] = "false", ["broadcast-console-to-ops"] = "false" });
        return e.HubOpened = true;
    }

    public static async Task InstallPlugins(ServerEntry e, Action<string> status)
    {
        foreach (var p in Plugins)
        {
            status($"Downloading {p}...");
            var version = (await Modrinth.Versions(p, "paper", null)).FirstOrDefault()
                ?? throw new InvalidOperationException($"Modrinth has no {p} download right now.");
            var file = version.PrimaryFile;
            await Http.Download(file.Url, Path.Combine(Content.PluginsDir(e), Modrinth.SafeName(file.Filename)), hash: file.Sha1);
        }
    }

    // ---------------- what the hub's console says ----------------

    [GeneratedRegex(Head + @"<(\.?\w{2,16})> !hub\s*$")] private static partial Regex BackRx();

    public static (string Player, int Spot)? Entered(string line) =>
        Said(line) is (var player, "portal", var n) && int.TryParse(n, out var spot) && spot is >= 0 and < Spots ? (player, spot) : null;

    public static string? AsksForHub(string line) => BackRx().Match(line) is { Success: true } m ? m.Groups[1].Value : null;

    // ---------------- commands for a running hub ----------------

    static string Quote(string s) => "\"" + new string(s.Where(c => !char.IsControl(c)).ToArray()).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    public static string Tell(string player, string text, string? link = null) => link == null
        ? $"tellraw {player} {{text:{Quote(text)},color:\"yellow\"}}"
        : $"tellraw {player} {{text:{Quote(text)},color:\"aqua\",underlined:true,click_event:{{action:\"open_url\",url:{Quote(link)}}}}}";

    public static string SetLook(int spot, PortalLook look) =>
        $"data modify entity @e[type=item_display,tag=mcsm.p{spot},limit=1] item.components.\"minecraft:custom_model_data\".strings set value [\"{look.ToString().ToLowerInvariant()}_{spot}\"]";

    public static string SetInfo(int spot, IEnumerable<string> lines) =>
        SetText($"mcsm.i{spot}", lines);

    /// <summary>A shut or sleeping portal is dark: no outline, sparks or hum.</summary>
    public static string[] SetGlow(int spot, PortalLook look) => look == PortalLook.Open
        ? [$"tag @e[type=item_display,tag=mcsm.p{spot}] remove mcsm.dark", $"data merge entity @e[type=item_display,tag=mcsm.p{spot},limit=1] {{Glowing:1b}}"]
        : [$"tag @e[type=item_display,tag=mcsm.p{spot}] add mcsm.dark", $"data merge entity @e[type=item_display,tag=mcsm.p{spot},limit=1] {{Glowing:0b}}"];

    // ---------------- publishing ----------------

    static readonly (string Name, uint Rgb)[] Panes =
    [
        ("white", 0xF9FFFE), ("orange", 0xF9801D), ("magenta", 0xC74EBD), ("light_blue", 0x3AB3DA), ("yellow", 0xFED83D), ("lime", 0x80C71F),
        ("pink", 0xF38BAA), ("gray", 0x474F52), ("light_gray", 0x9D9D97), ("cyan", 0x169C9C), ("purple", 0x8932B8), ("blue", 0x3C44AA),
        ("brown", 0x835432), ("green", 0x5E7C16), ("red", 0xB02E26), ("black", 0x1D1D21),
    ];

    /// <summary>The stained glass nearest a colour: what someone without the pack sees as the portal.</summary>
    public static string Pane(uint c)
    {
        static int Far(uint a, uint b) => new[] { 0, 8, 16 }.Sum(s => { var d = (int)(a >> s & 255) - (int)(b >> s & 255); return d * d; });
        return Panes.MinBy(p => Far(p.Rgb, c)).Name + "_stained_glass_pane";
    }

    static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Turns to whoever looks, unless a yaw is given.</summary>
    static string Display(double scale, int? yaw = null) =>
        (yaw is { } y ? $"billboard:\"fixed\",Rotation:[{y}f,0f]," : "billboard:\"vertical\",") + $"brightness:{{sky:15,block:15}},transformation:{{translation:[0f,0f,0f],left_rotation:[0f,0f,0f,1f],right_rotation:[0f,0f,0f,1f],scale:[{N(scale)}f,{N(scale)}f,{N(scale)}f]}}";

    /// <summary>The datapack: file path inside it to file text.</summary>
    public static Dictionary<string, string> Datapack(IReadOnlyList<Portal> portals)
    {
        var f = new Dictionary<string, string>();
        void Function(string name, params IEnumerable<string> lines) => f[$"data/mcsm/function/{name}.mcfunction"] = string.Join('\n', lines) + "\n";

        f["pack.mcmeta"] = """{"pack":{"description":"MC Server Manager hub","pack_format":48,"supported_formats":[48,999],"min_format":48,"max_format":999}}""";
        f["data/minecraft/tags/function/load.json"] = """{"values":["mcsm:load"]}""";
        f["data/minecraft/tags/function/tick.json"] = """{"values":["mcsm:tick"]}""";

        Function("load", "forceload add -16 -16 15 15", "scoreboard objectives add mcsm.left minecraft.custom:minecraft.leave_game",
            "schedule function mcsm:setup 3s", "schedule function mcsm:care 1s", "schedule function mcsm:spin_0 4s", "schedule function mcsm:hum 4s");
        // Built once, so anything the owner changes later stays.
        Function("setup", "execute unless data storage mcsm:hub built run function mcsm:build", "function mcsm:portals");
        var build = new List<string> { $"fill -16 {FloorY - 1} -16 15 {FloorY - 1} 15 minecraft:smooth_stone", $"fill -3 {FloorY - 1} -3 3 {FloorY - 1} 3 minecraft:polished_andesite" };
        for (int i = 0; i < Spots; i++)
        {
            var (x, z) = At(i);
            int bx = (int)Math.Floor(x), bz = (int)Math.Floor(z);
            build.Add($"fill {bx - 1} {FloorY - 1} {bz - 1} {bx + 1} {FloorY - 1} {bz + 1} minecraft:chiseled_stone_bricks");
            build.Add($"setblock {bx} {FloorY - 1} {bz} minecraft:sea_lantern");
        }
        build.Add($"setworldspawn 0 {FloorY} 0");
        build.Add("data modify storage mcsm:hub built set value 1b");
        Function("build", build);
        Function("care", "effect give @a minecraft:resistance infinite 4 true", "effect give @a minecraft:saturation infinite 1 true",
            "time set noon", "weather clear", "schedule function mcsm:care 5s");

        var place = new List<string> { "kill @e[tag=mcsm]" };
        foreach (var p in portals)
        {
            var (x, z) = At(p.Spot);
            var a = Angles[p.Spot] * Math.PI / 180;
            var s = p.Spot;
            place.Add($"summon minecraft:item_display {N(x)} {N(FloorY + 1.8)} {N(z)} {{Tags:[\"mcsm\",\"mcsm.p{s}\"],{Display(3, Angles[s])},Glowing:1b,glow_color_override:{p.Colour & 0xFFFFFF},item:{{id:\"minecraft:{Pane(p.Colour)}\",count:1,components:{{\"minecraft:custom_model_data\":{{strings:[\"open_{s}\"]}}}}}}}}");
            place.Add($"summon minecraft:text_display {N(x)} {N(FloorY + 3.6)} {N(z)} {{Tags:[\"mcsm\",\"mcsm.t{s}\"],{Display(3, Angles[s])},background:0,line_width:1000,text:{{translate:\"mcsm.title.{s}\",fallback:{Quote(p.Title)}}}}}");
            place.Add($"summon minecraft:text_display {N(x + 3.3 * Math.Cos(a) - .6 * Math.Sin(a))} {N(FloorY + 1.2)} {N(z + 3.3 * Math.Sin(a) + .6 * Math.Cos(a))} {{Tags:[\"mcsm\",\"mcsm.i{s}\"],{Display(1)},line_width:120,text:{{text:{Quote(p.Title)}}}}}");
        }
        Function("portals", place);

        // Someone coming back starts at spawn again, or they would stand in the portal they left by.
        var tick = new List<string>
        {
            "execute as @a[scores={mcsm.left=1..}] run function mcsm:arrive",
            "execute as @a[tag=!mcsm.seen] run function mcsm:arrive",
            "execute as @a[tag=mcsm.in] at @s unless entity @e[type=minecraft:item_display,tag=mcsm,distance=..3] run tag @s remove mcsm.in",
        };
        foreach (var p in portals)
        {
            var (x, z) = At(p.Spot);
            tick.Add($"execute as @a[tag=!mcsm.in,x={N(x)},y={FloorY},z={N(z)},distance=..1.4] run function mcsm:enter_{p.Spot}");
            Function($"enter_{p.Spot}", "tag @s add mcsm.in", "execute at @s run playsound minecraft:block.portal.trigger ambient @s ~ ~ ~ 0.4 1.4", Report("portal", p.Spot));
        }
        Function("tick", tick);
        Effects(portals, Function);
        Function("arrive", $"tp @s 0.5 {FloorY} 0.5 180 0", "tag @s add mcsm.seen", "scoreboard players reset @s mcsm.left");
        return f;
    }

    const int Turns = 8;

    /// <summary>Sparks in the portal's two colours, turning round its oval like the swirl, and a quiet hum.</summary>
    static void Effects(IReadOnlyList<Portal> portals, Action<string, IEnumerable<string>> function)
    {
        static string Rgb(uint c) => $"[{N((c >> 16 & 255) / 255.0)},{N((c >> 8 & 255) / 255.0)},{N((c & 255) / 255.0)}]";
        static string Lit(int spot) => $"execute if entity @e[type=minecraft:item_display,tag=mcsm.p{spot},tag=!mcsm.dark] run ";
        for (int turn = 0; turn < Turns; turn++)
        {
            var lines = new List<string> { $"schedule function mcsm:spin_{(turn + 1) % Turns} 2t" };
            foreach (var p in portals)
            {
                var (x, z) = At(p.Spot);
                var a = Angles[p.Spot] * Math.PI / 180;
                for (int arm = 0; arm < 3; arm++)
                {
                    var t = (arm * 120 + turn * 120.0 / Turns) * Math.PI / 180;
                    var side = 1.35 * Math.Cos(t);
                    var (from, to) = arm == 1 ? (p.Colour2, p.Colour) : (p.Colour, p.Colour2);
                    lines.Add($"{Lit(p.Spot)}particle minecraft:dust_color_transition{{from_color:{Rgb(from)},to_color:{Rgb(to)},scale:1.1}} {N(x + side * Math.Cos(a))} {N(FloorY + 1.8 + 1.75 * Math.Sin(t))} {N(z + side * Math.Sin(a))} 0.08 0.08 0.08 0 3");
                }
            }
            function($"spin_{turn}", lines);
        }
        function("hum", [.. portals.Select(p => At(p.Spot) is var (x, z) ? $"{Lit(p.Spot)}playsound minecraft:block.portal.ambient ambient @a {N(x)} {N(FloorY + 1.8)} {N(z)} 0.3 {N(.9 + .05 * p.Spot)}" : ""), "schedule function mcsm:hum 4s"]);
    }

    /// <summary>The resource pack: the swirls, and the titles as letters of the game's font. Without it players still see glass and plain text.</summary>
    public static Dictionary<string, byte[]> ResourcePack(IReadOnlyList<Portal> portals, Func<Portal, Pixels> title)
    {
        var f = new Dictionary<string, byte[]>();
        void Json(string path, JsonNode j) => f[path] = Encoding.UTF8.GetBytes(j.ToJsonString());
        static JsonObject Model(string id) => new() { ["type"] = "minecraft:model", ["model"] = id };

        f["pack.mcmeta"] = """{"pack":{"description":"Hub portals","pack_format":46,"supported_formats":[46,999],"min_format":46,"max_format":999}}"""u8.ToArray();
        var panes = new Dictionary<string, List<(string When, string Model)>>();
        var glyphs = new JsonArray();
        var lang = new JsonObject();
        foreach (var p in portals.OrderBy(p => p.Spot))
        {
            foreach (var look in Enum.GetValues<PortalLook>())
            {
                var id = $"{look.ToString().ToLowerInvariant()}_{p.Spot}";
                f[$"assets/mcsm/textures/item/{id}.png"] = HubArt.Strip(p.Colour, p.Colour2, look).Png();
                if (look == PortalLook.Open) Json($"assets/mcsm/textures/item/{id}.png.mcmeta", new JsonObject { ["animation"] = new JsonObject { ["frametime"] = 2 } });
                Json($"assets/mcsm/models/item/{id}.json", new JsonObject { ["parent"] = "minecraft:item/generated", ["textures"] = new JsonObject { ["layer0"] = $"mcsm:item/{id}" } });
                panes.TryAdd(Pane(p.Colour), []);
                panes[Pane(p.Colour)].Add((id, $"mcsm:item/{id}"));
            }
            var picture = title(p);
            f[$"assets/mcsm/textures/font/title_{p.Spot}.png"] = picture.Png();
            var height = Math.Min(24, picture.H);
            var letter = ((char)(0xE000 + p.Spot)).ToString();
            glyphs.Add((JsonNode)new JsonObject { ["type"] = "bitmap", ["file"] = $"mcsm:font/title_{p.Spot}.png", ["height"] = height, ["ascent"] = height - 3, ["chars"] = new JsonArray((JsonNode)JsonValue.Create(letter)!) });
            lang[$"mcsm.title.{p.Spot}"] = letter;
        }
        foreach (var (pane, cases) in panes)
            Json($"assets/minecraft/items/{pane}.json", new JsonObject
            {
                ["model"] = new JsonObject
                {
                    ["type"] = "minecraft:select", ["property"] = "minecraft:custom_model_data",
                    ["cases"] = new JsonArray(cases.Select(c => (JsonNode)new JsonObject { ["when"] = c.When, ["model"] = Model(c.Model) }).ToArray()),
                    ["fallback"] = Model($"minecraft:item/{pane}"),
                },
            });
        Json("assets/minecraft/font/default.json", new JsonObject { ["providers"] = glyphs });
        Json("assets/minecraft/lang/en_us.json", lang);
        return f;
    }

    static byte[] Zip(Dictionary<string, byte[]> files)
    {
        using var o = new MemoryStream();
        using (var zip = new ZipArchive(o, ZipArchiveMode.Create, true))
            foreach (var (name, data) in files.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                var entry = zip.CreateEntry(name);
                entry.LastWriteTime = new DateTime(2000, 1, 1); // same layout, same file, same checksum
                using var s = entry.Open();
                s.Write(data);
            }
        return o.ToArray();
    }

    /// <summary>
    /// Writes the portals into the hub's world and packs the pictures. A running hub takes the portals on /reload;
    /// a changed pack needs a restart. Returns true when the pack changed.
    /// </summary>
    public static bool Write(ServerEntry hub, IReadOnlyList<Portal> portals, Func<Portal, Pixels> title, string address, HubExtras? extras = null)
    {
        var data = Path.Combine(Content.WorldDir(hub), "datapacks", "mcsmhub");
        if (Directory.Exists(data)) Directory.Delete(data, true); // ours alone, so old portals leave no functions behind
        var files = Datapack(portals);
        if (extras != null) AddExtras(files, portals, extras);
        foreach (var (name, text) in files)
        {
            var path = Path.Combine(data, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        var zip = Zip(ResourcePack(portals, title));
        var sha1 = Convert.ToHexStringLower(SHA1.HashData(zip));
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Path.Combine(Folder, "pack.zip"), zip);
        var file = Path.Combine(hub.Folder, "server.properties");
        var before = PropertiesFile.Load(file).LastOrDefault(p => p.Key == "resource-pack").Value;
        var url = address == "" ? "" : $"http://{address}:{DoorRules.Port}/mcsm/{sha1}.zip";
        PropertiesFile.Save(file, new Dictionary<string, string> { ["resource-pack"] = url, ["resource-pack-sha1"] = address == "" ? "" : sha1 });
        return (before ?? "") != url;
    }

    // ---------------- setup helper ----------------

    /// <summary>
    /// A .mrpack of a Fabric or NeoForge server's mods, as links to Modrinth and not copies, so a friend can get the same ones.
    /// Returns the names of mods Modrinth doesn't have.
    /// </summary>
    public static async Task<List<string>> ModPack(ServerEntry e, string dest)
    {
        var jars = Directory.Exists(Content.ModsDir(e)) ? Directory.GetFiles(Content.ModsDir(e), "*.jar") : [];
        var hashes = jars.ToDictionary(j => j, Modrinth.Sha1);
        var known = hashes.Count == 0 ? [] : await Modrinth.ByHashes(hashes.Values.Distinct());
        var missing = new List<string>();
        var files = new JsonArray();
        foreach (var (jar, sha1) in hashes)
        {
            if (!known.TryGetValue(sha1, out var v) || v.Files.FirstOrDefault(x => x.Sha1 == sha1) is not { } file) { missing.Add(Path.GetFileName(jar)); continue; }
            using var s = File.OpenRead(jar);
            files.Add((JsonNode)new JsonObject
            {
                ["path"] = $"mods/{Modrinth.SafeName(file.Filename)}",
                ["hashes"] = new JsonObject { ["sha1"] = sha1, ["sha512"] = Convert.ToHexStringLower(SHA512.HashData(s)) },
                ["downloads"] = new JsonArray((JsonNode)JsonValue.Create(file.Url)!),
                ["fileSize"] = new FileInfo(jar).Length,
            });
        }
        var index = new JsonObject
        {
            ["formatVersion"] = 1, ["game"] = "minecraft", ["versionId"] = "1", ["name"] = e.Name, ["files"] = files,
            ["dependencies"] = new JsonObject { ["minecraft"] = e.McVersion, [e.Type == ServerType.Fabric ? "fabric-loader" : "neoforge"] = e.LoaderVersion },
        };
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Delete(dest);
        using var zip = ZipFile.Open(dest, ZipArchiveMode.Create);
        using var w = new StreamWriter(zip.CreateEntry("modrinth.index.json").Open());
        w.Write(index.ToJsonString());
        return missing;
    }
}
