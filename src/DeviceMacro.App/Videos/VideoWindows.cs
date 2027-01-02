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
    /// <summary>The ready choices for where the video goes.</summary>
    enum Goes { Own, YouTube, TikTok, Discord }
    static Goes _goes;
    static int _most = 20;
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
        // The parts of the choice that the person makes for all of them.
        ExportChoice From(ExportChoice how) => how with { Hardware = Choice.Hardware, From = Choice.From, To = Choice.To };
        var mine = Choice;
        void Show()
        {
            bool fits = true;
            Choice = From(_goes switch
            {
                Goes.YouTube => new(own, d.Fps, VideoQuality.Best),
                Goes.TikTok => new(Math.Min(own, 1080), Math.Min(d.Fps, 60), VideoQuality.Best) { Upright = d.Width >= d.Height },
                Goes.Discord => new(own, d.Fps, VideoQuality.Good) { Most = _most * 1_000_000L },
                _ => mine
            });
            if (_goes == Goes.Discord)
            {
                var fit = VideoExport.Fit(d, Choice);
                (fits, Choice) = (fit != null, fit ?? Choice);
            }
            OkButton.IsEnabled = fits;
            var shape = Choice.Upright ? VideoExport.Upright(d) : d;
            var size = VideoExport.SizeOf(shape, Choice);
            long length = (Choice.To > 0 ? Choice.To : d.Length) - Choice.From;
            about.Text = !fits ? $"{TimelineView.TimeText(length)} is too long for a file of {_most} MB. Make the video shorter, or allow a bigger file."
                : $"{size.Width} x {size.Height}, {Choice.Fps} frames per second, {TimelineView.TimeText(length)}, {(Choice.Most > 0 ? "at most" : "about")} {VideoPart.Size(Choice.Most > 0 ? Math.Min(Choice.Most, VideoExport.Bytes(shape, Choice)) : VideoExport.Bytes(shape, Choice))}" + (Choice.Height > own ? ". The project is smaller than this, so the picture does not get sharper." : "");
            about.Foreground = fits ? Ui.Muted : Ui.Warning;
        }
        void Set(Func<ExportChoice, ExportChoice> change)
        {
            (mine, Choice) = (change(mine), change(Choice));
            Show();
        }
        ComboBox Named(ComboBox box, string name)
        {
            box.Width = 410;
            AutomationProperties.SetName(box, name);
            return box;
        }
        var height = Named(Ui.Choice(sizes.Select(h => ($"{(h == 2160 ? "4K, 2160p" : $"{h}p")}{(h == own ? " (as the project)" : "")}", h)), Choice.Height, v => Set(c => c with { Height = _height = v })), "Size");
        var fps = Named(Ui.Choice(VideoPart.Rates.Append(d.Fps).Distinct().Order().Select(r => ($"{r}{(r == d.Fps ? " (as the project)" : "")}", r)), d.Fps, v => Set(c => c with { Fps = v })), "Frames per second");
        var quality = Named(Ui.Choice([("Small file", VideoQuality.Small), ("Good, for most uses", VideoQuality.Good), ("Best, a large file", VideoQuality.Best)], _quality, v => Set(c => c with { Quality = _quality = v })), "Quality");
        var own_ = Ui.Column(Ui.Field("Size", height), Ui.Field("Quality", quality), Ui.Field("Frames per second", fps));
        var megabytes = new NumericUpDown { Value = _most, Minimum = 1, Maximum = 4000, Increment = 5, FormatString = "0", Width = 130 };
        AutomationProperties.SetName(megabytes, "Megabytes");
        megabytes.ValueChanged += (_, e) =>
        {
            _most = (int)(e.NewValue ?? 20);
            Show();
        };
        var limit = Ui.Column(Ui.Field("The file is at most", Ui.Row(megabytes, Ui.Hint("MB"))), Wide(Ui.Hint("Discord takes 20 MB without Nitro and 50 MB with Nitro Basic (January 2027). The size of the picture is chosen so that it still looks good.")));
        var tip = Wide(Ui.Hint(""));
        TextBlock Wide(TextBlock t)
        {
            t.Width = 410;
            return t;
        }
        var ready = new WrapPanel { Width = 420, ItemSpacing = 8, LineSpacing = 8 };
        void Mark()
        {
            (own_.IsVisible, limit.IsVisible, tip.IsVisible) = (_goes == Goes.Own, _goes == Goes.Discord, _goes is Goes.YouTube or Goes.TikTok);
            tip.Text = _goes == Goes.YouTube ? "In the size of the project and with a high quality, because YouTube packs every video again." : d.Width >= d.Height ? "An upright picture for a phone. This project is not upright, so the sides are cut away. Change the shape of the project to choose yourself what shows." : "An upright picture for a phone, also for Shorts and Reels.";
            foreach (var (i, b) in ready.Children.OfType<Button>().Index())
                if (i == (int)_goes) b.Background = Ui.Chosen;
                else b.ClearValue(BackgroundProperty);
            Show();
        }
        foreach (var (name, goes) in new[] { ("My own choices", Goes.Own), ("YouTube", Goes.YouTube), ("TikTok", Goes.TikTok), ("Discord", Goes.Discord) })
            ready.Children.Add(Ui.Button(name, () =>
            {
                _goes = goes;
                Mark();
            }));
        var body = Ui.Column(ready, own_, tip, limit);
        if (part is var (from, to))
        {
            var only = new CheckBox { Content = "Only the part with the chosen pieces" };
            only.IsCheckedChanged += (_, _) => Set(only.IsChecked == true ? c => c with { From = from, To = to } : c => c with { From = 0, To = 0 });
            body.Children.Add(only);
        }
        var card = new CheckBox { Content = "Use the graphics card", IsChecked = _hardware };
        ToolTip.SetTip(card, "Often faster, but not every graphics card can do it. If it fails, the processor makes the video.");
        card.IsCheckedChanged += (_, _) => Set(c => c with { Hardware = _hardware = card.IsChecked == true });
        about.Width = 410;
        body.Children.AddRange([card, about, Ui.Hint("An MP4 video (H.264) without a watermark.")]);
        SetBody(body);
        Mark();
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
