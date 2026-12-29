using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;

namespace ServerManager.Core;

/// <summary>Draws items the way they look in a slot: blocks in 3D, everything else flat. Works for mods whose .jar is given to the assets.</summary>
public sealed class ItemPictures(Blocks blocks)
{
    readonly record struct Part(string Model, uint[] Tints, Vector3 Move);

    /// <summary>The name players see, like "Diamond Sword".</summary>
    public string Name(string id) => NameOf(blocks.Assets, id);

    public static string NameOf(GameAssets? assets, string id)
    {
        var (n, p) = GameAssets.Split(id);
        var lang = assets?.Json("lang", n + ":en_us");
        return lang?[$"item.{n}.{p.Replace('/', '.')}"]?.ToString() ?? lang?[$"block.{n}.{p.Replace('/', '.')}"]?.ToString() ?? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(p.Replace('_', ' ').Replace('/', ' '));
    }

    /// <summary>The picture, or null for the few items the game draws in code this app doesn't have, like banners. Flat ones come in the size of their texture.</summary>
    public (uint[] Pixels, int W, int H)? Draw(string id, int size)
    {
        var (n, p) = GameAssets.Split(id);
        var parts = new List<Part>();
        if (blocks.Assets.Json("items", id)?["model"] is JsonObject m) Collect(m, parts);
        else parts.Add(new($"{n}:item/{p}", p.StartsWith("leather_") ? [0xA06540] : p.EndsWith("potion") ? [0x385DC6] : [VoxScene.Plant(p)], default));

        if (parts.Any(q => blocks.HasShape(q.Model)))
        {
            var quads = parts.SelectMany(q => VoxScene.ModelQuads(blocks, q.Model, q.Move, q.Tints.Length > 0 ? Rgb(q.Tints[0]) : null)).ToList();
            return Some(VoxScene.Fit(quads, size));
        }
        var layers = parts.SelectMany(q => blocks.Layers(q.Model).Select((t, i) => (Tex: t, Tint: i < q.Tints.Length ? Rgb(q.Tints[i]) : Vector3.One))).ToList();
        if (layers.Count > 0) return Flat(layers);

        if (p is "chest" or "trapped_chest" or "ender_chest") return Some(VoxScene.Icon(blocks, p, size));
        if (p.EndsWith("shulker_box") && blocks.Assets.Texture("entity/shulker/shulker" + (p == "shulker_box" ? "" : "_" + p[..^12])) is { } box)
            return Some(VoxScene.Fit(Creatures.Quads(Creatures.Shulker, box, new Pose(new(.5f, 0, .5f))), size));
        if (p == "shield" && blocks.Assets.Texture("entity/shield/shield_base_nopattern", "entity/shield_base_nopattern") is { } plate) return Some(VoxScene.Fit(Creatures.Quads(Creatures.Shield, plate, new Pose(new(.5f, 0, .5f), .3f, .8f)), size));
        if (p == "player_head" && blocks.Assets.Texture("entity/player/wide/steve") is { } steve) return Some(VoxScene.Fit(Creatures.Quads(Creatures.Wide[..2], steve, new Pose(new(.5f, -1.05f, .5f), 0, .9f)), size));
        return null;

        static (uint[], int, int)? Some(Baked b) => b.Pixels.Any(q => q != 0) ? (b.Pixels, b.W, b.H) : null;
    }

    static Vector3 Rgb(uint c) => new((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f);

    /// <summary>An item can look different while used, trimmed or on some days. This takes how it looks lying in a slot.</summary>
    static void Collect(JsonNode? node, List<Part> parts, int depth = 0)
    {
        if (node is not JsonObject m || depth > 12) return;
        switch (GameAssets.Split(m["type"]?.ToString() ?? "").Path)
        {
            case "model":
                var tints = (m["tints"] as JsonArray ?? []).OfType<JsonObject>().Select(t => t["type"]?.ToString() == "minecraft:grass" ? 0x7CBD6Bu : Color(t["value"] ?? t["default"])).ToArray();
                var move = m["transformation"]?["translation"] is JsonArray { Count: 3 } a ? new Vector3((float)a[0]!, (float)a[1]!, (float)a[2]!) : default;
                parts.Add(new(m["model"]!.ToString(), tints, move));
                break;
            case "composite": foreach (var q in m["models"] as JsonArray ?? []) Collect(q, parts, depth + 1); break;
            case "condition": Collect(m["on_false"], parts, depth + 1); break;
            case "select": Collect(
                // A trident is flat in a slot and 3D in the hand.
                (m["cases"] as JsonArray)?.FirstOrDefault(c => (c?["when"] is JsonArray w ? w.Select(x => x?.ToString()) : [c?["when"]?.ToString()]).Contains("gui"))?["model"] ??
                m["fallback"] ?? (m["cases"] as JsonArray)?.FirstOrDefault()?["model"], parts, depth + 1); break;
            case "range_dispatch": Collect(m["fallback"] ?? (m["entries"] as JsonArray)?.FirstOrDefault()?["model"], parts, depth + 1); break;
        }
    }

    static uint Color(JsonNode? c) => c switch
    {
        JsonArray { Count: >= 3 } a => (uint)((float)a[0]! * 255) << 16 | (uint)((float)a[1]! * 255) << 8 | (uint)((float)a[2]! * 255),
        JsonValue v when v.TryGetValue(out long n) => unchecked((uint)n),
        _ => 0xFFFFFF,
    };

    static (uint[], int, int) Flat(List<(Tex Tex, Vector3 Tint)> layers)
    {
        int w = layers.Max(l => l.Tex.W), h = layers.Max(l => l.Tex.H);
        var o = new uint[w * h];
        for (int i = 0; i < o.Length; i++)
        {
            Vector3 c = default;
            float a = 0;
            foreach (var (t, tint) in layers)
            {
                var q = (i / w * t.H / h * t.W + i % w * t.W / w) * 4;
                var s = t.Rgba[q + 3] / 255f;
                c = c * (1 - s) + new Vector3(t.Rgba[q], t.Rgba[q + 1], t.Rgba[q + 2]) * tint * s;
                a = a * (1 - s) + s;
            }
            o[i] = Vox.Pack(c, a);
        }
        return (o, w, h);
    }
}
