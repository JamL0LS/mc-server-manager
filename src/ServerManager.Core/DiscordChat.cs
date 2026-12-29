using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ServerManager.Core;

public record DiscordMessage(string Id, string Author, string Text, bool FromBot)
{
    /// <summary>Addresses of the pictures to draw under the message.</summary>
    public IReadOnlyList<string> Pictures { get; init; } = [];
}

/// <summary>A Discord channel read and written with the user's own bot. Asking for new messages needs no open connection.</summary>
public partial class DiscordChat(string token, string channel)
{
    const string Api = "https://discord.com/api/v10/channels/";
    public string Token { get; } = token;
    public string Channel { get; } = channel;
    string? _after;

    public static bool IsChannelId(string s) => ChannelRx().IsMatch(s);
    public static bool IsToken(string s) => TokenRx().IsMatch(s);

    /// <summary>Text from a player or a Discord user, on one line, without colour codes and not too long.</summary>
    public static string Clean(string s)
    {
        var t = new string(s.Where(c => !char.IsControl(c) || c == '\n').Where(c => c is not ('§' or '\uFE0F' or '\u200D')).ToArray()).Replace('\n', ' ').Trim();
        t = SkinToneRx().Replace(t, ""); // the game's font has no joiners or skin tones, only boxes for them
        return t.Length > 256 ? t[..256] + "…" : t;
    }

    /// <summary>The command that shows a Discord message in the game. JSON keeps the text from being read as anything else.</summary>
    public static string Tellraw(DiscordMessage m) => "tellraw @a " + new JsonArray(
        new JsonObject { ["text"] = "[Discord] ", ["color"] = "blue" },
        new JsonObject { ["text"] = $"<{Clean(m.Author)}> {Clean(m.Text)}" }).ToJsonString();

    /// <summary>Discord's list is newest first; this returns oldest first.</summary>
    public static List<DiscordMessage> Parse(string json) => JsonNode.Parse(json)!.AsArray().Reverse().Select(m => Read(m!)).ToList();

    static string Name(JsonNode user) => (string?)user["global_name"] ?? (string)user["username"]!;

    /// <summary>Turns Discord's codes into words, and lists what can be drawn: custom emoji, lone emoji, stickers, images.</summary>
    static DiscordMessage Read(JsonNode m)
    {
        var text = (string?)m["content"] ?? "";
        var pictures = ChatPictures.OnlyEmoji(text).Select(ChatPictures.EmojiUrl).ToList();
        pictures.AddRange(CustomEmojiRx().Matches(text).Select(x => $"https://cdn.discordapp.com/emojis/{x.Groups[2].Value}.png?size=32").Distinct().Take(3));
        text = CustomEmojiRx().Replace(text, ":$1:");
        foreach (var u in m["mentions"]?.AsArray() ?? [])
            text = text.Replace($"<@{(string)u!["id"]!}>", "@" + Name(u)).Replace($"<@!{(string)u["id"]!}>", "@" + Name(u));
        text = RoleRx().Replace(ChannelMentionRx().Replace(text, "#channel"), "@role");
        var words = new List<string> { text };
        foreach (var s in m["sticker_items"]?.AsArray() ?? [])
        {
            words.Add($"[sticker: {(string?)s!["name"]}]");
            if ((int?)s["format_type"] != 3) pictures.Add($"https://media.discordapp.net/stickers/{(string)s["id"]!}.png?size=64"); // 3 is an animation file
        }
        foreach (var f in m["attachments"]?.AsArray() ?? [])
        {
            var image = ((string?)f!["content_type"])?.StartsWith("image/") == true && (string?)f["proxy_url"] is { };
            words.Add(image ? "[picture]" : $"[file: {(string?)f["filename"]}]");
            if (image && (int?)f["width"] is > 0 and var w && (int?)f["height"] is > 0 and var h)
            {
                var url = (string)f["proxy_url"]!;
                var scale = Math.Min(1, 128.0 / Math.Max(w, h)); // ask Discord for a small copy
                pictures.Add($"{url}{(url.Contains('?') ? '&' : '?')}format=png&width={Math.Max(1, (int)(w * scale))}&height={Math.Max(1, (int)(h * scale))}");
            }
        }
        var a = m["author"]!;
        return new DiscordMessage((string)m["id"]!, Name(a), string.Join(' ', words.Where(x => x != "")),
            (bool?)a["bot"] == true || m["webhook_id"] != null) { Pictures = pictures.Take(4).ToList() };
    }

    /// <summary>Messages written since the last call. The first call only notes where to start.</summary>
    public async Task<List<DiscordMessage>> Poll()
    {
        var first = _after == null;
        using var resp = await Send(HttpMethod.Get, first ? "?limit=1" : $"?limit=50&after={_after}");
        var list = Parse(await resp.Content.ReadAsStringAsync());
        _after = list.Count > 0 ? list[^1].Id : _after ?? "0";
        return first ? [] : list;
    }

    public async Task Post(string message)
    {
        using var _ = await Send(HttpMethod.Post, "", new JsonObject
        {
            ["content"] = message,
            ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() }, // a player typing @everyone pings nobody
        }.ToJsonString());
    }

    async Task<HttpResponseMessage> Send(HttpMethod method, string query, string? body = null)
    {
        using var req = new HttpRequestMessage(method, $"{Api}{Channel}/messages{query}");
        req.Headers.TryAddWithoutValidation("Authorization", $"Bot {Token}");
        req.Headers.UserAgent.Clear();
        req.Headers.TryAddWithoutValidation("User-Agent", "DiscordBot (https://github.com/JamL0LS/mc-server-manager, 1.0)");
        if (body != null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        var resp = await Http.Client.SendAsync(req);
        if (resp.IsSuccessStatusCode) return resp;
        var code = resp.StatusCode;
        resp.Dispose();
        throw new HttpRequestException(code switch
        {
            HttpStatusCode.Unauthorized => "Discord didn't accept the bot token.",
            HttpStatusCode.Forbidden => "The bot isn't allowed in that channel. Give it View Channel, Send Messages and Read Message History.",
            HttpStatusCode.NotFound => "Discord has no channel with that ID.",
            _ => $"Discord answered {(int)code}.",
        }, null, code);
    }

    /// <summary>Posts with the bot when one is set up, else through the webhook. A problem never stops the server.</summary>
    public static async Task<string> Tell(ServerEntry e, string message)
    {
        if (!e.HasDiscordBot) { await Discord.Send(e.DiscordWebhook, message); return ""; }
        try { await new DiscordChat(e.DiscordBotToken, e.DiscordChannel).Post(message); return ""; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return ex.Message; }
    }

    static (string Url, string Channel)? _hook;

    /// <summary>The channel a webhook posts in, or "" if Discord won't say.</summary>
    static async Task<string> HookChannel(string webhook)
    {
        if (_hook is { } h && h.Url == webhook) return h.Channel;
        try
        {
            var channel = (string?)(await Http.GetJson(webhook))["channel_id"] ?? "";
            _hook = (webhook, channel);
            return channel;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException or InvalidOperationException or System.Text.Json.JsonException) { return ""; }
    }

    /// <summary>
    /// Posts as the player, with their face, through the webhook. Without a usable one, or if Discord refuses
    /// the name, sends the plain line the usual way.
    /// </summary>
    public static async Task<string> TellAs(ServerEntry e, string player, string message, string plain)
    {
        if (e.DiscordWebhook != "" && (!e.HasDiscordBot || await HookChannel(e.DiscordWebhook) == e.DiscordChannel)
            && await Discord.Send(e.DiscordWebhook, message, player, Face(player))) return "";
        return await Tell(e, plain);
    }

    /// <summary>The name in chat can carry a team prefix, so the face is looked up by its last word.</summary>
    public static string Face(string player) =>
        $"https://mc-heads.net/avatar/{Uri.EscapeDataString(player.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "Steve")}/128";

    [GeneratedRegex(@"\ud83c[\udffb-\udfff]")] private static partial Regex SkinToneRx();
    [GeneratedRegex(@"<a?:(\w+):(\d+)>")] private static partial Regex CustomEmojiRx();
    [GeneratedRegex(@"<#\d+>")] private static partial Regex ChannelMentionRx();
    [GeneratedRegex(@"<@&\d+>")] private static partial Regex RoleRx();
    [GeneratedRegex(@"^\d{15,22}$")] private static partial Regex ChannelRx();
    [GeneratedRegex(@"^[\w.\-]{40,100}$")] private static partial Regex TokenRx();
}
