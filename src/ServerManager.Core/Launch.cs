using System.Diagnostics;

namespace ServerManager.Core;

public static class Launch
{
    public static ProcessStartInfo Build(ServerEntry e, string? javaPath)
    {
        ProcessStartInfo psi;
        if (e.Type == ServerType.Calcite)
        {
            var exe = Path.Combine(e.Folder, OperatingSystem.IsWindows() ? "calcite-server.exe" : "calcite-server");
            psi = new ProcessStartInfo(exe);
        }
        else
        {
            psi = new ProcessStartInfo(javaPath ?? throw new ArgumentNullException(nameof(javaPath)));
            psi.ArgumentList.Add($"-Xms{e.MemoryMb}M");
            psi.ArgumentList.Add($"-Xmx{e.MemoryMb}M");
            // shortcut: splits extra args on spaces, so quoted args with spaces aren't supported yet.
            foreach (var a in e.ExtraJvmArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries)) psi.ArgumentList.Add(a);
            // Paper colours its console; those codes would show up as junk here.
            if (e.Type == ServerType.Paper) psi.ArgumentList.Add("-Dterminal.ansi=false");
            if (e.Type == ServerType.NeoForge)
            {
                var args = Path.Combine("libraries", "net", "neoforged", "neoforge", e.LoaderVersion,
                    OperatingSystem.IsWindows() ? "win_args.txt" : "unix_args.txt");
                if (!File.Exists(Path.Combine(e.Folder, args)))
                    throw new FileNotFoundException($"NeoForge {e.LoaderVersion} isn't fully installed in this folder ({args} is missing).");
                psi.ArgumentList.Add("@" + args);
            }
            else
            {
                psi.ArgumentList.Add("-jar");
                psi.ArgumentList.Add(e.Jar);
            }
        }
        // shortcut: splits on spaces, so world names with spaces aren't supported here yet.
        foreach (var a in $"{e.ServerArgs} {e.NextStartArgs}".Split(' ', StringSplitOptions.RemoveEmptyEntries)) psi.ArgumentList.Add(a);
        if (!(e.Type == ServerType.Calcite && e.ShowServerWindow)) psi.ArgumentList.Add("nogui");
        psi.WorkingDirectory = e.Folder;
        psi.RedirectStandardInput = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.CreateNoWindow = true;
        psi.UseShellExecute = false;
        return psi;
    }
}
