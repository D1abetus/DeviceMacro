using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.App.Images;
using DeviceMacro.Core;

namespace DeviceMacro.App.Videos;

/// <summary>The shape of a project: its size and how many pictures it has in a second.</summary>
public sealed class VideoShapeWindow : Dialog
{
    static readonly (string Name, string For, int Width, int Height)[] Shapes =
    [
        ("Landscape 16 : 9", "YouTube, TV, computer", 1920, 1080), ("Portrait 9 : 16", "TikTok, Shorts, Reels", 1080, 1920), ("Square 1 : 1", "Posts", 1080, 1080),
        ("Portrait 4 : 5", "Instagram posts", 1080, 1350), ("Wide 21 : 9", "Like in a cinema", 2560, 1080), ("Landscape 4K", "Large screens", 3840, 2160)
    ];

    readonly NumericUpDown _wide, _high;
    readonly List<(Button Button, int Width, int Height)> _shapes = [];
    int _fps;

    /// <summary>An empty project in the chosen shape.</summary>
    public VideoDoc Made => new() { Width = VideoProjects.Even((int)(_wide.Value ?? 1920)), Height = VideoProjects.Even((int)(_high.Value ?? 1080)), Fps = _fps };

    public VideoShapeWindow(string title, VideoDoc now) : base(title)
    {
        _fps = now.Fps;
        NumericUpDown Size(string name, int value)
        {
            var n = new NumericUpDown { Value = value, Minimum = 16, Maximum = 4096, Increment = 2, FormatString = "0", Width = 130 };
            AutomationProperties.SetName(n, name);
            n.ValueChanged += (_, _) => Mark();
            return n;
        }
        (_wide, _high) = (Size("Width", now.Width), Size("Height", now.Height));
        var all = new WrapPanel { Width = 486, ItemSpacing = 8, LineSpacing = 8 };
        foreach (var (name, use, w, h) in Shapes)
        {
            double scale = 52.0 / Math.Max(w, h);
            var picture = new Border { Width = w * scale, Height = h * scale, BorderBrush = Ui.Accent, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3) };
            var b = new Button
            {
                Width = 156, Height = 128, HorizontalContentAlignment = HorizontalAlignment.Center,
                Content = new StackPanel { Spacing = 3, Children = { new Panel { Height = 58, Children = { picture } }, new TextBlock { Text = name, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center }, new TextBlock { Text = use, FontSize = 11, Foreground = Ui.Muted, HorizontalAlignment = HorizontalAlignment.Center } } }
            };
            AutomationProperties.SetName(b, name);
            ToolTip.SetTip(b, $"{w} x {h}");
            b.Click += (_, _) => (_wide.Value, _high.Value) = (w, h);
            _shapes.Add((b, w, h));
            all.Children.Add(b);
        }
        var fps = Ui.Choice(VideoPart.Rates.Append(now.Fps).Distinct().Order().Select(r => ($"{r}", r)), now.Fps, v => _fps = v);
        AutomationProperties.SetName(fps, "Frames per second");
        var hint = Ui.Hint("30 is good for most videos, and 60 for games and fast movement.");
        hint.MaxWidth = 486;
        SetBody(Ui.Column(all, Ui.Row(Ui.Field("Width", _wide), Ui.Field("Height", _high), Ui.Field("Frames per second", fps)), hint));
        Mark();
    }

    void Mark()
    {
        foreach (var (b, w, h) in _shapes)
            if ((_wide.Value, _high.Value) == (w, h)) b.Background = Ui.Chosen;
            else b.ClearValue(BackgroundProperty);
    }
}

/// <summary>How the finished video is made.</summary>
public sealed class VideoExportWindow : Dialog
{
    static int _height;
    static VideoQuality _quality = VideoQuality.Good;
    static bool _hardware;

    public ExportChoice Choice { get; private set; }

    /// <param name="part">Where the chosen pieces are, or null when none is chosen.</param>
    public VideoExportWindow(VideoDoc d, (long From, long To)? part) : base("Export video", true, "Choose the place")
    {
        int own = Math.Min(d.Width, d.Height);
        var sizes = new[] { 2160, 1440, 1080, 720, 480 }.Append(own).Distinct().OrderDescending().ToList();
        Choice = new(sizes.Contains(_height) ? _height : own, d.Fps, _quality, _hardware);
        var about = Ui.Hint("");
        void Show()
        {
            var size = VideoExport.SizeOf(d, Choice);
            long length = (Choice.To > 0 ? Choice.To : d.Length) - Choice.From;
            about.Text = $"{size.Width} x {size.Height}, {TimelineView.TimeText(length)}, about {VideoPart.Size(VideoExport.Bytes(d, Choice))}" + (Choice.Height > own ? ". The project is smaller than this, so the picture does not get sharper." : "");
        }
        void Set(ExportChoice how)
        {
            Choice = how;
            Show();
        }
        ComboBox Named(ComboBox box, string name)
        {
            box.Width = 330;
            AutomationProperties.SetName(box, name);
            return box;
        }
        var height = Named(Ui.Choice(sizes.Select(h => ($"{(h == 2160 ? "4K, 2160p" : $"{h}p")}{(h == own ? " (as the project)" : "")}", h)), Choice.Height, v => Set(Choice with { Height = _height = v })), "Size");
        var fps = Named(Ui.Choice(VideoPart.Rates.Append(d.Fps).Distinct().Order().Select(r => ($"{r}{(r == d.Fps ? " (as the project)" : "")}", r)), d.Fps, v => Set(Choice with { Fps = v })), "Frames per second");
        var quality = Named(Ui.Choice([("Small file", VideoQuality.Small), ("Good, for most uses", VideoQuality.Good), ("Best, a large file", VideoQuality.Best)], _quality, v => Set(Choice with { Quality = _quality = v })), "Quality");
        var body = Ui.Column(Ui.Field("Size", height), Ui.Field("Quality", quality), Ui.Field("Frames per second", fps));
        if (part is var (from, to))
        {
            var only = new CheckBox { Content = "Only the part with the chosen pieces" };
            only.IsCheckedChanged += (_, _) => Set(only.IsChecked == true ? Choice with { From = from, To = to } : Choice with { From = 0, To = 0 });
            body.Children.Add(only);
        }
        var card = new CheckBox { Content = "Use the graphics card", IsChecked = _hardware };
        ToolTip.SetTip(card, "Often faster, but not every graphics card can do it. If it fails, the processor makes the video.");
        card.IsCheckedChanged += (_, _) => Set(Choice with { Hardware = _hardware = card.IsChecked == true });
        about.Width = 330;
        body.Children.AddRange([card, about, Ui.Hint("An MP4 video (H.264) without a watermark.")]);
        SetBody(body);
        Show();
    }
}

/// <summary>The settings of VideoMacro. Changes are kept as they are made.</summary>
public sealed class VideoSettingsWindow : Dialog
{
    readonly ImageKeysPanel _keys;

    internal VideoSettingsWindow(AppModel model, IReadOnlyList<ImageCommand> all) : base("VideoMacro shortcuts", false, "Close")
    {
        OkButton.IsDefault = false;
        _keys = new ImageKeysPanel(model, all, "VideoMacro", VideoPart.Fixed) { Width = 600, Height = 560 };
        SetBody(_keys);
    }

    protected override void OnKey(KeyEventArgs e, bool down) => _keys.OnKey(e, down);
}
