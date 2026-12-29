using Avalonia.Controls;
using Avalonia.Layout;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>What the server folder uses, how many backups to keep, old logs, and world trimming.</summary>
static class DiskWindow
{
    static readonly int[] Keep = [5, 10, 20, 50, 0];
    static readonly (string Name, int Seconds)[] Times = [("under 1 minute", 60), ("under 5 minutes", 300), ("under 15 minutes", 900)];

    public static async Task Show(Window owner, ServerViewModel vm, Action changed)
    {
        var e = vm.Entry;
        var sizes = new StackPanel { Spacing = 4 };
        var status = Look.Text("");
        var keep = new ComboBox { ItemsSource = Keep.Select(k => k == 0 ? "All of them" : $"The newest {k}").ToList(), SelectedIndex = Math.Max(0, Array.IndexOf(Keep, e.KeepBackups)) };
        var time = new ComboBox { ItemsSource = Times.Select(t => t.Name).ToList(), SelectedIndex = 0 };
        Button logs = null!, trim = null!;
        Window win = null!;

        async Task Measure()
        {
            sizes.Children.Clear();
            sizes.Children.Add(Ui.Muted("Measuring..."));
            var (parts, old) = await Task.Run(() => (DiskSpace.Measure(e), DiskSpace.OldLogs(e).Sum(f => f.Length)));
            sizes.Children.Clear();
            foreach (var (name, n) in parts.Append(("All together", parts.Sum(p => p.Bytes))))
                sizes.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { new TextBlock { Text = name }, Look.At(new TextBlock { Text = DiskSpace.Size(n) }, 1) } });
            logs.Content = $"Clear old logs ({DiskSpace.Size(old)})";
            logs.IsEnabled = old > 0 && !vm.IsBusy;
        }

        // One job at a time, shared with the rest of the app.
        async Task Run(string doing, Func<Task<string>> work)
        {
            if (vm.IsBusy) { status.Text = "Wait for the current job to finish."; return; }
            vm.BusyText = doing;
            status.Text = doing;
            trim.IsEnabled = logs.IsEnabled = false;
            string msg;
            try { msg = await work(); }
            catch (Exception ex) { msg = $"Failed: {ex.Message}"; }
            vm.BusyText = "";
            vm.Log(msg);
            status.Text = msg;
            trim.IsEnabled = true;
            await Measure();
            changed();
        }

        logs = Ui.Btn("Clear old logs", () => _ = ClearLogs());
        async Task ClearLogs()
        {
            if (await Dialogs.Choose(win, "Clear old logs?", "Zipped old logs and all crash reports except the newest are deleted for good. The current log stays.", "Clear them", "Cancel") != 0) return;
            await Run("Clearing old logs...", async () => $"Freed {DiskSpace.Size(await Task.Run(() => DiskSpace.ClearOldLogs(e)))}.");
        }

        trim = Ui.Btn("Check what would go", () => _ = TrimWorld(), true);
        async Task TrimWorld()
        {
            var seconds = Times[time.SelectedIndex].Seconds;
            if (!vm.IsStopped) { status.Text = "Stop the server first."; return; }
            Trim.Result? found = null;
            await Run("Checking the world...", async () =>
            {
                found = await Trim.Preview(e, seconds, vm.BusyProgress());
                return found.Removed == 0 ? $"Nothing to trim: all {found.Chunks:N0} chunks are in use or near ones that are."
                    : $"{found.Removed:N0} of {found.Chunks:N0} chunks can go, about {DiskSpace.Size(found.Bytes)}.";
            });
            if (found is not { Removed: > 0 }) return;
            if (await Dialogs.Choose(win, "Trim the world?",
                    $"{found.Removed:N0} chunks where players spent {Times[time.SelectedIndex].Name} are removed and generate fresh next time. " +
                    "Anything changed there by commands or world tools, rather than by players being there, is lost. " +
                    "A full backup is made first, so you can bring the world back.", "Trim it", "Cancel") != 0) return;
            await Run("Backing up before trimming...", async () =>
            {
                if (!vm.IsStopped) return "Stop the server first.";
                var r = await Trim.Apply(e, seconds, new Progress<string>(s => { if (vm.BusyText != "") status.Text = vm.BusyText = s; }), vm.BusyProgress());
                return $"Removed {r.Removed:N0} chunks and freed {DiskSpace.Size(r.Bytes)}. To undo, use the backup {Path.GetFileName(r.Backup)}.";
            });
        }

        keep.SelectionChanged += (_, _) => { e.KeepBackups = Keep[keep.SelectedIndex]; vm.SaveEntry(); changed(); };

        win = Win.Small("Disk space", new StackPanel { Spacing = 10, Children =
        {
            Look.Title("Disk space"), sizes, logs,
            Ui.Heading("Old backups"), keep,
            Ui.Muted("Counted separately for planned backups and for those made before an update, restore or trim. Older ones are deleted at the next backup. Backups you make yourself are always kept."),
            Ui.Heading("Trim the world"),
            Ui.Muted("Removes land nobody stayed in. Land near spawn and near places players used is kept."),
            Ui.Row(new TextBlock { Text = "Players spent", VerticalAlignment = VerticalAlignment.Center }, time, trim),
            status,
            Win.Buttons(Ui.Btn("Close", () => win.Close())),
        } }, 520);
        win.Closing += (_, a) => a.Cancel = !trim.IsEnabled; // stay open while a job runs
        _ = Measure();
        await win.ShowDialog(owner);
    }
}
