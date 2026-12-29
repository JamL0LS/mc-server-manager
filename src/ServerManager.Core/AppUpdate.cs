using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Nodes;

namespace ServerManager.Core;

public record AppRelease(Version Version, string Url, string Notes);

/// <summary>Updates the app itself from GitHub releases.</summary>
public static class AppUpdate
{
    public const string Repo = "JamL0LS/mc-server-manager";

    /// <summary>Three parts for a normal release; a nightly build adds its build number as a fourth.</summary>
    public static Version Current =>
        Assembly.GetEntryAssembly()?.GetName().Version is not { } v ? new Version(0, 0, 0)
        : v.Revision > 0 ? v : new Version(v.Major, v.Minor, Math.Max(v.Build, 0));

    /// <summary>Whether to offer nightly builds: what Settings says, else whether this copy is one.</summary>
    public static bool Nightly => AppSettings.Current.Nightly ?? Current.Revision > 0;

    public static Version? ParseTag(string tag) => Version.TryParse(tag.TrimStart('v', 'V'), out var v) ? v : null;

    /// <summary>The newest build on the chosen channel if it's newer than this app, else null.</summary>
    public static async Task<AppRelease?> Check()
    {
        // GitHub's "latest" skips pre-releases, so normal users never see the nightly one.
        var stable = await Get("latest");
        var nightly = Nightly ? await Get("tags/nightly") : null;
        return Pick(stable, nightly, Current);
    }

    static async Task<JsonNode?> Get(string which)
    {
        try { return await Http.GetJson($"https://api.github.com/repos/{Repo}/releases/{which}"); }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { return null; } // no such release yet
    }

    /// <summary>A release is versioned by its tag (v1.2.3); the nightly one keeps its tag, so by its name (v1.2.3.4).</summary>
    public static AppRelease? Pick(JsonNode? stable, JsonNode? nightly, Version current)
    {
        AppRelease? Read(JsonNode? j, string field)
        {
            if (ParseTag((string?)j?[field] ?? "") is not { } v || v <= current) return null;
            var url = (j!["assets"]?.AsArray() ?? [])
                .Select(a => (string?)a?["browser_download_url"])
                .FirstOrDefault(u => u != null && u.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            return url == null ? null : new AppRelease(v, url, (string?)j["body"] ?? "");
        }
        var s = Read(stable, "tag_name");
        var n = Read(nightly, "name");
        return n != null && (s == null || n.Version > s.Version) ? n : s;
    }

    /// <summary>Downloads the new .exe over the running one (Windows lets a running exe be renamed) and starts it.</summary>
    public static async Task Install(AppRelease r, IProgress<double>? progress = null, Action? beforeStart = null)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Can't find the app's own file.");
        var fresh = exe + ".new";
        await Http.Download(r.Url, fresh, progress);
        File.Move(exe, exe + ".old", overwrite: true);
        try { File.Move(fresh, exe); }
        catch { File.Move(exe + ".old", exe); throw; } // never leave the user without an exe

        beforeStart?.Invoke(); // the new copy must not find this one still running
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
    }

    /// <summary>Deletes the previous version left behind by an update.</summary>
    public static void CleanUp()
    {
        try { if (Environment.ProcessPath is { } exe && File.Exists(exe + ".old")) File.Delete(exe + ".old"); }
        catch (IOException) { } catch (UnauthorizedAccessException) { } // old one still closing; next start gets it
    }
}
