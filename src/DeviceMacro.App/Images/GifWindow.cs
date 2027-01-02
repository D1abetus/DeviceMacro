using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeviceMacro.App.Videos;
using DeviceMacro.Core;

namespace DeviceMacro.App.Images;

/// <summary>Makes a short GIF of images or a video, for a Stream Deck key or for Discord. It plays in the window as it will be in the file.</summary>
public sealed class GifWindow : Dialog
{
    /// <summary>Changed by the controls. The GIF is made again after each change.</summary>
    internal GifPlan Plan { get; private set; } = new();
    /// <summary>Null while it is being made, and when it can't be.</summary>
    internal GifMade? Made { get; private set; }
    /// <summary>The person wants it on a key. The window has closed then.</summary>
    public bool ToDeck { get; private set; }

    /// <summary>Where saving begins.</summary>
    readonly string? _folder;
    readonly Image _picture = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
    readonly TextBlock _about = new() { TextWrapping = TextWrapping.Wrap };
    readonly StackPanel _source = Ui.Column(), _look = Ui.Column();
    readonly Button _save, _deck;
    readonly DispatcherTimer _timer = new();
    readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(250) };
    CancellationTokenSource _stop = new();
    double _videoLength;
    int _frame;

    /// <param name="open">The image in the editor, or null.</param>
    /// <param name="folder">Where saving begins.</param>
    public GifWindow(ImageDoc? open, bool hasDeck, string? folder = null) : base("Make a GIF", false, "Close")
    {
        _folder = folder;
        OkButton.IsDefault = false;
        OkButton.Classes.Remove("accent");
        _save = Ui.Button("Save…", () => _ = Save());
        _save.Classes.Add("accent");
        _deck = Ui.Button("To a Stream Deck key…", () => { ToDeck = true; Close(true); });
        _deck.IsVisible = hasDeck;
        Ends.Children.InsertRange(0, [_save, _deck]);

        var from = Ui.Wrap(Ui.Button("Images…", () => _ = PickImages()), Ui.Button("Video…", () => _ = PickVideo()));
        if (open?.Layers.Count > 1) from.Children.Add(Ui.Button("Layers of the open image", () => Use(Plan with { Layers = open, Video = null, Files = [] }), "Each layer that shows is one image, from the bottom up"));
        var well = new Border { Width = 420, Height = 420, Background = Ui.Well, CornerRadius = new CornerRadius(6), Padding = new Thickness(10), Child = _picture };
        var right = Ui.Column(Ui.Field("Make it of", from), _source, _look);
        right.Width = 340;
        SetBody(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 20,
            Children = { Ui.Column(well, _about), new ScrollViewer { Content = new Border { Padding = new Thickness(0, 0, 16, 0), Child = right }, Height = 470 } }
        });
        _timer.Tick += (_, _) => Next();
        _soon.Tick += (_, _) => { _soon.Stop(); _ = Make(); };
        Closed += (_, _) => { _timer.Stop(); _soon.Stop(); _stop.Cancel(); };
        ShowSource();
        ShowLook();
        ShowMade("Choose images or a video.");
    }

    /// <summary>Another thing to make it of.</summary>
    internal void Use(GifPlan plan)
    {
        Plan = plan;
        ShowSource();
        ShowLook();
        Soon();
    }

    void Set(GifPlan plan)
    {
        Plan = plan;
        Soon();
    }

    void Soon()
    {
        _stop.Cancel();
        ShowMade(Plan.Empty ? "Choose images or a video." : "Making…");
        _soon.Stop();
        if (!Plan.Empty) _soon.Start();
    }

    async Task Make()
    {
        var stop = _stop = new();
        var plan = Plan;
        try
        {
            var made = await Task.Run(() => GifMaker.Make(plan, stop.Token));
            if (stop.IsCancellationRequested) return;
            Made = made;
            var p = made.Frames[0].Picture;
            ShowMade($"{p.Width} × {p.Height} · {made.Frames.Count} {(made.Frames.Count == 1 ? "image" : "images")} · {made.Ms / 1000.0:0.0} s · {Size(made.File.Length)}"
                + (plan.For == GifFor.Discord && made.File.Length > GifMaker.DiscordBytes ? ". It is too big for Discord. Make it shorter." : ""));
            _frame = -1;
            Next();
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            if (stop.IsCancellationRequested) return;
            Log.Write($"The GIF could not be made: {e}");
            ShowMade(e.Message);
        }
    }

    static string Size(long bytes) => bytes < 1_000_000 ? $"{Math.Max(1, bytes / 1000)} kB" : $"{bytes / 1_000_000.0:0.0} MB";

    void ShowMade(string about)
    {
        if (about.EndsWith('…') || Plan.Empty || Made == null) (Made, _save.IsEnabled, _deck.IsEnabled) = (null, false, false);
        else (_save.IsEnabled, _deck.IsEnabled) = (true, true);
        if (Made == null) _timer.Stop();
        if (Plan.Empty) _picture.Source = null;
        _about.Text = about;
    }

    void Next()
    {
        if (Made is not { } m) return;
        _frame = (_frame + 1) % m.Frames.Count;
        var f = m.Frames[_frame];
        _picture.Source = VideoThumbs.ToBitmap(f.Picture);
        _timer.Interval = TimeSpan.FromMilliseconds(f.Ms);
        if (m.Frames.Count > 1) _timer.Start();
    }

    // --- what it is made of ------------------------------------------------------------

    static NumericUpDown Seconds(string name, double now, double least, double most, Action<double> changed)
    {
        var n = new NumericUpDown { Value = (decimal)now, Minimum = (decimal)least, Maximum = (decimal)Math.Max(least, most), Increment = 0.5m, FormatString = "0.0", Width = 130, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(n, name);
        n.ValueChanged += (_, e) => { if (e.NewValue is { } v) changed((double)v); };
        return n;
    }

    Control Each() => Ui.Field("Each image shows for, in seconds", Seconds("Each image shows for", Plan.Each / 1000.0, 0.1, 10, v => Set(Plan with { Each = (int)Math.Round(v * 1000) })));

    void ShowSource()
    {
        _source.Children.Clear();
        if (Plan.Video is { } video)
        {
            double most = Math.Max(0.1, _videoLength);
            _source.Children.AddRange([Ui.Hint($"{Path.GetFileName(video)} · {_videoLength:0.0} s"),
                Ui.Row(Ui.Field("Begins at, in seconds", Seconds("Begins at", Plan.From, 0, Math.Max(0, most - 0.1), v => Set(Plan with { From = v }))), Ui.Field("Length, in seconds", Seconds("Length", Plan.Length, 0.1, GifMaker.MostSeconds, v => Set(Plan with { Length = v })))),
                Ui.Field("Images in a second", Ui.Choice([("10 (small file)", 10), ("15", 15), ("20", 20), ("25 (smooth)", 25)], Plan.Fps, v => Set(Plan with { Fps = v })))]);
        }
        else if (Plan.Layers != null)
        {
            var behind = new CheckBox { Content = "The bottom layer stays behind the others", IsChecked = Plan.Behind };
            behind.IsCheckedChanged += (_, _) => Set(Plan with { Behind = behind.IsChecked == true });
            _source.Children.AddRange([Ui.Hint("Each layer that shows is one image, from the bottom up."), behind, Each()]);
        }
        else if (Plan.Files.Count > 0)
        {
            foreach (var (i, file) in Plan.Files.Index())
            {
                string name = Path.GetFileName(file);
                void Move(int by)
                {
                    var all = Plan.Files.ToList();
                    all.RemoveAt(i);
                    if (by != 0) all.Insert(i + by, file);
                    Use(Plan with { Files = all });
                }
                var (up, down, off) = (ClipTools.Tool("Earlier", ImageTools.Up, name, () => Move(-1)), ClipTools.Tool("Later", ImageTools.Down, name, () => Move(1)), ClipTools.Tool("Leave out", ImageTools.Cross, name, () => Move(0)));
                (up.IsEnabled, down.IsEnabled) = (i > 0, i < Plan.Files.Count - 1);
                var buttons = Ui.Row(up, down, off);
                DockPanel.SetDock(buttons, Dock.Right);
                _source.Children.Add(new DockPanel { Children = { buttons, new TextBlock { Text = $"{i + 1}. {name}", TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center } } });
            }
            _source.Children.Add(Each());
        }
    }

    void ShowLook()
    {
        _look.Children.Clear();
        _look.Children.Add(Ui.Field("For", Ui.Choice([("Stream Deck key", GifFor.Deck), ("Discord", GifFor.Discord), ("Something else", GifFor.Own)], Plan.For, v => { Set(Plan with { For = v }); ShowLook(); })));
        switch (Plan.For)
        {
            case GifFor.Deck:
                _look.Children.Add(Ui.Field("The key is square", Ui.Choice([("Fill it, and cut the edges", true), ("Show everything", false)], Plan.Fills, v => Set(Plan with { Fills = v }))));
                break;
            case GifFor.Discord:
                _look.Children.Add(Ui.Hint("At most 10 MB, which everyone can send. It is made smaller until it fits."));
                break;
            default:
                _look.Children.Add(Ui.Field("Longer side, in pixels", Ui.Number(Plan.Side, 16, GifMaker.MostSide, 10, v => Set(Plan with { Side = v }))));
                break;
        }
    }

    async Task PickImages()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose the images", AllowMultiple = true, FileTypeFilter = [new("Images") { Patterns = ImageFiles.Reads }] });
        List<string> all = [.. files.Select(f => f.TryGetLocalPath()).OfType<string>().Order(StringComparer.CurrentCultureIgnoreCase)];
        // More can be added to those that are there.
        if (all.Count > 0) Use(Plan with { Files = [.. Plan.Files, .. all], Video = null, Layers = null });
    }

    async Task PickVideo()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose a video", FileTypeFilter = [new("Videos") { Patterns = SoundFiles.VideoPatterns }] });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } file) await UseVideo(file);
    }

    internal async Task UseVideo(string file)
    {
        try
        {
            _videoLength = await Task.Run(() => { using var feed = new VideoFeed(file, 64); return (double)feed.Info.Length / VideoDoc.Second; });
            Use(Plan with { Video = file, Files = [], Layers = null, From = 0, Length = Math.Round(Math.Clamp(_videoLength, 0.1, 5), 1) });
        }
        catch (Exception e)
        {
            Log.Write($"{file} could not be opened for a GIF: {e}");
            _about.Text = e.Message;
        }
    }

    async Task Save()
    {
        if (Made is not { } made) return;
        string name = Plan.Video ?? Plan.Files.FirstOrDefault() ?? "Animation";
        IStorageFolder? start = null;
        try { if (_folder != null) start = await StorageProvider.TryGetFolderFromPathAsync(Directory.CreateDirectory(_folder).FullName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { } // The dialog then opens where Windows wants.
        var to = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Save the GIF", SuggestedFileName = Path.GetFileNameWithoutExtension(name), DefaultExtension = "gif", SuggestedStartLocation = start, FileTypeChoices = [new("GIF") { Patterns = ["*.gif"] }] });
        if (to?.TryGetLocalPath() is not { } file) return;
        try
        {
            await File.WriteAllBytesAsync(file, made.File);
            _about.Text = $"Saved as {Path.GetFileName(file)}.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _about.Text = $"It could not be saved: {e.Message}"; }
    }
}
