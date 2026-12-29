using System.Diagnostics;
using System.Reflection;

namespace ServerManager.Core;

public record AppRelease(Version Version, string Url, string Notes);

/// <summary>Updates the app itself from the latest GitHub release.</summary>
public static class AppUpdate
{
    public const string Repo = "JamL0LS/mc-server-manager";

    public static Version Current =>
        Assembly.GetEntryAssembly()?.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : new Version(0, 0, 0);

    public static Version? ParseTag(string tag) => Version.TryParse(tag.TrimStart('v', 'V'), out var v) ? v : null;

    /// <summary>The latest release if it's newer than this app and has an .exe attached, else null.</summary>
    public static async Task<AppRelease?> Check()
    {
        try
        {
            var j = await Http.GetJson($"https://api.github.com/repos/{Repo}/releases/latest");
            if (ParseTag((string?)j["tag_name"] ?? "") is not { } v || v <= Current) return null;
            var url = (j["assets"]?.AsArray() ?? [])
                .Select(a => (string?)a?["browser_download_url"])
                .FirstOrDefault(u => u != null && u.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            return url == null ? null : new AppRelease(v, url, (string?)j["body"] ?? "");
        }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { return null; } // no releases yet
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
