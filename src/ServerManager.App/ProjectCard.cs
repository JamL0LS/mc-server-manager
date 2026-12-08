using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using ServerManager.Core;

namespace ServerManager.App;

static class Images
{
    static readonly ConcurrentDictionary<string, Task<Bitmap?>> Cache = new();

    /// <summary>Downloads an image once; null if it can't be shown (e.g. SVG icons).</summary>
    public static Task<Bitmap?> Load(string url, int decodeWidth = 0) =>
        string.IsNullOrEmpty(url) ? Task.FromResult<Bitmap?>(null) : Cache.GetOrAdd($"{url}|{decodeWidth}", async _ =>
        {
            try
            {
                var bytes = await Http.Client.GetByteArrayAsync(url);
                using var ms = new MemoryStream(bytes);
                return decodeWidth > 0 ? Bitmap.DecodeToWidth(ms, decodeWidth) : new Bitmap(ms);
            }
            catch (Exception) { return null; } // missing or unsupported image: just show no picture
        });

    public static Image Async(string url, double w, double h, int decodeWidth = 0)
    {
        var img = new Image { Width = w, Height = h, Stretch = Stretch.UniformToFill };
        _ = Load(url, decodeWidth).ContinueWith(t => Avalonia.Threading.Dispatcher.UIThread.Post(() => img.Source = t.Result),
            TaskScheduler.Default);
        return img;
    }
}

/// <summary>A Modrinth project in a list: icon, title, summary and an action button. Click it to expand details.</summary>
class ProjectCard : Border
{
    readonly StackPanel _details = new() { Spacing = 8, IsVisible = false, Margin = new Thickness(0, 10, 0, 0) };
    readonly ModHit _hit;
    bool _loaded;

    public ProjectCard(ModHit hit, Button action)
    {
        _hit = hit;
        Padding = new Thickness(10, 8);
        CornerRadius = new CornerRadius(6);
        Background = new SolidColorBrush(Color.Parse("#22FFFFFF"));
        Margin = new Thickness(0, 0, 0, 6);
        Cursor = new Cursor(StandardCursorType.Hand);

        var icon = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(8), ClipToBounds = true,
            Background = new SolidColorBrush(Color.Parse("#33FFFFFF")), Child = Images.Async(hit.IconUrl, 56, 56, 112),
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0) };
        var text = new StackPanel { Children =
        {
            new TextBlock { Text = hit.Title, FontWeight = FontWeight.SemiBold, FontSize = 15 },
            new TextBlock { Text = $"by {hit.Author} · {Win.Downloads(hit.Downloads)} downloads · click for details", FontSize = 11, Opacity = 0.6 },
            new TextBlock { Text = hit.Description, TextWrapping = TextWrapping.Wrap, Opacity = 0.85, MaxLines = 2 },
        } };
        action.VerticalAlignment = VerticalAlignment.Center;
        action.Margin = new Thickness(10, 0, 0, 0);
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        head.Children.Add(icon);
        Grid.SetColumn(text, 1); head.Children.Add(text);
        Grid.SetColumn(action, 2); head.Children.Add(action);
        Child = new StackPanel { Children = { head, _details } };

        head.PointerReleased += (_, e) =>
        {
            if (e.Source is Visual v && v.FindAncestorOfType<Button>(true) != null) return; // the button, not the card
            _details.IsVisible = !_details.IsVisible;
            if (_details.IsVisible && !_loaded) { _loaded = true; _ = LoadDetails(); }
        };
    }

    async Task LoadDetails()
    {
        _details.Children.Add(Ui.Muted("Loading details..."));
        ProjectDetails d;
        try { d = await Modrinth.Details(_hit.Id); }
        catch (Exception ex) { _details.Children.Clear(); _details.Children.Add(Ui.Muted($"Couldn't load details: {ex.Message}")); _loaded = false; return; }
        _details.Children.Clear();

        var versions = d.GameVersions.Count == 0 ? "" : d.GameVersions.Count <= 4 ? string.Join(", ", d.GameVersions)
            : $"{d.GameVersions[0]} – {d.GameVersions[^1]}";
        _details.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.75, FontSize = 12, Text =
            string.Join("  ·  ", new[] { $"{Win.Downloads(_hit.Downloads)} downloads", $"{Win.Downloads(d.Followers)} followers",
                versions == "" ? "" : $"Minecraft {versions}", string.Join(", ", d.Loaders), d.License, d.Updated == "" ? "" : $"updated {d.Updated}" }
                .Where(x => x != "")) });

        var links = new WrapPanel();
        foreach (var (label, url) in d.Links)
            if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
                links.Children.Add(new HyperlinkButton { Content = label, NavigateUri = u, Margin = new Thickness(0, 0, 12, 0) });
        _details.Children.Add(links);

        if (d.Gallery.Count > 0)
        {
            var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var g in d.Gallery)
            {
                var thumb = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Cursor = new Cursor(StandardCursorType.Hand),
                    Child = Images.Async(g.Url, 256, 144, 512) };
                ToolTip.SetTip(thumb, g.Title == "" ? "Click to enlarge" : g.Title);
                thumb.PointerReleased += (_, _) => _ = ShowLarge(g);
                strip.Children.Add(thumb);
            }
            _details.Children.Add(new ScrollViewer { Content = strip, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Height = 162 });
        }

        if (d.Body != "")
            _details.Children.Add(new Border { MaxHeight = 320, Child = new ScrollViewer { Content =
                new SelectableTextBlock { Text = d.Body, TextWrapping = TextWrapping.Wrap, Opacity = 0.9 } } });
    }

    async Task ShowLarge(GalleryImage g)
    {
        var bmp = await Images.Load(g.Url);
        if (bmp == null || TopLevel.GetTopLevel(this) is not Window owner) return;
        var w = new Window
        {
            Title = g.Title == "" ? _hit.Title : g.Title, Width = 1100, Height = 700,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new Image { Source = bmp, Stretch = Stretch.Uniform, Margin = new Thickness(8) },
        };
        await w.ShowDialog(owner);
    }
}
