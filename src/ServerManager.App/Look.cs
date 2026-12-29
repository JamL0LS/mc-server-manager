using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

using Path = Avalonia.Controls.Shapes.Path;

namespace ServerManager.App;

/// <summary>The parts the pages are built from: icons, cards, rows and panels, in the open page's colours.</summary>
static class Look
{
    public static readonly FontFamily Font = new("avares://MCServerManager/Assets#Minecraftia");

    // Line icons from the design, drawn in a 24 x 24 box.
    static readonly Dictionary<string, string> Icons = new()
    {
        ["users"] = "M5.5 8A3.5 3.5 0 1 0 12.5 8A3.5 3.5 0 1 0 5.5 8Z M2.500 20c.5-4 3-6 6.500-6s6 2 6.500 6M16 5a3.500 3.500 0 0 1 0 6.500M18 14.500c2 .8 3.200 2.700 3.500 5.500",
        ["bolt"] = "M13 3L5 13.500h6L10 21l8-10.500h-6z",
        ["check"] = "M5 12.500l4.500 4.500L19 7.500",
        ["warn"] = "M12 4l9 16H3zM12 10v4.500M12 17.300v.01",
        ["globe"] = "M3 12A9 9 0 1 0 21 12A9 9 0 1 0 3 12Z M3 12h18M12 3c3 3 3 15 0 18M12 3c-3 3-3 15 0 18",
        ["home"] = "M4 11l8-7 8 7v9h-5.500v-6h-5v6H4z",
        ["chat"] = "M4 5h16v11H11l-4.500 4v-4H4z",
        ["file"] = "M6 3h8l4 4v14H6zM14 3v4h4M9 12h6M9 16h6",
        ["search"] = "M4.5 11A6.5 6.5 0 1 0 17.5 11A6.5 6.5 0 1 0 4.5 11Z M16 16l4.500 4.500",
        ["gift"] = "M4 9h16v4H4zM5.500 13h13v7.500h-13zM12 9v11.500M12 9C8 9 7 4 9.500 4S12 9 12 9s0-5 2.500-5S16 9 12 9",
        ["game"] = "M3 8h18v10h-5l-2-3h-4l-2 3H3zM8 10v3M6.500 11.500h3M16 11.500h.01",
        ["right"] = "M9 6l6 6-6 6",
        ["clock"] = "M3 12A9 9 0 1 0 21 12A9 9 0 1 0 3 12Z M12 7v5l3.500 2",
        ["save"] = "M4 7h16v13H4zM3 3.500h18V7H3zM10 11h4",
        ["skull"] = "M5 14V9a7 7 0 0 1 14 0v5l-2.500 1.500V20h-9v-4.500zM9 11h.01M15 11h.01",
        ["copy"] = "M8 8h12v12h-12Z M16 8V4H4v12h4",
        ["plus"] = "M12 5v14M5 12h14",
        ["x"] = "M6 6l12 12M18 6L6 18",
        ["map"] = "M3 6l6-2 6 2 6-2v14l-6 2-6-2-6 2zM9 4v14M15 6v14",
        ["box"] = "M12 3l8 4.500v9L12 21l-8-4.500v-9zM4 7.500l8 4.500 8-4.500M12 12v9",
        ["phone"] = "M7 3h10v18h-10Z M11 18h2",
        ["folder"] = "M3 6h6.500l2 2.500H21V19H3z",
        ["undo"] = "M9 5L4 10l5 5M4 10h10a5.500 5.500 0 0 1 0 11h-3",
        ["cut"] = "M3.5 6A2.5 2.5 0 1 0 8.5 6A2.5 2.5 0 1 0 3.5 6Z M3.5 18A2.5 2.5 0 1 0 8.5 18A2.5 2.5 0 1 0 3.5 18Z M8 7.500L20 17M8 16.500L20 7",
        ["gear"] = "M4 7h9M17 7h3M4 17h3M11 17h9 M13 7A2 2 0 1 0 17 7A2 2 0 1 0 13 7Z M7 17A2 2 0 1 0 11 17A2 2 0 1 0 7 17Z",
        ["term"] = "M4 6l6 6-6 6M12.500 18H20",
        ["bell"] = "M6 16V11a6 6 0 0 1 12 0v5l1.500 2h-15zM10 21h4",
        ["moon"] = "M19.500 14A8 8 0 0 1 10 4.500 8 8 0 1 0 19.500 14z",
        ["disk"] = "M4 6A8 3 0 1 0 20 6A8 3 0 1 0 4 6Z M4 6v12c0 1.700 3.600 3 8 3s8-1.300 8-3V6M4 12c0 1.700 3.600 3 8 3s8-1.300 8-3",
        ["sun"] = "M8 12A4 4 0 1 0 16 12A4 4 0 1 0 8 12Z M12 2.500v2.500M12 19v2.500M2.500 12H5M19 12h2.500M5.300 5.300L7 7M17 17l1.700 1.700M18.700 5.300L17 7M7 17l-1.700 1.700",
    };

    /// <summary>A line icon in the colour of the text around it.</summary>
    public static Control Icon(string name, double size = 18)
    {
        var p = new Path { Data = Geometry.Parse(Icons[name]), StrokeThickness = 1.8, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        p[!Shape.StrokeProperty] = p[!TextElement.ForegroundProperty];
        return new Viewbox { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, Child = new Canvas { Width = 24, Height = 24, Children = { p } } };
    }

    public static Border Card(Control child, double pad = 14, double radius = 8, string color = "Card") =>
        new Border { Child = child, Padding = new Thickness(pad), CornerRadius = new CornerRadius(radius) }.Paint(Border.BackgroundProperty, color);

    /// <summary>A panel in colours of its own, with everything in it following them.</summary>
    public static ThemeVariantScope Scope(Biome b, Control child)
    {
        var s = new ThemeVariantScope { Child = child };
        b.Dress(s);
        TextElement.SetForeground(s, new SolidColorBrush(b.Color(b.Ink)));
        return s;
    }

    public static TextBlock Text(string text, double size = 12) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };

    public static TextBlock Title(string text) => new() { Text = text, FontSize = 24, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>A name with a softer line under it.</summary>
    public static StackPanel Two(string name, string under, double size = 12)
    {
        var p = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { Text(name, size) } };
        if (under != "") p.Children.Add(Ui.Muted(under));
        return p;
    }

    /// <summary>Icon, name and what it does on the left, its control on the right.</summary>
    public static Border Row(string icon, string name, string under, params Control[] right)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 14, MinHeight = 36 };
        var r = Ui.Row(right);
        r.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(Icon(icon, 20));
        g.Children.Add(At(Two(name, under), 1));
        g.Children.Add(At(r, 2));
        return Card(g, 14);
    }

    public static T At<T>(T c, int column, int row = 0) where T : Control { Grid.SetColumn(c, column); Grid.SetRow(c, row); return c; }

    /// <summary>A button with an icon in front.</summary>
    public static Button Btn(string icon, string text, Action a, bool accent = false)
    {
        var b = Ui.Btn(text, a, accent);
        b.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Icon(icon, 16), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } } };
        AutomationProperties.SetName(b, text);
        return b;
    }

    /// <summary>A small button with only an icon; the text is its tooltip.</summary>
    public static Button Small(string icon, string text, Action a)
    {
        var b = Ui.Btn(text, a);
        b.Content = Icon(icon, 16);
        b.Padding = new Thickness(9, 8);
        AutomationProperties.SetName(b, text);
        ToolTip.SetTip(b, text);
        return b;
    }

    public static TextBox Find(string hint, double width) => new() { Watermark = hint, Width = width, Height = 40, InnerLeftContent = new Border { Child = Icon("search", 16), Margin = new Thickness(12, 0, 0, 0) } };

    /// <summary>A small coloured label.</summary>
    public static Border Chip(string text, string color, string ink) =>
        new Border { Padding = new Thickness(10, 4), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = text }.Paint(TextBlock.ForegroundProperty, ink) }.Paint(Border.BackgroundProperty, color);
}

/// <summary>An on and off switch.</summary>
class Switch : ToggleButton
{
    public Switch(bool on, string name, Action<bool> changed)
    {
        IsChecked = on;
        AutomationProperties.SetName(this, name);
        (Width, Height, VerticalAlignment, Background) = (44, 24, VerticalAlignment.Center, Brushes.Transparent);
        IsCheckedChanged += (_, _) => changed(IsChecked == true);
        Template = new FuncControlTemplate<Switch>((s, _) =>
        {
            var move = new TranslateTransform(s.IsChecked == true ? 20 : 0, 0);
            var knob = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = move }.Paint(Border.BackgroundProperty, "Card");
            var track = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(3), Child = knob };
            void Color() => track.Paint(Border.BackgroundProperty, s.IsChecked == true ? "Acc" : "Mut").Opacity = s.IsChecked == true ? 1 : .55;
            Color();
            s.IsCheckedChanged += (_, _) => { Color(); Motion.To(s, move, TranslateTransform.XProperty, s.IsChecked == true ? 20 : 0, 220); };
            var ring = new Border { CornerRadius = new CornerRadius(14), Margin = new Thickness(-3), BorderThickness = new Thickness(2), IsVisible = false }.Paint(Border.BorderBrushProperty, "Ink");
            s.GotFocus += (_, e) => ring.IsVisible = e.NavigationMethod is Avalonia.Input.NavigationMethod.Tab or Avalonia.Input.NavigationMethod.Directional;
            s.LostFocus += (_, _) => ring.IsVisible = false;
            return new Panel { Children = { ring, track } };
        });
    }
}
