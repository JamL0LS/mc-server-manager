using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using ServerManager.Core;
using SkiaSharp;

namespace ServerManager.App;

/// <summary>The Minecraft that's installed on this PC, as a source of pictures. Without one, or when it's switched off, the app uses its own drawings.</summary>
static class Game
{
    /// <summary>The game's blocks, or null for the app's own drawings.</summary>
    public static Blocks? Blocks { get; private set; }
    public static string Jar { get; private set; } = "";
    public static string Version { get; private set; } = "";
    /// <summary>False until the first search is done.</summary>
    public static bool Ready { get; private set; }
    public static event Action? Changed;

    /// <summary>True when a page has the far country behind it, which some pages need other colours for.</summary>
    public static bool Scenic => Blocks != null && AppSettings.Current.Background is "Blurred" or "Scenery";

    static readonly Dictionary<string, Bitmap?> Icons = [];
    static int _load;

    static Game() => GameAssets.Decode = png =>
    {
        using var codec = SKCodec.Create(new MemoryStream(png));
        if (codec == null || codec.Info.Width > 4096 || codec.Info.Height > 16384) return null;
        using var b = SKBitmap.Decode(codec, new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        return b == null ? null : (b.Width, b.Height, b.Bytes);
    };

    /// <summary>Looks for the game again, after the start or a changed setting.</summary>
    public static async Task Load()
    {
        var id = ++_load;
        var s = AppSettings.Current;
        var (on, folder) = (s.GameTextures, s.GameFolder);
        var (jar, name, blocks) = await Task.Run(() =>
        {
            var j = GameFinder.Newest(folder) ?? "";
            return (j, j == "" ? "" : GameFinder.Name(j), on && j != "" ? new Blocks(new GameAssets([j])) : null);
        });
        if (id != _load) return;
        // The old one isn't closed here: a picture may still be drawing from it. It goes when nothing uses it.
        (Jar, Version, Blocks, Ready) = (jar, name, blocks, true);
        Icons.Clear();
        Changed?.Invoke();
    }

    public static void Refresh() => Changed?.Invoke();

    public static WriteableBitmap Picture(uint[] px, int w, int h)
    {
        var b = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        Copy(px, w, 0, b);
        return b;
    }

    /// <summary>Copies the part of a picture that starts at column x into a bitmap.</summary>
    public static void Copy(uint[] px, int stride, int x, WriteableBitmap to)
    {
        using var l = to.Lock();
        var n = Math.Min(l.Size.Width, stride - x);
        for (int y = 0; y < l.Size.Height; y++) Marshal.Copy((int[])(object)px, y * stride + x, l.Address + y * l.RowBytes, n);
    }

    /// <summary>A block as the game shows it in a slot, or null when the app draws its own.</summary>
    public static Bitmap? Icon(string block)
    {
        if (Blocks is not { } b) return null;
        if (Icons.TryGetValue(block, out var known)) return known;
        var i = VoxScene.Icon(b, block, 96);
        return Icons[block] = i.Pixels.All(p => p == 0) ? null : Picture(i.Pixels, i.W, i.H);
    }

    /// <summary>One frame of a picture, in a colour if given.</summary>
    public static WriteableBitmap Flat(Tex t, uint? color = null)
    {
        var o = new uint[t.W * t.H];
        for (int i = 0; i < o.Length; i++)
        {
            uint a = t.Rgba[i * 4 + 3], r = t.Rgba[i * 4], g = t.Rgba[i * 4 + 1], b = t.Rgba[i * 4 + 2];
            if (color is { } c) (r, g, b) = (c >> 16 & 255, c >> 8 & 255, c & 255);
            o[i] = a << 24 | r * a / 255 << 16 | g * a / 255 << 8 | b * a / 255;
        }
        return Picture(o, t.W, t.H);
    }
}

/// <summary>What the players of the open server look like.</summary>
static class Players
{
    static readonly ConcurrentDictionary<string, (string? Uuid, DateTime At)> Ids = new();

    /// <summary>The folder of the server that's showing. Its files tell which account a name belongs to.</summary>
    public static string Folder { get; set; } = "";

    static string? Uuid(string name)
    {
        // A new player's id is only in the server's files a moment after joining, so an unknown one is looked up again.
        var key = Folder + "|" + name;
        if (Ids.TryGetValue(key, out var k) && (k.Uuid != null || DateTime.UtcNow - k.At < TimeSpan.FromSeconds(3))) return k.Uuid;
        var id = Skins.Uuid(Folder, name);
        Ids[key] = (id, DateTime.UtcNow);
        return id;
    }

    /// <summary>The skin to draw right now: the player's own once it's here, until then the one the game gives a new player.</summary>
    public static (Tex? Tex, bool Slim) Now(string name)
    {
        var id = Uuid(name);
        var skin = id != null && Skins.Get(id) is { IsCompletedSuccessfully: true, Result: { } own } ? own : Game.Blocks is { } b ? Skins.Default(id, b.Assets) : null;
        return (skin?.Tex, skin?.Slim ?? false);
    }

    /// <summary>The same, once it's as good as it gets.</summary>
    public static Skin? Best(string name) => Now(name) is (var t, var slim) && t != null ? new(t, slim) : null;

    /// <summary>A player's face. Without a skin or an installed game it's their first letter.</summary>
    public static Border Face(string name, double size)
    {
        var letter = new TextBlock { Text = name[..1].ToUpperInvariant(), FontSize = size > 60 ? 32 : 16, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        var img = new Image { Width = size, Height = size };
        RenderOptions.SetBitmapInterpolationMode(img, BitmapInterpolationMode.None);
        void Show() { if (Now(name).Tex is { } t) { img.Source = Game.Picture(Skins.Face(t), 8, 8); letter.IsVisible = false; } }
        Show();
        if (Uuid(name) is { } id && Skins.Get(id) is { IsCompleted: false } wait) _ = wait.ContinueWith(_ => Dispatcher.UIThread.Post(Show), TaskScheduler.Default);
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(6), ClipToBounds = true, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Child = new Panel { Children = { letter, img } } }.Paint(Border.BackgroundProperty, "Line");
    }
}

/// <summary>A player in 3D on a block of grass, who breathes, waves hello and looks at the pointer.</summary>
class Hero : Control
{
    readonly string _name;
    readonly DispatcherTimer _timer;
    readonly double _start = Land3D.Time;
    static (Blocks Of, WriteableBitmap Image)? _foot;
    WriteableBitmap? _body;
    uint[]? _pixels;
    System.Numerics.Vector2 _look, _to;
    bool _busy;

    public Hero(string name)
    {
        _name = name;
        (Width, Height, IsHitTestVisible) = (190, 322, false);
        Avalonia.Automation.AutomationProperties.SetName(this, $"{name}'s skin");
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.MediumQuality);
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background, (_, _) => _ = Step());
        _timer.Stop();
        AttachedToVisualTree += (_, _) => { if (TopLevel.GetTopLevel(this) is { } top) top.PointerMoved += Look; _timer.Start(); _ = Step(); };
        DetachedFromVisualTree += (_, e) => { (e.Root as TopLevel)!.PointerMoved -= Look; _timer.Stop(); };
    }

    void Look(object? s, Avalonia.Input.PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        float F(double v) => (float)Math.Clamp(v, -1, 1);
        _to = new(F((p.X - Width / 2) / 430), F((p.Y - 75) / 350));
    }

    async Task Step()
    {
        if (_busy || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) is Window { WindowState: WindowState.Minimized } || Players.Best(_name) is not { } skin) return;
        if (Motion.Off && _body != null) { _timer.Interval = TimeSpan.FromSeconds(2); } // only for a skin that arrives late
        _busy = true;
        try
        {
            if (Game.Blocks is { } b && _foot?.Of != b) _foot = (b, Game.Picture(await Task.Run(() => Scenes.Foot(b)), 460, 780));
            _look += (_to - _look) * .2f;
            var (t, look) = (Land3D.Time, _look);
            _pixels = await Task.Run(() => Scenes.Hero(skin, t, look, t - _start, _pixels));
            if (_body == null) _body = Game.Picture(_pixels, 420, 580); else Game.Copy(_pixels, 420, 0, _body);
            InvalidateVisual();
        }
        finally { _busy = false; }
    }

    public override void Render(DrawingContext ctx)
    {
        var k = Width / 460;
        if (Game.Blocks != null && _foot is { } f) ctx.DrawImage(f.Image, new Rect(0, 0, Width, 780 * k));
        if (_body != null) ctx.DrawImage(_body, new Rect(20 * k, 70 * k, 420 * k, 580 * k));
    }
}

/// <summary>Pictures of items, drawn once and kept.</summary>
static class Items
{
    public record Picture(IImage? Image, string Name, bool Flat);
    static readonly Dictionary<string, Picture> Known = [];
    static Blocks? _of;

    /// <summary>Draws every item that isn't known yet. Mods' items come from the server's own mods folder, whose files are only open while that runs.</summary>
    public static async Task<Dictionary<string, Picture>> Get(IEnumerable<string> ids, string modsDir)
    {
        if (_of != Game.Blocks) { Known.Clear(); _of = Game.Blocks; }
        var (all, blocks, jar) = (ids.Distinct().ToList(), Game.Blocks, Game.Jar);
        string Key(string id) => id.StartsWith("minecraft:") ? id : modsDir + "|" + id;
        var todo = all.Where(i => !Known.ContainsKey(Key(i))).ToList();
        if (todo.Count > 0)
        {
            var drawn = await Task.Run(() =>
            {
                var o = new List<(string Id, (uint[] Pixels, int W, int H)? Px, string Name)>();
                void Draw(IEnumerable<string> which, Blocks b) { var p = new ItemPictures(b); foreach (var i in which) try { o.Add((i, p.Draw(i, 64), p.Name(i))); } catch (Exception e) when (e is not OutOfMemoryException) { } } // a mod's files can be wrong in any way: that item only shows its name
                if (blocks != null) Draw(todo.Where(i => i.StartsWith("minecraft:")), blocks);
                else o.AddRange(todo.Where(i => i.StartsWith("minecraft:")).Select(i => (i, ((uint[], int, int)?)null, ItemPictures.NameOf(null, i))));
                var modded = todo.Where(i => !i.StartsWith("minecraft:")).ToList();
                if (modded.Count > 0)
                {
                    var mods = Directory.Exists(modsDir) ? Directory.GetFiles(modsDir, "*.jar") : [];
                    using var a = new GameAssets(mods.Prepend(jar).Where(j => j != ""));
                    Draw(modded, new Blocks(a));
                }
                return o;
            });
            foreach (var (id, px, name) in drawn) Known[Key(id)] = new(px is var (p, w, h) ? Game.Picture(p, w, h) : null, name, px?.W < 64);
        }
        return all.ToDictionary(i => i, i => Known.GetValueOrDefault(Key(i)) ?? new(null, ItemPictures.NameOf(null, i), false));
    }
}

/// <summary>What's far behind a page: the biome up to the horizon, or a wall of blocks.</summary>
class Backdrop : Control
{
    // One block per page for the wall.
    static readonly string[] Walls = ["blue_ice", "deepslate_tiles", "netherrack", "cherry_leaves", "grass_block_top", "end_stone", "tuff_bricks", "stone_bricks", "prismarine_bricks", "terracotta"];
    static readonly LinearGradientBrush Fade = new() { StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(0, 1, RelativeUnit.Relative), GradientStops = { new(Colors.Black, 0), new(Colors.Transparent, .72) } };

    record Picture(IImage Image, string Key);

    readonly Dictionary<int, Picture> _far = [];
    readonly DispatcherTimer _settle;
    int _page = -1, _old = -1, _job;
    double _in = 1;
    (Bitmap Image, string Key)? _clouds;

    public Backdrop()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        _settle = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) => { _settle!.Stop(); Draw(); });
        _settle.Stop();
        SizeChanged += (_, _) => { _settle.Stop(); _settle.Start(); };
    }

    static string Mode => AppSettings.Current.Background;
    string Key => $"{Mode} {(int)Bounds.Width}x{(int)Bounds.Height} {Game.Jar}";

    public void Reset() { _far.Clear(); _clouds = null; (_old, _in) = (-1, 0); InvalidateVisual(); Draw(); }

    public void Show(int page)
    {
        (_old, _page, _in) = (_page, page, 0);
        Draw();
    }

    /// <summary>Works out the open page's background away from the window's own thread, once per size.</summary>
    async void Draw()
    {
        if (_page < 0 || Bounds.Width < 1 || Game.Blocks is not { } blocks || !Game.Scenic) { _in = 1; InvalidateVisual(); return; }
        var (page, key, w, h, blur, job) = (_page, Key, (int)Bounds.Width, (int)Bounds.Height, Mode == "Blurred", ++_job);
        if (_far.GetValueOrDefault(page)?.Key != key)
        {
            var shrink = blur ? 2 : 1;
            var (px, clouds) = await Task.Run(() =>
            {
                var p = Scenes.Draw(Scenes.Fars[page], blocks, w, h, shrink);
                if (blur) Scenes.Blur(p, w / shrink, h / shrink, 4);
                return (p, Clouds(blur));
            });
            if (blocks != Game.Blocks || key != Key) return;
            _far[page] = new(Game.Picture(px, w / shrink, h / shrink), key);
            _clouds = (clouds, key);
            foreach (var k in _far.Keys.Where(k => k != _page && k != _old && k != page).Skip(3).ToList()) _far.Remove(k);
            if (job != _job) return;
        }
        // Only a page change fades in. After a resize the new picture just takes the old one's place, or the screen would flash.
        if (_in > 0) { InvalidateVisual(); return; }
        Motion.Run(this, this, "in", 400, 0, Motion.Out, t => { _in = t; InvalidateVisual(); });
    }

    const int CloudWidth = 1920;

    /// <summary>Blocky clouds on a strip that ends the way it begins, so it can slide for ever.</summary>
    static Bitmap Clouds(bool blur)
    {
        const int N = 80, w = 24, h = 9, up = 9, H = 190, pad = 48;
        static double Puff(int a, int d)
        {
            double k = ((a % N) + N) % N / 5.0, g = d / 2.2, f = k - Math.Floor(k), v = g - Math.Floor(g), t = f * f * (3 - 2 * f);
            int i = (int)k, j = (int)g;
            double Q(int p, int e) => Vox.Hash(p % 16, e, 77);
            return (Q(i, j) * (1 - t) + Q(i + 1, j) * t) * (1 - v) + (Q(i, j + 1) * (1 - t) + Q(i + 1, j + 1) * t) * v;
        }
        static bool On(int a, int d) => d is > 0 and < 16 && Puff(a, d) > .6;
        using var wide = new SKBitmap(new SKImageInfo(CloudWidth + 2 * pad, H, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(wide))
        {
            c.Clear();
            using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.StrokeAndFill, StrokeWidth = .8f };
            void Side(uint color, params (int X, int Y)[] at) { using var p = new SKPath(); p.AddPoly([.. at.Select(q => new SKPoint(q.X, q.Y))]); paint.Color = new SKColor(color); c.DrawPath(p, paint); }
            for (int d = 0; d < 17; d++)
                for (int a = -4; a <= N + 4; a++)
                {
                    if (((a + d) & 1) != 0 || !On(a, d)) continue;
                    int X = pad + a * w, Y = 14 + d * h;
                    Side(0xFFFFFFFF, (X, Y - h), (X + w, Y), (X, Y + h), (X - w, Y));
                    if (!On(a - 1, d + 1)) Side(0xFFE3EAF6, (X - w, Y), (X, Y + h), (X, Y + h + up), (X - w, Y + up));
                    if (!On(a + 1, d + 1)) Side(0xFFCFDAEC, (X + w, Y), (X, Y + h), (X, Y + h + up), (X + w, Y + up));
                }
        }
        var all = MemoryMarshal.Cast<byte, uint>(wide.GetPixelSpan()).ToArray();
        if (blur) Scenes.Blur(all, wide.Width, H, 6);
        var b = new WriteableBitmap(new PixelSize(CloudWidth, H), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        Game.Copy(all, wide.Width, pad, b);
        return b;
    }

    public override void Render(DrawingContext ctx)
    {
        if (Game.Blocks == null || _page < 0) return;
        if (_in < 1 && _old >= 0) Page(ctx, _old, 1); // stays underneath until the new one covers it
        Page(ctx, _page, _in);
    }

    void Page(DrawingContext ctx, int page, double solid)
    {
        var all = new Rect(Bounds.Size);
        if (Mode == "Block wall" && Game.Blocks!.Assets.Texture("block/" + Walls[page]) is { } t)
        {
            using (ctx.PushOpacity(solid))
            {
                ctx.FillRectangle(new SolidColorBrush(Color.Parse(Biome.All[page].Bg)), all);
                using (ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
                using (ctx.PushOpacity(.2))
                    ctx.FillRectangle(new ImageBrush(Wall(t, page)) { TileMode = TileMode.Tile, DestinationRect = new RelativeRect(0, 0, 64, 64, RelativeUnit.Absolute) }, all);
            }
            return;
        }
        if (!Game.Scenic || !_far.TryGetValue(page, out var p)) return;
        var f = Scenes.Fars[page];
        using var _ = ctx.PushOpacity(solid);
        ctx.DrawImage(p.Image, all);
        if (f.Clouds && _clouds is var (clouds, _))
            using (ctx.PushOpacity(page == Biome.Today ? .5 : .82))
                for (var x = -(Land3D.Time / 260 % 1) * CloudWidth; x < all.Width; x += CloudWidth) ctx.DrawImage(clouds, new Rect(x, 0, CloudWidth, clouds.Size.Height));
        if (f.Rays)
        {
            // Light from the surface, sliding sideways one repeat every 24 seconds.
            var x = -(Land3D.Time / 24 % 1) * 280.4;
            Color C(byte a, byte r = 201, byte g = 251) => Color.FromArgb(a, r, g, 255);
            using (ctx.PushOpacityMask(Fade, all))
                ctx.FillRectangle(new LinearGradientBrush { SpreadMethod = GradientSpreadMethod.Repeat, StartPoint = new(x, 0, RelativeUnit.Absolute), EndPoint = new(x + 260 * .927, 260 * .3746, RelativeUnit.Absolute),
                    GradientStops = { new(C(0), 0), new(C(0), .27), new(C(28), .35), new(C(28), .5), new(C(0), .58), new(C(0), 1) } }, all);
        }
    }

    readonly Dictionary<int, WriteableBitmap> _wall = [];
    WriteableBitmap Wall(Tex t, int page) => _wall.TryGetValue(page, out var b) ? b : _wall[page] = Game.Flat(t, null);
}

/// <summary>The 3D land in front of the background. It stands in strips, so on a page change the old land sinks and the new one rises in a wave.</summary>
class Land3D : Control
{
    const int Scale = 2, Strip = 64; // a strip is 64 wide, drawn at twice the size so it stays sharp on dense screens

    class Drawn(int page, double width, Baked picture, Stage stage, Projection view, WriteableBitmap[] strips)
    {
        public readonly int Page = page;
        public readonly double Width = width;
        public readonly Baked Picture = picture;
        public readonly Stage Stage = stage;
        public readonly Projection View = view;
        public readonly WriteableBitmap[] Strips = strips;
        public readonly double[] Down = [.. Enumerable.Repeat(1.0, strips.Length)], From = new double[strips.Length];
        public double Life; // how solid the moving things are
        public bool Up;
        public string Who = "";
        public List<Func<double, Mover>> Movers = [];
        public (Rect At, WriteableBitmap Image)?[] Shown = [];
        public uint[]?[] Buffers = []; // each creature's pixels, used again for its next picture
    }

    /// <summary>Seconds on the clock everything moves by. It stands still when Windows' animations are off.</summary>
    public static double Time => Motion.Off ? 7 : Clock.Elapsed.TotalSeconds;
    static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

    readonly List<Drawn> _lands = []; // the open one last
    readonly Dictionary<(string, uint?), WriteableBitmap?> _motes = [];
    readonly DispatcherTimer _timer, _settle;
    int _page = -1, _job, _turn;
    double _origin;
    bool _busy;
    IReadOnlyList<string> _online = [];
    (Rect At, WriteableBitmap Image)? _crystal;

    /// <summary>What slides along with the land's clock, like the clouds.</summary>
    public Backdrop? Behind { get; set; }

    public Land3D()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.MediumQuality);
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background, (_, _) => _ = Step());
        _timer.Stop();
        _settle = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) => { _settle!.Stop(); if (_lands.LastOrDefault()?.Width != Math.Ceiling(Bounds.Width)) _ = Build(false); });
        _settle.Stop();
        SizeChanged += (_, _) => { _settle.Stop(); _settle.Start(); };
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    /// <summary>Who's on the server. They stand on the Today page.</summary>
    public void Online(IEnumerable<string> names) => _online = [.. names.Take(Scenes.MostPlayers)];

    public void Reset() { _lands.Clear(); _motes.Clear(); _crystal = null; InvalidateVisual(); if (_page >= 0) _ = Build(true); }

    public void Show(int page, double x)
    {
        if (page == _page) return;
        (_page, _origin) = (page, x);
        _ = Build(true);
    }

    async Task Build(bool wave)
    {
        var job = ++_job;
        if (Game.Blocks is not { } blocks || Bounds.Width < 1) return;
        var (page, width) = (_page, Math.Ceiling(Bounds.Width));
        if (wave && _lands.Count > 0) { Wave(null); }
        var land = _lands.FirstOrDefault(l => l.Page == page && l.Width == width);
        if (land == null)
        {
            var (p, g, v) = await Task.Run(() => Scenes.Draw(Scenes.Lands[page], blocks, width, Scale, Players.Now));
            if (job != _job || blocks != Game.Blocks) return;
            var strips = new WriteableBitmap[(p.W + Strip * Scale - 1) / (Strip * Scale)];
            for (int i = 0; i < strips.Length; i++)
            {
                strips[i] = new WriteableBitmap(new PixelSize(Math.Min(Strip * Scale, p.W - i * Strip * Scale), p.H), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
                Game.Copy(p.Pixels, p.W, i * Strip * Scale, strips[i]);
            }
            land = new(page, width, p, g, v, strips);
            // After a resize the creatures stay on screen until their next picture is drawn.
            if (!wave && _lands.FirstOrDefault(l => l.Page == page) is { } was) land.Shown = was.Shown;
            _lands.RemoveAll(l => l.Page == page);
            if (!wave) { Array.Clear(land.Down); land.Life = 1; land.Up = true; }
        }
        _lands.Remove(land);
        _lands.Add(land);
        if (_lands.Count > 3) _lands.RemoveAt(0); // each takes tens of MB, and drawing one again takes a moment
        if (wave) Wave(land); else InvalidateVisual();
    }

    /// <summary>Raises this land and sinks every other, each strip a little later the further it is from the pressed tab.</summary>
    void Wave(Drawn? up)
    {
        foreach (var l in _lands) { l.Up = l == up; l.Down.CopyTo(l.From, 0); }
        var life = _lands.ToDictionary(l => l, l => l.Life);
        Motion.Run(this, this, "wave", 1300, 0, new Avalonia.Animation.Easings.LinearEasing(), t =>
        {
            var ms = t * 1300;
            foreach (var l in _lands)
            {
                for (int i = 0; i < l.Down.Length; i++)
                {
                    var q = Math.Clamp((ms - Math.Min(480, Math.Abs(i - _origin / Strip) * 12) - (l.Up ? 40 : 0)) / (l.Up ? 440 : 280), 0, 1);
                    l.Down[i] = l.Up ? l.From[i] * (1 - Motion.Out.Ease(q)) : l.From[i] + (1 - l.From[i]) * Motion.InOut.Ease(q);
                }
                var from = life.GetValueOrDefault(l);
                l.Life = l.Up ? from + (1 - from) * Math.Clamp((ms - 400) / 300, 0, 1) : from * (1 - Math.Clamp(ms / 120, 0, 1));
            }
            InvalidateVisual();
        });
    }

    /// <summary>One picture further: moving textures 20 times a second as in the game, creatures and sparks as often as the screen gets drawn.</summary>
    async Task Step()
    {
        if (_busy || Game.Blocks is not { } blocks || !IsEffectivelyVisible || _lands.LastOrDefault() is not { Up: true } l || TopLevel.GetTopLevel(this) is not Window w || w.WindowState == WindowState.Minimized) return;
        if (Motion.Off && l.Shown.Length == l.Movers.Count && l.Who == string.Join(',', _online) && _turn++ % 30 != 0) return;
        if (!w.IsActive && _turn++ % 3 != 0) return; // calmer while you're playing
        _busy = true;
        try
        {
            var who = string.Join(',', _online);
            var land = Scenes.Lands[l.Page];
            if (land.Movers != null && (l.Who != who || l.Movers.Count == 0)) {
                (l.Who, l.Movers) = (who, land.Movers(l.Stage, _online));
                l.Buffers = new uint[]?[l.Movers.Count];
            }
            var (t, movers) = (Time, l.Movers);
            var touched = new bool[l.Strips.Length];
            var (moved, crystal) = await Task.Run(() =>
            {
                l.Picture.Tick(Math.Floor(t * 20), x => touched[x / (Strip * Scale)] = true);
                return (movers.Select((m, i) => { var d = Scenes.Draw(m(t), l.Stage, l.Picture, l.View, Scale, l.Buffers[i]); l.Buffers[i] = d?.Pixels; return d; }).ToArray(), l.Page == Biome.Mods ? Crystal(blocks, l, t) : null);
            });
            for (int i = 0; i < touched.Length; i++) if (touched[i]) Game.Copy(l.Picture.Pixels, l.Picture.W, i * Strip * Scale, l.Strips[i]);
            if (l.Shown.Length != moved.Length) l.Shown = new (Rect, WriteableBitmap)?[moved.Length];
            for (int i = 0; i < moved.Length; i++) l.Shown[i] = Put(l.Shown[i], moved[i]);
            _crystal = Put(_crystal, crystal);
            InvalidateVisual();
            Behind?.InvalidateVisual();
        }
        finally { _busy = false; }
    }

    static (Rect, WriteableBitmap)? Put((Rect At, WriteableBitmap Image)? old, (uint[] Pixels, int W, int H, int X, int Y)? now)
    {
        if (now is not var (px, w, h, x, y)) return null;
        var at = new Rect((double)x / Scale, (double)y / Scale, (double)w / Scale, (double)h / Scale);
        if (old is not { } o || o.Image.PixelSize != new PixelSize(w, h)) return (at, Game.Picture(px, w, h));
        Game.Copy(px, w, 0, o.Image);
        return (at, o.Image);
    }

    static (uint[], int, int, int, int)? Crystal(Blocks blocks, Drawn l, double t)
    {
        if (blocks.Assets.Texture("entity/end_crystal/end_crystal") is not { } tex) return null;
        const int w = 132 * Scale, h = 118 * Scale;
        var b = Vox.Bake(Creatures.Crystal(tex, t), Vox.Iso(w / 2, h / 2, 25 / 16f * Scale), w, h);
        return (b.Pixels, w, h, (int)((l.Width / 2 + l.Stage.Sx(96) - 66) * Scale), l.Picture.H - (352 + 118) * Scale);
    }

    WriteableBitmap? MotePicture(string name, uint? color)
    {
        if (_motes.TryGetValue((name, color), out var b)) return b;
        return _motes[(name, color)] = Game.Blocks?.Assets.Texture("particle/" + name) is { } t ? Game.Flat(t, color) : null;
    }

    public override void Render(DrawingContext ctx)
    {
        if (Game.Blocks == null) return;
        foreach (var l in _lands)
        {
            if (!l.Up && l.Down.All(d => d >= 1)) continue;
            double h = l.Picture.H / (double)Scale, top = Bounds.Height - h, left = Math.Round((Bounds.Width - l.Width) / 2);
            for (int i = 0; i < l.Strips.Length; i++)
                if (l.Down[i] < 1) ctx.DrawImage(l.Strips[i], new Rect(left + i * Strip, top + Math.Round(l.Down[i] * h), l.Strips[i].PixelSize.Width / (double)Scale, h));
            if (l.Life <= 0) continue;
            using var _ = ctx.PushOpacity(l.Life);
            foreach (var m in l.Shown) if (m is var (at, image)) ctx.DrawImage(image, at.Translate(new Vector(left, top)));
            if (l.Page == Biome.Mods && _crystal is var (c, picture)) ctx.DrawImage(picture, c.Translate(new Vector(left, top)));
            if (!l.Up || Scenes.Lands[l.Page].Motes is not { } motes) continue;
            using var __ = ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None });
            foreach (var m in motes(l.Stage, Time, l.Width, h, h - Bounds.Height))
                if (m.Alpha > .01 && MotePicture(m.Tex, m.Color) is { } p)
                    using (ctx.PushOpacity(Math.Min(1, m.Alpha)))
                        ctx.DrawImage(p, new Rect(left + Math.Round(m.X), top + Math.Round(m.Y), p.PixelSize.Width * m.Size, p.PixelSize.Height * m.Size));
        }
    }
}
