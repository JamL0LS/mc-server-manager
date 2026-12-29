using System.Buffers;
using System.Collections.Concurrent;
using System.Numerics;
using System.Text.Json.Nodes;

namespace ServerManager.Core;

/// <summary>One flat piece of a scene: a corner, two sides, the picture on it and how much light it gets (one colour, or one per corner).</summary>
public sealed class Quad
{
    public Vector3 O, U, V;
    public float U0, V0, U1, V1;
    public required Tex T;
    public required float[] L;
    public float Lift;
    public int Phase;
}

public delegate Vector3 Projection(Vector3 p);

/// <summary>3D block pictures drawn pixel by pixel. x and y of a projected point are pixels, z is how near it is.</summary>
public static class Vox
{
    /// <summary>A cube seen from the game's 30 degree angle is 32 wide and 19.6 tall.</summary>
    public const float Up = 19.6f;

    public static Projection Iso(float ox, float oy, float s) => p => new(ox + 16 * s * (p.X - p.Z), oy + 8 * s * (p.X + p.Z) - Up * s * p.Y, p.X + p.Z + p.Y * 16 / Up);

    public static Projection Camera(float ox, float oy, float s, float yaw, float pitch)
    {
        var (n, c) = MathF.SinCos(yaw);
        var (P, C) = MathF.SinCos(pitch);
        return p => { var h = p.X * n + p.Z * c; return new(ox + s * (p.X * c - p.Z * n), oy + s * (h * P - p.Y * C), h * C + p.Y * P); };
    }

    interface ISink { void Put(int p, int texel, float z, float r, float g, float b); }

    /// <summary>Goes over every pixel of one piece: which texel it shows, how near it is and how much light it gets.</summary>
    static void Scan<S>(Quad q, Projection proj, int w, int h, ref S sink) where S : struct, ISink
    {
        Vector3 o = proj(q.O), a = proj(q.O + q.U) - o, b = proj(q.O + q.V) - o;
        var det = a.X * b.Y - a.Y * b.X;
        if (Math.Abs(det) < .02f) return;
        int x0 = Math.Max(0, (int)MathF.Floor(o.X + Math.Min(0, a.X) + Math.Min(0, b.X))), x1 = Math.Min(w - 1, (int)MathF.Ceiling(o.X + Math.Max(0, a.X) + Math.Max(0, b.X)));
        int y0 = Math.Max(0, (int)MathF.Floor(o.Y + Math.Min(0, a.Y) + Math.Min(0, b.Y))), y1 = Math.Min(h - 1, (int)MathF.Ceiling(o.Y + Math.Max(0, a.Y) + Math.Max(0, b.Y)));
        var t = q.T;
        float du = q.U1 - q.U0, dv = q.V1 - q.V0, nu = Math.Max(1, MathF.Round(Math.Abs(du))), nv = Math.Max(1, MathF.Round(Math.Abs(dv))), z0 = o.Z + q.Lift;
        var l = q.L;
        var flat = l.Length == 3;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float px = x + .5f - o.X, py = y + .5f - o.Y, u = (px * b.Y - py * b.X) / det + 1e-5f, v = (py * a.X - px * a.Y) / det + 1e-5f;
                if (u < 0 || u >= 1.00001f || v < 0 || v >= 1.00001f) continue;
                int tx = Math.Clamp((int)MathF.Floor(q.U0 + du * u), 0, t.W - 1), ty = Math.Clamp((int)MathF.Floor(q.V0 + dv * v), 0, t.H - 1);
                var z = z0 + u * a.Z + v * b.Z;
                if (flat) { sink.Put(y * w + x, ty * t.W + tx, z, l[0], l[1], l[2]); continue; }
                // Light changes per texel, not per pixel, so it keeps the blocky look.
                float su = (MathF.Floor(u * nu) + .5f) / nu, sv = (MathF.Floor(v * nv) + .5f) / nv, A = (1 - su) * (1 - sv), B = su * (1 - sv), C = (1 - su) * sv, E = su * sv;
                sink.Put(y * w + x, ty * t.W + tx, z, A * l[0] + B * l[3] + C * l[6] + E * l[9], A * l[1] + B * l[4] + C * l[7] + E * l[10], A * l[2] + B * l[5] + C * l[8] + E * l[11]);
            }
    }

    struct Hard(float[] z, int[] quad, int[] texel, Vector3[] light) : ISink
    {
        public int K;
        public byte[] D = null!;
        public readonly void Put(int p, int tx, float d, float r, float g, float b)
        {
            if (d < z[p] - 1e-4f || D[tx * 4 + 3] < 128) return;
            (z[p], quad[p], texel[p], light[p]) = (d, K, tx, new(r, g, b));
        }
    }

    record struct Soft(int P, int K, int Tx, float Z, Vector3 L);

    struct See(float[] z, List<Soft> list, float[]? front) : ISink
    {
        public int K;
        public Tex T = null!;
        public readonly void Put(int p, int tx, float d, float r, float g, float b)
        {
            if (d < z[p] - 1e-4f || (T.Frames == 1 && T.Rgba[tx * 4 + 3] < 8)) return;
            list.Add(new(p, K, tx, d, new(r, g, b)));
            if (front != null && T.Rgba[tx * 4 + 3] >= 128 && d > front[p]) front[p] = d;
        }
    }

    /// <summary>Draws a scene once. After that only the pixels that show a moving picture are painted again, with Tick.
    /// Start can fill in how near things are that already stand there. Into is an array to use again, for what's drawn many times a second.</summary>
    public static Baked Bake(List<Quad> quads, Projection proj, int w, int h, bool keepDepth = false, Action<float[]>? start = null, uint[]? into = null)
    {
        int n = w * h;
        // Only small pictures (creatures, many times a second) share their arrays: the pool would hold on to a whole scene's 100 MB for good.
        var small = n <= 1 << 19;
        T[] Rent<T>() => small ? ArrayPool<T>.Shared.Rent(n) : new T[n];
        void Return<T>(T[] a) { if (small) ArrayPool<T>.Shared.Return(a); }
        var (z, quad, texel, light) = (Rent<float>(), Rent<int>(), Rent<int>(), Rent<Vector3>());
        Array.Fill(z, -1e9f, 0, n);
        Array.Fill(quad, -1, 0, n);
        start?.Invoke(z);
        var hard = new Hard(z, quad, texel, light);
        for (int k = 0; k < quads.Count; k++)
        {
            var t = quads[k].T;
            if (t.Thin || (t.Frames > 1 && t.Cut)) continue;
            (hard.K, hard.D) = (k, t.Rgba);
            Scan(quads[k], proj, w, h, ref hard);
        }
        var front = keepDepth ? z.AsSpan(0, n).ToArray() : null;
        var soft = new List<Soft>();
        var see = new See(z, soft, front);
        for (int k = 0; k < quads.Count; k++)
        {
            var t = quads[k].T;
            if (!t.Thin && !(t.Frames > 1 && t.Cut)) continue;
            (see.K, see.T) = (k, t);
            Scan(quads[k], proj, w, h, ref see);
        }
        // See-through pieces per pixel, far to near. The place in the list settles a tie, so the order never flickers.
        var order = soft.Select((s, i) => (s, i)).ToArray();
        Array.Sort(order, (a, b) => a.s.P != b.s.P ? a.s.P.CompareTo(b.s.P) : a.s.Z != b.s.Z ? a.s.Z.CompareTo(b.s.Z) : a.i.CompareTo(b.i));

        var px = into?.Length == n ? into : new uint[n];
        Array.Clear(px);
        var pixels = new List<int>();
        var from = new List<int>();
        var layers = new List<Layer>();
        int e = 0;
        for (int p = 0; p < n; p++)
        {
            int s0 = e;
            while (e < order.Length && order[e].s.P == p) e++;
            var k = quad[p];
            if (k < 0 && s0 == e) continue;
            var moves = k >= 0 && quads[k].T.Frames > 1;
            for (int i = s0; i < e && !moves; i++) moves = quads[order[i].s.K].T.Frames > 1;
            if (moves)
            {
                pixels.Add(p);
                from.Add(layers.Count);
                if (k >= 0) layers.Add(new(k, texel[p], light[p]));
                for (int i = s0; i < e; i++) layers.Add(new(order[i].s.K, order[i].s.Tx, order[i].s.L));
                continue;
            }
            Vector3 c = default;
            float A = 0;
            if (k >= 0) { var d = quads[k].T.Rgba; var o = texel[p] * 4; c = new Vector3(d[o], d[o + 1], d[o + 2]) * light[p]; A = 1; }
            for (int i = s0; i < e; i++)
            {
                var s = order[i].s;
                var d = quads[s.K].T.Rgba;
                var o = s.Tx * 4;
                var a = d[o + 3] / 255f;
                c = c * (1 - a) + new Vector3(d[o], d[o + 1], d[o + 2]) * s.L * a;
                A = A * (1 - a) + a;
            }
            px[p] = Pack(c, A);
        }
        from.Add(layers.Count);
        Return(z);
        Return(quad);
        Return(texel);
        Return(light);
        return new Baked(px, w, h, front, quads, [.. pixels], [.. from], [.. layers]);
    }

    internal readonly record struct Layer(int K, int Tx, Vector3 L);

    /// <summary>Colours already multiplied by how solid the pixel is, as the screen wants them (BGRA).</summary>
    internal static uint Pack(Vector3 c, float a)
    {
        var A = (uint)Math.Clamp(a * 255 + .5f, 0, 255);
        uint C(float v) => (uint)Math.Clamp(v, 0, A);
        return A << 24 | C(c.X) << 16 | C(c.Y) << 8 | C(c.Z);
    }

    public static double Hash(int x, int y, int s = 0)
    {
        unchecked
        {
            // Same numbers as the design's JavaScript, so things stand in the same places.
            var h = (int)(uint)(long)((double)x * 374761393 + (double)y * 668265263 + (double)s * 2147483647) * 1274126177;
            h = (h ^ (int)((uint)h >> 13)) * 1274126177;
            return ((uint)h ^ ((uint)h >> 16)) / 4294967296.0;
        }
    }

    public static double Hash(double x, double y, int s = 0) => Hash((int)Math.Floor(x), (int)Math.Floor(y), s);

    public static double Noise(double x, double y, int s)
    {
        int i = (int)Math.Floor(x), j = (int)Math.Floor(y);
        double f = x - i, g = y - j, a = f * f * (3 - 2 * f), b = g * g * (3 - 2 * g);
        return (Hash(i, j, s) * (1 - a) + Hash(i + 1, j, s) * a) * (1 - b) + (Hash(i, j + 1, s) * (1 - a) + Hash(i + 1, j + 1, s) * a) * b;
    }
}

/// <summary>A drawn scene.</summary>
public sealed class Baked
{
    readonly List<Quad> _quads;
    readonly int[] _pixels, _from;
    readonly Vox.Layer[] _layers;
    readonly int[] _live, _last, _fa, _fb;
    readonly float[] _mix;
    readonly bool[] _changed;

    public uint[] Pixels { get; }
    public int W { get; }
    public int H { get; }
    /// <summary>How near each pixel is, for things that move in front of or behind it.</summary>
    public float[]? Depth { get; }
    public bool Moves => _pixels.Length > 0;

    internal Baked(uint[] px, int w, int h, float[]? depth, List<Quad> quads, int[] pixels, int[] from, Vox.Layer[] layers)
    {
        (Pixels, W, H, Depth, _quads, _pixels, _from, _layers) = (px, w, h, depth, quads, pixels, from, layers);
        _live = [.. layers.Select(l => l.K).Distinct().Where(k => quads[k].T.Frames > 1)];
        _last = new int[quads.Count];
        Array.Fill(_last, -1);
        (_fa, _fb, _mix, _changed) = (new int[quads.Count], new int[quads.Count], new float[quads.Count], new bool[quads.Count]);
        Tick(0);
    }

    /// <summary>Moves the pictures to a game tick (20 a second). Reports each changed pixel's column to touched, and returns whether anything changed.</summary>
    public bool Tick(double tick, Action<int>? touched = null)
    {
        var any = false;
        foreach (var k in _live)
        {
            var t = _quads[k].T;
            var (a, b, m, id) = t.At(tick + _quads[k].Phase);
            any |= _changed[k] = id != _last[k];
            var size = t.W * t.H * 4;
            (_last[k], _fa[k], _fb[k], _mix[k]) = (id, a * size, b * size, m);
        }
        if (!any) return false;
        int lastColumn = -1;
        for (int i = 0; i < _pixels.Length; i++)
        {
            int e0 = _from[i], e1 = _from[i + 1];
            var go = false;
            for (int e = e0; e < e1 && !go; e++) go = _changed[_layers[e].K];
            if (!go) continue;
            Vector3 c = default;
            float A = 0;
            for (int e = e0; e < e1; e++)
            {
                ref readonly var l = ref _layers[e];
                var d = _quads[l.K].T.Rgba;
                int o = l.Tx * 4, x = _fa[l.K] + o, y = _fb[l.K] + o;
                float m = _mix[l.K], w = 1 - m, a = (d[x + 3] * w + d[y + 3] * m) / 255f;
                if (a < .02f) continue;
                c = c * (1 - a) + new Vector3(d[x] * w + d[y] * m, d[x + 1] * w + d[y + 1] * m, d[x + 2] * w + d[y + 2] * m) * l.L * a;
                A = A * (1 - a) + a;
            }
            Pixels[_pixels[i]] = Vox.Pack(c, A);
            if (touched != null && _pixels[i] % W is var column && column != lastColumn) touched(lastColumn = column);
        }
        return true;
    }
}

/// <summary>How much light a place has: sky 0 to 15, light of its own, and a colour over everything.</summary>
public record Air(int Sky = 15, float Own = 0, float Gamma = .5f, bool End = false, Vector3? Tint = null);

/// <summary>Block shapes from the game's own files, so a block from a mod works the same way as one from the game.</summary>
public sealed class Blocks(GameAssets assets)
{
    public GameAssets Assets => assets;

    internal sealed record Face(Vector3 O, Vector3 U, Vector3 V, float U0, float V0, float U1, float V1, Tex T, Vector3 N, (int X, int Y, int Z)? Cull, bool Tint, bool Shade, bool Soft, int Axis);
    internal sealed record Shape(List<Face> Faces, bool Full);
    sealed record Model(Dictionary<string, string> Textures, JsonArray? Elements, bool Soft);

    readonly ConcurrentDictionary<string, Shape> _shapes = new();
    readonly ConcurrentDictionary<string, Model> _models = new();

    // When a scene doesn't say how a block stands, take the state that looks most like a placed one.
    static readonly Dictionary<string, string> Usual = ("facing=south axis=y lit=true powered=false half=lower open=false hinge=left snowy=false layers=1 waterlogged=false extended=false mode=compare delay=1 shape=north_south "
        + "conditional=false triggered=false crafting=false orientation=south_up type=bottom face=floor can_summon=false bloom=false sculk_sensor_phase=active trial_spawner_state=active vault_state=active ominous=false age=0 "
        + "honey_level=5 flower_amount=4 pickles=3 enabled=true eye=true up=false part=foot attachment=floor occupied=false locked=false power=15").Split(' ').Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1]);

    static bool Fits(JsonObject when, Dictionary<string, string> p)
    {
        if (when["OR"] is JsonArray or) return or.OfType<JsonObject>().Any(q => Fits(q, p));
        if (when["AND"] is JsonArray and) return and.OfType<JsonObject>().All(q => Fits(q, p));
        return when.All(kv =>
        {
            var want = kv.Value?.ToString() ?? "";
            var has = p.GetValueOrDefault(kv.Key) ?? Usual.GetValueOrDefault(kv.Key) ?? "false";
            return want.TrimStart('!').Split('|').Contains(has) != want.StartsWith('!');
        });
    }

    /// <summary>The models a block state asks for.</summary>
    List<JsonObject> States(string id, Dictionary<string, string> p, double pick)
    {
        if (assets.Json("blockstates", id) is not { } s) return [];
        JsonObject? One(JsonNode? a) => a is JsonArray { Count: > 0 } l ? l[(int)(pick * l.Count)] as JsonObject : a as JsonObject;
        if (s["multipart"] is JsonArray parts)
            return parts.OfType<JsonObject>().Where(q => q["when"] is not JsonObject w || Fits(w, p)).Select(q => One(q["apply"])).OfType<JsonObject>().ToList();
        JsonNode? best = null;
        var top = -1;
        foreach (var (k, a) in s["variants"] as JsonObject ?? [])
        {
            int n = 0;
            var ok = true;
            foreach (var pair in k.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(q => q.Split('=')).Where(q => q.Length == 2))
                if (p.TryGetValue(pair[0], out var has)) ok &= has == pair[1];
                else if (Usual.GetValueOrDefault(pair[0]) == pair[1] || (pair[0], pair[1]) is ("shape", "straight") or ("half", "bottom")) n++; // stairs name the same settings differently
            if (ok && n > top) (top, best) = (n, a);
        }
        return One(best) is { } b ? [b] : [];
    }

    Model Load(string id, int depth = 0) => _models.TryGetValue(id, out var known) ? known : _models[id] = Read(id, depth);

    Model Read(string id, int depth)
    {
        if (depth > 20 || assets.Json("models", id) is not { } j) return new([], null, true);
        var b = j["parent"] is { } up ? Load(GameAssets.Full(up.ToString()), depth + 1) : new([], null, true);
        var tex = new Dictionary<string, string>(b.Textures);
        foreach (var (k, v) in j["textures"] as JsonObject ?? []) tex[k] = v is JsonObject o ? o["sprite"]?.ToString() ?? "" : v?.ToString() ?? "";
        return new(tex, j["elements"] as JsonArray ?? b.Elements, (bool?)j["ambientocclusion"] ?? b.Soft);
    }

    /// <summary>The pictures of a flat item model (layer0, layer1...), from bottom to top.</summary>
    public List<Tex> Layers(string model)
    {
        var m = Load(GameAssets.Full(model));
        return Enumerable.Range(0, 5).Select(i => m.Textures.GetValueOrDefault("layer" + i)).OfType<string>().Select(t => assets.Texture(t)).OfType<Tex>().ToList();
    }

    public bool HasShape(string model) => Load(GameAssets.Full(model)).Elements is { Count: > 0 };

    static readonly Dictionary<string, (int X, int Y, int Z)> Dirs = new() { ["down"] = (0, -1, 0), ["up"] = (0, 1, 0), ["north"] = (0, 0, -1), ["south"] = (0, 0, 1), ["west"] = (-1, 0, 0), ["east"] = (1, 0, 0) };

    static float At(Vector3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;

    static Vector3 Spin(Vector3 p, char axis, float a, Vector3 c)
    {
        var (s, k) = MathF.SinCos(a);
        p -= c;
        return c + axis switch
        {
            'x' => new Vector3(p.X, p.Y * k - p.Z * s, p.Y * s + p.Z * k),
            'y' => new Vector3(p.Z * s + p.X * k, p.Y, p.Z * k - p.X * s),
            _ => new Vector3(p.X * k - p.Y * s, p.X * s + p.Y * k, p.Z),
        };
    }

    /// <summary>Where a face's picture starts, and which way it runs across and down.</summary>
    static Vector3[] Corner(string f, Vector3 a, Vector3 b) => f switch
    {
        "up" => [new(a.X, b.Y, a.Z), new(b.X, b.Y, a.Z), new(a.X, b.Y, b.Z)],
        "down" => [new(a.X, a.Y, b.Z), new(b.X, a.Y, b.Z), new(a.X, a.Y, a.Z)],
        "north" => [new(b.X, b.Y, a.Z), new(a.X, b.Y, a.Z), new(b.X, a.Y, a.Z)],
        "south" => [new(a.X, b.Y, b.Z), new(b.X, b.Y, b.Z), new(a.X, a.Y, b.Z)],
        "west" => [new(a.X, b.Y, a.Z), new(a.X, b.Y, b.Z), new(a.X, a.Y, a.Z)],
        _ => [new(b.X, b.Y, b.Z), new(b.X, b.Y, a.Z), new(b.X, a.Y, b.Z)],
    };

    static float[] AutoUv(string f, Vector3 a, Vector3 b) => f switch
    {
        "up" => [a.X, a.Z, b.X, b.Z],
        "down" => [a.X, 16 - b.Z, b.X, 16 - a.Z],
        "north" => [16 - b.X, 16 - b.Y, 16 - a.X, 16 - a.Y],
        "south" => [a.X, 16 - b.Y, b.X, 16 - a.Y],
        "west" => [a.Z, 16 - b.Y, b.Z, 16 - a.Y],
        _ => [16 - b.Z, 16 - b.Y, 16 - a.Z, 16 - a.Y],
    };

    static Vector3 Vec(JsonNode? n) => n is JsonArray { Count: 3 } a ? new((float)a[0]!, (float)a[1]!, (float)a[2]!) : default;

    /// <summary>The flat pieces of one block, in block units. Pieces turned away from the viewer are left out.</summary>
    internal Shape Get(string id, Dictionary<string, string> p, double pick) => Build(States(id, p, pick));

    internal Shape GetModel(string model) => Build([new JsonObject { ["model"] = model }]);

    Shape Build(List<JsonObject> list)
    {
        var key = string.Join(',', list.Select(m => $"{m["model"]}|{m["x"]}|{m["y"]}|{m["z"]}|{m["uvlock"]}"));
        return _shapes.GetOrAdd(key, _ =>
        {
            var faces = new List<Face>();
            var full = false;
            foreach (var s in list)
            {
                var m = Load(GameAssets.Full(s["model"]?.ToString() ?? ""));
                float sx = (float?)s["x"] ?? 0, sy = (float?)s["y"] ?? 0, sz = (float?)s["z"] ?? 0;
                var uvlock = (bool?)s["uvlock"] ?? false;
                var mid = new Vector3(8);
                Tex? Look(string? t)
                {
                    for (int n = 0; t is ['#', ..] && n < 20; n++) t = m.Textures.GetValueOrDefault(t[1..]);
                    return string.IsNullOrEmpty(t) || t[0] == '#' ? null : assets.Texture(t);
                }
                Vector3 Turn(Vector3 q)
                {
                    if (sx != 0) q = Spin(q, 'x', -sx * MathF.PI / 180, mid);
                    if (sy != 0) q = Spin(q, 'y', -sy * MathF.PI / 180, mid);
                    return sz != 0 ? Spin(q, 'z', -sz * MathF.PI / 180, mid) : q;
                }
                (int, int, int) TurnDir(string d)
                {
                    var (x, y, z) = Dirs[d];
                    var q = Turn(mid + new Vector3(x, y, z) * 8) - mid;
                    return ((int)MathF.Round(q.X / 8), (int)MathF.Round(q.Y / 8), (int)MathF.Round(q.Z / 8));
                }
                foreach (var e in (m.Elements ?? []).OfType<JsonObject>())
                {
                    Vector3 a = Vec(e["from"]), b = Vec(e["to"]);
                    var r = e["rotation"] as JsonObject;
                    Vector3 Put(Vector3 q)
                    {
                        if (r != null)
                        {
                            var c = Vec(r["origin"]);
                            if (r["axis"]?.ToString() is { Length: 1 } axis)
                            {
                                var angle = ((float?)r["angle"] ?? 0) * MathF.PI / 180;
                                if ((bool?)r["rescale"] ?? false)
                                {
                                    var k = 1 / MathF.Cos(angle);
                                    q = c + (q - c) * new Vector3(axis == "x" ? 1 : k, axis == "y" ? 1 : k, axis == "z" ? 1 : k);
                                }
                                q = Spin(q, axis[0], angle, c);
                            }
                            else foreach (var ax in "xyz") if ((float?)r[ax.ToString()] is { } deg) q = Spin(q, ax, deg * MathF.PI / 180, c); // 1.21.11 and newer
                        }
                        return Turn(q);
                    }
                    var fs = e["faces"] as JsonObject ?? [];
                    var shut = r == null && a == default && b == new Vector3(16) && fs.Count == 6;
                    foreach (var (f, gn) in fs)
                    {
                        if (gn is not JsonObject g || !Dirs.ContainsKey(f)) continue;
                        if (Look(g["texture"]?.ToString()) is not { } t) { shut = false; continue; }
                        if (t.Cut || t.Thin) shut = false;
                        var q = Corner(f, a, b).Select(Put).ToArray();
                        Vector3 o = q[0], u = q[1], v = q[2], w = u + v - o;
                        var uv = g["uv"] is JsonArray { Count: 4 } own ? own.Select(c => (float)c!).ToArray() : AutoUv(f, a, b);
                        for (int k = ((int?)g["rotation"] ?? 0) / 90; k > 0; k--) (o, u, v, w) = (u, w, o, v); // the picture turned a quarter clockwise
                        if (uvlock && r == null)
                        {
                            Vector3 lo = Vector3.Min(Vector3.Min(o, u), Vector3.Min(v, w)), hi = Vector3.Max(Vector3.Max(o, u), Vector3.Max(v, w));
                            var to = TurnDir(f);
                            var face = Dirs.FirstOrDefault(d => d.Value == to).Key ?? f;
                            var c = Corner(face, lo, hi);
                            (o, u, v) = (c[0], c[1], c[2]);
                            uv = AutoUv(face, lo, hi);
                        }
                        Vector3 U = (u - o) / 16, V = (v - o) / 16, N = Vector3.Cross(V, U);
                        N = N.Length() is > 0 and var len ? N / len : N;
                        if (N.X + N.Y * Vox.Up / 16 + N.Z < 1e-4) continue; // turned away from us
                        float kx = t.W / 16f, ky = t.H / 16f;
                        faces.Add(new(o / 16, U, V, uv[0] * kx, uv[1] * ky, uv[2] * kx, uv[3] * ky, t, N, g["cullface"]?.ToString() is { } cull && Dirs.ContainsKey(cull) ? TurnDir(cull) : null,
                            g["tintindex"] != null, (bool?)e["shade"] ?? true, m.Soft, N.X > .999f ? 0 : N.Y > .999f ? 1 : N.Z > .999f ? 2 : -1));
                    }
                    full |= shut;
                }
            }
            return new(faces, full);
        });
    }
}
