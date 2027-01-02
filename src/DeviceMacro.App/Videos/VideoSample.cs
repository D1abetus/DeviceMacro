using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;

namespace DeviceMacro.App.Videos;

/// <summary>A choice that shows what it does. It moves while the mouse is on it.</summary>
public sealed class VideoSample : Button
{
    const int Wide = 160, High = 90;
    static readonly long Round = VideoDoc.Second * 2;
    /// <summary>Made by the same code as the video itself.</summary>
    static readonly Lazy<VideoFrames> Scenes = new(() =>
    {
        var all = new VideoFrames(Wide);
        all.Give("day", Scene(new(0x4A, 0x90, 0xD9), new(0xF6, 0xD6, 0xA8), new(0x3F, 0x7D, 0x58), new(0xFF, 0xF1, 0xC4), 0.3f));
        all.Give("evening", Scene(new(0x2B, 0x1F, 0x5C), new(0xE0, 0x6C, 0x75), new(0x1E, 0x2A, 0x44), new(0xFF, 0xC9, 0x6B), 0.72f));
        return all;
    });

    static SKBitmap Scene(SKColor top, SKColor low, SKColor hill, SKColor sun, float at)
    {
        var b = new SKBitmap(new SKImageInfo(Wide, High, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var c = new SKCanvas(b);
        using var sky = new SKPaint { Shader = SKShader.CreateLinearGradient(new(0, 0), new(0, High), [top, low], SKShaderTileMode.Clamp) };
        c.DrawRect(0, 0, Wide, High, sky);
        using var fill = new SKPaint { Color = sun, IsAntialias = true };
        c.DrawCircle(at * Wide, High * 0.3f, High * 0.13f, fill);
        fill.Color = hill;
        using var path = new SKPath();
        path.MoveTo(0, High);
        path.LineTo((1 - at) * Wide, High * 0.45f);
        path.LineTo(Wide, High);
        path.Close();
        c.DrawPath(path, fill);
        return b;
    }

    static TimeClip Of(string scene, long length) => new() { Kind = ClipKind.Image, File = scene, Length = length, FileWidth = Wide, FileHeight = High };

    /// <summary>One scene that changes into another.</summary>
    public static VideoDoc For(Passage how) => new() { Width = Wide, Height = High, Main = [Of("day", Round * 7 / 10), Of("evening", Round * 7 / 10) with { Passage = how, PassageLength = Round * 4 / 10 }] };
    /// <summary>A text that comes to its place and goes.</summary>
    public static VideoDoc For(Func<TimeClip, TimeClip> look) => new()
    {
        Width = Wide, Height = High, Main = [Of("day", Round)],
        Layers = [look(new() { Kind = ClipKind.Text, Text = "Text", Bold = true, FontSize = 380, Length = Round, FadeIn = Round / 6, FadeOut = Round / 6, Size = 0.8, To = new(0.5, 0.5, 1.1, 0), Even = true })]
    };

    readonly VideoDoc _doc;
    readonly Image _image = new() { Width = 80, Height = 45, Stretch = Stretch.Uniform };
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(40) };
    long _from;

    protected override Type StyleKeyOverride => typeof(Button);

    public VideoSample(string name, VideoDoc doc, bool chosen, Action act)
    {
        _doc = doc;
        Content = new StackPanel { Spacing = 3, Children = { new Border { CornerRadius = new CornerRadius(3), ClipToBounds = true, Child = _image }, new TextBlock { Text = name, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 80, TextTrimming = TextTrimming.CharacterEllipsis } } };
        Padding = new Thickness(4);
        Chosen = chosen;
        AutomationProperties.SetName(this, name);
        ToolTip.SetTip(this, name);
        Click += (_, _) => act();
        // The middle shows the most.
        Draw(Round / 2);
        _clock.Tick += (_, _) => Draw((Environment.TickCount64 - _from) * 10_000 % Round);
        DetachedFromVisualTree += (_, _) => _clock.Stop();
    }

    public bool Chosen
    {
        set
        {
            if (value) Background = Ui.Chosen;
            else ClearValue(BackgroundProperty);
        }
    }
    public bool Moves => _clock.IsEnabled;

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        _from = Environment.TickCount64;
        _clock.Start();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _clock.Stop();
        Draw(Round / 2);
    }

    void Draw(long time)
    {
        var b = new WriteableBitmap(new PixelSize(Wide, High), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var locked = b.Lock())
        {
            using var surface = SKSurface.Create(new SKImageInfo(Wide, High, SKColorType.Bgra8888, SKAlphaType.Opaque), locked.Address, locked.RowBytes);
            VideoPaint.Draw(surface.Canvas, new(Wide, High), _doc, Math.Min(time, _doc.Length - 1), Scenes.Value);
            surface.Canvas.Flush();
        }
        _image.Source = b;
    }
}
