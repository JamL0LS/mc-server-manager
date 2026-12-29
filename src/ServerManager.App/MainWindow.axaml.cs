using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ServerManager.Core;
using Path = Avalonia.Controls.Shapes.Path;

namespace ServerManager.App;

/// <summary>The frame: nine pages, each with its own biome, that blend into each other.</summary>
public partial class MainWindow : Window
{
    /// <summary>The app's one main window, for pages that link to each other.</summary>
    public static MainWindow? Open { get; private set; }

    bool _closingHandled;
    MainViewModel Vm => (MainViewModel)DataContext!;

    // The frame's colours. They fade from one page's to the next, and everything on the frame follows.
    readonly SolidColorBrush _bg = new(), _bar = new(), _barInk = new(), _cmd = new(), _cmdInk = new();
    readonly ThemeVariantScope?[] _pages = new ThemeVariantScope?[Biome.All.Length];
    int _page = -1;
    ServerViewModel? _shown;

    public MainWindow()
    {
        Open = this;
        InitializeComponent();
        BuildFrame();
        Closing += OnClosing;
        Opened += async (_, _) =>
        {
            AppUpdate.CleanUp();
            PhonePanel.Apply(Vm);
            Vm.ServePacks();
            if (Vm.Hub != null) ShowHub(true); // the app opens on the hub
            try { if (await AppUpdate.Check() is { } r) ShowUpdate(r); } catch (Exception) { } // offline: stay quiet
        };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.Selected)) ShowServer(); };
            foreach (var s in vm.Servers) s.Crashed += OnCrash;
            vm.Servers.CollectionChanged += (_, e) => { foreach (ServerViewModel s in e.NewItems ?? Array.Empty<ServerViewModel>()) s.Crashed += OnCrash; };
            ShowServer();
        };
        Blocks.Behind = Sky;
        Game.Changed += Restyle;
        Go(Biome.Today);
        _ = Game.Load();
    }

    /// <summary>The pictures changed: draws the scenes anew and rebuilds the pages in their colours.</summary>
    void Restyle()
    {
        Biome.Fit();
        for (int i = 0; i < _pages.Length; i++) if (_pages[i] is { } old) { old.Child = null; Pages.Children.Remove(old); _pages[i] = null; }
        var page = _page;
        _page = -1;
        Go(page);
        Sky.Reset();
        Blocks.Reset();
    }

    // ---- the frame

    void BuildFrame()
    {
        Root.Background = _bar;
        Ground.Background = _bg;
        CommandBar.Background = _cmd;
        Avalonia.Controls.Documents.TextElement.SetForeground(Root, _barInk);
        Avalonia.Controls.Documents.TextElement.SetForeground(CommandBar, _cmdInk);
        foreach (var b in new[] { ServerButton, SoundButton, PowerButton }) b.Foreground = _barInk;
        PowerButton.BorderBrush = PowerIcon.Fill = _barInk;
        SendButton.Foreground = SendButton.BorderBrush = CommandBox.Foreground = CommandBox.CaretBrush = _cmdInk;
        // The command box sits on the bar's colour in every state.
        foreach (var k in new[] { "", "PointerOver", "Focused", "Disabled" })
        {
            CommandBox.Resources["TextControlBackground" + k] = Brushes.Transparent;
            CommandBox.Resources["TextControlForeground" + k] = _cmdInk;
            CommandBox.Resources["TextControlPlaceholderForeground" + k] = _cmdInk;
            CommandBox.Resources["TextControlBorderBrush" + k] = Brushes.Transparent;
        }

        for (int i = 0; i < Biome.All.Length; i++)
        {
            var at = i;
            var tab = new Button { Content = TabFace(i, _barInk), Classes = { "flat", "ownsound" }, Foreground = _barInk, Height = 40, Padding = new Thickness(9, 0), CornerRadius = new CornerRadius(8) };
            AutomationProperties.SetName(tab, Biome.All[i].Label);
            tab.Click += (_, _) => Go(at);
            Tabs.Children.Add(tab);
            LitTabs.Children.Add(new Border { Child = TabFace(i, _bar), Height = 40, Padding = new Thickness(9, 0) });
        }
        // The lit tab is a second row in swapped colours, seen through a window that slides.
        Lit.Background = _barInk;
        Tabs.LayoutUpdated += (_, _) =>
        {
            for (int i = 0; i < Tabs.Children.Count; i++) LitTabs.Children[i].Width = Tabs.Children[i].Bounds.Width; // rounding can differ by a pixel per tab
            MoveLit(false);
        };
        SizeChanged += (_, _) => FitTabs();

        foreach (var (name, shape, act) in new (string, string, Action)[]
        {
            ("Minimize", "M0 5H10", () => WindowState = WindowState.Minimized),
            ("Maximize", "M.5 .5H9.500V9.500H.5Z", Maximize),
            ("Close", "M0 0L10 10M10 0L0 10", Close),
        })
        {
            var b = new Button { Classes = { "flat", "ownsound" }, Width = 44, Height = 34, Padding = new Thickness(0), CornerRadius = new CornerRadius(0), HorizontalContentAlignment = HorizontalAlignment.Center, Focusable = false,
                Content = new Path { Data = Geometry.Parse(shape), Stroke = _barInk, StrokeThickness = 1, Width = 11, Height = 11, VerticalAlignment = VerticalAlignment.Center } };
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => act();
            WindowButtons.Children.Add(b);
        }
        TitleBar.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { if (e.ClickCount == 2) Maximize(); else BeginMoveDrag(e); } };

        ServerButton.Click += (_, _) => ServerMenu();
        SoundButton.Click += (_, _) => SoundMenu();
        PowerButton.Click += (_, _) => _ = Power();
        ShowSound();
        HubButton.Foreground = _barInk;
        HubButton.Content = Look.Icon("home", 20);
        HubButton.Click += (_, _) => ShowHub(_hub == null);

        // Keyboard: Ctrl+1 to Ctrl+0 and Ctrl+Tab change page. Anything done by key skips the movement.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            Motion.Instant = true;
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
            var shown = Enumerable.Range(0, Biome.All.Length).Where(i => Tabs.Children[i].IsVisible).ToList(); // Plugins is only there for Paper
            var n = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1 : e.Key == Key.D0 ? 9 : -1;
            if (n >= 0 && n < shown.Count) { Go(shown[n]); e.Handled = true; }
            else if (e.Key == Key.Tab) { Go(shown[(shown.IndexOf(_page) + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? shown.Count - 1 : 1)) % shown.Count]); e.Handled = true; }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => Motion.Instant = false, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    static StackPanel TabFace(int i, IBrush ink) => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center,
        Children = { new BlockTile(Biome.All[i]) { Width = 16, Height = 16 }.Watch(), new TextBlock { Text = Biome.All[i].Label, Foreground = ink, VerticalAlignment = VerticalAlignment.Center } },
    };

    void Maximize() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    double _tabsWidth;

    void ShowPluginsTab(bool show)
    {
        if (Tabs.Children[Biome.Plugins].IsVisible == show) return;
        Tabs.Children[Biome.Plugins].IsVisible = LitTabs.Children[Biome.Plugins].IsVisible = show;
        if (!show && _page == Biome.Plugins) Go(Biome.Today);
        _tabsWidth = 0; // measure again, with one tab more or less
        FitTabs();
    }

    /// <summary>In a narrow window the tabs show only their blocks.</summary>
    void FitTabs()
    {
        if (_tabsWidth == 0) { Tabs.Measure(Size.Infinity); _tabsWidth = Tabs.DesiredSize.Width; }
        var names = _tabsWidth < ClientSize.Width - 40 - 190 - 194;
        foreach (var (row, tabs) in new[] { (true, Tabs), (false, LitTabs) })
            for (int i = 0; i < tabs.Children.Count; i++)
            {
                var face = (StackPanel)(row ? ((Button)tabs.Children[i]).Content! : ((Border)tabs.Children[i]).Child!);
                face.Children[1].IsVisible = names;
                if (row) ToolTip.SetTip(tabs.Children[i], names ? null : Biome.All[i].Label);
            }
    }

    Rect _litAt, _litNow;

    void MoveLit(bool slide)
    {
        var to = Tabs.Children[_page].Bounds;
        if (to.Width == 0 || to == _litAt) return;
        var from = _litAt.Width == 0 || !slide ? to : _litNow;
        _litAt = to;
        Motion.Run(this, Lit, "slide", 300, 0, Motion.InOut, t =>
        {
            _litNow = new Rect(from.X + (to.X - from.X) * t, 0, from.Width + (to.Width - from.Width) * t, 40);
            Lit.Clip = new RectangleGeometry(_litNow, 8, 8);
        });
    }

    // ---- pages

    Control MakePage(int i) => i switch
    {
        Biome.Today => new TodayPage(),
        Biome.Console => new ConsoleView(),
        Biome.Lag => new LagPage(),
        Biome.Players => new PlayersTab(),
        Biome.World => new WorldsTab(),
        Biome.Mods => new Views(("Mods", new ContentTab { IsModsTab = true }, s => s.HasMods), ("Datapacks", new ContentTab(), null), ("Mod settings", new ConfigTab(), s => s.HasMods)),
        Biome.Plugins => new Views(("Plugins", new ContentTab(plugins: true) { IsModsTab = true }, null), ("Plugin settings", new ConfigTab { Plugins = true }, null)),
        Biome.Events => new EventsPage(),
        Biome.Connect => new ShareTab(),
        _ => new SettingsTab(),
    };

    /// <summary>Opens a page, and a view on it if given. Old words leave before the new ones arrive.</summary>
    public void Go(int page, string? view = null)
    {
        if (page != _page)
        {
            var old = _page;
            _page = page;
            var b = Biome.Current = Biome.All[page];
            if (old >= 0) Sounds.Play("tab", page);
            foreach (var (brush, c) in new[] { (_bg, b.Bg), (_bar, b.Bar), (_barInk, b.BarInk), (_cmd, b.Cmd), (_cmdInk, b.CmdInk) })
                if (old < 0) brush.Color = b.Color(c); else Motion.To(this, brush, b.Color(c), 350);
            if (old >= 0) Leave(_pages[old]!, page > old ? -28 : 28);
            var p = _pages[page];
            if (p == null)
            {
                p = _pages[page] = new ThemeVariantScope { Opacity = 0, RenderTransform = new TranslateTransform() };
                b.Dress(p);
                p.Paint(ForegroundProperty, "Ink");
                Avalonia.Controls.Documents.TextElement.SetForeground(p, new SolidColorBrush(b.Color(b.Ink)));
                Pages.Children.Add(p);
            }
            Fill(p);
            Enter(p, old < 0 ? 0 : page > old ? 28 : -28);
            MoveLit(true);
            Blocks.ZIndex = page == Biome.World ? 1 : 0; // the map fills that page, so the land stands in front of it
            Sky.Show(page);
            Blocks.Show(page, Tabs.Children[page].Bounds.Center.X + Nav.Bounds.X + 20);
            Land.Show(page, Tabs.Children[page].Bounds.Center.X + Nav.Bounds.X + 20);
        }
        if (view != null) (_pages[page]!.Child as IPick)?.Pick(view);
    }

    void Leave(ThemeVariantScope p, double x)
    {
        p.IsHitTestVisible = false;
        Motion.To(this, (TranslateTransform)p.RenderTransform!, TranslateTransform.XProperty, x, 300);
        Motion.To(this, p, OpacityProperty, 0, 130, done: () => p.IsVisible = false);
    }

    void Enter(ThemeVariantScope p, double x)
    {
        p.IsVisible = p.IsHitTestVisible = true;
        var move = (TranslateTransform)p.RenderTransform!;
        if (p.Opacity == 0) move.X = x; // coming back mid-way carries on from where it is
        Motion.To(this, move, TranslateTransform.XProperty, 0, 300, 60);
        Motion.To(this, p, OpacityProperty, 1, 220, 100);
    }

    /// <summary>Gives a page its content. Pages read files from disk, so they reload whenever they're shown.</summary>
    void Fill(ThemeVariantScope p)
    {
        if (DataContext is not MainViewModel vm) return;
        if (vm.Selected is not { } s) { p.Child = new WelcomePage(this); return; }
        if (p.Child is null or WelcomePage) p.Child = MakePage(_page);
        ((IServerTab)p.Child).Load(s);
    }

    void ShowServer()
    {
        if (_shown != null) { _shown.PropertyChanged -= ServerChanged; _shown.OnlinePlayers.CollectionChanged -= WhoChanged; }
        _shown = Vm.Selected;
        if (_shown != null) { _shown.PropertyChanged += ServerChanged; _shown.OnlinePlayers.CollectionChanged += WhoChanged; }
        Players.Folder = _shown?.Folder ?? "";
        _state = (_shown?.IsStopped, _shown?.IsBusy);
        WhoChanged(null, null);
        ShowPluginsTab(_shown?.HasPlugins == true);
        if (_page >= 0) Fill(_pages[_page]!);
        ShowPower();
        ShowNote();
    }

    void WhoChanged(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs? e) => Blocks.Online(_shown?.OnlinePlayers ?? []);

    (bool?, bool?) _state;

    void ServerChanged(object? s, PropertyChangedEventArgs e)
    {
        // What these two pages offer depends on whether the server runs or is busy.
        if (_state != (_state = (_shown?.IsStopped, _shown?.IsBusy)) && _page is Biome.World or Biome.Players) Fill(_pages[_page]!);
        // While starting, keep checking: Calcite and custom jars come up without the status changing.
        if (e.PropertyName == nameof(ServerViewModel.StatusText) || _shown?.Process.State == ServerState.Starting) ShowPower();
        if (e.PropertyName is nameof(ServerViewModel.LastNote) or nameof(ServerViewModel.BusyText)) ShowNote();
    }

    void ShowPower()
    {
        var stopped = _shown?.IsStopped ?? true;
        PowerButton.IsEnabled = _shown != null;
        PowerText.Text = stopped ? "Start" : _shown!.Process.CanCancelStart ? "Cancel start"
            : _shown.Process.State == ServerState.Stopping ? "Force stop" : "Stop";
        PowerIcon.Data = Geometry.Parse(stopped ? "M0 0L10 6L0 12Z" : "M0 0H12V12H0Z");
        CommandBox.IsEnabled = SendButton.IsEnabled = !stopped;
    }

    void ShowNote()
    {
        var text = _shown == null ? "" : _shown.IsBusy ? _shown.BusyText : _shown.LastNote;
        if (NoteText.Text == text) return;
        ToolTip.SetTip(NoteText, text == "" ? null : text);
        NoteText.Text = text;
        NoteText.Opacity = 0;
        Motion.To(this, NoteText, OpacityProperty, 1, 220);
    }

    /// <summary>Starts or stops the server that's showing.</summary>
    public async Task Power()
    {
        if (_shown is not { } s) return;
        Sounds.Play(s.IsStopped ? "start" : "stop");
        if (s.IsStopped) await s.StartCommand.ExecuteAsync(null);
        else if (s.Process.State == ServerState.Stopping) await ForceStop(s);
        else await s.StopCommand.ExecuteAsync(null);
    }

    async Task ForceStop(ServerViewModel s)
    {
        if (!s.Process.CanCancelStart && await Dialogs.Choose(this, $"Force stop {s.Name}?",
            "This closes the server right away without saving. Anything since its last save is lost.",
            "Force stop", "Cancel") != 0) return;
        if (s.KillCommand.CanExecute(null)) s.KillCommand.Execute(null);
    }

    void Command_KeyDown(object? sender, KeyEventArgs e) { if (e.Key == Key.Enter) Send(); }
    void Send_Click(object? sender, RoutedEventArgs e) => Send();

    void Send()
    {
        if (_shown?.SendCommand.CanExecute(null) != true) return;
        _shown.SendCommand.Execute(null);
        Sounds.Play("send");
        Go(Biome.Console, "Console"); // so the answer is in view
    }

    // ---- the hub

    ThemeVariantScope? _hub;

    /// <summary>The hub page lies over the server pages.</summary>
    public void ShowHub(bool show)
    {
        if (_hub != null) { Frame.Children.Remove(_hub); _hub = null; }
        if (!show) { if (_page >= 0) Fill(_pages[_page]!); return; }
        var biome = Biome.All[Biome.World];
        var page = new HubPage(Vm, () => ShowHub(false));
        _hub = Look.Scope(biome, new Border { Child = page, Background = new SolidColorBrush(biome.Color(biome.Bg)) });
        Grid.SetRow(_hub, 1);
        Grid.SetRowSpan(_hub, 3);
        _hub.ZIndex = 5;
        Frame.Children.Add(_hub);
    }

    // ---- menus

    /// <summary>A menu that grows out of the button you pressed.</summary>
    Flyout Menu(Control anchor, Control content, double width)
    {
        var box = new Border { Child = content, Width = width, Padding = new Thickness(12), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(2),
            RenderTransform = new ScaleTransform(.92, .92), RenderTransformOrigin = new RelativePoint(.5, 0, RelativeUnit.Relative), Opacity = 0 }
            .Paint(Border.BackgroundProperty, "Card").Paint(Border.BorderBrushProperty, "Ink");
        var scope = Look.Scope(Biome.Current, box);
        var f = new Flyout { Content = scope, Placement = PlacementMode.Bottom };
        f.FlyoutPresenterTheme = new Avalonia.Styling.ControlTheme(typeof(FlyoutPresenter))
        {
            Setters = { new Avalonia.Styling.Setter(Avalonia.Controls.Primitives.TemplatedControl.TemplateProperty,
                new Avalonia.Controls.Templates.FuncControlTemplate<FlyoutPresenter>((p, _) => new Avalonia.Controls.Presenters.ContentPresenter { [!Avalonia.Controls.Presenters.ContentPresenter.ContentProperty] = p[!ContentControl.ContentProperty] })) },
        };
        f.Opened += (_, _) =>
        {
            Sounds.Play("open");
            var s = (ScaleTransform)box.RenderTransform!;
            Motion.Run(box, box, "grow", 220, 0, Motion.Out, t => { s.ScaleX = s.ScaleY = .92 + .08 * t; box.Opacity = Math.Min(1, t * 1.4); });
        };
        f.Closed += (_, _) => Sounds.Play("close");
        f.ShowAt(anchor);
        return f;
    }

    static Button MenuItem(string text, Action a, bool enabled = true, bool on = false)
    {
        var b = new Button { Content = text, IsEnabled = enabled, Classes = { "ownsound" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (on) b.Classes.Add("accent");
        b.Click += (_, _) => { Sounds.Play("pick"); a(); };
        return b;
    }

    void ServerMenu()
    {
        Flyout menu = null!;
        var list = new StackPanel { Spacing = 4 };
        Button Item(string text, Action a, bool enabled = true, bool on = false) => MenuItem(text, () => { menu.Hide(); a(); }, enabled, on);
        if (Vm.Servers.Count > 0) list.Children.Add(new TextBlock { Text = "Your servers", Margin = new Thickness(2, 0, 0, 4) });
        foreach (var s in Vm.Servers)
        {
            var b = Item("", () => Vm.Selected = s, on: s == Vm.Selected);
            var state = new TextBlock { Text = s.PlayingText, Opacity = .8, Margin = new Thickness(12, 0, 0, 0) };
            Grid.SetColumn(state, 1);
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children =
                { new StackPanel { Children = { new TextBlock { Text = s.Name, TextTrimming = TextTrimming.CharacterEllipsis }, new TextBlock { Text = s.Summary, Opacity = .75, TextTrimming = TextTrimming.CharacterEllipsis } } }, state } };
            list.Children.Add(b);
        }
        list.Children.Add(new TextBlock { Text = "Add a server", Margin = new Thickness(2, 10, 0, 4) });
        list.Children.Add(Item("New server", () => _ = NewServer()));
        list.Children.Add(Item("Install a modpack", () => _ = NewModpack()));
        list.Children.Add(Item("Import a server folder", () => _ = Import()));
        if (Vm.Selected is { } cur)
        {
            list.Children.Add(new TextBlock { Text = cur.Name, Margin = new Thickness(2, 10, 0, 4), TextTrimming = TextTrimming.CharacterEllipsis });
            list.Children.Add(Item("Open its folder", () => cur.OpenFolderCommand.Execute(null)));
            if (cur.CanChangeVersion) list.Children.Add(Item("Change Minecraft version", () => _ = ChangeVersion(cur), cur.IsStopped));
            list.Children.Add(Item("Restart", () => cur.RestartCommand.Execute(null), cur.IsActive));
            list.Children.Add(Item("Force stop (no save)", () => _ = ForceStop(cur), cur.IsActive));
            list.Children.Add(Item("Remove from this list", () => _ = Remove(cur)));
        }
        menu = Menu(ServerButton, new ScrollViewer { Content = list, MaxHeight = Math.Max(240, ClientSize.Height - 160) }, 340);
    }

    void SoundMenu()
    {
        Flyout menu = null!;
        var list = new StackPanel { Spacing = 4, Children = { new TextBlock { Text = "Sounds", Margin = new Thickness(2, 0, 0, 4) } } };
        for (int i = 0; i < Sounds.Levels.Length; i++)
        {
            var level = i;
            list.Children.Add(MenuItem(Sounds.Levels[i], () =>
            {
                AppSettings.Current.Volume = level;
                AppSettings.Current.Save();
                ShowSound();
                menu.Hide();
            }, on: AppSettings.Current.Volume == i));
        }
        menu = Menu(SoundButton, list, 200);
    }

    void ShowSound() => SoundButton.Content = new Path
    {
        Width = 20, Height = 20, Stroke = _barInk, StrokeThickness = 1.8, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
        Data = Geometry.Parse("M4 9.500V14.500H7.500L12 18.500V5.500L7.500 9.500Z " +
            (AppSettings.Current.Volume == 0 ? "M16 9.500L21 14.500M21 9.500L16 14.500" : "M15.500 9A4 4 0 0 1 15.500 15M18 6.500A8 8 0 0 1 18 17.500")),
        RenderTransform = new ScaleTransform(20 / 24.0, 20 / 24.0), RenderTransformOrigin = RelativePoint.TopLeft,
    };

    // ---- app updates

    AppRelease? _release;
    readonly TextBlock _updateStatus = Ui.Muted("");
    Button? _updateButton;
    public Version? UpdateReady => _release?.Version;

    /// <summary>The part of Settings about the app itself.</summary>
    public StackPanel AppSection()
    {
        Ui.Detach(_updateStatus);
        _updateStatus.VerticalAlignment = VerticalAlignment.Center;
        _updateButton = Ui.Btn("", () => _ = UpdateApp());
        ShowUpdateButton();
        var volume = new ComboBox { ItemsSource = Sounds.Levels, SelectedIndex = AppSettings.Current.Volume, MinWidth = 100 };
        volume.SelectionChanged += (_, _) => { AppSettings.Current.Volume = volume.SelectedIndex; AppSettings.Current.Save(); ShowSound(); };
        string[] looks = ["Blurred", "Scenery", "Block wall", "Plain"];
        var backgrounds = new ComboBox { ItemsSource = looks, SelectedIndex = Math.Max(0, Array.IndexOf(looks, AppSettings.Current.Background)), MinWidth = 100, IsEnabled = Game.Blocks != null };
        backgrounds.SelectionChanged += (_, _) => { AppSettings.Current.Background = looks[backgrounds.SelectedIndex]; AppSettings.Current.Save(); Dispatcher.UIThread.Post(Game.Refresh); };
        Control textures = Ui.Btn("Choose folder", () => _ = FindGame());
        if (Game.Jar != "")
        {
            var pick = new ComboBox { ItemsSource = new[] { "Minecraft", "The app's own" }, SelectedIndex = AppSettings.Current.GameTextures ? 0 : 1, MinWidth = 100 };
            pick.SelectionChanged += (_, _) => { AppSettings.Current.GameTextures = pick.SelectedIndex == 0; AppSettings.Current.Save(); _ = Game.Load(); };
            textures = pick;
        }
        var nightly = new CheckBox { Content = "Offer them", IsChecked = AppUpdate.Nightly };
        nightly.IsCheckedChanged += (_, _) =>
        {
            AppSettings.Current.Nightly = nightly.IsChecked == true;
            AppSettings.Current.Save();
            _release = null; // found on the other channel: check again
            _updateStatus.Text = "";
            ShowUpdateButton();
        };
        var section = new StackPanel { Spacing = 8, Children =
        {
            Look.Row("phone", "Phone panel", "Control your servers from your phone", Ui.Btn("Set up", () => _ = PhonePanelWindow.Show(this, Vm))),
            Look.Row("undo", "App updates", $"You have v{AppUpdate.Current}", _updateStatus, _updateButton),
            Look.Row("undo", "Nightly builds", "Quick fixes early, less tested", nightly),
            Look.Row("box", "Textures", Game.Jar == "" ? "Minecraft isn't on this PC, or somewhere else" : $"Found Minecraft {Game.Version} on this PC", textures),
            Look.Row("map", "Backgrounds", Game.Blocks == null ? "Only with Minecraft's textures" : "What's behind each page", backgrounds),
            Look.Row("bell", "Sounds", "Each page has its own block sound", volume),
            Ui.Muted($"Font: Minecraftia by Andrew Tyler (andrewtyler.net), Creative Commons Attribution Share Alike, moved onto the text line for this app."),
        } };
        section.Children.InsertRange(1, Tray.Rows());
        return section;
    }

    /// <summary>For a Minecraft in a place the app doesn't know, like a launcher in a folder of its own.</summary>
    async Task FindGame()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Choose your launcher's folder" });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is not { } dir) return;
        if (await Task.Run(() => GameFinder.In(dir)) == null) { await Dialogs.Message(this, "No Minecraft there", "The app needs Minecraft 1.21 or newer. Start the game once in your launcher so it gets downloaded, then try again."); return; }
        AppSettings.Current.GameFolder = dir;
        AppSettings.Current.Save();
        await Game.Load();
    }

    void ShowUpdateButton()
    {
        if (_updateButton == null) return;
        _updateButton.Content = _release == null ? "Check now" : $"Update to v{_release.Version}";
        _updateButton.Classes.Set("accent", _release != null);
    }

    void ShowUpdate(AppRelease r)
    {
        _release = r;
        ShowUpdateButton();
    }

    public async Task UpdateApp()
    {
        void Say(string t) { _updateStatus.Text = t; if (_shown != null && t != "") _shown.LastNote = t; }
        if (_updateButton != null) _updateButton.IsEnabled = false;
        try
        {
            if (_release == null)
            {
                Say("Checking...");
                if (await AppUpdate.Check() is not { } r) { Say($"You have the latest version (v{AppUpdate.Current})."); return; }
                ShowUpdate(r);
                Say("");
            }
            var rel = _release!;
            if (Vm.Servers.Any(s => s.IsBusy)) { Say("Wait for the current job to finish, then update."); return; }
            var notes = rel.Notes.Length > 1500 ? rel.Notes[..1500] + "..." : rel.Notes;
            if (Vm.Servers.Any(s => !s.IsStopped))
                notes += "\n\nYour running servers will be stopped first.";
            if (await Dialogs.Choose(this, $"Update to v{rel.Version}?", notes, "Update now", "Not now") != 0) return;
            foreach (var s in Vm.Servers.Where(s => !s.IsStopped)) { Say($"Stopping {s.Name}..."); await s.Process.Stop(); }
            await AppUpdate.Install(rel, new Progress<double>(p => Say($"Downloading... {p:P0}")), Program.Release);
            _closingHandled = true;
            Close();
        }
        catch (Exception ex)
        {
            Say($"Update failed: {ex.Message}");
        }
        finally { if (_updateButton != null) _updateButton.IsEnabled = true; }
    }

    // ---- servers

    async void OnCrash(ServerViewModel s, CrashResult r)
    {
        if (!IsVisible) return; // in the tray: the pop-up says it, and Today keeps the reason
        var willRestart = s.Entry.AutoRestart ? "\n\nAuto-restart will try to start it again." : "";
        var choice = await (s.HasMods || s.HasPlugins
            ? Dialogs.Choose(this, $"{s.Name} crashed", r.Summary + willRestart, "OK", s.HasMods ? "Show me the mods" : "Show me the plugins")
            : Dialogs.Choose(this, $"{s.Name} crashed", r.Summary + willRestart, "OK"));
        if (choice == 1) { Vm.Selected = s; if (s.HasMods) Go(Biome.Mods, "Mods"); else Go(Biome.Plugins, "Plugins"); }
    }

    public async Task NewServer()
    {
        if (await new NewServerWindow().ShowDialog<ServerEntry?>(this) is { } entry) Vm.Add(entry);
    }

    public async Task NewModpack()
    {
        if (await ModpackWindow.Show(this) is { } entry) Vm.Add(entry);
    }

    public async Task Import()
    {
        if (await new ImportWindow(Vm).ShowDialog<ServerEntry?>(this) is { } entry) Vm.Add(entry);
    }

    async Task ChangeVersion(ServerViewModel s)
    {
        if (s.IsBusy) return;
        s.BusyText = "Changing version..."; // a joining player must not wake it halfway through
        try { if (await UpdateWindow.Show(this, s.Entry)) { s.Entry.Protocol = 0; Vm.Save(); s.Refresh(); ShowServer(); } }
        finally { s.BusyText = ""; }
    }

    async Task Remove(ServerViewModel s)
    {
        if (!s.IsStopped)
        {
            await Dialogs.Message(this, "Stop the server first", "Stop the server before removing it.");
            return;
        }
        var choice = await Dialogs.Choose(this, $"Remove \"{s.Name}\"?",
            "Removing only takes it off this list. The server's files stay where they are, so you can import it again later.",
            "Remove from list", "Cancel");
        if (choice == 0) Vm.Remove(s);
    }

    async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        var running = Vm.Servers.Where(s => !s.IsStopped).ToList();
        if (_closingHandled) return;
        if (e.CloseReason == WindowCloseReason.OSShutdown && running.Count == 0 && !Vm.Servers.Any(s => s.IsBusy)) return; // never hold Windows up
        // A sleeping server needs the app to wake it, and a job that is changing files must not be cut off.
        if (Tray.Hide(running.Count > 0 || Vm.Servers.Any(s => s.Asleep || s.IsBusy))) { e.Cancel = true; return; }
        if (Vm.Servers.FirstOrDefault(s => s.IsBusy) is { } busy)
        {
            e.Cancel = true;
            await Dialogs.Message(this, "Wait a moment", $"{busy.Name} is still busy ({busy.BusyText}). Close the app when that has finished.");
            return;
        }
        if (running.Count == 0) return;
        e.Cancel = true;
        var choice = await Dialogs.Choose(this, "Servers are still running",
            $"{running.Count} server(s) are running. Closing will save and stop them first.",
            "Stop servers and close", "Cancel");
        if (choice != 0) return;
        Title = "MC Server Manager - stopping servers...";
        await Task.WhenAll(running.Select(s => s.Process.Stop()));
        _closingHandled = true;
        Close();
    }
}

static class Dialogs
{
    public static Task Message(Window owner, string title, string text) => Choose(owner, title, text, "OK");

    /// <summary>Small modal with buttons; returns the index of the clicked button, or -1 if closed.</summary>
    public static async Task<int> Choose(Window owner, string title, string text, params string[] buttons)
    {
        var result = -1;
        var win = new Window
        {
            Title = title, Width = 440, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        Biome.Current.Dress(win);
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        for (int i = 0; i < buttons.Length; i++)
        {
            int idx = i;
            var b = new Button { Content = buttons[i] };
            if (i == 0) b.Classes.Add("accent");
            b.Click += (_, _) => { result = idx; win.Close(); };
            row.Children.Add(b);
        }
        win.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(20), Spacing = 16,
            Children =
            {
                new TextBlock { Text = title, FontSize = 16 },
                new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                row,
            },
        };
        await win.ShowDialog(owner);
        return result;
    }
}
