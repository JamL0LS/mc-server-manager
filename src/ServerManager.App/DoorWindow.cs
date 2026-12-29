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
        var first = new CheckBox { Content = "Friends who type just the address land here", IsChecked = e.DoorName != "" ? main.IsDoorDefault(vm) : !main.Servers.Any(s => s.Entry.DoorName != "") };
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
                if (await Dialogs.Choose(win, "Stop handing out the resource pack?", "The app sends this server's resource pack through the one address, so players would stop getting it.", "Turn it off anyway", "Cancel") != 0 || !vm.IsStopped) return;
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
            Look.Title("One address for your servers"),
            Look.Text("The app answers on port 25565 and passes each friend to a server on this PC. Turning it on moves this server to a private port; turning it off puts its old settings back."),
            on,
            Look.Text("Short name. With your own domain, name.yourdomain leads straight here (add that name in your DNS)."),
            name, first, sleep, after,
            Look.Text("A sleeping server wakes on the first join, and that friend joins again about a minute later. Pressing Stop keeps it off. Bedrock players can't wake it. Ban addresses with /ban-ip and the address itself, never a player's name."),
            status,
            Win.Buttons(Ui.Btn("Save", Save, true), Ui.Btn("Close", () => win.Close())),
        } }, 560);
        return win.ShowDialog(owner);
    }
}
