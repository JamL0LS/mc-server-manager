using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ServerManager.Core;

public record DiscordMessage(string Id, string Author, string Text, bool FromBot);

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
        var t = new string(s.Where(c => !char.IsControl(c) || c == '\n').Where(c => c != '§').ToArray()).Replace('\n', ' ').Trim();
        return t.Length > 256 ? t[..256] + "…" : t;
    }

    /// <summary>The command that shows a Discord message in the game. JSON keeps the text from being read as anything else.</summary>
    public static string Tellraw(DiscordMessage m) => "tellraw @a " + new JsonArray(
        new JsonObject { ["text"] = "[Discord] ", ["color"] = "blue" },
        new JsonObject { ["text"] = $"<{Clean(m.Author)}> {Clean(m.Text)}" }).ToJsonString();

    /// <summary>Discord's list is newest first; this returns oldest first.</summary>
    public static List<DiscordMessage> Parse(string json) => JsonNode.Parse(json)!.AsArray().Reverse().Select(m =>
    {
        var a = m!["author"]!;
        return new DiscordMessage((string)m["id"]!, (string?)a["global_name"] ?? (string)a["username"]!, (string?)m["content"] ?? "",
            (bool?)a["bot"] == true || m["webhook_id"] != null);
    }).ToList();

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

    [GeneratedRegex(@"^\d{15,22}$")] private static partial Regex ChannelRx();
    [GeneratedRegex(@"^[\w.\-]{40,100}$")] private static partial Regex TokenRx();
}
