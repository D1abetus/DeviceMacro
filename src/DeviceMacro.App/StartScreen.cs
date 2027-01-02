using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using DeviceMacro.App.Images;
using DeviceMacro.App.Videos;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App;

/// <summary>A big button of a start screen.</summary>
/// <param name="Light">The color of its picture, or null for the usual one.</param>
public sealed record StartButton(string Name, string Shape, string Tip, Action Act, IBrush? Light = null, bool Filled = false);

/// <summary>What an editor shows when nothing is open in it: how to begin, and what was open before.</summary>
sealed class StartScreen : UserControl
{
    const int Most = 8, Wide = 150, High = 84;
    readonly AppModel _model;
    readonly RecentKind _kind;
    readonly Func<string, Task> _open;
    readonly Action<string> _say;
    readonly WrapPanel _recent = new() { HorizontalAlignment = HorizontalAlignment.Center };
    readonly StackPanel _before;
    (string, string)[]? _shown;

    /// <param name="open">Opens a file again. It is there when this is called.</param>
    /// <param name="say">Tells why something could not be opened.</param>
    public StartScreen(AppModel model, RecentKind kind, PartIcon icon, string title, string hint, StartButton[] buttons, Func<string, Task> open, Action<string> say)
    {
        (_model, _kind, _open, _say) = (model, kind, open, say);
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var b in buttons) row.Children.Add(Big(b));
        _before = new StackPanel { Spacing = 6, Children = { Middle(new TextBlock { Text = "Opened before", FontWeight = FontWeight.SemiBold, Foreground = Ui.DarkMuted }), _recent } };
        static T Middle<T>(T c) where T : Control
        {
            c.HorizontalAlignment = HorizontalAlignment.Center;
            return c;
        }
        var text = Ui.Hint(hint);
        (text.TextAlignment, text.Foreground) = (TextAlignment.Center, Ui.DarkMuted);
        // The place is dark in every theme.
        var head = new TextBlock { Text = title, FontSize = 19, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White };
        var all = new StackPanel { Spacing = 14, Margin = new Thickness(16), VerticalAlignment = VerticalAlignment.Center, Children = { Middle(new Viewbox { Width = 64, Height = 52, Child = icon }), Middle(head), Middle(text), row, _before } };
        // What is under this tells how to begin too.
        Content = new Border { Background = Ui.Well, Child = new ScrollViewer { Content = all } };
        // A low place has room for the buttons when the picture is left out.
        SizeChanged += (_, e) =>
        {
            (all.Children[0].IsVisible, head.IsVisible, text.IsVisible) = (e.NewSize.Height > 460, e.NewSize.Height > 240, e.NewSize.Height > 300);
            all.Spacing = e.NewSize.Height > 460 ? 14 : 8;
        };
        AttachedToVisualTree += (_, _) => { model.RecentChanged += Load; Load(); };
        DetachedFromVisualTree += (_, _) => model.RecentChanged -= Load;
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && IsVisible) Load(); };
    }

    static HomeCard Big(StartButton b)
    {
        var brush = b.Light ?? Ui.Accent;
        var picture = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(b.Shape), Width = 28, Height = 28, Stretch = Stretch.Uniform, Stroke = b.Filled ? null : brush, Fill = b.Filled ? brush : null, StrokeThickness = 2, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        var card = new HomeCard(new StackPanel { Spacing = 9, Children = { picture, new TextBlock { Text = b.Name, FontSize = 12.5, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } } }, "Start: " + b.Name, brush, b.Act, null, new Thickness(5, 14)) { Width = 106, Margin = new Thickness(5) };
        ToolTip.SetTip(card, b.Tip);
        return card;
    }

    void Load()
    {
        if (!IsVisible || VisualRoot == null) return;
        var now = DateTime.UtcNow;
        (string File, string When)[] next = [.. _model.Config.Recent.Where(r => r.Kind == _kind).Take(Most).Select(r => (r.Id, RecentList.Ago(r.At, now)))];
        if (_shown != null && next.SequenceEqual(_shown)) return;
        _shown = next;
        _before.IsVisible = next.Length > 0;
        _recent.Children.Clear();
        foreach (var (file, when) in next) _recent.Children.Add(Card(file, when));
    }

    HomeCard Card(string file, string when)
    {
        string name = file[(file.LastIndexOfAny(['/', '\\']) + 1)..];
        PartIcon icon = _kind switch { RecentKind.Sound => new ClipIcon(), RecentKind.Video => new VideoIcon(), _ => new ImageIcon() };
        // Until the small picture is ready, and when there is none.
        var place = new Panel { Width = Wide, Height = High, Children = { new Viewbox { Child = icon, Width = 40, Opacity = 0.55 } } };
        var text = new StackPanel { Margin = new Thickness(8, 5, 8, 7), Children = { new TextBlock { Text = name, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis }, new TextBlock { Text = when, FontSize = 11, Foreground = Ui.Muted } } };
        var card = new HomeCard(new StackPanel { Children = { new Border { Background = Ui.Well, CornerRadius = new CornerRadius(8, 8, 0, 0), ClipToBounds = true, Child = place }, text } }, "Open " + name, Ui.Accent, () => _ = Again(file), null, new Thickness(0)) { Width = Wide + 3, Margin = new Thickness(5) };
        ToolTip.SetTip(card, file);
        _ = Fill(place, file);
        return card;
    }

    async Task Fill(Panel place, string file)
    {
        if (await SmallPictures.Of(_kind, file) is not { } picture) return;
        place.Children.Clear();
        // A small image is not made bigger than it is, and a big one fills the place.
        bool fills = _kind != RecentKind.Sound && picture.PixelSize.Width >= Wide && picture.PixelSize.Height >= High;
        place.Children.Add(new Image { Source = picture, Stretch = fills ? Stretch.UniformToFill : Stretch.Uniform, StretchDirection = StretchDirection.DownOnly });
    }

    async Task Again(string file)
    {
        // A drive of the network can take long to answer.
        if (await Task.Run(() => File.Exists(file))) await _open(file);
        else
        {
            _model.Forget(new(_kind, file, default));
            _say($"The file is not there any more: {file}");
        }
    }
}

/// <summary>Small pictures of files. They are made one at a time in the background, and again only when the file has changed.</summary>
static class SmallPictures
{
    const int Wide = 300, High = 168;
    /// <summary>A bigger sound would take long only to draw its curve.</summary>
    const long MostSound = 60_000_000;
    static readonly SemaphoreSlim One = new(1);
    static readonly Dictionary<string, (DateTime Changed, Bitmap? Picture)> Made = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Null when the file can't be read.</summary>
    public static async Task<Bitmap?> Of(RecentKind kind, string file)
    {
        // Not through the window: if it is gone before this ends, the next pictures would wait for ever.
        await One.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                if (!File.Exists(file)) return null;
                var changed = File.GetLastWriteTimeUtc(file);
                if (Made.TryGetValue(file, out var known) && known.Changed == changed) return known.Picture;
                Bitmap? made = null;
                try
                {
                    using var b = kind switch { RecentKind.Sound => Sound(file), RecentKind.Video => Video(file), _ => Shrunk(Image(file)) };
                    if (b != null) made = VideoThumbs.ToBitmap(b);
                }
                catch (Exception e) { Log.Once($"No small picture of {file}: {e.Message}"); }
                if (Made.Count > 100) Made.Clear();
                Made[file] = (changed, made);
                return made;
            }).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        finally { One.Release(); }
    }

    static SKBitmap Image(string file) => ImageFiles.KeepsLayers(file) ? ImageFiles.Open(file).Render() : ImageFiles.Read(file);

    static SKBitmap Shrunk(SKBitmap from)
    {
        float scale = Math.Max((float)Wide / from.Width, (float)High / from.Height);
        if (scale >= 1) return from;
        using (from)
        {
            var b = ImageEdit.Scaled(from, Math.Max(1, (int)(from.Width * scale)), Math.Max(1, (int)(from.Height * scale)));
            return b;
        }
    }

    static SKBitmap? Video(string file)
    {
        // The first thing in the project that has a picture.
        if (VideoProjects.Open(file).Main.FirstOrDefault(c => c.Kind is ClipKind.Video or ClipKind.Image && File.Exists(c.File)) is not { } first) return null;
        if (first.Kind == ClipKind.Image) return Shrunk(Image(first.File));
        using var feed = new VideoFeed(first.File, Wide);
        return feed.At(first.From) is { } b ? Pixel.Copy(b) : null;
    }

    static SKBitmap? Sound(string file)
    {
        if (new FileInfo(file).Length > MostSound) return null;
        var sound = SoundFiles.Load(file);
        if (sound.Length == 0) return null;
        var peaks = new SoundPeaks(sound);
        var b = Pixel.New(Wide, High);
        using var canvas = new SKCanvas(b);
        using var pen = new SKPaint { Color = new SKColor(0x3C, 0xCB, 0x7F), IsAntialias = true };
        const int Bars = 50;
        for (int i = 0; i < Bars; i++)
        {
            int from = (int)((long)sound.Length * i / Bars), to = Math.Max(from + 1, (int)((long)sound.Length * (i + 1) / Bars));
            float top = 0;
            for (int c = 0; c < sound.Channels.Length; c++) top = Math.Max(top, peaks.Between(c, from, to) is var (low, up) ? Math.Max(-low, up) : 0);
            float x = 16 + i * (Wide - 32f) / Bars, half = Math.Max(2, Math.Min(1, top) * (High / 2f - 16));
            canvas.DrawRoundRect(x, High / 2f - half, 3.4f, 2 * half, 1.7f, 1.7f, pen);
        }
        return b;
    }
}
