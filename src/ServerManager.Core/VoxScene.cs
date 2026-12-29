using System.Numerics;
using System.Text.RegularExpressions;

namespace ServerManager.Core;

/// <summary>Blocks in a place, with the game's light. Build turns them into pieces that Vox can draw.</summary>
public sealed partial class VoxScene(Blocks blocks, Air? air = null)
{
    public sealed class Block
    {
        public int X, Y, Z;
        public required string Id, Name;
        public required Dictionary<string, string> P;
        /// <summary>The settings a redstone pulse switches on for a moment, and when.</summary>
        public Dictionary<string, string>? Pulse;
        public int Phase;
        public bool Falls;
        internal bool? Full;
    }

    static readonly Vector3 White = Vector3.One;
    readonly Air _air = air ?? new();
    readonly Dictionary<(int, int, int), Block> _m = [];
    readonly Dictionary<(int, int), int> _top = [];
    readonly Dictionary<int, Vector3> _lights = [];
    readonly List<Quad> _q = [];
    readonly List<Action> _late = [];
    readonly Dictionary<(Tex?, Vector3, Tex?, Vector3), Tex> _pairs = [];
    int _lx, _ly, _lz, _nx, _ny, _nz;
    byte[] _sky = [], _own = [];

    public Blocks Blocks => blocks;

    static (string Id, Dictionary<string, string> P) Parse(string spec)
    {
        var i = spec.IndexOf('[');
        var p = new Dictionary<string, string>();
        if (i >= 0) foreach (var q in spec[(i + 1)..^1].Split(',')) if (q.Split('=') is [var k, var v]) p[k] = v;
        return (GameAssets.Full(i < 0 ? spec : spec[..i]), p);
    }

    /// <summary>Puts a block down, written like the game's commands: "oak_stairs[facing=north]".</summary>
    public Block Set(int x, int y, int z, string spec, string? pulse = null, int phase = 0)
    {
        var (id, p) = Parse(spec);
        var b = new Block { X = x, Y = y, Z = z, Id = id, Name = id.StartsWith("minecraft:") ? id[10..] : id, P = p, Phase = phase };
        if (pulse != null)
        {
            b.Pulse = Parse($"x[{pulse}]").P;
            foreach (var k in b.Pulse.Keys) p.TryAdd(k, "false");
        }
        _m[(x, y, z)] = b;
        if ((b.Name.Contains("leaves") || (b.Name is not ("water" or "lava") && !b.Name.EndsWith("chest") && IsFull(b))) && !(_top.TryGetValue((x, z), out var t) && t >= y)) _top[(x, z)] = y;
        return b;
    }

    bool IsFull(Block b) => b.Full ??= blocks.Get(b.Id, b.P, 0).Full;
    public string? Get(int x, int y, int z) => _m.GetValueOrDefault((x, y, z))?.Name;
    public void Remove(int x, int y, int z) => _m.Remove((x, y, z));
    bool Solid(int x, int y, int z) => _m.TryGetValue((x, y, z), out var b) && IsFull(b);

    // How much light a block gives off, in the game's 0 to 15.
    static readonly Dictionary<string, int> Glow = ("lava=15 fire=15 soul_fire=10 campfire=15 soul_campfire=10 shroomlight=15 glowstone=15 magma_block=3 sea_lantern=15 redstone_lamp=15 lantern=15 soul_lantern=10 torch=14 "
        + "wall_torch=14 soul_torch=10 redstone_torch=7 sculk_catalyst=6 sculk_sensor=1 end_rod=14 crying_obsidian=10 copper_bulb=15 exposed_copper_bulb=12 weathered_copper_bulb=8 oxidized_copper_bulb=4 trial_spawner=8 vault=12 "
        + "sea_pickle=12 furnace=13 jack_o_lantern=15 beacon=15 ender_chest=7 glow_lichen=7").Split(' ').Select(p => p.Split('=')).ToDictionary(p => p[0], p => int.Parse(p[1]));
    [GeneratedRegex("leaves|water|ice|cobweb|slab|stairs")] private static partial Regex Pale();
    [GeneratedRegex("^(short_grass|fern|dandelion|poppy|allium|azure_bluet|cornflower|oxeye_daisy|pink_tulip|dead_bush|crimson_roots|crimson_fungus|seagrass)$")] private static partial Regex Sways();
    [GeneratedRegex("^(oak|jungle|acacia|dark_oak|mangrove)_leaves$|^vine$")] private static partial Regex Leafy();
    [GeneratedRegex("^(grass_block|short_grass|tall_grass|fern|large_fern|sugar_cane)$")] private static partial Regex Grassy();
    [GeneratedRegex("^(redstone_wire|redstone_torch|redstone_block|lever|target)$")] private static partial Regex Powers();

    static Vector3 Hex(uint c) => new((c >> 16) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f);

    /// <summary>The colour the game gives a plant or water, white for everything else.</summary>
    public static uint Plant(string name) { var c = TintOf(name, []) * 255; return (uint)c.X << 16 | (uint)c.Y << 8 | (uint)c.Z; }

    static Vector3 TintOf(string name, Dictionary<string, string> p)
    {
        if (name == "redstone_wire")
        {
            var q = float.Parse(p.GetValueOrDefault("power") ?? "15") / 15;
            return new(q > 0 ? q * .6f + .4f : .3f, Math.Max(0, q * q * .7f - .5f), Math.Max(0, q * q * .6f - .7f));
        }
        return name == "spruce_leaves" ? Hex(0x619961) : name == "birch_leaves" ? Hex(0x80A755) : Leafy().IsMatch(name) ? Hex(0x77AB2F) : name.Contains("water") ? Hex(0x3F76E4) : Grassy().IsMatch(name) ? Hex(0x91BD59) : White;
    }

    /// <summary>The game's own light table: sky and block light in, colour out.</summary>
    Vector3 Map(float sky, float own)
    {
        var key = (int)MathF.Round(sky * 4) * 64 + (int)MathF.Round(own * 4);
        if (_lights.TryGetValue(key, out var known)) return known;
        float a = _air.Own, S = Br(sky), b = Br(own) * 1.45f;
        float Br(float l) { var q = l / 15; return a + (1 - a) * q / (4 - 3 * q); }
        static float Grey(float v) => v + (.75f - v) * .04f;
        var c = new Vector3(b, b * ((b * .6f + .4f) * .6f + .4f), b * (b * b * .6f + .4f));
        c = _air.End ? c + (new Vector3(.99f, 1.12f, 1) - c) * .25f : c + new Vector3(S);
        float Last(float v)
        {
            v = Math.Clamp(Grey(v), 0, 1);
            v += (1 - MathF.Pow(1 - v, 4) - v) * _air.Gamma;
            return Math.Clamp(Grey(v), 0, 1);
        }
        return _lights[key] = new Vector3(Last(c.X), Last(c.Y), Last(c.Z)) * (_air.Tint ?? White);
    }

    /// <summary>Light spreads from block to block and loses a step each time, as in the game.</summary>
    void Light()
    {
        int hx = int.MinValue, hy = hx, hz = hx;
        (_lx, _ly, _lz) = (int.MaxValue, int.MaxValue, int.MaxValue);
        foreach (var b in _m.Values)
        {
            (_lx, _ly, _lz) = (Math.Min(_lx, b.X), Math.Min(_ly, b.Y), Math.Min(_lz, b.Z));
            (hx, hy, hz) = (Math.Max(hx, b.X), Math.Max(hy, b.Y), Math.Max(hz, b.Z));
        }
        if (_m.Count == 0) return;
        (_lx, _ly, _lz) = (_lx - 1, _ly - 1, _lz - 1);
        (_nx, _ny, _nz) = (hx - _lx + 2, hy - _ly + 2, hz - _lz + 2);
        int n = _nx * _ny * _nz, X = _ny * _nz, Y = _nz;
        var stop = new byte[n];
        (_sky, _own) = (new byte[n], new byte[n]);
        List<int>[] qs = [.. Enumerable.Range(0, 16).Select(_ => new List<int>())], qb = [.. Enumerable.Range(0, 16).Select(_ => new List<int>())];
        foreach (var b in _m.Values)
        {
            var i = (b.X - _lx) * X + (b.Y - _ly) * Y + b.Z - _lz;
            stop[i] = (byte)(Pale().IsMatch(b.Name) ? 1 : IsFull(b) ? 15 : 0);
            var glow = b.P.GetValueOrDefault("lit") == "false" || b.Pulse != null ? 0 : Glow.GetValueOrDefault(b.Name.StartsWith("waxed_") ? b.Name[6..] : b.Name);
            if (glow > 0) { _own[i] = (byte)glow; qb[glow].Add(i); }
        }
        if (_air.Sky > 0)
            for (int x = 0; x < _nx; x++)
                for (int z = 0; z < _nz; z++)
                    for (int y = _ny - 1, v = _air.Sky; y >= 0 && v > 0; y--)
                    {
                        var i = x * X + y * Y + z;
                        if (stop[i] > 0) v = Math.Max(0, v - stop[i]);
                        if (v > 0) { _sky[i] = (byte)v; qs[v].Add(i); }
                    }
        foreach (var (L, q) in new[] { (_sky, qs), (_own, qb) })
            for (int l = 15; l > 1; l--)
                for (int at = 0; at < q[l].Count; at++)
                {
                    var i = q[l][at];
                    if (L[i] != l) continue;
                    int x = i / X, y = i % X / Y, z = i % Y;
                    void Go(bool ok, int k)
                    {
                        if (!ok || stop[k] >= 15) return;
                        var v = l - Math.Max(1, (int)stop[k]);
                        if (v > L[k]) { L[k] = (byte)v; q[v].Add(k); }
                    }
                    Go(x > 0, i - X); Go(x < _nx - 1, i + X); Go(y > 0, i - Y); Go(y < _ny - 1, i + Y); Go(z > 0, i - 1); Go(z < _nz - 1, i + 1);
                }
    }

    (int Sky, int Own) LightAt(int x, int y, int z)
    {
        int i = x - _lx, j = y - _ly, k = z - _lz;
        if (i < 0 || j < 0 || k < 0 || i >= _nx || j >= _ny || k >= _nz) return (_air.Sky, 0);
        var q = (i * _ny + j) * _nz + k;
        return (_sky[q], _own[q]);
    }

    public Vector3 LightAt(Vector3 p) { var (s, o) = LightAt((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z)); return Map(s, o); }

    bool Dims(int x, int y, int z) => _m.TryGetValue((x, y, z), out var b) && (b.Name.Contains("leaves") || (IsFull(b) && !b.Name.Contains("glass")));

    static float At(Vector3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;

    /// <summary>Smooth light: each corner of a face mixes the four blocks that touch it, and full blocks darken it.</summary>
    Vector3 CornerLight(Vector3 p, int n, float k, (int X, int Y, int Z) F)
    {
        int i0 = n == 0 ? 1 : 0, i1 = n == 2 ? 1 : 2;
        int f0 = i0 == 0 ? F.X : F.Y, f1 = i1 == 1 ? F.Y : F.Z;
        Span<(int X, int Y, int Z, bool D, int Off)> g = stackalloc (int, int, int, bool, int)[4];
        int c = 0, edges = 0, dark = 0;
        for (int a = 0; a < 2; a++)
            for (int b = 0; b < 2; b++)
            {
                int u = (int)MathF.Floor(At(p, i0) + a - .5f), v = (int)MathF.Floor(At(p, i1) + b - .5f);
                var (x, y, z) = n == 0 ? (F.X, u, v) : n == 1 ? (u, F.Y, v) : (u, v, F.Z);
                var off = (u != f0 ? 1 : 0) + (v != f1 ? 1 : 0);
                var d = Dims(x, y, z);
                if (off == 1) { edges++; if (d) dark++; }
                g[c++] = (x, y, z, d, off);
            }
        var shut = edges == 2 && dark == 2;
        var own = LightAt(F.X, F.Y, F.Z);
        float s = 0, l = 0, ao = 0;
        foreach (var (x, y, z, d0, off) in g)
        {
            var d = d0 || (off == 2 && shut);
            ao += d ? .2f : 1;
            var at = d || Solid(x, y, z) ? own : LightAt(x, y, z);
            if (at == (0, 0)) at = own;
            s += at.Sky;
            l += at.Own;
        }
        return Map(s / 4, l / 4) * (ao / 4 * k);
    }

    static readonly (string D, int X, int Z)[] Sides = [("north", 0, -1), ("south", 0, 1), ("west", -1, 0), ("east", 1, 0)];
    static string Opposite(string d) => d switch { "north" => "south", "south" => "north", "east" => "west", _ => "east" };

    /// <summary>Which neighbours a wire, fence, pane or chorus stem joins up with, as the game works it out.</summary>
    Dictionary<string, string> Joins(Block b)
    {
        var p = new Dictionary<string, string>();
        var s = b.Name;
        Block? Next(int x, int z) => _m.GetValueOrDefault((b.X + x, b.Y, b.Z + z));
        if (s == "redstone_wire")
        {
            foreach (var (d, x, z) in Sides)
                p[d] = Next(x, z) is { } n && (Powers().IsMatch(n.Name) || (n.Name is "repeater" or "comparator" && (n.P.GetValueOrDefault("facing") ?? "south") is var f && (f == d || f == Opposite(d)))
                    || (n.Name == "observer" && (n.P.GetValueOrDefault("facing") ?? "south") == d)) ? "side" : "none";
            var on = Sides.Where(q => p[q.D] == "side").Select(q => q.D).ToList();
            if (on.Count == 0) foreach (var (d, _, _) in Sides) p[d] = "side";
            else if (on.Count == 1) p[Opposite(on[0])] = "side";
        }
        else if (s == "chorus_plant")
        {
            foreach (var (d, x, z) in Sides) p[d] = Next(x, z)?.Name.StartsWith("chorus") == true ? "true" : "false";
            p["up"] = Get(b.X, b.Y + 1, b.Z)?.StartsWith("chorus") == true ? "true" : "false";
            p["down"] = Get(b.X, b.Y - 1, b.Z) is { } low && (low.StartsWith("chorus") || low == "end_stone") ? "true" : "false";
        }
        else if (s.EndsWith("fence") || s.EndsWith("pane") || s.EndsWith("bars"))
            foreach (var (d, x, z) in Sides) p[d] = Next(x, z) is { } n && (n.Name == s || IsFull(n)) ? "true" : "false";
        else if (s.EndsWith("wall"))
        {
            foreach (var (d, x, z) in Sides) p[d] = Next(x, z) is { } n && (n.Name == s || IsFull(n)) ? "low" : "none";
            p["up"] = "true";
        }
        return p;
    }

    /// <summary>Two states of one block taking turns: the pulse in a redstone line.</summary>
    Tex Pair(Tex? a, Vector3 ca, Tex? b, Vector3 cb)
    {
        if (_pairs.TryGetValue((a, ca, b, cb), out var known)) return known;
        var s = (a ?? b)!;
        int n = s.W * s.H * 4;
        var d = new byte[n * 2];
        void Put(Tex? t, Vector3 c, int o)
        {
            if (t == null || t.W != s.W || t.H != s.H) return;
            for (int i = 0; i < n; i += 4) (d[o + i], d[o + i + 1], d[o + i + 2], d[o + i + 3]) = ((byte)(t.Rgba[i] * c.X), (byte)(t.Rgba[i + 1] * c.Y), (byte)(t.Rgba[i + 2] * c.Z), t.Rgba[i + 3]);
        }
        Put(a, ca, 0);
        Put(b, cb, n);
        return _pairs[(a, ca, b, cb)] = new Tex { Rgba = d, W = s.W, H = s.H, Frames = 2, FrameTime = 2, Order = [.. Enumerable.Repeat(0, 12), .. Enumerable.Repeat(1, 8)] }.Sorted();
    }

    static float Shade(Vector3 n) => n.Y > 0 ? n.Y * n.Y + .8f * n.Z * n.Z + .6f * n.X * n.X : .8f * n.Z * n.Z + .6f * n.X * n.X + .5f * n.Y * n.Y;

    public List<Quad> Build()
    {
        Light();
        foreach (var b in _m.Values)
        {
            var (x, y, z, s) = (b.X, b.Y, b.Z, b.Name);
            if (s is "water" or "lava") { Fluid(b); continue; }
            if (s is "chest" or "ender_chest" or "trapped_chest") { Chest(x, y, z, s == "ender_chest" ? "ender" : "normal"); continue; }
            var p = Joins(b);
            foreach (var (k, v) in b.P) p[k] = v;
            var r = Vox.Hash(x * 3 + y, z * 5 + y, 9);
            var faces = blocks.Get(b.Id, p, r).Faces;
            var tint = TintOf(s, p);
            var list = new List<(Blocks.Face F, Tex T, Vector3 C)>();
            if (b.Pulse != null)
            {
                var q = new Dictionary<string, string>(p);
                foreach (var (k, v) in b.Pulse) q[k] = v;
                var lit = blocks.Get(b.Id, q, r).Faces;
                var on = TintOf(s, q);
                for (int i = 0; i < Math.Max(faces.Count, lit.Count); i++)
                {
                    var (f, g) = (i < faces.Count ? faces[i] : null, i < lit.Count ? lit[i] : null);
                    list.Add(((g ?? f)!, Pair(f?.T, f is { Tint: true } ? tint : White, g?.T, g is { Tint: true } ? on : White), White));
                }
            }
            else foreach (var f in faces) list.Add((f, f.T, !f.Tint ? White : !b.Id.StartsWith("minecraft:") && f.T.Grey ? Hex(0x91BD59) : tint));

            var sway = Sways().IsMatch(s) ? new Vector3((float)(Vox.Hash(x, z, 5) - .5) * .5f, 0, (float)(Vox.Hash(x, z, 6) - .5) * .5f) : default;
            Vector3? own = null;
            foreach (var (f, t, c) in list)
            {
                if (f.Cull is var (cx, cy, cz))
                {
                    if (Solid(x + cx, y + cy, z + cz)) continue;
                    if ((s.Contains("glass") || s.Contains("ice")) && Get(x + cx, y + cy, z + cz) == s) continue;
                }
                var o = f.O + new Vector3(x, y, z) + sway;
                var k = f.Shade ? Shade(f.N) : 1;
                (int X, int Y, int Z) front = (x, y, z);
                if (f.Axis >= 0 && (f.Cull != null || Math.Abs(At(o, f.Axis) - MathF.Round(At(o, f.Axis))) < 1e-4f))
                    front = f.Axis == 0 ? (x + 1, y, z) : f.Axis == 1 ? (x, y + 1, z) : (x, y, z + 1);
                float[] l;
                if (s == "magma_block") l = One(new(k), c);
                else if (b.Pulse != null && s is "redstone_wire" or "redstone_torch" or "repeater" or "comparator") l = One(new(.97f * k), c);
                else if (f.Axis >= 0 && f.Soft) l = Four(o, f.U, f.V, f.Axis, k, front, c);
                else if (f.Cull != null) { var (sk, bl) = LightAt(front.X, front.Y, front.Z); l = One(Map(sk, bl) * k, c); }
                else { own ??= LightAt(new Vector3(x, y, z)); l = One(own.Value * k, c); }
                _q.Add(new() { O = o, U = f.U, V = f.V, U0 = f.U0, V0 = f.V0, U1 = f.U1, V1 = f.V1, T = t, L = l, Phase = b.Phase });
            }
        }
        foreach (var f in _late) f();
        return _q;
    }

    static float[] One(Vector3 l, Vector3 c) { l *= c; return [l.X, l.Y, l.Z]; }

    float[] Four(Vector3 o, Vector3 u, Vector3 v, int axis, float k, (int, int, int) front, Vector3 c)
    {
        Vector3 a = CornerLight(o, axis, k, front) * c, b = CornerLight(o + u, axis, k, front) * c, d = CornerLight(o + v, axis, k, front) * c, e = CornerLight(o + u + v, axis, k, front) * c;
        return [a.X, a.Y, a.Z, b.X, b.Y, b.Z, d.X, d.Y, d.Z, e.X, e.Y, e.Z];
    }

    /// <summary>Water and lava have no model file; the game draws them by code, a little lower than a full block.</summary>
    void Fluid(Block b)
    {
        var (x, y, z, s) = (b.X, b.Y, b.Z, b.Name);
        if (blocks.Assets.Texture($"block/{s}_still") is not { } still || blocks.Assets.Texture($"block/{s}_flow") is not { } flow) return;
        var up = Get(x, y + 1, z) == s;
        var h = up ? 1 : 14.2f / 16;
        var c = s == "lava" ? White : TintOf("water", []);
        void Put(Vector3 o, Vector3 u, Vector3 v, Tex t, int n, float k, float v1) =>
            _q.Add(new() { O = o, U = u, V = v, T = t, U1 = n == 1 && !b.Falls ? t.W : 16, V1 = v1, L = Four(o, u, v, n, k, n == 0 ? (x + 1, y, z) : n == 1 ? (x, y + 1, z) : (x, y, z + 1), c) });
        if (!up) Put(new(x, y + h, z), Vector3.UnitX, Vector3.UnitZ, b.Falls ? flow : still, 1, 1, b.Falls ? 16 : still.H);
        if (Get(x, y, z + 1) != s && !Solid(x, y, z + 1)) Put(new(x, y + h, z + 1), Vector3.UnitX, new(0, -h, 0), flow, 2, .8f, 16 * h);
        if (Get(x + 1, y, z) != s && !Solid(x + 1, y, z)) Put(new(x + 1, y + h, z + 1), new(0, 0, -1), new(0, -h, 0), flow, 0, .6f, 16 * h);
    }

    /// <summary>Boxes for the few blocks the game draws as creatures, like chests.</summary>
    void Box(int x, int y, int z, float[] b, Tex t, float[][] uv)
    {
        var at = LightAt(new Vector3(x, y, z));
        float a = b[0] / 16, lo = b[1] / 16, c = b[2] / 16, d = b[3] / 16, e = b[4] / 16, f = b[5] / 16;
        void Face(Vector3 o, Vector3 u, Vector3 v, float k, float[] r) => _q.Add(new() { O = o + new Vector3(x, y, z), U = u, V = v, T = t, L = One(at, new(k)), U0 = r[0], V0 = r[1], U1 = r[2], V1 = r[3] });
        Face(new(a, e, c), new(d - a, 0, 0), new(0, 0, f - c), 1, uv[0]);
        Face(new(a, e, f), new(d - a, 0, 0), new(0, lo - e, 0), .8f, uv[1]);
        Face(new(d, e, f), new(0, 0, c - f), new(0, lo - e, 0), .6f, uv[2]);
    }

    void Chest(int x, int y, int z, string kind)
    {
        if (blocks.Assets.Texture("entity/chest/" + kind) is not { } t) return;
        Box(x, y, z, [1, 0, 1, 15, 10, 15], t, [[28, 19, 42, 33], [56, 43, 42, 33], [42, 43, 28, 33]]);
        Box(x, y, z, [1, 9, 1, 15, 14, 15], t, [[28, 0, 42, 14], [56, 19, 42, 14], [42, 19, 28, 14]]);
        Box(x, y, z, [7, 7, 15, 9, 11, 16], t, [[3, 0, 5, 1], [6, 5, 4, 1], [4, 5, 3, 1]]);
    }

    /// <summary>A creature that stands still, lit like the place it's in.</summary>
    public VoxScene Stand(Limb[] model, Tex? tex, Pose pose, bool glows = false)
    {
        if (tex != null) _late.Add(() => _q.AddRange(Creatures.Quads(model, tex, pose with { Light = glows ? White : LightAt(pose.At + new Vector3(0, .6f, 0)) })));
        return this;
    }

    /// <summary>A snow golem's carved pumpkin.</summary>
    public void PumpkinHead(float x, float y, float z) => _late.Add(() =>
    {
        const float k = .625f, o = (1 - k) / 2;
        var at = LightAt(new Vector3(x + .5f, y, z + .5f));
        foreach (var f in blocks.Get("minecraft:carved_pumpkin", new() { ["facing"] = "south" }, 0).Faces)
            _q.Add(new() { O = new Vector3(x + o, y, z + o) + f.O * k, U = f.U * k, V = f.V * k, U0 = f.U0, V0 = f.V0, U1 = f.U1, V1 = f.V1, T = f.T, L = One(at, new(f.N.Y > .5f ? 1 : f.N.Z > .5f ? .74f : .5f)) });
    });

    /// <summary>The game's oak shape: two wide layers, then a plus.</summary>
    public void Tree(int x, int y, int z, int h, string log, string leaf, int seed = 1)
    {
        void Leaf(int dx, int dy, int dz) { if (Get(x + dx, y + dy, z + dz) == null) Set(x + dx, y + dy, z + dz, leaf); }
        for (int i = 0; i < h; i++) Set(x, y + i, z, log);
        for (int j = h - 2; j < h; j++)
            for (int a = -2; a <= 2; a++)
                for (int b = -2; b <= 2; b++) if (Math.Abs(a) + Math.Abs(b) < 4 || Vox.Hash(a + x * 9 + j, b + z * 5, seed) > .5) Leaf(a, j, b);
        foreach (var (a, b) in new[] { (0, 0), (1, 0), (-1, 0), (0, 1), (0, -1) }) { Leaf(a, h, b); Leaf(a, h + 1, b); }
        foreach (var (a, b) in new[] { (1, 1), (-1, 1), (1, -1), (-1, -1) }) if (Vox.Hash(a + x, b + z, seed) > .45) Leaf(a, h, b);
    }

    public void Spruce(int x, int y, int z, int h)
    {
        for (int i = 0; i < h; i++) Set(x, y + i, z, "spruce_log");
        for (int j = h, r = 0; j > 0; j--)
        {
            for (int a = -r; a <= r; a++)
                for (int b = -r; b <= r; b++)
                    if (Math.Abs(a) + Math.Abs(b) <= (r == 2 ? 3 : r) && (a != 0 || b != 0 || j >= h) && Get(x + a, y + j, z + b) == null) Set(x + a, y + j, z + b, "spruce_leaves");
            r = r == 0 ? 1 : r == 1 ? h - j > 2 ? 2 : 0 : 1;
            if (j == h) r = 1;
        }
    }

    /// <summary>Snow on top of the trees and roofs in an area.</summary>
    public void Snow(int x0, int x1, int z0, int z1)
    {
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                if (_top.TryGetValue((x, z), out var y) && Get(x, y, z) is { } n && (n.Contains("leaves") || n.Contains("planks") || n.Contains("log")) && Get(x, y + 1, z) == null) Set(x, y + 1, z, "snow");
    }

    /// <summary>A block the way the game shows it in a slot, size pixels wide.</summary>
    public static Baked Icon(Blocks blocks, string spec, int size)
    {
        var s = new VoxScene(blocks);
        s.Set(0, 0, 0, spec);
        return Fit(s.Build(), size);
    }

    /// <summary>The pieces of a model file, which is how items name their shape.</summary>
    public static IEnumerable<Quad> ModelQuads(Blocks blocks, string model, Vector3 move, Vector3? tint) => blocks.GetModel(model).Faces.Select(f =>
        new Quad { O = f.O + move, U = f.U, V = f.V, U0 = f.U0, V0 = f.V0, U1 = f.U1, V1 = f.V1, T = f.T, L = One(new(f.Shade ? Shade(f.N) : 1), f.Tint ? tint ?? White : White) });

    /// <summary>Draws pieces in the middle of a square picture, smaller when they're more than one block.</summary>
    public static Baked Fit(List<Quad> quads, int size)
    {
        var top = quads.Count == 0 ? 1 : quads.Max(q => Math.Max(q.O.X, q.O.Z)); // a bed is two blocks long
        var big = top > 1.5f ? 2 : 1;
        var k = size * .625f / MathF.Sqrt(2) / 16 / (big == 2 ? 1.5f : 1);
        var c = Vox.Iso(0, 0, k)(new(.5f, .5f, .5f * big));
        return Vox.Bake(quads, Vox.Iso(size / 2f - c.X, size / 2f - c.Y, k), size, size);
    }
}

/// <summary>One box of a creature, in the game's own model numbers.</summary>
public record Limb(string Name, Vector3 Pivot, float[] Box, int U, int V, float Puff = 0, Vector3 Turn = default);

/// <summary>Where a creature is and how it stands. Limbs: extra turn and shift per limb name.</summary>
public record Pose(Vector3 At, float Yaw = 0, float Scale = 1)
{
    public Dictionary<string, (Vector3 Turn, Vector3 Shift)> Limbs { get; init; } = [];
    public Vector3 Light { get; init; } = Vector3.One;
    public float Lift { get; init; }
    /// <summary>The width the model's numbers were made for, when the picture is bigger.</summary>
    public int TexWidth { get; init; }
}

/// <summary>Creatures and players, built from boxes like in the game.</summary>
public static class Creatures
{
    const float H = MathF.PI / 2;
    static Limb L(string n, float px, float py, float pz, float x, float y, float z, float w, float h, float d, int u, int v, float puff = 0, float rx = 0, float ry = 0, float rz = 0) =>
        new(n, new(px, py, pz), [x, y, z, w, h, d], u, v, puff, new(rx, ry, rz));

    public static readonly Limb[] Wide = Person(false), Slim = Person(true),
        Cow = [L("head", 0, 4, -8, -4, -4, -6, 8, 8, 6, 0, 0), L("head", 0, 4, -8, -5, -5, -4, 1, 3, 1, 22, 0), L("head", 0, 4, -8, 4, -5, -4, 1, 3, 1, 22, 0), L("body", 0, 5, 2, -6, -10, -7, 12, 18, 10, 18, 4, 0, H),
            L("l1", -4, 12, 7, -2, 0, -2, 4, 12, 4, 0, 16), L("l2", 4, 12, 7, -2, 0, -2, 4, 12, 4, 0, 16), L("l3", -4, 12, -6, -2, 0, -2, 4, 12, 4, 0, 16), L("l4", 4, 12, -6, -2, 0, -2, 4, 12, 4, 0, 16)],
        Golem = [L("b1", 0, 13, 0, -5, -10, -5, 10, 10, 10, 0, 16, -.5f), L("b2", 0, 24, 0, -6, -12, -6, 12, 12, 12, 0, 36, -.5f), L("a1", 5, 6, 1, -1, 0, -1, 12, 2, 2, 32, 0, -.5f, 0, 0, .7f), L("a2", -5, 6, -1, -1, 0, -1, 12, 2, 2, 32, 0, -.5f, 0, MathF.PI, .7f)],
        Enderman = [L("head", 0, -18, 0, -4, -8, -4, 8, 8, 8, 0, 0), L("body", 0, -18, 0, -4, 0, -2, 8, 12, 4, 32, 16), L("ra", -5, -16, 0, -1, -2, -1, 2, 30, 2, 56, 0), L("la", 5, -16, 0, -1, -2, -1, 2, 30, 2, 56, 0),
            L("rl", -2, -6, 0, -1, 0, -1, 2, 30, 2, 56, 0), L("ll", 2, -6, 0, -1, 0, -1, 2, 30, 2, 56, 0)],
        Fox = [L("head", -1, 16.5f, -3, -3, -2, -5, 8, 6, 6, 1, 5), L("head", -1, 16.5f, -3, -3, -4, -4, 2, 2, 1, 8, 1), L("head", -1, 16.5f, -3, 3, -4, -4, 2, 2, 1, 15, 1), L("head", -1, 16.5f, -3, -1, 2.01f, -8, 4, 2, 3, 6, 18),
            L("body", 0, 16, -6, -3, 3.999f, -3.5f, 6, 11, 6, 24, 15, 0, H), L("l1", -5, 17.5f, 7, 2, .5f, -1, 2, 6, 2, 13, 24), L("l2", -1, 17.5f, 7, 2, .5f, -1, 2, 6, 2, 4, 24), L("l3", -5, 17.5f, 0, 2, .5f, -1, 2, 6, 2, 13, 24), L("l4", -1, 17.5f, 0, 2, .5f, -1, 2, 6, 2, 4, 24)],
        Bee = [L("body", 0, 19, 0, -3.5f, -4, -5, 7, 7, 10, 0, 0), L("rw", -1.5f, 15, -3, -9, 0, 0, 9, 0, 6, 0, 18, .001f), L("lw", 1.5f, 15, -3, 0, 0, 0, 9, 0, 6, 0, 18, .001f)],
        Cod = [L("b", 0, 22, 0, -1, -2, 0, 2, 4, 7, 0, 0), L("b", 0, 22, 0, -1, -2, -3, 2, 4, 3, 11, 0), L("b", 0, 22, -3, -1, -2, -1, 2, 3, 1, 0, 0), L("rf", -1, 23, 0, -2, 0, -1, 2, 0, 2, 22, 1, 0, 0, 0, -H / 2), L("lf", 1, 23, 0, 0, 0, -1, 2, 0, 2, 22, 4, 0, 0, 0, H / 2),
            L("tail", 0, 22, 7, 0, -2, 0, 0, 4, 4, 22, 3), L("b", 0, 20, 0, 0, -1, -1, 0, 1, 6, 20, -6)],
        Salmon = [L("b", 0, 20, 0, -1.5f, -2.5f, 0, 3, 5, 8, 0, 0), L("tail", 0, 20, 8, -1.5f, -2.5f, 0, 3, 5, 8, 0, 13), L("b", 0, 20, 0, -1, -2, -3, 2, 4, 3, 22, 0), L("tail", 0, 20, 8, 0, -2.5f, 8, 0, 5, 6, 20, 10), L("b", 0, 15.5f, 5, 0, 0, 0, 0, 2, 3, 2, 1),
            L("tail", 0, 20, 8, 0, -4.5f, -1, 0, 2, 4, 0, 2), L("rf", -1.5f, 21.5f, 0, -2, 0, 0, 2, 0, 2, -4, 0, 0, 0, 0, -H / 2), L("lf", 1.5f, 21.5f, 0, 0, 0, 0, 2, 0, 2, 0, 0, 0, 0, 0, H / 2)],
        TropicalA = [L("b", 0, 22, 0, -1, -1.5f, -3, 2, 3, 6, 0, 0), L("tail", 0, 22, 3, 0, -1.5f, 0, 0, 3, 6, 22, -6), L("b", -1, 22.5f, 0, -2, -1, 0, 2, 2, 0, 2, 16, 0, 0, H / 2), L("b", 1, 22.5f, 0, 0, -1, 0, 2, 2, 0, 2, 12, 0, 0, -H / 2), L("b", 0, 20.5f, -3, 0, -3, 0, 0, 3, 6, 10, -5)],
        TropicalB = [L("b", 0, 19, 0, -1, -3, -3, 2, 6, 6, 0, 20), L("tail", 0, 19, 3, 0, -3, 0, 0, 6, 5, 21, 16), L("b", -1, 20, 0, -2, 0, 0, 2, 2, 0, 2, 16, 0, 0, H / 2), L("b", 1, 20, 0, 0, 0, 0, 2, 2, 0, 2, 12, 0, 0, -H / 2), L("b", 0, 16, -3, 0, -4, 0, 0, 4, 6, 20, 11), L("b", 0, 22, -3, 0, 0, 0, 0, 4, 6, 20, 21)],
        Puffer = [L("b", 0, 23, 0, -1.5f, -2, -1.5f, 3, 2, 3, 0, 27), L("b", 0, 20, 0, -1.5f, 0, -1.5f, 1, 1, 1, 24, 6), L("b", 0, 20, 0, .5f, 0, -1.5f, 1, 1, 1, 28, 6), L("b", 0, 22, 1.5f, -1.5f, 0, 0, 3, 0, 3, -3, 0), L("rf", -1.5f, 22, -1.5f, -1, 0, 0, 1, 0, 2, 25, 0), L("lf", 1.5f, 22, -1.5f, 0, 0, 0, 1, 0, 2, 25, 0)],
        Cart = [L("f", 0, 22, 0, -10, -8, -1, 20, 16, 2, 0, 10, 0, H), L("s", -9, 20, 0, -8, -9, -1, 16, 8, 2, 0, 0, 0, 0, H * 3), L("s", 9, 20, 0, -8, -9, -1, 16, 8, 2, 0, 0, 0, 0, H), L("s", 0, 20, -7, -8, -9, -1, 16, 8, 2, 0, 0, 0, 0, MathF.PI), L("s", 0, 20, 7, -8, -9, -1, 16, 8, 2, 0, 0)],
        Shulker = [L("base", 0, 24, 0, -8, -8, -8, 16, 8, 16, 0, 28), L("lid", 0, 24, 0, -8, -16, -8, 16, 12, 16, 0, 0)],
        Shield = [L("plate", 0, 14, 0, -6, -11, -2, 12, 22, 1, 0, 0)],
        CrystalBase = [L("p", 0, 24, 0, -6, -4, -6, 12, 4, 12, 0, 16)];

    static Limb[] Person(bool slim)
    {
        float w = slim ? 3 : 4, a = slim ? -2 : -3, y = slim ? 2.5f : 2;
        return [L("head", 0, 0, 0, -4, -8, -4, 8, 8, 8, 0, 0), L("head", 0, 0, 0, -4, -8, -4, 8, 8, 8, 32, 0, .5f), L("body", 0, 0, 0, -4, 0, -2, 8, 12, 4, 16, 16), L("body", 0, 0, 0, -4, 0, -2, 8, 12, 4, 16, 32, .25f),
            L("ra", -5, y, 0, a, -2, -2, w, 12, 4, 40, 16), L("ra", -5, y, 0, a, -2, -2, w, 12, 4, 40, 32, .25f), L("la", 5, y, 0, -1, -2, -2, w, 12, 4, 32, 48), L("la", 5, y, 0, -1, -2, -2, w, 12, 4, 48, 48, .25f),
            L("rl", -1.9f, 12, 0, -2, 0, -2, 4, 12, 4, 0, 16), L("rl", -1.9f, 12, 0, -2, 0, -2, 4, 12, 4, 0, 32, .25f), L("ll", 1.9f, 12, 0, -2, 0, -2, 4, 12, 4, 16, 48), L("ll", 1.9f, 12, 0, -2, 0, -2, 4, 12, 4, 0, 48, .25f)];
    }

    /// <summary>The end crystal's three turning cubes.</summary>
    public static List<Quad> Crystal(Tex t, double time)
    {
        var y = (float)Math.Sin(time * 1.6) * .12f - 2.25f;
        var q = new List<Quad>();
        foreach (var (n, k, u) in new[] { (1, 1f, 0), (2, .8f, 0), (3, .56f, 32) })
            q.AddRange(Quads([L("g", 0, 0, 0, -4, -4, -4, 8, 8, 8, u, 0)], t, new Pose(new(0, y + 2.25f * (1 - k), 0), (float)time * .9f * n, 1.5f * k)
                { TexWidth = 64, Limbs = { ["g"] = (new(MathF.PI / 3 * n, 0, MathF.PI / 4), default) } }));
        return q;
    }

    static Vector3 Turn(Vector3 p, Vector3 r)
    {
        if (r.X != 0) { var (s, c) = MathF.SinCos(r.X); p = new(p.X, p.Y * c - p.Z * s, p.Y * s + p.Z * c); }
        if (r.Y != 0) { var (s, c) = MathF.SinCos(r.Y); p = new(p.X * c + p.Z * s, p.Y, p.Z * c - p.X * s); }
        if (r.Z != 0) { var (s, c) = MathF.SinCos(r.Z); p = new(p.X * c - p.Y * s, p.X * s + p.Y * c, p.Z); }
        return p;
    }

    public static List<Quad> Quads(Limb[] model, Tex t, Pose pose)
    {
        var q = new List<Quad>(model.Length * 6);
        var us = pose.TexWidth > 0 ? (float)t.W / pose.TexWidth : t.W == 128 && model.Length == 12 ? 2 : 1;
        var (sy, cy) = MathF.SinCos(pose.Yaw);
        foreach (var m in model)
        {
            var extra = pose.Limbs.GetValueOrDefault(m.Name);
            var turn = m.Turn + extra.Turn;
            Vector3 Pt(float x, float y, float z)
            {
                var p = Turn(new(x, y, z), turn) + m.Pivot + extra.Shift;
                float X = p.X / 16 * pose.Scale, Y = (24 - p.Y) / 16 * pose.Scale, Z = -p.Z / 16 * pose.Scale;
                return pose.At + new Vector3(X * cy + Z * sy, Y, Z * cy - X * sy);
            }
            float w = m.Box[3], h = m.Box[4], d = m.Box[5], x0 = m.Box[0] - m.Puff, y0 = m.Box[1] - m.Puff, z0 = m.Box[2] - m.Puff, x1 = m.Box[0] + w + m.Puff, y1 = m.Box[1] + h + m.Puff, z1 = m.Box[2] + d + m.Puff;
            int u = m.U, v = m.V;
            void Face(Vector3 o, Vector3 a, Vector3 b, float u0, float v0, float u1, float v1)
            {
                Vector3 U = a - o, V = b - o, n = Vector3.Cross(V, U);
                n = n.Length() is > 0 and var len ? n / len : n;
                var k = Math.Min(1, .4f + .485f * (Math.Max(0, .2f * n.X + n.Y - .7f * n.Z) + Math.Max(0, -.2f * n.X + n.Y + .7f * n.Z)));
                var l = pose.Light * k;
                q.Add(new() { O = o, U = U, V = V, T = t, U0 = u0 * us, V0 = v0 * us, U1 = u1 * us, V1 = v1 * us, L = [l.X, l.Y, l.Z], Lift = pose.Lift + (m.Puff > 0 ? .01f : 0) });
            }
            Face(Pt(x0, y0, z0), Pt(x1, y0, z0), Pt(x0, y1, z0), u + d, v + d, u + d + w, v + d + h);
            Face(Pt(x0, y0, z1), Pt(x0, y0, z0), Pt(x0, y1, z1), u, v + d, u + d, v + d + h);
            Face(Pt(x1, y0, z0), Pt(x1, y0, z1), Pt(x1, y1, z0), u + d + w, v + d, u + 2 * d + w, v + d + h);
            Face(Pt(x1, y0, z1), Pt(x0, y0, z1), Pt(x1, y1, z1), u + 2 * d + w, v + d, u + 2 * d + 2 * w, v + d + h);
            Face(Pt(x0, y0, z1), Pt(x1, y0, z1), Pt(x0, y0, z0), u + d, v, u + d + w, v + d);
            Face(Pt(x0, y1, z0), Pt(x1, y1, z0), Pt(x0, y1, z1), u + d + w, v, u + d + 2 * w, v + d);
        }
        return q;
    }
}
