using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace ServerManager.Core;

/// <summary>Downloads and caches Eclipse Temurin Java runtimes per major version.</summary>
public static class JavaManager
{
    static readonly SemaphoreSlim Lock = new(1, 1);
    static string Exe => OperatingSystem.IsWindows() ? "java.exe" : "java";

    public static string? FindInstalled(int major)
    {
        var dir = Path.Combine(AppPaths.JavaDir, major.ToString());
        if (!Directory.Exists(dir)) return null;
        return Directory.EnumerateFiles(dir, Exe, SearchOption.AllDirectories)
            .FirstOrDefault(f => Path.GetFileName(Path.GetDirectoryName(f)) == "bin");
    }

    public static async Task<string> EnsureJava(int major, IProgress<string>? status = null, IProgress<double>? pct = null)
    {
        await Lock.WaitAsync();
        try
        {
            if (FindInstalled(major) is { } found) return found;

            string os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "mac" : "linux";
            string arch = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "aarch64" : "x64";
            string ext = os == "windows" ? ".zip" : ".tar.gz";
            var dir = Path.Combine(AppPaths.JavaDir, major.ToString());
            var archive = Path.Combine(AppPaths.JavaDir, $"java{major}{ext}");

            status?.Report($"Downloading Java {major}...");
            try
            {
                await Http.Download(Url(major, os, arch, "jre"), archive, pct);
            }
            catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                // Some versions/platforms only publish a JDK.
                await Http.Download(Url(major, os, arch, "jdk"), archive, pct);
            }

            status?.Report($"Unpacking Java {major}...");
            var tmpDir = dir + ".tmp";
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
            // Off the UI thread: unpacking Java takes a while and would freeze the window.
            if (ext == ".zip") await Task.Run(() => ZipFile.ExtractToDirectory(archive, tmpDir));
            else
            {
                Directory.CreateDirectory(tmpDir);
                await using var gz = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress);
                await TarFile.ExtractToDirectoryAsync(gz, tmpDir, true);
            }
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.Move(tmpDir, dir);
            File.Delete(archive);

            return FindInstalled(major) ?? throw new IOException($"Java {major} was downloaded but java could not be found in it.");
        }
        finally { Lock.Release(); }
    }

    static string Url(int major, string os, string arch, string kind) =>
        $"https://api.adoptium.net/v3/binary/latest/{major}/ga/{os}/{arch}/{kind}/hotspot/normal/eclipse";
}
