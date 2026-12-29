using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace ServerManager.App;

/// <summary>Something standing on the ground: pixel rows from top to bottom, "." is empty.</summary>
record Sprite(string Rows, string Colors, params int[] Columns);

/// <summary>One page's look: colours, the block on its tab, and the land along the bottom of the window.</summary>
record Biome(string Label, bool Dark, string Bg, string Bar, string BarInk, string Ink, string Mut, string Card, string Acc, string AccInk, string Line,
    string Cmd, string CmdInk, string Tile, string TilePattern, string Ground, string Heights, params Sprite[] Sprites)
{
    public Color Color(string hex) => Avalonia.Media.Color.Parse(hex);

    /// <summary>Dresses a page or window: a Fluent theme in this biome's colours, plus the app's own colour names.</summary>
    public void Dress(StyledElement e)
    {
        var (bg, ink, card, mut, acc) = (Color(Bg), Color(Ink), Color(Card), Color(Mut), Color(Acc));
        Color Mix(Color a, Color b, double t) => Avalonia.Media.Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        var variant = Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var low = Mix(bg, ink, .14);
        e.Styles.Add(new FluentTheme { Palettes = { [variant] = new ColorPaletteResources
        {
            Accent = acc, RegionColor = bg, ErrorText = Color(Bad),
            AltHigh = card, AltMediumHigh = card, AltMedium = card, AltMediumLow = card, AltLow = card,
            BaseHigh = ink, BaseMediumHigh = ink, BaseMedium = mut, BaseMediumLow = Mix(bg, ink, .45), BaseLow = low,
            ChromeAltLow = ink, ChromeBlackHigh = ink, ChromeBlackMedium = ink, ChromeBlackMediumLow = mut, ChromeBlackLow = low,
            ChromeDisabledHigh = low, ChromeDisabledLow = mut, ChromeGray = mut, ChromeHigh = Mix(bg, ink, .3),
            ChromeLow = card, ChromeMedium = Mix(card, ink, .08), ChromeMediumLow = card, ChromeWhite = Color(AccInk),
            ListLow = Mix(card, ink, .12), ListMedium = Mix(card, ink, .22),
        } } });
        foreach (var (k, v) in new[] { ("Bg", Bg), ("Ink", Ink), ("Mut", Mut), ("Card", Card), ("Acc", Acc), ("AccInk", AccInk), ("Line", Line), ("Bad", Bad) })
            e.Resources[k] = new ImmutableSolidColorBrush(Color(v));
        foreach (var k in new[] { "", "PointerOver", "Pressed" }) e.Resources["AccentButtonForeground" + k] = e.Resources["AccInk"];
        if (e is ThemeVariantScope s) s.RequestedThemeVariant = variant;
        else if (e is Window w) { w.RequestedThemeVariant = variant; w.Background = (IBrush)e.Resources["Bg"]!; w.Foreground = (IBrush)e.Resources["Ink"]!; }
    }

    string Bad => Dark ? "#FF9A8F" : "#A3211A";

    /// <summary>The page that's open. New windows take its colours.</summary>
    public static Biome Current { get; set; } = null!;

    public const int Today = 0, Console = 1, Lag = 2, Players = 3, World = 4, Mods = 5, Plugins = 6, Events = 7, Connect = 8, Settings = 9;

    // Shapes and colours come from the approved design (project files, ui-designs/source/f.py).
    const string Spruce = "...a.../..aab../..aab../.aaabb./.aaabb./aaaabbb/...t.../...t...", Oak = ".aaab./aaaabb/aaaabb/aaabbb/..tt../..tt..",
        Cherry = "..aaab.../.aaaaabb./aaaaaabbb/aaaabbbbb/.aab.bbb./...tt..../...t...../...tt....", Sculk = "a..a/aa.a/.aaa/..b./..b.",
        Tower = ".c../aaab/aaab/aaab/aaab/aaab/aaab/aaab/aaab", ShortTower = ".c../aaab/aaab/aaab/aaab/aaab", Torch = "y/o/t/t", Kelp = ".a/a./.a/a./.a/a./.a",
        Coral = "a.a.a/aaaaa/.aaa./..a..", Cactus = "..a../a.a../a.a.a/aaa.a/..aaa/..a../..a..", Fire = "..y../.yo../.yoy./yooyy/yoroy",
        Bulb = "yyy/yyy/.c./.d./.c.",
        Mesa = "..aaaaaaaaaaaa..../..bbbbbbbbbbbb..../.cccccccccccccc.../.aaaaaaaaaaaaaaa../bbbbbbbbbbbbbbbbb./cccccccccccccccccc";

    public static readonly Biome[] All =
    [
        new("Today", false, "#FFFFFF", "#FFFFFF", "#10222E", "#10222E", "#516672", "#E4F2F8", "#10222E", "#FFFFFF", "#BFDDEA", "#FFFFFF", "#10222E",
            "#FFFFFF #EAF5FA #CFE6F0", "abbaabbcbabababaacbbbbbcaacabbcacaabaaaabbcbcbbcbbaaaaabaacbcabb", "#E4F2F8:2 #BFDDEA:2 #8DB9CC:9",
            "7777777777777777777777777777776666666666666666665555555555556666666666667777777777777777777777777777777766665555555555555555556666666555556655555555555555666666",
            new Sprite(Spruce, "a#2F6B57 b#23523F t#5B3D26", 84, 92, 103, 122, 131, 146)),
        new("Console", true, "#07171D", "#07171D", "#D3ECEA", "#D3ECEA", "#86ABAE", "#0B2A33", "#3FD8C6", "#07171D", "#1C444C", "#0B2A33", "#D3ECEA",
            "#0B2A33 #07171D #1FB8B0", "aaacbbaaaabbaaabbaaaaaaacaaaaaaccaabacbbaaabaabaaabcababbbabbaaa", "#1FB8B0:1 #0F4850:1 #0B2A33:9",
            "7777777666665555555555555555555566667777776666667777666655555555555555555555555555555555555566666666666665555555555555556666665555555555555555555555666655555555",
            new Sprite(Sculk, "a#3FD8C6 b#0F4850", 8, 40, 72, 97, 121, 150)),
        new("Lag finder", true, "#2B0A0C", "#2B0A0C", "#FFE3CF", "#FFE3CF", "#E0A48F", "#4A1518", "#2FB7A3", "#062320", "#7A2A2A", "#FFE3CF", "#2B0A0C",
            "#8C251D #6B1512 #C9472F", "bacacccbabacaaaababbabaacabaabaaabbbaaaaaaaaaaabccaacabaaabaaaaa", "#A33025:1 #7A1F1A:2 #5A1512:9",
            "7777777665556666777765555555555555567777776666666555555555555556667777777777777777777777777666666655555555556666777777765555555555555556666677777777777766666666",
            new Sprite(Fire, "y#FFD04A o#FF7A1A r#FFE9A8", 6, 30, 58, 81, 109, 133, 151)),
        new("Players", false, "#FBDDE8", "#FBDDE8", "#3B1428", "#3B1428", "#74405A", "#FFFFFF", "#A82C5F", "#FFFFFF", "#F0BCD0", "#FFFFFF", "#10222E",
            "#F4A9C8 #EE8FB6 #FBD3E2", "babaaaacbbcaaaabacbbbcaabbccacbcabaaababcaaccaaabacababbccbacaab", "#8CC46A:1 #8A5C3E:2 #6E4630:9",
            "7777777777777766666655555555555555555555555555555555555555556667777777776666665555555555666666666666777776667777777777777777777766666666666666667776777777777777",
            new Sprite(Cherry, "a#F4A9C8 b#E583AE t#4A2433", 1, 14, 26)),
        new("World", true, "#24451A", "#24451A", "#F3F8E9", "#F3F8E9", "#C3D6B4", "#315A25", "#F7F6E4", "#1F2E14", "#4B7A3A", "#F7F6E4", "#1F2E14",
            "#6CB545 #5A9C38 #86C95A", "aabcaabaababaaabbaaabbabaaccbabbbaaabaababababcaabbcaaabcabababc", "#6CB545:1 #7D5636:2 #5C3D26:9",
            "5555665555555555666666667777777777777777777767777777777777777777666666777777777777777777777777776677777777776666556677776666666666666666666677777777776666666666",
            new Sprite(Oak, "a#3F7C2C b#2F5F20 t#5B3D26", 4, 18, 64, 92, 108, 142)),
        new("Mods", false, "#E9ECA6", "#17101F", "#E9ECA6", "#17101F", "#4B4A2C", "#F6F7D2", "#6A3A8C", "#FFFFFF", "#C9CC82", "#17101F", "#E9ECA6",
            "#E9ECA6 #D6D98A #F6F7D2", "aabaacaaaababcabbbbbbababaacabbbbcacaaabbbacaaacabcbababababcaab", "#D6D98A:1 #BFC272:2 #A3A65C:9",
            "7777665567777777777777777777777777776666665555555555555555555555555555556666666666665555555555555566666666665555556677777777776655555555555566665555555555555555",
            new Sprite(Tower, "a#241733 b#3D2853 c#C65BD0", 3, 24), new Sprite(ShortTower, "a#241733 b#3D2853 c#C65BD0", 14)),
        new("Plugins", true, "#565E57", "#262B27", "#F4EFE8", "#FFFFFF", "#E3E7E0", "#434A44", "#F0A07A", "#1B1310", "#6E766F", "#262B27", "#F4EFE8",
            "#5E665F #C4704A #747C73", "aaaaaaaaacccccbaacaaacbaacacacbaacaaacbaacccccbaaaaaaaaabbbbbbbb", "#747C73:1 #5E665F:2 #434A44:9",
            "7777777766666666666666666666777777777777777777777777666666666666666677777777777777777777777777666666666666666666777777777777777777776666666666666666777777777777",
            new Sprite(Bulb, "y#FFD27A c#C4704A d#8F4C30", 3, 24, 57, 88, 119, 150)),
        new("Events", false, "#B9B9B9", "#1C1717", "#F2F0EE", "#1C1717", "#403A3A", "#F2F0EE", "#C81509", "#FFFFFF", "#8C8C8C", "#1C1717", "#F2F0EE",
            "#8C8C8C #D3170A #767676", "bbaaaacaabbbaabbcacbacbcbaaaaaabbacbcaaacacbaaabaaaacababbaaabca", "#7D7D7D:2 #666666:2 #525252:9",
            new string('6', 160), new Sprite(Torch, "y#FFB0A0 o#FF2A17 t#6B4A2C", 5, 33, 61, 89, 117, 145)),
        new("Connect", true, "#0B4F5C", "#0B4F5C", "#F1FFFB", "#F1FFFB", "#B7E0DA", "#083943", "#F3DFA2", "#083943", "#2F8F98", "#F1FFFB", "#083943",
            "#2F8F98 #1D6F7C #8FE3CF", "babbbaabbacaabbaaacaabababbacabacacaababbbabaaaaabaaacbbbbacbaba", "#E6D08E:1 #CDB26D:2 #A98F50:9",
            "7777666665556666667777776666665555555555555555556666666677777777666666666666677777776666555555555555556666667777777777777777776666666666666655555556666666666666",
            new Sprite(Kelp, "a#4FA35A", 4, 9, 47, 86, 112, 155), new Sprite(Coral, "a#FF7F6B", 20, 132), new Sprite(Coral, "a#F2B63D", 60), new Sprite(Coral, "a#E070B0", 98)),
        new("Settings", false, "#F6D9B4", "#F6D9B4", "#3A1A0D", "#3A1A0D", "#74452C", "#FFF3E1", "#A8401C", "#FFFFFF", "#E8BE8E", "#3A1A0D", "#F6D9B4",
            "#C8662F #E29A56 #9C4522", "bbbbbbaabbcbaabaaabccabbbccbcababaaaaabababbabacabacabcabbacaaab", "#D9793A:1 #C25E2A:1 #E9B36E:1 #A8401C:1 #7E3318:9",
            "5555555556665555555555555556777777777777777777777777777766667777776655555555565566665555555677776666666666666666776677777777777766665555555566665555666666666666",
            new Sprite(Mesa, "a#C25E2A b#E9B36E c#A8401C", 6, 112), new Sprite(Cactus, "a#4E7A35", 48, 84, 146)),
    ];

    /// <summary>The End by day. Its pale cards stay on the dark page too.</summary>
    public static readonly Biome Day = All[Mods];
    static readonly Biome Night = Day with { Dark = true, Bg = "#1D1428", Ink = "#F3EDFF", Mut = "#D9CFEA", Card = "#2C1F3D", Acc = "#6A3A8C", AccInk = "#FFFFFF", Line = "#4B3A63" };

    /// <summary>With the End's dark sky behind it, the Mods page needs light words.</summary>
    public static void Fit() => All[Mods] = Game.Scenic ? Night : Day;

    /// <summary>"a#112233 b#445566" to a colour per letter.</summary>
    public static Dictionary<char, IBrush> Brushes(string s) => s.Split(' ').ToDictionary(p => p[0], p => (IBrush)new ImmutableSolidColorBrush(Avalonia.Media.Color.Parse(p[1..])));
}

/// <summary>The little block on a tab.</summary>
class BlockTile(Biome b) : Control
{
    readonly IBrush[] _brushes = b.Tile.Split(' ').Select(c => (IBrush)new ImmutableSolidColorBrush(Color.Parse(c))).ToArray();

    // The same page's block in the game, in the order of the tabs.
    static readonly string[] Blocks = ["snow_block", "sculk", "crimson_nylium", "cherry_leaves", "grass_block", "end_stone", "waxed_copper_bulb[lit=true]", "redstone_lamp[lit=true]", "prismarine", "red_sand"];

    public BlockTile Watch() { RenderOptions.SetBitmapInterpolationMode(this, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality); Game.Changed += InvalidateVisual; return this; } // tabs live as long as the app

    public override void Render(DrawingContext ctx)
    {
        if (Game.Icon(Blocks[Array.FindIndex(Biome.All, a => a.Label == b.Label)]) is { } icon) { ctx.DrawImage(icon, new Rect(Bounds.Size).Inflate(4)); return; }
        var s = Bounds.Width / 8;
        for (int i = 0; i < 64; i++) ctx.FillRectangle(_brushes[b.TilePattern[i] - 'a'], new Rect(i % 8 * s, i / 8 * s, s, s));
    }
}

/// <summary>The land along the bottom. On a page change the old land sinks and the new one rises in a wave from the pressed tab.</summary>
class Scenery : Control
{
    const int Cell = 8, Chunk = 8, Columns = 160;
    record Piece(int Column, bool Standing, List<(IBrush Brush, Rect Rect)> Rects);

    class Land(List<Piece> pieces)
    {
        public readonly List<Piece> Pieces = pieces;
        public readonly Dictionary<int, double> From = [], Now = []; // how far down each piece is, in cells
        public bool Up;
    }

    readonly Land?[] _lands = new Land?[Biome.All.Length];
    int _page = -1;
    double _origin;

    public Scenery()
    {
        Game.Changed += InvalidateVisual;
        IsHitTestVisible = false;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
    }

    static Land Build(Biome b)
    {
        var pieces = new List<Piece>();
        var h = b.Heights.Select(c => c - '0').ToArray();
        foreach (var s in b.Sprites)
        {
            var rows = s.Rows.Split('/');
            var colors = Biome.Brushes(s.Colors);
            foreach (var x in s.Columns)
            {
                var top = h.Skip(x).Take(rows[0].Length).Min() - rows.Length;
                var rects = new List<(IBrush, Rect)>();
                for (int y = 0; y < rows.Length; y++)
                    for (int i = 0; i < rows[y].Length; i++)
                        if (colors.TryGetValue(rows[y][i], out var br)) // the lowest row reaches into the ground, so uneven land leaves no gap
                            rects.Add((br, new Rect((x + i) * Cell, (top + y) * Cell, Cell, y == rows.Length - 1 ? 2 * Cell : Cell)));
                pieces.Add(new(x, true, rects));
            }
        }
        var layers = b.Ground.Split(' ').Select(l => l.Split(':')).Select(l => ((IBrush)new ImmutableSolidColorBrush(Color.Parse(l[0])), int.Parse(l[1]))).ToArray();
        for (int c = 0; c < Columns; c += Chunk)
        {
            var rects = new List<(IBrush, Rect)>();
            for (int x = c; x < c + Chunk; x++)
            {
                var y = h[x];
                foreach (var (brush, thick) in layers) { rects.Add((brush, new Rect(x * Cell, y * Cell, Cell, Math.Max(0, 16 - y) * Cell))); y += thick; }
            }
            pieces.Add(new(c, false, rects));
        }
        return new(pieces);
    }

    static double Hidden(Piece p) => p.Standing ? 28 : 18;

    /// <summary>Shows a page's land. x is where the change starts, in pixels.</summary>
    public void Show(int page, double x)
    {
        if (page == _page) return;
        _page = page;
        _origin = x;
        var land = _lands[page] ??= Build(Biome.All[page]);
        foreach (var l in _lands)
        {
            if (l == null) continue;
            l.Up = l == land;
            l.From.Clear();
            for (int i = 0; i < Copies * l.Pieces.Count; i++) l.From[i] = l.Now.GetValueOrDefault(i, Hidden(l.Pieces[i % l.Pieces.Count]));
        }
        Motion.Run(this, this, "wave", 1100, 0, new Avalonia.Animation.Easings.LinearEasing(), t => { Step(t * 1100); InvalidateVisual(); });
    }

    int Copies => Math.Max(1, (int)Math.Ceiling(Bounds.Width / (Columns * Cell)));

    void Step(double ms)
    {
        foreach (var l in _lands)
        {
            if (l == null) continue;
            foreach (var (i, from) in l.From)
            {
                var p = l.Pieces[i % l.Pieces.Count];
                var x = (i / l.Pieces.Count * Columns + p.Column) * Cell;
                var wait = Math.Min(Math.Abs(x - _origin) / (Chunk * Cell) * 12, 240) + (l.Up ? p.Standing ? 110 : 40 : 0);
                var t = Math.Clamp((ms - wait) / (l.Up ? p.Standing ? 420 : 360 : 280), 0, 1);
                l.Now[i] = l.Up ? from * (1 - Motion.Out.Ease(t)) : from + (Hidden(p) - from) * Motion.InOut.Ease(t);
            }
        }
    }

    public override void Render(DrawingContext ctx)
    {
        if (!Game.Ready || Game.Blocks != null) return; // the game's own blocks stand here instead
        foreach (var l in _lands.Where(l => l is { Up: false }).Concat(_lands.Where(l => l is { Up: true })))
            for (int copy = 0; copy < Copies; copy++)
                for (int i = 0; i < l!.Pieces.Count; i++)
                {
                    var p = l.Pieces[i];
                    var down = l.Now.GetValueOrDefault(copy * l.Pieces.Count + i, l.Up ? 0 : Hidden(p)); // a wider window adds land that's already up
                    if (down >= Hidden(p)) continue;
                    using (ctx.PushTransform(Matrix.CreateTranslation(copy * Columns * Cell, Math.Round(down * Cell))))
                        foreach (var (b, r) in p.Rects) ctx.FillRectangle(b, r);
                }
    }
}
