using System.IO.Compression;

namespace ServerManager.Core;

/// <summary>A picture as RGBA bytes.</summary>
public record Pixels(int W, int H, byte[] Rgba)
{
    public static Pixels Blank(int w, int h) => new(w, h, new byte[w * h * 4]);

    public void Set(int x, int y, (int R, int G, int B) c, byte a = 255)
    {
        if (x < 0 || y < 0 || x >= W || y >= H) return;
        var i = (y * W + x) * 4;
        (Rgba[i], Rgba[i + 1], Rgba[i + 2], Rgba[i + 3]) = ((byte)c.R, (byte)c.G, (byte)c.B, a);
    }

    public byte[] Png()
    {
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, true))
            for (int y = 0; y < H; y++) { z.WriteByte(0); z.Write(Rgba, y * W * 4, W * 4); }
        using var o = new MemoryStream();
        o.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Chunk("IHDR", [.. Big((uint)W), .. Big((uint)H), 8, 6, 0, 0, 0]);
        Chunk("IDAT", raw.ToArray());
        Chunk("IEND", []);
        return o.ToArray();

        void Chunk(string type, byte[] data)
        {
            byte[] body = [.. System.Text.Encoding.ASCII.GetBytes(type), .. data];
            var crc = 0xFFFFFFFFu;
            foreach (var b in body) { crc ^= b; for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1)); }
            o.Write(Big((uint)data.Length));
            o.Write(body);
            o.Write(Big(~crc));
        }
        static byte[] Big(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
    }

    /// <summary>Shrinks to fit, keeping the shape. Never grows.</summary>
    public Pixels Fit(int maxW, int maxH)
    {
        var k = Math.Min(1, Math.Min((double)maxW / W, (double)maxH / H));
        if (k >= 1) return this;
        var o = Blank(Math.Max(1, (int)(W * k)), Math.Max(1, (int)(H * k)));
        for (int y = 0; y < o.H; y++)
            for (int x = 0; x < o.W; x++)
                Array.Copy(Rgba, ((y * H / o.H) * W + x * W / o.W) * 4, o.Rgba, (y * o.W + x) * 4, 4);
        return o;
    }
}

public enum PortalLook { Open, Asleep, Crashed }

/// <summary>The portals' own pictures and lettering, all drawn here: nothing of Mojang's goes into the pack sent to players.</summary>
public static class HubArt
{
    public const int PortalW = 32, PortalH = 48, Frames = 32;

    static double Hash(double x, double y) { var n = Math.Sin(x * 127.1 + y * 311.7) * 43758.5453; return n - Math.Floor(n); }
    static (int R, int G, int B) Rgb(uint c) => ((int)(c >> 16 & 255), (int)(c >> 8 & 255), (int)(c & 255));

    // ---------------- colours ----------------

    /// <summary>The two strongest colours of a picture, as 0xRRGGBB.</summary>
    public static (uint, uint) Colours(Pixels p)
    {
        var all = new List<double[]>();
        for (int i = 0; i < p.Rgba.Length; i += 4 * Math.Max(1, p.W * p.H / 1024))
            if (p.Rgba[i + 3] > 127) all.Add([p.Rgba[i], p.Rgba[i + 1], p.Rgba[i + 2]]);
        if (all.Count == 0) return (0x5A82A0, 0x3C5A78);
        static double Far(double[] a, double[] b) => Math.Sqrt(a.Zip(b, (x, y) => (x - y) * (x - y)).Sum());
        var means = new List<double[]> { all[0] };
        while (means.Count < 6) means.Add(all.MaxBy(c => means.Min(m => Far(m, c)))!);
        var count = new int[6];
        for (int round = 0; round < 8; round++)
        {
            var sum = Enumerable.Range(0, 6).Select(_ => new double[3]).ToArray();
            count = new int[6];
            foreach (var c in all)
            {
                var best = Enumerable.Range(0, 6).MinBy(i => Far(c, means[i]));
                for (int j = 0; j < 3; j++) sum[best][j] += c[j];
                count[best]++;
            }
            for (int i = 0; i < 6; i++) if (count[i] > 0) means[i] = sum[i].Select(v => v / count[i]).ToArray();
        }
        // Colourful beats common, so a mostly grey or black icon still gives its accent.
        var ranked = Enumerable.Range(0, 6).Where(i => count[i] > 0)
            .OrderByDescending(i => count[i] * (.15 + (means[i].Max() - means[i].Min()) / 255) * (means[i].Max() < 50 ? .2 : 1))
            .Select(i => means[i]).ToList();
        var second = ranked.Skip(1).FirstOrDefault(c => Far(c, ranked[0]) > 60) ?? ranked[0];
        static uint Pack(double[] c) => (uint)c[0] << 16 | (uint)c[1] << 8 | (uint)c[2];
        return (Pack(ranked[0]), Pack(second));
    }

    /// <summary>One colour as six flat tones from deep to pale. The hue is kept; only the light changes.</summary>
    public static (int R, int G, int B)[] Ramp(uint colour)
    {
        var (r, g, b) = Rgb(colour);
        double max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        var h = d == 0 ? 0 : (max == r ? ((g - b) / d + 6) % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4) * 60;
        var s = max == 0 ? 0 : d / max;
        s = s < .12 ? s : Math.Min(.92, s * .5 + .45);
        var cool = h is > 60 and < 250 ? 1 : -1;
        (double, double, double)[] steps = [(14, 1, .2), (9, 1, .42), (3, 1, .66), (0, .94, .9), (-6, .56, 1), (-8, .14, 1)];
        return steps.Select(t =>
        {
            var (hue, sat, v) = ((h + t.Item1 * cool + 360) % 360, Math.Min(1, s * t.Item2), t.Item3);
            int Part(int n) { var k = (n + hue / 60) % 6; return (int)Math.Round(255 * (v - v * sat * Math.Max(0, Math.Min(k, Math.Min(4 - k, 1))))); }
            return (Part(5), Part(3), Part(1));
        }).ToArray();
    }

    // ---------------- the portal ----------------

    /// <summary>One frame of the swirl, t running 0 to 1. A sleeping portal is dark, a crashed one grey and cracked.</summary>
    public static Pixels Portal(uint first, uint second, double t, PortalLook look = PortalLook.Open)
    {
        var ramps = new[] { Ramp(first), Ramp(second) };
        var o = Pixels.Blank(PortalW, PortalH);
        var turn = t * Math.PI * 2;
        for (int y = 0; y < PortalH; y++)
            for (int x = 0; x < PortalW; x++)
            {
                double u = (x + .5 - PortalW / 2.0) / (PortalW / 2.0), v = (y + .5 - PortalH / 2.0) / (PortalH / 2.0), r = Math.Sqrt(u * u + v * v);
                if (r > 1) continue;
                var ph = Math.Atan2(v, u) + 3.1 * Math.Log(r + .1) - turn;
                var w = Math.Sin(2 * ph);
                var arm = Math.Sin(ph - .5) > .45 ? 1 : 0;
                var n = Hash(x / 2, (y + 3 * (x / 5)) / 3) * .6 + Hash((x + y % 3) / 3, y) * .4;
                var q = (int)Math.Clamp(Math.Floor(3.15 + w * 1.05 + (n - .5) * 1.3 - Math.Max(0, .4 - r) * 5), 0, 4);
                if (w > .86 && n > .36 && r > .1) q = 5;
                double Out(double pad) => Math.Sqrt(Math.Pow((Math.Abs(x + .5 - PortalW / 2.0) + pad) / (PortalW / 2.0), 2) + Math.Pow((Math.Abs(y + .5 - PortalH / 2.0) + pad) / (PortalH / 2.0), 2));
                bool rim = Out(1.15) > 1, inner = Out(2.3) > 1; // a pale broken edge
                if (rim) q = 5; else if (inner) q = n > .55 ? 4 : Math.Max(q, 3);
                var ramp = ramps[rim || inner ? 0 : arm];
                var k = ramp[q];
                if (look == PortalLook.Asleep) k = ramp[new[] { 0, 0, 0, 1, 1, 2 }[q]];
                if (look == PortalLook.Crashed)
                {
                    var e = new[] { 34, 52, 74, 98, 122, 150 }[q];
                    k = (e, e, e + 4);
                    bool Crack(double at, double f) => Math.Abs(u - at - .22 * Math.Sin(v * f) - .12 * (Hash(0, y / 3) - .5)) < .06;
                    if (Crack(-.1, 5) || (v > -.1 && Crack(.15 + v * .6, 3)) || (v < .2 && Crack(-.2 + v * .7, 4))) k = (14, 12, 16);
                }
                o.Set(x, y, k);
            }
        return o;
    }

    /// <summary>Every frame below each other, each in the middle of a square, which is what an item picture has to be.</summary>
    public static Pixels Strip(uint first, uint second, PortalLook look)
    {
        var frames = look == PortalLook.Open ? Frames : 1;
        var o = Pixels.Blank(PortalH, PortalH * frames);
        for (int f = 0; f < frames; f++)
        {
            var p = Portal(first, second, (double)f / Frames, look);
            for (int y = 0; y < PortalH; y++)
                Array.Copy(p.Rgba, y * PortalW * 4, o.Rgba, ((f * PortalH + y) * PortalH + (PortalH - PortalW) / 2) * 4, PortalW * 4);
        }
        return o;
    }

    // ---------------- the title ----------------

    // Heavy square capitals of our own: width, then ten rows of bits.
    static readonly Dictionary<char, int[]> Font = ("A8,255,255,231,231,231,255,255,231,231,231;B8,254,255,231,231,254,254,231,231,255,254;C8,255,255,224,224,224,224,224,224,255,255;" +
        "D8,254,255,231,231,231,231,231,231,255,254;E8,255,255,224,224,252,252,224,224,255,255;F8,255,255,224,224,252,252,224,224,224,224;G8,255,255,224,224,239,239,231,231,255,255;" +
        "H8,231,231,231,231,255,255,231,231,231,231;I3,7,7,7,7,7,7,7,7,7,7;J8,7,7,7,7,7,7,231,231,255,255;K8,231,231,238,252,248,248,252,238,231,231;L8,224,224,224,224,224,224,224,224,255,255;" +
        "M11,1799,1935,2015,2047,1911,1831,1799,1799,1799,1799;W11,1799,1799,1799,1799,1831,1911,2047,2015,1935,1799;N9,455,487,503,511,479,463,455,455,455,455;" +
        "O8,255,255,231,231,231,231,231,231,255,255;P8,255,255,231,231,255,255,224,224,224,224;Q8,255,255,231,231,231,231,231,255,255,7;R8,255,255,231,231,254,252,238,231,231,231;" +
        "S8,255,255,224,224,255,255,7,7,255,255;T9,511,511,56,56,56,56,56,56,56,56;U8,231,231,231,231,231,231,231,231,255,255;V9,455,455,455,455,455,455,495,254,124,56;" +
        "X9,455,455,495,254,124,124,254,495,455,455;Y9,455,455,455,495,254,124,56,56,56,56;Z8,255,255,7,14,28,56,112,224,255,255;08,126,255,231,231,231,231,231,231,255,126;" +
        "15,7,15,31,31,7,7,7,7,7,7;28,255,255,7,7,255,255,224,224,255,255;38,255,255,7,7,63,63,7,7,255,255;48,231,231,231,231,255,255,7,7,7,7;58,255,255,224,224,254,255,7,7,255,254;" +
        "68,255,255,224,224,255,255,231,231,255,255;78,255,255,7,7,14,14,28,28,28,28;88,255,255,231,231,126,126,231,231,255,255;98,255,255,231,231,255,255,7,7,255,255;" +
        "-5,0,0,0,0,31,31,0,0,0,0;!3,7,7,7,7,7,7,0,0,7,7;.3,0,0,0,0,0,0,0,0,7,7;'3,7,7,7,0,0,0,0,0,0,0;:3,0,7,7,0,0,0,7,7,0,0;+6,0,0,12,12,63,63,12,12,0,0;&9,240,504,504,240,503,510,444,476,510,247")
        .Split(';').ToDictionary(s => s[0], s => s[1..].Split(',').Select(int.Parse).ToArray());

    /// <summary>A raised block title in the portal's colour, at most 256 wide so it fits in the game's text.</summary>
    public static Pixels Title(string text, uint colour)
    {
        text = text.ToUpperInvariant().Trim();
        if (text.Length > 24) text = text[..24];
        var lines = new List<string> { text };
        var space = text.Select((c, i) => (c, i)).Where(p => p.c == ' ').OrderBy(p => Math.Abs(p.i - text.Length / 2.0)).Select(p => p.i).FirstOrDefault();
        if (text.Length > 9 && space > 0) lines = [text[..space], text[(space + 1)..]];
        int Width(string l) => l.Sum(c => Font.TryGetValue(c, out var f) ? f[0] + 1 : 5) - 1;
        var wide = Math.Max(12, lines.Max(Width));
        var on = new HashSet<(int X, int Y)>();
        for (int n = 0; n < lines.Count; n++)
        {
            var x = (wide - Width(lines[n])) / 2;
            foreach (var ch in lines[n])
            {
                if (!Font.TryGetValue(ch, out var f)) { x += 5; continue; }
                for (int y = 0; y < 10; y++)
                    for (int i = 0; i < f[0]; i++)
                        if ((f[y + 1] >> (f[0] - 1 - i) & 1) != 0) on.Add((x + i, y + n * 13));
                x += f[0] + 1;
            }
        }
        const int U = 2, Deep = 4, Edge = 2;
        var o = Pixels.Blank(wide * U + Edge * 2, (lines.Count * 13 - 3) * U + Deep + Edge * 2);
        var r = Ramp(colour);
        void Layer(int down, int grow, (int, int, int) c)
        {
            foreach (var (a, b) in on)
                for (int y = -grow; y < U + grow; y++)
                    for (int x = -grow; x < U + grow; x++) o.Set(Edge + a * U + x, Edge + b * U + down + y, c);
        }
        for (int d = Deep; d >= 0; d--) Layer(d, Edge, (8, 6, 12));
        for (int d = Deep; d > 0; d--) Layer(d, 0, r[d > 2 ? 0 : 1]);
        foreach (var (a, b) in on)
            for (int j = 0; j < U; j++)
                for (int i = 0; i < U; i++)
                {
                    var k = !on.Contains((a, b - 1)) && j == 0 ? r[5] : !on.Contains((a, b + 1)) && j == U - 1 ? r[2] : !on.Contains((a - 1, b)) && i == 0 ? r[4] : r[3];
                    o.Set(Edge + a * U + i, Edge + b * U + j, k);
                }
        return o.Fit(256, 256);
    }
}
