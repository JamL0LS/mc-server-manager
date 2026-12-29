using Avalonia.Controls;
using ServerManager.Core;

namespace ServerManager.App;

/// <summary>One server's switches for the shared address and sleeping when empty.</summary>
static class DoorWindow
{
    public static Task Show(Window owner, MainViewModel main, ServerViewModel vm)
    {
        var e = vm.Entry;
        int[] minutes = [5, 10, 30, 60];
        var on = new CheckBox { Content = "Put this server on your one address (port 25565)", IsChecked = e.DoorName != "" };
        var name = new TextBox { Text = e.DoorName != "" ? e.DoorName : DoorRules.ShortName(vm.Name), Width = 240, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        var first = new CheckBox { Content = "The plain address leads here", IsChecked = e.DoorName != "" ? main.IsDoorDefault(vm) : !main.Servers.Any(s => s.Entry.DoorName != "") };
        first.IsEnabled = !(e.DoorName != "" && main.IsDoorDefault(vm)); // to move it, tick another server's box
        var sleep = new CheckBox { Content = "Sleep when empty, wake when someone joins", IsChecked = e.SleepWhenEmpty };
        var after = new ComboBox { ItemsSource = minutes.Select(m => $"After {m} minutes").ToList(), SelectedIndex = Math.Max(0, Array.IndexOf(minutes, e.SleepMinutes)), MinWidth = 160 };
        var status = Look.Text("");
        Window win = null!;

        async void Save()
        {
            var want = on.IsChecked == true;
            var label = DoorRules.ShortName(name.Text ?? "");
            if (want && label == "") { status.Text = "Give it a short name, using letters or numbers."; return; }
            if (want && main.Servers.Any(s => s != vm && s.Entry.DoorName == label)) { status.Text = "Another server already has that name."; return; }
            if (want != (e.DoorName != "") && !vm.IsStopped) { status.Text = "Stop the server first."; return; }
            if (!want && PackHost.IsHosting(e))
            {
                if (await Dialogs.Choose(win, "Stop handing out the resource pack?", "Players would stop getting this server's resource pack.", "Turn it off anyway", "Cancel") != 0 || !vm.IsStopped) return;
                PackHost.Remove(e);
            }
            try
            {
                if (want) DoorRules.Connect(e, label, main.Servers.Select(s => s.Entry));
                else DoorRules.Disconnect(e);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { status.Text = $"Couldn't change the server's settings: {ex.Message}"; return; }
            e.SleepWhenEmpty = want && sleep.IsChecked == true;
            e.SleepMinutes = minutes[Math.Max(0, after.SelectedIndex)];
            if (want && first.IsChecked == true) { AppSettings.Current.DoorDefault = e.Id; AppSettings.Current.Save(); }
            vm.SaveEntry();
            main.ApplyDoor();
            vm.Refresh();
            if (main.DoorError != "") { status.Text = main.DoorError; return; }
            win.Close();
        }

        win = Win.Small("One address", new StackPanel { Spacing = 12, Children =
        {
            Look.Title("One address"),
            Look.Text("The app shares port 25565. Turning this on moves the server to a private port; turning it off restores it."),
            on,
            Look.Text("Short name, for name.yourdomain (add it in your DNS)."),
            name, first, sleep, after,
            Look.Text("A join wakes a sleeping server; join again a minute later. Stop keeps it off. Bedrock can't wake it. Use /ban-ip with an address, not a name."),
            status,
            Win.Buttons(Ui.Btn("Save", Save, true), Ui.Btn("Close", () => win.Close())),
        } }, 560);
        return win.ShowDialog(owner);
    }
}
