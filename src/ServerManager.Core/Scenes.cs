using System.Numerics;

namespace ServerManager.Core;

/// <summary>Something that moves by itself: what it is, how it stands right now, and the size of the picture it needs.</summary>
public record Mover(Limb[] Model, Tex? Tex, Pose Pose, int W, int H, float Up);

/// <summary>A snowflake, spark or bubble: which picture, where, how big, how solid, and its colour (null keeps the picture's own).</summary>
public readonly record struct Mote(string Tex, double X, double Y, int Size, double Alpha, uint? Color = null);

/// <summary>One page's land. H is its height in pixels, Y where its far edge is in a window 800 high.</summary>
public sealed record Land(int H, int Y, Air Air, Action<Stage> Build)
{
    public Func<Stage, IReadOnlyList<string>, List<Func<double, Mover>>>? Movers { get; init; }
    /// <summary>Time, width, height, and the window's top edge counted from the top of the land.</summary>
    public Func<Stage, double, double, double, double, IEnumerable<Mote>>? Motes { get; init; }
}

/// <summary>The country behind a page, up to the horizon. Sky colours run from the top down.</summary>
public sealed record Far(int Y, Air Air, uint[] Sky, Vector3 Haze, float Near, float Away, Action<Stage> Build) { public bool Clouds, Rays; }

/// <summary>Where a scene gets built. Places are [screen x in a 1280 wide window, row], and a wider window spreads them out. Row 0 is the far edge of the land, 14 the bottom of the window.</summary>
public sealed class Stage(VoxScene scene, double width)
{
    public VoxScene S => scene;
    public double Width => width;
    /// <summary>How much further apart things stand than in the design.</summary>
    public double Wide { get; } = Math.Max(1, width / 1280);
    /// <summary>A player's skin, and whether its arms are the slim kind.</summary>
    public Func<string, (Tex? Tex, bool Slim)> Skin { get; init; } = _ => (null, false);

    public double Sx(double x) => (x - 640) * Wide;
    static int Round(double v) => (int)Math.Floor(v + .5);

    public (int X, int Z) At(double sx, int d) { var c = Round(Sx(sx) / 16); if (((c + d) & 1) != 0) c++; return ((c + d) / 2, (d - c) / 2); }
    public (double X, double Z) World(double sx, double d) { var c = Sx(sx) / 16; return ((c + d) / 2, (d - c) / 2); }

    int Columns(double shrink = 1) => (int)Math.Ceiling(Math.Max(width, 1280) / 32 / shrink) + 4;

    /// <summary>Lays the land. Height, surface and filling go by column and row, with columns as in the design. No height leaves a gap.</summary>
    public void Land(Func<double, int, int?> height, Func<double, int, int, string> top, Func<double, int, int, string> fill, int deep = 3)
    {
        var n = Columns();
        for (int d = -14; d <= 16; d++)
            for (int k = -n; k <= n; k++)
            {
                var c = k / Wide;
                if (((k + d) & 1) != 0 || height(c, d) is not { } y) continue;
                int x = (k + d) / 2, z = (d - k) / 2;
                for (int j = y; j > y - deep; j--) S.Set(x, j - 1, z, j == y ? top(c, d, y) : fill(c, d, j));
            }
    }

    /// <summary>The far country. Only the blocks that can be seen are placed.</summary>
    public void Country(Func<int, int, int?> height, Func<int, int, int, string> top, Func<int, int, int, string> fill, int from = -64)
    {
        var n = Columns(.5);
        for (int d = from; d <= 6; d++)
            for (int c = -n; c <= n; c++)
            {
                if (((c + d) & 1) != 0 || height(c, d) is not { } y) continue;
                int lo = Math.Min(y, Math.Min(height(c + 1, d + 1) ?? y, height(c - 1, d + 1) ?? y)) - 1, x = (c + d) / 2, z = (d - c) / 2;
                for (int j = y; j >= lo; j--) S.Set(x, j - 1, z, j == y ? top(c, d, y) : fill(c, d, j));
            }
    }

    public static int Edge(double c, double k, int seed) => Round((Vox.Noise(c / 5, 0, seed) - .5) * k);
    public static int Hill(int c, int d, int seed, double n, double w = 14) => Round(Math.Max(0, Vox.Noise(c / w, d / w, seed) * 1.5 - .45) * n * Math.Clamp((-d - 6) / 24.0, 0, 1));

    /// <summary>Nothing stands in thin air: walks forward to the first row that has land.</summary>
    public void Spot(double sx, int d, Action<int, int, int> f)
    {
        for (int e = d; e < d + 14; e++)
        {
            var (x, z) = At(sx, e);
            int y = 14;
            while (y > -6 && S.Get(x, y - 1, z) == null) y--;
            if (y > -4) { f(x, y, z); return; }
        }
    }

    /// <summary>Scatters n things over blocks that fit.</summary>
    public void Strew(int n, int seed, double x0, double x1, int d0, int d1, Func<string, bool> on, Action<int, int, int, int> f)
    {
        for (int i = 0; i < (int)(n * Wide); i++)
            Spot(x0 + Vox.Hash(i, 1, seed) * (x1 - x0), (int)Math.Floor(d0 + Vox.Hash(i, 2, seed) * (d1 - d0 + 1)), (x, y, z) => { if (S.Get(x, y - 1, z) is { } b && on(b) && S.Get(x, y, z) == null) f(x, y, z, i); });
    }

    /// <summary>The same for the far country.</summary>
    public void Scatter(int n, int seed, Func<string, bool> on, Action<int, int, int, int> f, int d0 = -60, int d1 = -6)
    {
        for (int i = 0; i < (int)(n * Wide); i++)
        {
            var (x, z) = At((Vox.Hash(i, 1, seed) * 160 - 80) * 16 + 640, Round(d0 + Vox.Hash(i, 2, seed) * (d1 - d0)));
            int y = 40;
            while (y > -6 && S.Get(x, y - 1, z) == null) y--;
            if (y > -5 && S.Get(x, y - 1, z) is { } b && on(b)) f(x, y, z, i);
        }
    }
}

/// <summary>What stands on each page, in the order of the tabs. The places come from the approved design.</summary>
public static class Scenes
{
    const float F = MathF.PI / 4;
    const string Snow = "snow_block";
    static readonly Air Day = new();

    public static readonly Land[] Lands =
    [
        new(440, 676, Day, Today) { Movers = Folk, Motes = (s, t, w, h, top) => Drift(s, 90, 1, (i, r) =>
            { var p = Frac(t / (11 + r(1) * 7) + r(2)); return new("generic_" + i % 3, r(3) * (w + 60) + Math.Sin(t * .7 + i) * 14 - p * 40, top + p * (h - top), r(4) > .6 ? 2 : 1, Fade(p, 5, 5), 0xA9C7DE); }).Concat(Smoke(s.Sx(1062) + w / 2, 84, t)) },
        new(140, 694, new(0, .05f, 1), Deep) { Motes = (s, t, w, h, _) => Drift(s, 20, 2, (i, r) =>
            { var p = Frac(t / (4 + r(1) * 3) + r(2)); return new("sculk_charge_" + (int)(p * 6.99), r(3) * w, 100 - p * 90 + Math.Sin(t + i) * 4, 1, Fade(p, 4, 3)); }) },
        new(290, 686, new(0, .1f, 1), Nether) { Motes = (s, t, w, h, _) => Drift(s, 26, 3, (i, r) =>
            { var p = Frac(t / (5 + r(1) * 5) + r(2)); var hot = r(5) > .7; return new(hot ? "lava" : "generic_1", r(3) * w + Math.Sin(t + i) * 10, 270 - p * 480, 1, Fade(p, 9, 2), hot ? null : 0xFF8A3C); }) },
        new(330, 690, Day, Cherry) { Movers = (s, _) => [Bee(s, 420, 3, 1.3, 90, 11, 0), Bee(s, 760, 3, 1.6, 120, 14, .4), Bee(s, 1090, 3, 1.2, 80, 10, .7), Bee(s, 200, 4, 1.4, 60, 9, .2)], Motes = (s, t, w, h, top) => Drift(s, 44, 4, (i, r) =>
            { var p = Frac(t / (12 + r(1) * 8) + r(2)); return new("cherry_" + i % 12, r(3) * (w + 20) - 20 + Math.Sin(t + i) * 22 + p * 40, top + p * (h - top), 2, Fade(p, 6, 6)); }) },
        new(330, 686, Day, Plains) { Movers = (s, _) => [Cow(s, 420, 3, .3f, 0), Cow(s, 520, 4, 1.4f, 1), Cow(s, 1010, 3, .6f, 2)] },
        new(440, 684, new(0, 0, 1, true), End) { Motes = (s, t, w, h, _) => Drift(s, 22, 6, (i, r) =>
            { var p = Frac(t / (4 + r(1) * 3) + r(2)); return new("glitter_" + (int)((1 - p) * 7.9), i < 9 ? w / 2 + s.Sx(90) - 50 + r(3) * 110 : r(3) * w, i < 9 ? 40 + r(4) * 330 : 440 - p * 110, 1, Fade(p, 5, 3), i % 2 != 0 ? 0x8E3FBFu : 0xC77BE8u); }) },
        new(250, 686, new(0, .04f, 1), Trial) { Motes = (s, t, w, h, _) => Drift(s, 24, 9, (i, r) =>
            { var p = Frac(t / (2 + r(1) * 2) + r(2)); return new("flame", s.Sx(i % 2 != 0 ? 420 : 1090) + w / 2 - 14 + r(3) * 28, 150 - p * 46, 1, Fade(p, 5, 2)); }) },
        new(140, 692, Day, Redstone) { Motes = (s, t, w, h, _) => Enumerable.Range(0, 3).Select(i =>
            { var p = Frac(t / 1.8 + i / 3.0); return new Mote("note", 42 + i * 6, 44 - p * 34, 1, Math.Min(1, Math.Min(p * 12, (1 - p) * 1.6)), new uint[] { 0xD93AD0, 0x3ACB55, 0xE8A21C }[i]); }) },
        new(310, 694, new(14, Tint: new(.6f, .84f, .93f)), Ocean) { Movers = (s, _) => Fishes(s), Motes = (s, t, w, h, top) => Drift(s, 30, 7, (i, r) =>
            { var p = Frac(t / (7 + r(1) * 7) + r(2)); return new("bubble", (i < 10 ? w / 2 - 40 + r(3) * 80 : r(3) * w) + Math.Sin(t * 2 + i) * 4, 290 - p * (290 - top), i % 3 != 0 ? 1 : 2, Fade(p, 9, 4)); }) },
        new(260, 694, Day, Badlands) { Motes = (s, t, w, h, _) => Drift(s, 16, 8, (i, r) =>
            { var p = Frac(t / (5 + r(1) * 5) + r(2)); return new("generic_" + i % 4, -20 + Frac(r(3) + p) * (w + 40), 120 + r(4) * 110 + Math.Sin(t + i) * 6, 1, Fade(p, 5, 5) * .8, 0xD98A4A); }) },
    ];

    static double Frac(double v) => v - Math.Floor(v);
    static double Fade(double p, double start, double end) => Math.Min(1, Math.Min(p * start, (1 - p) * end));
    static IEnumerable<Mote> Drift(Stage s, int n, int seed, Func<int, Func<int, double>, Mote> f) => Enumerable.Range(0, (int)(n * s.Wide)).Select(i => f(i, k => Vox.Hash(i, k, seed)));
    static IEnumerable<Mote> Smoke(double x, double y, double t) => Enumerable.Range(0, 7).Select(i =>
        { var p = Frac(t / 4.2 + i / 7.0); return new Mote("big_smoke_" + Math.Min(11, (int)(p * 12)), x + Math.Sin(i * 2 + p * 3) * 6 + p * 16, y - p * 80, 1, Math.Min(1, Math.Min(p * 8, 1 - p)) * .55); });

    // ---- the land of each page

    static void Today(Stage g)
    {
        var s = g.S;
        g.Land((c, d) => d < 1 + Stage.Edge(c, 4, 3) - (c > 6 ? 9 : 0) ? null : c > 30 && d < 1 ? 1 : 0,
            (c, d, _) => c > -19 && c < -7 && d > 2 + Math.Abs(c + 13) / 3 && d < 9 - Math.Abs(c + 13) / 4 ? "ice" : Snow, (_, _, _) => "dirt");
        // The cabin
        var (X, Z) = g.At(1010, -7);
        const int w = 6, dz = 5;
        for (int x = -1; x <= w; x++) for (int z = -1; z <= dz + 1; z++) { s.Set(X + x, -1, Z + z, Snow); s.Remove(X + x, 0, Z + z); }
        for (int y = 0; y < 3; y++)
            for (int x = 0; x < w; x++)
                for (int z = 0; z < dz; z++)
                {
                    bool cx = x is 0 or w - 1, cz = z is 0 or dz - 1;
                    if (cx || cz) s.Set(X + x, y, Z + z, cx && cz ? "spruce_log" : y == 0 ? "cobblestone" : "spruce_planks");
                }
        for (int i = 0; i <= 2; i++)
            for (int x = -1; x <= w; x++)
            {
                s.Set(X + x, 2 + i, Z + dz - i, "spruce_stairs[facing=north]");
                s.Set(X + x, 2 + i, Z - 1 + i, "spruce_stairs[facing=south]");
                if (x is 0 or w - 1) for (int z = i; z < dz - i; z++) s.Set(X + x, 2 + i, Z + z, "spruce_planks");
            }
        for (int x = -1; x <= w; x++) s.Set(X + x, 5, Z + 2, "spruce_slab");
        foreach (var x in new[] { 1, 4 }) { s.Set(X + x, 1, Z + dz - 1, "glass_pane"); s.Set(X + x, 1, Z + dz - 2, "shroomlight"); }
        s.Set(X + w - 1, 1, Z + 2, "glass_pane");
        s.Set(X + w - 2, 1, Z + 2, "shroomlight");
        s.Set(X + 2, 0, Z + dz - 1, "spruce_door[facing=north,half=lower]");
        s.Set(X + 2, 1, Z + dz - 1, "spruce_door[facing=north,half=upper]");
        for (int y = 3; y < 6; y++) s.Set(X + 4, y, Z + 1, y == 5 ? "mossy_cobblestone" : "cobblestone");
        s.Set(X + 4, 6, Z + 1, "campfire");
        s.Set(X + 4, 0, Z + dz, "lantern");
        s.Set(X + w, 0, Z + 1, "spruce_log[axis=x]");
        s.Set(X + w, 0, Z + 2, "spruce_log[axis=x]");
        s.Set(X + w, 1, Z + 1, "spruce_log[axis=x]");
        foreach (var (sx, d, h) in new[] { (1180, -6, 8), (1240, -1, 7), (850, -6, 7), (780, -2, 5), (1100, -8, 8) })
            g.Spot(sx, d, (x, y, z) => { s.Spruce(x, y, z, h); s.Snow(x - 2, x + 2, z - 2, z + 2); });
        g.Spot(1175, 3, (x, y, z) => s.Set(x, y, z, "chest"));
        g.Strew(9, 4, 40, 1260, 3, 7, b => b == Snow, (x, y, z, i) => s.Set(x, y, z, i % 3 != 0 ? "fern" : "short_grass"));
        var a = s.Blocks.Assets;
        g.Spot(600, 2, (x, y, z) => { s.Stand(Creatures.Golem, a.Texture("entity/snow_golem/snow_golem", "entity/snow_golem"), new(new(x + .5f, y, z + .5f), F - .5f, .9f)); s.PumpkinHead(x, y + 1.02f, z); });
        g.Spot(320, 3, (x, y, z) => s.Stand(Creatures.Fox, a.Texture("entity/fox/fox_snow", "entity/fox/snow_fox"), new(new(x + .5f, y, z + .5f), F + .9f, .95f)));
    }

    static void Deep(Stage g)
    {
        var s = g.S;
        g.Land((c, d) => d < 1 + Stage.Edge(c, 4, 5) ? null : Vox.Noise(c / 7, d / 6.0, 9) > .68 && d < 5 ? 1 : 0,
            (c, d, _) => Vox.Noise(c / 4, d / 4.0, 2) > .47 ? "sculk" : Vox.Hash(c, d) > .5 ? "deepslate_tiles" : Vox.Hash(c, d, 2) > .5 ? "cracked_deepslate_tiles" : "deepslate_bricks", (_, _, _) => "deepslate");
        foreach (var (sx, d) in new[] { (60, 2), (420, 2), (676, 3), (1010, 2), (1230, 2) }) g.Spot(sx, d, (x, y, z) => { s.Set(x, y, z, "deepslate_bricks"); s.Set(x, y + 1, z, "soul_lantern"); });
        foreach (var (sx, d) in new[] { (150, 3), (560, 3), (905, 2), (1150, 4) }) g.Spot(sx, d, (x, y, z) => s.Set(x, y, z, "sculk_shrieker[can_summon=true]"));
        foreach (var (sx, d) in new[] { (270, 2), (780, 3), (1080, 3) }) g.Spot(sx, d, (x, y, z) => s.Set(x, y, z, "sculk_sensor[sculk_sensor_phase=active]"));
        foreach (var (sx, d) in new[] { (340, 3), (850, 4) }) g.Spot(sx, d, (x, y, z) => { s.Set(x, y - 1, z, "soul_sand"); s.Set(x, y, z, "soul_fire"); });
        foreach (var (sx, d) in new[] { (210, 4), (640, 4), (970, 3) }) g.Spot(sx, d, (x, y, z) => s.Set(x, y - 1, z, "sculk_catalyst"));
    }

    static void Nether(Stage g)
    {
        var s = g.S;
        static bool Lake(double c, int d) => Math.Pow((c - 4) / 15, 2) + Math.Pow((d - 7) / 6.0, 2) < 1 || Math.Pow((c + 33) / 7, 2) + Math.Pow((d - 6) / 4.0, 2) < 1;
        g.Land((c, d) => Lake(c, d) ? 0 : d < Stage.Edge(c, 6, 8) ? null : Vox.Noise(c / 6, d / 5.0, 4) > .62 && d < 5 ? 1 : 0,
            (c, d, _) => Lake(c, d) ? "lava" : Vox.Hash(c, d, 3) > .93 ? "magma_block" : Vox.Noise(c / 9, d / 5.0, 6) > .4 ? "crimson_nylium" : "netherrack", (_, _, _) => "netherrack");
        foreach (var (sx, d) in new[] { (1165, 1), (140, 0), (905, -1) }) g.Spot(sx, d, (x, y, z) => Shroom(s, x, y, z, 3, 2));
        g.Strew(26, 6, 10, 1270, 0, 5, b => b.EndsWith("nylium"), (x, y, z, i) => s.Set(x, y, z, i % 3 != 0 ? "crimson_roots" : "crimson_fungus"));
        foreach (var (sx, d) in new[] { (330, 2), (500, 0), (820, 3), (1020, 2), (1090, 4) })
            g.Spot(sx, d, (x, y, z) => { if (s.Get(x, y - 1, z) != "lava" && s.Get(x, y, z) == null) { s.Set(x, y - 1, z, "netherrack"); s.Set(x, y, z, "fire"); } });
        foreach (var (sx, d, h) in new[] { (590, -1, 2), (625, -2, 3), (660, -1, 1) }) g.Spot(sx, d, (x, y, z) => { for (int i = 0; i < h; i++) s.Set(x, y + i, z, "basalt"); });
    }

    /// <summary>A crimson fungus: a ring of wart blocks around the stem with a smaller cap on top.</summary>
    static void Shroom(VoxScene s, int x, int y, int z, int h, int layers)
    {
        for (int i = 0; i < h; i++) s.Set(x, y + i, z, "crimson_stem");
        for (int j = 0; j < layers; j++)
            for (int a = -2; a <= 2; a++)
                for (int b = -2; b <= 2; b++)
                {
                    var e = Math.Max(Math.Abs(a), Math.Abs(b));
                    if (j == layers - 1 ? e < 2 : e == 2 && Math.Abs(a) + Math.Abs(b) < 4) s.Set(x + a, y + h - layers + 1 + j, z + b, Vox.Hash(a + x, b + z, j) > .86 ? "shroomlight" : "nether_wart_block");
                }
    }

    static void Cherry(Stage g)
    {
        var s = g.S;
        g.Land((c, d) => d < 1 + Stage.Edge(c, 4, 7) ? null : c < -34 && d < 3 ? 1 : 0, (_, _, _) => "grass_block", (_, _, _) => "dirt");
        g.Spot(88, 1, (x, y, z) => { s.Tree(x, y, z, 4, "cherry_log", "cherry_leaves", 2); s.Set(x, y + 1, z + 1, "bee_nest[honey_level=5]"); });
        g.Spot(250, 0, (x, y, z) => s.Tree(x, y, z, 4, "cherry_log", "cherry_leaves", 5));
        g.Spot(1268, 2, (x, y, z) => s.Tree(x, y, z, 5, "cherry_log", "cherry_leaves", 7));
        string[] small = ["pink_tulip", "short_grass", "azure_bluet", "short_grass", "allium", "oxeye_daisy"], ways = ["north", "east", "south", "west"];
        g.Strew(70, 11, 0, 1280, 1, 7, b => b == "grass_block", (x, y, z, i) => s.Set(x, y, z, i % 3 != 0 ? small[i % 6] : $"pink_petals[facing={ways[i % 4]}]"));
    }

    static void Plains(Stage g)
    {
        var s = g.S;
        static bool River(double c, int d) => Math.Abs(c - 12 - d * .8 - Math.Sin(d)) < 3.4;
        g.Land((c, d) => d < 1 + Stage.Edge(c, 5, 12) + (Math.Abs(c) < 12 ? 1 : 0) ? null : Math.Abs(c) > 33 && d < 5 && !River(c, d) ? 1 : 0, (c, d, _) => River(c, d) ? "water" : "grass_block", (c, d, _) => River(c, d) ? "gravel" : "dirt");
        foreach (var (sx, d, h, seed) in new[] { (80, 0, 5, 2), (1240, 2, 3, 3), (190, 2, 4, 8) }) g.Spot(sx, d, (x, y, z) => s.Tree(x, y, z, h, "oak_log", "oak_leaves", seed));
        string[] small = ["short_grass", "poppy", "short_grass", "dandelion", "cornflower"];
        g.Strew(50, 3, 0, 1280, 1, 7, b => b == "grass_block", (x, y, z, i) => s.Set(x, y, z, small[i % 5]));
        g.Spot(640, 3, (x, y, z) => { s.Set(x, y, z, "hay_block"); s.Set(x + 1, y, z, "hay_block[axis=x]"); });
    }

    static void End(Stage g)
    {
        var s = g.S;
        var a = s.Blocks.Assets;
        g.Land((c, d) => d < Stage.Edge(c, 6, 21) ? null : Vox.Noise(c / 7, d / 5.0, 13) > .66 && d < 4 ? 1 : 0, (_, _, _) => "end_stone", (_, _, _) => "end_stone");
        var (X, Z) = g.At(90, 2);
        for (int y = 0; y < 10; y++) for (int i = 0; i < 9; i++) s.Set(X + i / 3, y, Z + i % 3, Vox.Hash(X + i / 3, y * 7 + i % 3, 4) > .93 ? "crying_obsidian" : "obsidian");
        s.Set(X + 1, 10, Z + 1, "bedrock");
        s.Stand(Creatures.CrystalBase, a.Texture("entity/end_crystal/end_crystal"), new(new(X + 1.5f, 11, Z + 1.5f)) { TexWidth = 64 });
        // A stem with side arms, joined up the way chorus grows
        void Chorus(int sx, int d, int n, params (int X, int Z, int H, int K)[] arms) => g.Spot(sx, d, (x, y, z) =>
        {
            for (int i = 0; i < n; i++) s.Set(x, y + i, z, "chorus_plant");
            s.Set(x, y + n, z, "chorus_flower");
            foreach (var (dx, dz, h, k) in arms) { for (int i = 0; i < k; i++) s.Set(x + dx, y + h + i, z + dz, "chorus_plant"); s.Set(x + dx, y + h + k, z + dz, "chorus_flower"); }
        });
        Chorus(330, 0, 4, (1, 0, 2, 1), (0, 1, 1, 2));
        Chorus(420, 3, 2);
        Chorus(660, 1, 3, (-1, 0, 1, 2), (0, 1, 1, 1));
        Chorus(1050, 2, 2, (1, 0, 1, 1));
        var (P, Q) = g.At(1190, 0);
        for (int y = 0; y < 4; y++) for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) s.Set(P + i, y, Q + j, y == 3 ? "purpur_block" : i == 1 || j == 1 ? y == 1 ? "magenta_stained_glass" : "purpur_block" : "purpur_pillar");
        foreach (var (i, j) in new[] { (0, 2), (2, 0), (2, 2), (0, 0) }) s.Set(P + i, 4, Q + j, "end_rod[facing=up]");
        foreach (var (sx, d) in new[] { (520, 2), (860, 3) }) g.Spot(sx, d, (x, y, z) => { s.Set(x, y, z, "purpur_pillar"); s.Set(x, y + 1, z, "end_rod[facing=up]"); });
        g.Spot(770, 3, (x, y, z) =>
        {
            var at = new Pose(new(x + .5f, y, z + .5f), F - .4f, .9f);
            s.Stand(Creatures.Enderman, a.Texture("entity/enderman/enderman"), at with { Limbs = new() { ["ra"] = (new(-.3f, 0, 0), default), ["la"] = (new(.3f, 0, 0), default) } });
            s.Stand(Creatures.Enderman[..1], a.Texture("entity/enderman/enderman_eyes"), at with { Lift = .02f }, true);
        });
    }

    /// <summary>A trial chamber: tuff and copper, with spawners, a vault and crafters at work.</summary>
    static void Trial(Stage g)
    {
        var s = g.S;
        g.Land((c, d) => d < Stage.Edge(c, 4, 41) ? null : Vox.Noise(c / 6, d / 5.0, 23) > .66 && d < 3 ? 1 : 0,
            (c, d, _) => (d is 3 or 4) && c % 10 == 0 ? "waxed_copper_bulb[lit=true]" : Vox.Hash((int)c, d, 6) > .86 ? "chiseled_tuff_bricks" : Vox.Hash((int)c, d, 7) > .8 ? "polished_tuff" : "tuff_bricks", (_, _, _) => "tuff");
        void Post(int sx, int d, int n, string copper) => g.Spot(sx, d, (x, y, z) =>
        {
            for (int i = 0; i < n; i++) s.Set(x, y + i, z, i % 2 != 0 ? copper : "chiseled_copper");
            s.Set(x, y + n, z, "waxed_copper_bulb[lit=true]");
        });
        g.Spot(110, 0, (x, y, z) =>
        {
            foreach (var a in new[] { -2, 2 }) for (int i = 0; i < 4; i++) s.Set(x + a, y + i, z - a, i % 2 != 0 ? "cut_copper" : "chiseled_copper");
            for (int i = -2; i <= 2; i++) { s.Set(x + i, y + 4, z - i, i != 0 ? "chiseled_copper" : "waxed_copper_bulb[lit=true]"); if (i < 2) s.Set(x + i + 1, y + 4, z - i, "cut_copper"); }
        });
        Post(300, 1, 2, "cut_copper"); Post(980, 1, 2, "weathered_copper"); Post(1240, 0, 3, "oxidized_cut_copper"); Post(690, 0, 1, "oxidized_copper");
        foreach (var sx in new[] { 420, 1090 }) g.Spot(sx, 2, (x, y, z) => s.Set(x, y, z, "trial_spawner[trial_spawner_state=active]"));
        g.Spot(560, 1, (x, y, z) => { s.Set(x, y, z, "crafter[orientation=south_up,crafting=true]"); s.Set(x + 1, y, z, "crafter[orientation=south_up]"); s.Set(x, y + 1, z, "hopper"); });
        g.Spot(850, 2, (x, y, z) => s.Set(x, y, z, "vault[facing=south,vault_state=active]"));
        g.Spot(780, 2, (x, y, z) => s.Set(x, y, z, "heavy_core"));
        g.Spot(1160, 2, (x, y, z) => s.Set(x, y, z, "chest"));
    }

    static void Redstone(Stage g)
    {
        var s = g.S;
        g.Land((c, d) => d < (Vox.Hash(c / 4, 1, 5) > .6 ? 1 : 0) ? null : 0, (c, d, _) => d > 0 && d < 6 ? "smooth_stone" : Vox.Hash(c, d, 4) > .8 ? "andesite" : "stone_bricks", (_, _, _) => "stone");
        // One long redstone line. A pulse runs down it and switches on whatever it passes.
        string[] row = ["redstone_lamp", "note_block", "redstone_lamp", "tnt", "dispenser[facing=south]", "redstone_lamp", "target", "command_block[facing=south]", "chain_command_block[facing=south]", "redstone_lamp", "observer[facing=south]",
            "piston[facing=up]", "redstone_lamp", "tnt", "dropper[facing=south]", "redstone_lamp", "crafter[orientation=south_up]", "repeating_command_block[facing=south]", "redstone_lamp", "note_block", "redstone_lamp", "tnt"];
        var (x, z) = g.At(640 - 680, 2);
        var n = (int)Math.Ceiling(22 * g.Wide);
        for (int i = 0; i < n; i++, x += 2, z -= 2)
        {
            int Phase(int k) => 6000 - (i * 4 + k);
            void Wire(int a, int b, int k) => s.Set(a, 0, b, "redstone_wire[power=0]", "power=15", Phase(k));
            Wire(x, z, 0);
            if (i % 3 == 1) s.Set(x + 1, 0, z, "repeater[facing=west,delay=2]", "powered=true", Phase(1)); else Wire(x + 1, z, 1);
            Wire(x + 2, z, 2);
            Wire(x + 2, z - 1, 3);
            var b = row[i % row.Length];
            var lamp = b == "redstone_lamp" ? "lit=true" : null;
            s.Set(x, 0, z - 1, b, lamp, Phase(0));
            if (lamp != null && i % 2 != 0) s.Set(x, 1, z - 1, b, lamp, Phase(0));
            if (b == "note_block") s.Set(x, -1, z - 1, "gold_block");
            if (b.StartsWith("piston")) s.Set(x, 1, z - 1, "iron_block");
        }
    }

    static readonly string[] Corals = ["fire", "horn", "brain", "tube", "bubble"];

    static void Ocean(Stage g)
    {
        var s = g.S;
        g.Land((c, d) => d < Stage.Edge(c, 6, 31) + (Math.Abs(c) < 9 ? -3 : 0) ? null : Vox.Noise(c / 6, d / 5.0, 17) > .6 && d < 5 && Math.Abs(c) > 10 ? 1 : 0, (c, d, _) => Vox.Noise(c / 5, d / 4.0, 8) > .7 ? "gravel" : "sand", (_, _, _) => "sandstone");
        // A sunken gate under "This PC"
        var (X, Z) = g.At(640, -1);
        foreach (var x in new[] { -3, 3 }) for (int y = 0; y < 4; y++) s.Set(X + x, y, Z - x, y == 2 ? "sea_lantern" : y % 2 != 0 ? "prismarine" : "prismarine_bricks");
        for (int i = -3; i <= 3; i++)
        {
            s.Set(X + i, 4, Z - i, i != 0 ? "dark_prismarine" : "sea_lantern");
            if (Math.Abs(i) < 3) s.Set(X + i, 5, Z - i, "prismarine_bricks");
            s.Set(X + i, -1, Z - i, "dark_prismarine");
        }
        foreach (var (sx, d, k) in new[] { (40, 0, 3), (210, 1, 2), (300, 3, 4), (960, 1, 1), (1100, 0, 3), (1240, 2, 0), (430, 1, 0), (850, 2, 3) })
            g.Spot(sx, d, (x, y, z) =>
            {
                string b = Corals[k] + "_coral_block", t = Corals[k] + "_coral";
                s.Set(x, y, z, b);
                if (Vox.Hash(sx, d) > .3) { s.Set(x, y + 1, z, b); s.Set(x, y + 2, z, t); } else s.Set(x, y + 1, z, t);
                s.Set(x + 1, y, z, b);
                s.Set(x + 1, y + 1, z, t);
                if (s.Get(x, y, z + 1) == null) s.Set(x, y, z + 1, Corals[(k + 2) % 5] + "_coral");
            });
        foreach (var (sx, d, n) in new[] { (110, 1, 3), (150, 3, 2), (520, -1, 6), (555, 2, 4), (735, 0, 6), (770, 2, 4), (1010, 1, 3), (1175, 2, 2), (370, 2, 2) }) g.Spot(sx, d, (x, y, z) => Kelp(s, x, y, z, n));
        g.Strew(34, 5, 0, 1280, 0, 6, b => b is "sand" or "gravel", (x, y, z, i) => s.Set(x, y, z, i % 5 == 4 ? "sea_pickle[pickles=3,waterlogged=true]" : i % 4 != 0 ? "seagrass" : Corals[i % 5] + "_coral"));
        g.Spot(690, 4, (x, y, z) => s.Set(x, y, z, "chest"));
    }

    static void Kelp(VoxScene s, int x, int y, int z, int n) { for (int i = 0; i < n; i++) s.Set(x, y + i, z, i == n - 1 ? "kelp" : "kelp_plant"); }

    static readonly string[] Clay = ["terracotta", "orange_terracotta", "orange_terracotta", "yellow_terracotta", "orange_terracotta", "white_terracotta", "red_terracotta", "light_gray_terracotta", "orange_terracotta"];

    static void Badlands(Stage g)
    {
        var s = g.S;
        static int Mesa(double c, int d, double m, double w, int h)
        {
            var q = Math.Sqrt(Math.Pow((c - m) / w, 2) + Math.Pow((d + 1) / 6.0, 2)) + Vox.Noise(c / 3, d / 3.0, 5) * .35;
            return q < .75 ? h : q < .95 ? (int)Math.Ceiling(h * .55) : q < 1.12 ? 1 : 0;
        }
        g.Land((c, d) =>
        {
            var h = Math.Max(Mesa(c, d, -27, 9, 5), Math.Max(Mesa(c, d, -10, 6, 3), Mesa(c, d, 37, 8, 2)));
            return d < Stage.Edge(c, 5, 9) - (h > 0 || Math.Abs(c + 19) < 9 ? 5 : 0) ? null : h;
        }, (_, _, y) => y is > 1 and <= 4 ? Clay[y % 9] : "red_sand", (_, _, j) => Clay[Math.Max(0, j) % 9], 9);
        foreach (var (sx, d, n) in new[] { (640, 1, 3), (760, 3, 2), (980, 2, 2), (30, 6, 2), (1130, 5, 1) }) g.Spot(sx, d, (x, y, z) => { for (int i = 0; i < n; i++) s.Set(x, y + i, z, "cactus"); });
        var (X, Z) = g.At(800, 3);
        for (int i = -2; i < 9; i++) if (s.Get(X + i, -1, Z) != null && s.Get(X + i, 0, Z) == null) s.Set(X + i, 0, Z, i % 4 == 2 ? "powered_rail[shape=east_west,powered=true]" : "rail[shape=east_west]");
        s.Stand(Creatures.Cart, s.Blocks.Assets.Texture("entity/minecart/minecart", "entity/minecart"), new(new(X + 1.5f, .06f, Z + .5f), 0, .95f));
        g.Strew(22, 8, 0, 1280, 1, 6, b => b == "red_sand", (x, y, z, _) => s.Set(x, y, z, "dead_bush"));
        g.Spot(1060, 1, (x, y, z) => { s.Set(x, y, z, "dark_oak_log"); s.Set(x, y + 1, z, "lantern"); });
    }

    // ---- things that move by themselves, worked out anew for every picture

    static readonly (int X, int D, float Yaw)[] Places = [(960, 4, F - .35f), (905, 3, F + .5f), (1130, 4, F - .8f), (700, 5, F + .9f), (1040, 6, F - .1f), (820, 6, F + .3f), (520, 5, F + .6f), (1215, 6, F - .6f)];
    /// <summary>How many players fit on the Today page.</summary>
    public static int MostPlayers => Places.Length;

    static List<Func<double, Mover>> Folk(Stage s, IReadOnlyList<string> online) => online.Take(Places.Length).Select((n, i) =>
    {
        var (sx, d, yaw) = Places[i];
        var (x, z) = s.At(sx, d);
        return (Func<double, Mover>)(t =>
        {
            var (tex, slim) = s.Skin(n); // asked every time, so a skin that arrives late shows up by itself
            double q = (t + i * 2.7) % 8, w = q < 1.6 ? Math.Min(1, Math.Min(q * 4, (1.6 - q) * 4)) : 0;
            return new(slim ? Creatures.Slim : Creatures.Wide, tex, new Pose(new(x + .5f, 0, z + .5f), yaw, .9375f) { Limbs = Person(t + i, w * w * (3 - 2 * w), q, new((float)Math.Sin(t * .5 + i) * .06f, (float)Math.Sin(t * .37 + i * 2) * .5f, 0)) }, 60, 64, 1);
        });
    }).ToList();

    /// <summary>A player breathing, and waving with the right arm by how much says.</summary>
    static Dictionary<string, (Vector3, Vector3)> Person(double t, double wave, double beat, Vector3 head)
    {
        float b = (float)Math.Sin(t * 1.7) * .05f, e = (float)wave;
        return new() { ["head"] = (head, default), ["ra"] = (new(b * (1 - e), 0, .05f + e * (2.45f + (float)Math.Sin(beat * 14) * .22f)), new(-1.6f * e, 0, 0)), ["la"] = (new(-b, 0, -.05f), default) };
    }

    /// <summary>The player on the Players page, standing on a grass block. Look is where the pointer is, -1 to 1. Wave is seconds since the page opened.</summary>
    static List<Quad> Hero(Tex tex, bool slim, double t, Vector2 look, double wave)
    {
        var up = wave is > .25 and < 1.5 ? Math.Min(1, Math.Min(wave * 4, (1.5 - wave) * 4)) : 0;
        return Creatures.Quads(slim ? Creatures.Slim : Creatures.Wide, tex, new Pose(new(.5f, 0, .5f), look.X * .25f, .9375f) { Limbs = Person(t, up * up * (3 - 2 * up), wave, new(look.Y * .5f, -look.X * .7f, 0)) });
    }

    static (Vector3 At, float Yaw) Path(Func<double, Vector3> p, double t) { Vector3 a = p(t), b = p(t + .05); return (a, MathF.Atan2(b.X - a.X, b.Z - a.Z)); }

    static Func<double, Mover> Bee(Stage s, double sx, double d, double y, double a, double T, double ph)
    {
        var tex = s.S.Blocks.Assets.Texture("entity/bee/bee");
        return t =>
        {
            var (at, yaw) = Path(q => { var g = (q / T + ph) * Math.PI * 2; var (x, z) = s.World(sx + Math.Sin(g) * a, d + Math.Sin(g * 2) * 1.2); return new((float)x, (float)(y + Math.Sin(g * 3) * .25), (float)z); }, t);
            var k = (float)Math.Cos(t * 42) * .6f;
            return new(Creatures.Bee, tex, new Pose(at, yaw, .8f) { Limbs = new() { ["rw"] = (new(0, 0, k), default), ["lw"] = (new(0, 0, -k), default) } }, 56, 48, .3f);
        };
    }

    static Func<double, Mover> Cow(Stage s, double sx, int d, float yaw, int i)
    {
        var tex = s.S.Blocks.Assets.Texture("entity/cow/cow_temperate", "entity/cow/temperate_cow", "entity/cow/cow");
        var (x, z) = s.At(sx, d);
        return t =>
        {
            var q = (t + i * 5) % 14;
            var g = (float)Math.Clamp(Math.Min(q - 6, 14 - q) * 1.2, 0, 1);
            return new(Creatures.Cow, tex, new Pose(new(x + .5f, 0, z + .5f), yaw, .8f) { Limbs = new() { ["head"] = (new(g * .9f + (g == 1 ? (float)Math.Sin(t * 9) * .06f : 0), (float)Math.Sin(t * .6 + i) * .25f * (1 - g), 0), new(0, g * 3, 0)) } }, 64, 60, .6f);
        };
    }

    /// <summary>A fish on a closed path, so it never has to jump back to the start. Tail and body beat as fast as in the game.</summary>
    static Func<double, Mover> Fish(Stage s, Limb[] m, Tex? tex, double sx, double d, double y, double a, double b, double h, double T, double ph, float size) => t =>
    {
        var (at, yaw) = Path(q => { var g = (q / T + ph) * Math.PI * 2; var (x, z) = s.World(sx + Math.Cos(g) * a, d + Math.Sin(g) * b); return new((float)x, (float)(y + Math.Sin(g * 2 + ph) * h), (float)z); }, t);
        var k = (float)Math.Sin(t * 12);
        var fin = m == Creatures.Puffer ? -.2f + .4f * (float)Math.Sin(t * 4) : k * .1f;
        return new(m, tex, new Pose(at, yaw + k * .075f, size) { Limbs = new() { ["tail"] = (new(0, -k * (m == Creatures.Salmon ? .25f : .45f), 0), default), ["rf"] = (new(0, 0, fin), default), ["lf"] = (new(0, 0, -fin), default) } }, 140, 116, size * .2f);
    };

    static List<Func<double, Mover>> Fishes(Stage s)
    {
        var a = s.S.Blocks.Assets;
        // Tropical fish are two grey pictures, each coloured with a dye.
        Tex? Dyed(char body, int pattern, uint c1, uint c2)
        {
            if (a.Texture($"entity/fish/tropical_{body}") is not { } p || a.Texture($"entity/fish/tropical_{body}_pattern_{pattern}") is not { } q || q.Rgba.Length != p.Rgba.Length) return null;
            var o = new byte[p.Rgba.Length];
            for (int i = 0; i < o.Length; i += 4)
            {
                var (t, c) = q.Rgba[i + 3] > 128 ? (q, c2) : (p, c1);
                for (int k = 0; k < 3; k++) o[i + k] = (byte)(t.Rgba[i + k] * (c >> (16 - 8 * k) & 255) / 255);
                o[i + 3] = t.Rgba[i + 3];
            }
            return new Tex { Rgba = o, W = p.W, H = p.H }.Sorted();
        }
        Tex? kob = Dyed('a', 1, 0xF9801D, 0xF9FFFE), dash = Dyed('a', 4, 0x169C9C, 0xF38BAA), flop = Dyed('b', 1, 0xFED83D, 0xFED83D), tang = Dyed('b', 1, 0x474F52, 0x3C44AA), bett = Dyed('b', 5, 0xB02E26, 0xF9FFFE),
            cod = a.Texture("entity/fish/cod"), salmon = a.Texture("entity/fish/salmon"), puffer = a.Texture("entity/fish/pufferfish");
        Limb[] A = Creatures.TropicalA, B = Creatures.TropicalB;
        return
        [
            Fish(s, A, kob, 640, 1, 2.2, 150, 5, .3, 17, 0, 3), Fish(s, A, kob, 640, 1, 1.8, 150, 5, .3, 17, .08, 2.56f), Fish(s, B, tang, 330, 3, 3, 230, 3, .5, 26, .3, 3), Fish(s, B, flop, 960, 3, 3.2, 240, 3, .5, 28, .8, 3),
            Fish(s, A, dash, 1080, 4, 2.4, 150, 3, .4, 19, .5, 3), Fish(s, Creatures.Cod, cod, 560, 2, 5, 420, 5, .6, 38, .1, 2.88f), Fish(s, Creatures.Cod, cod, 560, 2, 4.6, 420, 5, .6, 38, .13, 2.88f),
            Fish(s, Creatures.Cod, cod, 560, 2, 5.4, 420, 5, .6, 38, .16, 2.88f), Fish(s, Creatures.Salmon, salmon, 760, 0, 6.2, 460, 4, .5, 34, .6, 2.88f), Fish(s, Creatures.Puffer, puffer, 200, 5, 2.3, 90, 2, .3, 22, .6, 3.84f),
            Fish(s, B, bett, 180, 3, 3.6, 150, 3, .4, 21, .9, 3),
        ];
    }

    // ---- far away: the same country carried on to the horizon, at half size and lost in haze

    static readonly Air Cave = new(0, .12f, 1);

    public static readonly Far[] Fars =
    [
        new(690, Day, [0x86AEF5, 0xB4CEFA, 0xE3EEFC], new(227, 238, 252), .3f, .8f, g =>
        {
            g.Country((c, d) => Stage.Hill(c, d, 71, 9), (_, _, _) => Snow, (_, _, j) => j > 4 ? "stone" : "dirt", -44);
            g.Scatter(80, 72, b => b.StartsWith("snow"), (x, y, z, i) => { if (y > 4) return; g.S.Spruce(x, y, z, 5 + i % 3); g.S.Snow(x - 2, x + 2, z - 2, z + 2); }, -42);
        }) { Clouds = true },
        new(700, Cave, [0x02080B, 0x041015, 0x07191F], new(4, 18, 23), .1f, .85f, g =>
        {
            Walls(g, 131, (c, d, _) => Vox.Noise(c / 5.0, d / 5.0, 132) > .42 ? "sculk" : "deepslate_tiles", (_, _, j) => j % 7 == 0 ? "deepslate_tiles" : "deepslate_bricks");
            g.Scatter(60, 133, b => b is "sculk" or "deepslate_tiles", (x, y, z, i) =>
            {
                if (i % 2 != 0) { g.S.Set(x, y, z, "deepslate_bricks"); g.S.Set(x, y + 1, z, "soul_lantern"); } else { g.S.Set(x, y - 1, z, "soul_sand"); g.S.Set(x, y, z, "soul_fire"); }
            });
        }),
        new(690, new(0, .16f, 1), [0x1C0507, 0x3A0C0C, 0x6B1A10], new(82, 20, 14), .15f, .8f, g =>
        {
            static bool Lake(int c, int d) => Vox.Noise(c / 13.0, d / 9.0, 122) > .6;
            g.Country((c, d) => Lake(c, d) ? 0 : 1 + Stage.Hill(c, d, 121, 22, 12), (c, d, _) => Lake(c, d) ? "lava" : Vox.Noise(c / 8.0, d / 8.0, 123) > .5 ? "crimson_nylium" : "netherrack", (_, _, _) => "netherrack");
            g.Scatter(26, 124, b => b.EndsWith("nylium"), (x, y, z, i) => Shroom(g.S, x, y, z, 4 + i % 4, 3));
        }),
        new(694, Day, [0xF3A9C6, 0xFAD0DF, 0xFFF0F2], new(255, 236, 240), .25f, .8f, g =>
        {
            g.Country((c, d) => Stage.Hill(c, d, 81, 13), (_, _, _) => "grass_block", (_, _, j) => j > 6 ? "stone" : "dirt");
            g.Scatter(70, 82, b => b == "grass_block", (x, y, z, i) => g.S.Tree(x, y, z, 4 + i % 2, "cherry_log", "cherry_leaves", i));
        }) { Clouds = true },
        // The World page shows the server's own map; this is for when there is none.
        new(690, Day, [0x7DABF7, 0xA9C8FA, 0xDCEBFD], new(220, 235, 252), .25f, .8f, g =>
        {
            g.Country((c, d) => Stage.Hill(c, d, 61, 11), (_, _, _) => "grass_block", (_, _, j) => j > 6 ? "stone" : "dirt");
            g.Scatter(80, 62, b => b == "grass_block", (x, y, z, i) => g.S.Tree(x, y, z, 4 + i % 2, "oak_log", "oak_leaves", i));
        }) { Clouds = true },
        new(690, new(0, 0, 1, true), [], new(44, 32, 60), .02f, .8f, g =>
        {
            g.Country((c, d) => d < -14 && Vox.Noise(c / 16.0, d / 13.0, 101) < .42 ? null : Stage.Hill(c, d, 102, 5, 9), (_, _, _) => "end_stone", (_, _, _) => "end_stone");
            foreach (var (sx, d, h) in new[] { (-300, -40, 22), (60, -52, 28), (460, -34, 17), (900, -48, 25), (1300, -38, 20), (1650, -54, 30) })
            {
                var (x, z) = g.At(sx, d);
                for (int i = -2; i < h; i++) for (int a = 0; a < 9; a++) g.S.Set(x + a / 3, i, z + a % 3, "obsidian");
                g.S.Set(x + 1, h, z + 1, "bedrock");
                g.S.Set(x + 1, h + 1, z + 1, "magenta_stained_glass");
            }
            g.Scatter(40, 103, b => b == "end_stone", (x, y, z, i) => { var n = 2 + i % 4; for (int j = 0; j < n; j++) g.S.Set(x, y + j, z, "chorus_plant"); g.S.Set(x, y + n, z, "chorus_flower"); });
        }),
        new(696, new(0, .1f, 1), [0x23271F, 0x383D35, 0x4C524A], new(64, 70, 63), .15f, .85f, g =>
            Walls(g, 141, (c, d, _) => (c + d * 3) % 34 == 0 ? "waxed_copper_bulb[lit=true]" : "tuff_bricks",
                (c, d, j) => j % 6 == 0 ? "cut_copper" : j % 6 == 3 && c % 8 == 0 ? "waxed_copper_bulb[lit=true]" : "tuff_bricks")),
        new(700, new(9, .1f), [0x8E8E92, 0xA6A6A8, 0xBDBDBD], new(176, 176, 178), .35f, .85f, g =>
            Walls(g, 151, (c, d, _) => Vox.Hash(c, d, 3) > .965 ? "redstone_block" : "stone", (c, d, j) => Vox.Hash(c, d, j) > .93 ? "andesite" : "stone")),
        new(700, new(14, Tint: new(.6f, .84f, .93f)), [0x2F8FA6, 0x17687C, 0x0C4654], new(16, 82, 98), .4f, .93f, g =>
        {
            g.Country((c, d) => Stage.Hill(c, d, 111, 12, 11), (c, d, _) => Vox.Noise(c / 6.0, d / 6.0, 8) > .6 ? "gravel" : "sand", (_, _, _) => "sandstone");
            g.Scatter(130, 112, b => b is "sand" or "gravel", (x, y, z, i) =>
            {
                if (i % 3 != 0) { Kelp(g.S, x, y, z, 3 + i % 8); return; }
                var k = Corals[i % 5];
                foreach (var (a, b) in new[] { (0, 0), (0, 1), (1, 0) }) g.S.Set(x + a, y + b, z, k + "_coral_block");
                g.S.Set(x, y + 2, z, k + "_coral");
            });
        }) { Rays = true },
        new(700, Day, [0xF2B27A, 0xF9CFA0, 0xFDEBCF], new(253, 232, 203), .25f, .78f, g =>
        {
            g.Country((c, d) => { var n = Vox.Noise(c / 10.0, d / 10.0, 91); return n > .56 ? (int)Math.Floor((n > .68 ? 14 : n > .62 ? 9 : 4) * Math.Clamp((-d - 8) / 16.0, 0, 1) + .5) : 0; }, (_, _, y) => y > 1 ? Clay[y % 9] : "red_sand", (_, _, j) => Clay[Math.Max(0, j) % 9]);
            g.Scatter(60, 92, b => b == "red_sand", (x, y, z, i) => { for (int j = 0; j < 1 + i % 3; j++) g.S.Set(x, y + j, z, "cactus"); });
        }) { Clouds = true },
    ];

    /// <summary>Under the ground: walls and pillars that rise out of sight.</summary>
    static void Walls(Stage g, int seed, Func<int, int, int, string> top, Func<int, int, int, string> fill) => g.Country((c, d) =>
    {
        double q = Vox.Noise(c / 9.0, d / 9.0, seed), k = Math.Clamp((-d - 5) / 10.0, 0, 1);
        return q > .62 ? (int)Math.Floor((q - .62) * 5 * 26 * k + .5) + (k > 0 ? 2 : 0) : 0;
    }, top, fill, -50);

    // ---- drawing

    /// <summary>A page's land at the given window width, ready to show. Scale is pixels per design pixel.</summary>
    public static (Baked Picture, Stage Stage, Projection View) Draw(Land l, Blocks blocks, double width, int scale, Func<string, (Tex?, bool)> skin)
    {
        var g = new Stage(new VoxScene(blocks, l.Air), width) { Skin = skin };
        l.Build(g);
        var view = Vox.Iso((float)(width / 2 * scale), (l.Y - 800 + l.H) * scale, scale);
        return (Vox.Bake(g.S.Build(), view, (int)Math.Ceiling(width) * scale, l.H * scale, l.Movers != null), g, view);
    }

    /// <summary>One mover as it is now, without what stands in front of it. X and Y are where its picture goes on the land's picture. Into is its last picture, to use again.</summary>
    public static (uint[] Pixels, int W, int H, int X, int Y)? Draw(Mover m, Stage stage, Baked land, Projection view, int scale, uint[]? into = null)
    {
        if (m.Tex == null) return null;
        var mid = view(m.Pose.At + new Vector3(0, m.Up, 0));
        int w = m.W * scale, h = m.H * scale, X = (int)MathF.Round(mid.X - w / 2f), Y = (int)MathF.Round(mid.Y - h / 2f);
        var lit = m.Pose with { Light = stage.S.LightAt(m.Pose.At + new Vector3(0, .5f, 0)) };
        var b = Vox.Bake(Creatures.Quads(m.Model, m.Tex, lit), p => view(p) - new Vector3(X, Y, 0), w, h, into: into, start: z =>
        {
            for (int y = Math.Max(0, -Y); y < h && Y + y < land.H; y++)
                for (int x = Math.Max(0, -X); x < w && X + x < land.W; x++) z[y * w + x] = land.Depth![(Y + y) * land.W + X + x] - .02f;
        });
        return (b.Pixels, w, h, X, Y);
    }

    /// <summary>The camera the player on the Players page is seen by, in a picture 230 by 390 design pixels.</summary>
    static Projection Portrait(float x, float y)
    {
        var (s, c) = MathF.SinCos(.42f);
        return Vox.Camera(230 - 118 * (c - s) - x, 588 - 118 * MathF.Sin(.3f) * (c + s) - y, 236, .42f, .3f);
    }

    /// <summary>The grass block under that player, 460 by 780 pixels.</summary>
    public static uint[] Foot(Blocks blocks)
    {
        var s = new VoxScene(blocks);
        s.Set(0, -1, 0, "grass_block");
        return Vox.Bake(s.Build(), Portrait(0, 0), 460, 780).Pixels;
    }

    /// <summary>That player, 420 by 580 pixels, whose place in the picture is 20, 70.</summary>
    public static uint[] Hero(Skin skin, double t, Vector2 look, double wave, uint[]? into) => Vox.Bake(Hero(skin.Tex, skin.Slim, t, look, wave), Portrait(20, 70), 420, 580, into: into).Pixels;

    /// <summary>The background of a page as BGRA, w by h. Shrink draws it that many times smaller, for when it's blurred anyway.</summary>
    public static uint[] Draw(Far f, Blocks blocks, int w, int h, int shrink)
    {
        int W = w / shrink, H = h / shrink;
        var o = new uint[W * H];
        double by = (f.Y - 800 + h) / (double)shrink, k = .5 / shrink;
        var sky = f.Sky.Length == 0 ? blocks.Assets.Texture("environment/end_sky") : null;
        for (int y = 0; y < H; y++)
        {
            var c = new Vector3(0x17, 0x11, 0x1F);
            if (f.Sky.Length > 0)
            {
                var q = Math.Clamp(y / (by * .85), 0, .9999) * (f.Sky.Length - 1);
                c = Vector3.Lerp(Rgb(f.Sky[(int)q]), Rgb(f.Sky[(int)q + 1]), (float)(q % 1));
            }
            for (int x = 0; x < W; x++)
            {
                var p = c;
                if (sky != null) { var i = (y * shrink * sky.H / 256 % sky.H * sky.W + x * shrink * sky.W / 256 % sky.W) * 4; p = Vector3.Lerp(p, new(sky.Rgba[i], sky.Rgba[i + 1], sky.Rgba[i + 2]), .28f); }
                o[y * W + x] = Vox.Pack(p, 1);
            }
        }
        var g = new Stage(new VoxScene(blocks, f.Air), w);
        f.Build(g);
        var b = Vox.Bake(g.S.Build(), Vox.Iso(W / 2f, (float)by, (float)k), W, H, true);
        for (int y = 0, i = 0; y < H; y++)
            for (int x = 0; x < W; x++, i++)
            {
                var px = b.Pixels[i];
                var a = (px >> 24) / 255f;
                if (a == 0) continue;
                var row = ((y - by) / k + 24.01 * b.Depth![i]) / 32.01; // how far away the block is that this pixel shows
                var q = f.Near + (f.Away - f.Near) * MathF.Pow((float)Math.Clamp(-row / 60, 0, 1), .8f);
                o[i] = Vox.Pack(Rgb(o[i]) * (1 - a) + Vector3.Lerp(Rgb(px), f.Haze * a, q), 1);
            }
        return o;
    }

    static Vector3 Rgb(uint c) => new(c >> 16 & 255, c >> 8 & 255, c & 255);

    /// <summary>Softens a picture so it looks out of focus.</summary>
    public static void Blur(uint[] p, int w, int h, int radius)
    {
        var line = new uint[Math.Max(w, h)];
        void Pass(int start, int step, int n)
        {
            for (int i = 0; i < n; i++) line[i] = p[start + i * step];
            int a = 0, r = 0, g = 0, b = 0, size = radius * 2 + 1;
            void Add(uint c, int s) { a += (int)(c >> 24) * s; r += (int)(c >> 16 & 255) * s; g += (int)(c >> 8 & 255) * s; b += (int)(c & 255) * s; }
            for (int i = -radius; i <= radius; i++) Add(line[Math.Clamp(i, 0, n - 1)], 1);
            for (int i = 0; i < n; i++)
            {
                p[start + i * step] = (uint)(a / size) << 24 | (uint)(r / size) << 16 | (uint)(g / size) << 8 | (uint)(b / size);
                Add(line[Math.Min(n - 1, i + radius + 1)], 1);
                Add(line[Math.Max(0, i - radius)], -1);
            }
        }
        for (int k = 0; k < 3; k++)
        {
            for (int y = 0; y < h; y++) Pass(y * w, 1, w);
            for (int x = 0; x < w; x++) Pass(x, w, h);
        }
    }
}
