using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace ServerManager.Core;

/// <summary>Shows a small picture in game chat as rows of coloured blocks, which vanilla can do with no resource pack.</summary>
public static class ChatPictures
{
    public const int Width = 32, Height = 16, EmojiSize = 10; // chat is 320 px wide and a block is 9 px

    /// <summary>The picture Discord itself draws for a standard emoji (Twemoji, CC BY 4.0).</summary>
    public static string EmojiUrl(string emoji)
    {
        var runes = emoji.EnumerateRunes().Select(r => r.Value).ToList();
        if (!runes.Contains(0x200D)) runes.Remove(0xFE0F);
        return $"https://cdn.jsdelivr.net/gh/jdecked/twemoji@latest/assets/72x72/{string.Join('-', runes.Select(r => r.ToString("x")))}.png";
    }

    /// <summary>The emoji of a message that holds nothing else, at most three; otherwise none.</summary>
    public static List<string> OnlyEmoji(string text)
    {
        var found = new List<string>();
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            var part = e.GetTextElement();
            if (string.IsNullOrWhiteSpace(part)) continue;
            var first = Rune.GetRuneAt(part, 0);
            if (first.Value < 0x2600 || Rune.GetUnicodeCategory(first) != UnicodeCategory.OtherSymbol || found.Count == 3) return [];
            found.Add(part);
        }
        return found;
    }

    /// <summary>One tellraw command for each row of the picture, shrunk to fit. Only Discord's and Twemoji's hosts are asked.</summary>
    public static async Task<List<string>> Load(string url)
    {
        if (!Allowed(url)) return [];
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var resp = await Http.Client.GetAsync(url, limit.Token);
            if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentLength > 4_000_000) return [];
            var emoji = url.Contains("/emojis/") || url.Contains("/twemoji@");
            return GameAssets.Decode(await resp.Content.ReadAsByteArrayAsync(limit.Token)) is var (w, h, px)
                ? Rows(w, h, px, emoji ? EmojiSize : Width, emoji ? EmojiSize : Height) : [];
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return []; }
    }

    public static bool Allowed(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https"
        && u.Host is "cdn.discordapp.com" or "media.discordapp.net" or "cdn.jsdelivr.net";

    public static List<string> Rows(int w, int h, byte[] rgba, int maxW, int maxH)
    {
        if (w < 1 || h < 1) return [];
        var scale = Math.Min(1, Math.Min((double)maxW / w, (double)maxH / h));
        int outW = Math.Max(1, (int)Math.Round(w * scale)), outH = Math.Max(1, (int)Math.Round(h * scale));
        var rows = new List<string>();
        for (var y = 0; y < outH; y++)
        {
            var line = new JsonArray("");
            var (last, run) = ("", 0);
            void Flush()
            {
                if (last != "" && run > 0) line.Add(new JsonObject { ["text"] = new string('█', run), ["color"] = last });
                // A blank as wide as a block (9 px) is a plain space (4) and a bold one (5).
                else for (var i = 0; i < run; i++) { line.Add(new JsonObject { ["text"] = " " }); line.Add(new JsonObject { ["text"] = " ", ["bold"] = true }); }
                run = 0;
            }
            for (var x = 0; x < outW; x++)
            {
                var color = Average(w, rgba, x * w / outW, y * h / outH, Math.Max(x * w / outW + 1, (x + 1) * w / outW), Math.Max(y * h / outH + 1, (y + 1) * h / outH));
                if (color != last) { Flush(); last = color; }
                run++;
            }
            Flush();
            rows.Add("tellraw @a " + line.ToJsonString());
        }
        return rows;
    }

    /// <summary>The colour of a patch as #rrggbb, or "" when it's mostly see-through.</summary>
    static string Average(int w, byte[] px, int x0, int y0, int x1, int y1)
    {
        long r = 0, g = 0, b = 0, a = 0;
        for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                var i = (y * w + x) * 4;
                r += px[i] * px[i + 3]; g += px[i + 1] * px[i + 3]; b += px[i + 2] * px[i + 3]; a += px[i + 3];
            }
        return a < 128L * (x1 - x0) * (y1 - y0) ? "" : $"#{r / a:x2}{g / a:x2}{b / a:x2}";
    }
}
