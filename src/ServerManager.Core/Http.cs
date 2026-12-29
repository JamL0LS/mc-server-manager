using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace ServerManager.Core;

public static class Http
{
    public static readonly HttpClient Client = CreateClient();

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("MCServerManager/0.1");
        return c;
    }

    public static async Task<JsonNode> GetJson(string url, CancellationToken ct = default) =>
        JsonNode.Parse(await Client.GetStringAsync(url, ct))!;

    /// <summary>Downloads to a temp file then moves into place, so a failed download never leaves a half file.</summary>
    public static async Task Download(string url, string dest, IProgress<double>? progress = null,
        string? hash = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var tmp = dest + ".part";
        using (var resp = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength;
            await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var dst = File.Create(tmp);
            var buf = new byte[81920];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                done += n;
                if (total > 0) progress?.Report((double)done / total.Value);
            }
        }
        if (hash != null)
        {
            await using var f = File.OpenRead(tmp);
            var actual = Convert.ToHexStringLower(hash.Length == 64 ? await SHA256.HashDataAsync(f, ct).ConfigureAwait(false) : await SHA1.HashDataAsync(f, ct).ConfigureAwait(false));
            if (!actual.Equals(hash, StringComparison.OrdinalIgnoreCase))
            {
                f.Close();
                File.Delete(tmp);
                throw new IOException($"Download of {Path.GetFileName(dest)} was corrupted (checksum mismatch). Try again.");
            }
        }
        File.Move(tmp, dest, true);
    }
}
