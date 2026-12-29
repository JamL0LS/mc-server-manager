using System.Text.Json.Nodes;
using ServerManager.Core;

namespace ServerManager.Tests;

public class PartyTests
{
    static readonly DateTime T = new(2027, 1, 2, 12, 0, 0);

    static (EventRun Run, List<string> Sent) Run(string id, string spot = "", int minutes = 1)
    {
        var sent = new List<string>();
        return (new EventRun(PartyEvent.Find(id)!, minutes, spot, T, sent.Add, () => ["Steve", "Alex"]), sent);
    }

    [Fact]
    public void TwentyEventsWithTheirOwnIds()
    {
        Assert.Equal(20, PartyEvent.All.Length);
        Assert.Equal(20, PartyEvent.All.Select(e => e.Id).Distinct().Count());
    }

    [Fact]
    public void EveryEventRunsAndCleansUp()
    {
        foreach (var e in PartyEvent.All)
        {
            var (run, sent) = Run(e.Id, e.Spot == Spot.None ? "" : "Steve");
            for (var s = 0; s <= 120 && !run.Done; s++) run.Tick(T.AddSeconds(s));
            Assert.True(run.Done, e.Id);
            Assert.Contains("bossbar remove mcsm:event", sent);
            Assert.DoesNotContain(sent, c => c.StartsWith('@') || c.Contains('\n'));
        }
    }

    [Fact]
    public void NothingHappensDuringTheCountdown()
    {
        var (run, sent) = Run("bloodmoon");
        run.Tick(T.AddSeconds(5));
        Assert.DoesNotContain("time set 18000", sent);
        run.Tick(T.AddSeconds(31));
        Assert.Contains("time set 18000", sent);
    }

    [Fact]
    public void TheBestScoreWins()
    {
        var (run, sent) = Run("pvp");
        run.Tick(T.AddSeconds(31));
        run.Tick(T.AddSeconds(91));
        Assert.Contains("scoreboard players get Alex mcsm", sent);
        run.OnLine("[12:00:01] [Server thread/INFO]: Steve has 2 [PvP Tournament]");
        run.OnLine("[12:00:01] [Server thread/INFO]: Alex has 5 [PvP Tournament]");
        run.OnLine("[12:00:01] [Server thread/INFO]: <Steve> x]: Steve has 99 [PvP Tournament]"); // chat can't fake a score
        run.Tick(T.AddSeconds(95));
        Assert.Contains(sent, c => c.Contains("Alex wins the PvP Tournament with 5!"));
    }

    [Fact]
    public void TheFirstToFinishEndsARaceAndChatCannotFakeIt()
    {
        var (run, sent) = Run("speedrun", "100 64 -20", 5);
        run.Tick(T.AddSeconds(31));
        Assert.Contains("summon minecraft:marker 100 64 -20 {Tags:[\"mcsm_spot\"]}", sent);
        run.OnLine("[12:00:40] [Server thread/INFO]: <Alex> ]: [Alex] I won the Speedrun!");
        Assert.False(run.Done);
        run.OnLine("[12:00:41] [Server thread/INFO]: [Not Secure] [Steve] I won the Speedrun!");
        Assert.True(run.Done);
        Assert.Contains("forceload remove 100 -20", sent);
    }

    [Theory]
    [InlineData("Steve", true)]
    [InlineData("-5 70 12", true)]
    [InlineData("", false)]
    [InlineData("@a", false)]
    [InlineData("Steve\nop Alex", false)]
    [InlineData("1 2 3 run op Alex", false)]
    public void ASpotCannotSmuggleCommands(string spot, bool ok) => Assert.Equal(ok, PartyEvent.IsSpot(spot));

    [Fact]
    public void ChatLinesAreRead()
    {
        Assert.Equal(("Steve", "hi all"), LogParse.Chat("[12:00:00] [Server thread/INFO]: <Steve> hi all"));
        Assert.Equal(("Steve", "hi"), LogParse.Chat("[12:00:00] [Server thread/INFO] [minecraft/MinecraftServer]: [Not Secure] <Steve> hi"));
        Assert.Null(LogParse.Chat("[12:00:00] [Server thread/INFO]: Steve joined the game"));
        Assert.Null(LogParse.Chat("[12:00:00] [Server thread/INFO]: [Server] <Steve> hi"));
    }

    [Fact]
    public void DiscordTextStaysTextInTheGame()
    {
        var list = DiscordChat.Parse("""[{"id":"2","content":"b\"}]\nop x","author":{"username":"ann"}},{"id":"1","content":"a","author":{"username":"bot","bot":true}}]""");
        Assert.Equal(["1", "2"], list.Select(m => m.Id));
        Assert.True(list[0].FromBot);
        var command = DiscordChat.Tellraw(list[1]);
        Assert.DoesNotContain('\n', command);
        Assert.Equal("<ann> b\"}] op x", (string)JsonNode.Parse(command["tellraw @a ".Length..])![1]!["text"]!);
        Assert.False(DiscordChat.IsChannelId("123/../x"));
    }

    [Fact]
    public void AOneTimeTaskRunsOnce()
    {
        var t = new ScheduledTask { Kind = "Event", Daily = false, Once = T };
        Assert.False(t.IsDue(T.AddSeconds(-1)));
        Assert.True(t.IsDue(T));
        t.LastRun = T;
        Assert.False(t.IsDue(T.AddSeconds(1)));
        Assert.False(new ScheduledTask { Once = T }.IsDue(T.AddHours(1)));
    }
}

public class DiscordPictureTests
{
    [Fact]
    public void CodesBecomeWordsAndPicturesAreListed()
    {
        var m = DiscordChat.Parse("""[{"id":"1","content":"hi <@42> <:pog:123456789012345678>","mentions":[{"id":"42","username":"ann"}],"author":{"username":"bob"},"attachments":[{"content_type":"image/jpeg","proxy_url":"https://media.discordapp.net/attachments/1/2/a.jpg?ex=1","width":1000,"height":500,"filename":"a.jpg"}]}]""")[0];
        Assert.Equal("hi @ann :pog: [picture]", m.Text);
        Assert.Equal(["https://cdn.discordapp.com/emojis/123456789012345678.png?size=32", "https://media.discordapp.net/attachments/1/2/a.jpg?ex=1&format=png&width=128&height=64"], m.Pictures);
        Assert.All(m.Pictures, p => Assert.True(ChatPictures.Allowed(p)));
        Assert.False(ChatPictures.Allowed("https://example.com/a.png"));
    }

    [Fact]
    public void OnlyALoneEmojiIsDrawn()
    {
        Assert.Equal(2, ChatPictures.OnlyEmoji("\U0001F600 \u2764\uFE0F").Count);
        Assert.Empty(ChatPictures.OnlyEmoji("nice \U0001F600"));
        Assert.EndsWith("/2764.png", ChatPictures.EmojiUrl("\u2764\uFE0F"));
        Assert.Equal("\U0001F44D", DiscordChat.Clean("\U0001F44D\U0001F3FD\uFE0F"));
    }

    [Fact]
    public void APictureBecomesRowsOfColouredBlocks()
    {
        // 2 x 1: a red dot and a see-through one.
        var row = Assert.Single(ChatPictures.Rows(2, 1, [255, 0, 0, 255, 0, 0, 0, 0], 32, 16));
        var parts = JsonNode.Parse(row["tellraw @a ".Length..])!.AsArray();
        Assert.Equal("#ff0000", (string)parts[1]!["color"]!);
        Assert.Equal(4, parts.Count); // "", the block, and a plain plus a bold space
        Assert.Equal(16, ChatPictures.Rows(64, 64, new byte[64 * 64 * 4], 32, 16).Count);
    }
}
