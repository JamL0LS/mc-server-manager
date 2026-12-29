using System.Text.Json.Nodes;
using ServerManager.Core;

namespace ServerManager.Tests;

public class UpdateTests
{
    static JsonNode Release(string tag, string name) => JsonNode.Parse(
        $$"""{"tag_name":"{{tag}}","name":"{{name}}","assets":[{"browser_download_url":"https://x/{{tag}}.exe"}]}""")!;

    [Theory]
    [InlineData("0.9.7", "0.9.7.3")] // newer nightly than the release
    [InlineData("0.9.7.3", null)]    // already on it
    [InlineData("0.9.7.2", "0.9.7.3")]
    public void Offers_the_newer_nightly(string current, string? expected) => Assert.Equal(expected,
        AppUpdate.Pick(Release("v0.9.7", "v0.9.7"), Release("nightly", "v0.9.7.3"), Version.Parse(current))?.Version.ToString());

    [Fact]
    public void A_newer_release_beats_an_old_nightly() => Assert.Equal("1.0.0",
        AppUpdate.Pick(Release("v1.0.0", "v1.0.0"), Release("nightly", "v0.9.7.3"), new Version(0, 9, 7, 1))?.Version.ToString());

    [Fact]
    public void Without_nightlies_only_releases_count() => Assert.Null(AppUpdate.Pick(Release("v0.9.7", "v0.9.7"), null, new Version(0, 9, 7)));
}
