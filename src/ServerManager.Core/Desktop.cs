using System.Diagnostics;
using System.IO.Pipes;
using Microsoft.Win32;

namespace ServerManager.Core;

/// <summary>Start with Windows: a line in this user's Run key, so no admin rights are needed.</summary>
public static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "MCServerManager";

    /// <summary>Starts the app in the tray, without its window.</summary>
    public const string TrayArg = "--tray";

    public static bool Enabled
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue(Name) != null;
        }
        set
        {
            if (!OperatingSystem.IsWindows()) return;
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            if (value) k.SetValue(Name, $"\"{Environment.ProcessPath}\" {TrayArg}");
            else k.DeleteValue(Name, false);
        }
    }

    /// <summary>Points the entry at this .exe again, in case the app was moved or renamed.</summary>
    public static void Refresh() { if (Enabled) Enabled = true; }
}

/// <summary>Windows pop-ups. Windows PowerShell shows them, so the app needs no Windows-only build.</summary>
public static class Toast
{
    const string AppId = "MCServerManager";

    // The words arrive in environment variables and become text nodes, so a server or player name is never run as code.
    const string Script = """
        $ErrorActionPreference = 'Stop'
        [void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
        $x = [Windows.UI.Notifications.ToastNotificationManager]::GetTemplateContent([Windows.UI.Notifications.ToastTemplateType]::ToastText02)
        $t = $x.GetElementsByTagName('text')
        [void]$t.Item(0).AppendChild($x.CreateTextNode($env:MCSM_TITLE))
        [void]$t.Item(1).AppendChild($x.CreateTextNode($env:MCSM_TEXT))
        [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier('MCServerManager').Show([Windows.UI.Notifications.ToastNotification]::new($x))
        """;

    public static ProcessStartInfo Build(string title, string text)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        { CreateNoWindow = true, UseShellExecute = false };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", Script }) psi.ArgumentList.Add(a);
        psi.Environment["MCSM_TITLE"] = title;
        psi.Environment["MCSM_TEXT"] = text.Length > 200 ? text[..200] + "..." : text;
        return psi;
    }

    public static void Show(string title, string text)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            // Gives the pop-ups the app's name.
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + AppId))
                k.SetValue("DisplayName", "MC Server Manager");
            Process.Start(Build(title, text))?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or System.Security.SecurityException) { } // a missed pop-up mustn't break anything
    }
}

/// <summary>Only one copy of the app runs, since a second one would manage the same servers. Opening it again shows the first.</summary>
public sealed class SingleInstance : IDisposable
{
    readonly NamedPipeServerStream _pipe;
    readonly CancellationTokenSource _stop = new();

    /// <summary>Raised on a background thread when another copy was opened.</summary>
    public event Action? Opened;

    SingleInstance(string name)
    {
        _pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        _ = Listen();
    }

    public static string DefaultName => "MCServerManager-" + Environment.UserName;

    /// <summary>Null when another copy already runs; it is told to show itself, unless quiet.</summary>
    public static SingleInstance? Claim(string name, bool quiet = false)
    {
        try
        {
            using var other = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            other.Connect(200);
            if (!quiet) other.WriteByte(1);
            return null;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { }
        try { return new SingleInstance(name); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    async Task Listen()
    {
        var one = new byte[1];
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await _pipe.WaitForConnectionAsync(_stop.Token);
                if (await _pipe.ReadAsync(one, _stop.Token) == 1) Opened?.Invoke();
                _pipe.Disconnect();
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
            catch (IOException) { try { _pipe.Disconnect(); } catch (InvalidOperationException) { } }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _pipe.Dispose();
    }
}
