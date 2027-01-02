using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>What the card of a word or sound shows.</summary>
/// <param name="Files">The recordings of a sound. None for a word.</param>
/// <param name="Does">The macro or the action.</param>
/// <param name="CanPlay">Whether the round button has something to play.</param>
sealed record TriggerLook(string Name, IReadOnlyList<string> Files, string Does, SortLook? Sort, bool Active, bool CanPlay, string PlayTip);

/// <summary>A word of VoiceMacro or a sound of SoundMacro, as a card or as a row. It flashes when it is heard.</summary>
sealed class TriggerCard : Button
{
    const string Heard = "#3CCB7F";
    static readonly Geometry StartShape = Geometry.Parse("M0,0 L16,10 L0,20 Z"), StopShape = Geometry.Parse("M0,2 L16,2 L16,18 L0,18 Z");

    protected override Type StyleKeyOverride => typeof(Button);
    readonly Border _face, _lit, _flash;
    readonly Button _play;
    readonly Avalonia.Controls.Shapes.Path _sign = new() { Width = 11, Height = 13, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _hits = new() { Foreground = Ui.Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    readonly string _name;
    readonly bool _row;
    bool _chosen, _checks;
    bool? _runs;

    public string Id { get; }
    public CheckBox Check { get; }
    public CheckBox Active { get; }
    public event Action? PlayPressed;
    /// <summary>How many times it has flashed.</summary>
    internal int Flashes { get; private set; }

    public TriggerCard(string id, TriggerLook look, bool row)
    {
        // The flash goes over its edges.
        (Id, _name, _row, ClipToBounds) = (id, look.Name, row, false);
        (Padding, BorderThickness, CornerRadius) = (new(0), new(0), new(10));
        (HorizontalAlignment, HorizontalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Stretch);
        (VerticalAlignment, VerticalContentAlignment) = (VerticalAlignment.Stretch, VerticalAlignment.Stretch);
        MacroCard.Fill(this, Brushes.Transparent, Brushes.Transparent);
        AutomationProperties.SetName(this, look.Name);

        var title = new TextBlock { Text = look.Name, FontWeight = FontWeight.SemiBold, FontSize = row ? 14 : 15, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(title, look.Name);
        Check = new CheckBox { MinWidth = 0, MinHeight = 0, Padding = new(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(Check, $"Check {look.Name}");
        Check.IsCheckedChanged += (_, _) => Look();
        Active = new CheckBox { Content = new TextBlock { Text = "Active", FontSize = 12 }, IsChecked = look.Active, MinWidth = 0, MinHeight = 0, Padding = new(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(Active, $"{look.Name} is active");

        _play = new Button
        {
            Content = _sign, Width = 34, Height = 34, Padding = new(0), CornerRadius = new(17), VerticalAlignment = VerticalAlignment.Center, IsEnabled = look.CanPlay, Opacity = look.CanPlay ? 1 : 0.35,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        MacroCard.Fill(_play, FolderLooks.Tint(Heard), FolderLooks.Tint(Heard, 0.4));
        ToolTip.SetTip(_play, look.PlayTip);
        ToolTip.SetShowOnDisabled(_play, true);
        _play.Click += (_, e) => { e.Handled = true; PlayPressed?.Invoke(); };

        var does = new TextBlock { Text = look.Does, FontSize = 12, Foreground = look.Sort?.Tone ?? Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(does, look.Does);
        var action = new DockPanel { Children = { does } };
        if (look.Sort is { } sort)
        {
            var icon = new MacroEditor.Icon(sort.Shape, sort.Tone, 14) { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 5, 0) };
            DockPanel.SetDock(icon, Dock.Left);
            action.Children.Insert(0, icon);
        }
        Control? wave = look.Files.Count == 0 ? null : new ClipPicture(look.Files[0]) { Height = row ? 26 : 40 };
        if (wave != null && look.Files.Count > 1) ToolTip.SetTip(wave, $"{look.Files.Count} samples. This is the first one.");

        _lit = new Border { Background = Ui.Accent, CornerRadius = new(8.5) };
        _flash = new Border
        {
            BorderBrush = FolderLooks.Tone(Heard), BorderThickness = new(2), CornerRadius = new(10), Background = FolderLooks.Tint(Heard, 0.25), Opacity = 0, IsHitTestVisible = false,
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 16, Spread = 2, Color = Color.Parse("#B03CCB7F") })
        };
        var inside = new Border { Padding = row ? new(12, 7) : new(12, 10), Child = row ? Row() : Card(), Opacity = 1 };
        _face = new Border { Background = Ui.Panel, CornerRadius = new(10), BorderThickness = new(1.5), Child = new Panel { Children = { _lit, inside } } };
        Content = new Panel { Children = { _face, _flash } };
        void Dim() => title.Opacity = action.Opacity = Active.IsChecked == true ? 1 : 0.5;
        if (wave != null) Active.IsCheckedChanged += (_, _) => wave.Opacity = Active.IsChecked == true ? 1 : 0.4;
        if (wave != null) wave.Opacity = look.Active ? 1 : 0.4;
        Active.IsCheckedChanged += (_, _) => Dim();
        Dim();
        ShowHits(0);
        ShowRunning(false);
        Look();

        Control Card()
        {
            var top = Line("Auto,*,Auto", _play, title, Check);
            var all = new StackPanel { Spacing = 8, Children = { top } };
            if (wave != null) all.Children.Add(wave);
            all.Children.AddRange([action, Line("*,Auto", Active, _hits)]);
            return all;
        }

        Control Row()
        {
            var texts = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { title, action } };
            _hits.MinWidth = 46;
            _hits.TextAlignment = TextAlignment.Right;
            return wave == null ? Line("Auto,Auto,*,Auto,Auto", Check, _play, texts, Active, _hits) : Line("Auto,Auto,3*,2*,Auto,Auto", Check, _play, texts, wave, Active, _hits);
        }
    }

    static Grid Line(string sizes, params Control[] parts)
    {
        var g = new Grid { ColumnDefinitions = new(sizes), ColumnSpacing = 10 };
        foreach (var (i, c) in parts.Index())
        {
            Grid.SetColumn(c, i);
            g.Children.Add(c);
        }
        return g;
    }

    public bool Chosen { get => _chosen; set { _chosen = value; Look(); } }
    /// <summary>The boxes of all cards are in sight when one of them is checked. Otherwise only that under the mouse.</summary>
    public bool Checks { set { _checks = value; Look(); } }

    public void ShowHits(int n)
    {
        _hits.Text = n == 1 ? "1 hit" : $"{n} hits";
        ToolTip.SetTip(_hits, $"Heard {(n == 1 ? "once" : $"{n} times")} since this page was opened");
    }

    /// <summary>The macro that the button plays is running.</summary>
    public void ShowRunning(bool on)
    {
        if (_runs == on) return;
        _runs = on;
        (_sign.Data, _sign.Fill) = (on ? StopShape : StartShape, on ? BigButton.Red : FolderLooks.Tone(Heard));
        AutomationProperties.SetName(_play, on ? $"Stop {_name}" : $"Play {_name}");
    }

    public void Flash()
    {
        Flashes++;
        // First at once, and then it fades.
        _flash.Transitions = null;
        _flash.Opacity = 1;
        Dispatcher.UIThread.Post(() =>
        {
            _flash.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromSeconds(1.4) }];
            _flash.Opacity = 0;
        }, DispatcherPriority.Background);
    }

    void Look()
    {
        if (_face == null) return;
        bool picked = _chosen || Check.IsChecked == true;
        _face.BorderBrush = picked || IsPointerOver ? Ui.Accent : Ui.Line;
        _lit.Opacity = picked ? 0.2 : 0;
        if (!_row) Check.Opacity = _checks || Check.IsChecked == true || IsPointerOver || IsKeyboardFocusWithin ? 1 : 0;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty) Look();
    }
}

/// <summary>The wave of a recording, in small.</summary>
sealed class ClipPicture : Control
{
    const int Bars = 200;
    /// <summary>A recording never changes, because every new one has a name of its own.</summary>
    static readonly ConcurrentDictionary<string, float[]> Read = [];
    static readonly IBrush Color = FolderLooks.Tone("#8B7CF6");

    float[] _peaks = [];

    public ClipPicture(string file)
    {
        ClipToBounds = true;
        if (Read.TryGetValue(file, out var known)) _peaks = known;
        else
            Task.Run(() =>
            {
                try
                {
                    var x = Wav.Read(Path.Combine(Paths.Recordings, file), SoundFeatures.Rate);
                    float loudest = Math.Max(1e-6f, x.Length == 0 ? 0 : x.Max(Math.Abs));
                    Read[file] = [.. x.Chunk(Math.Max(1, (x.Length + Bars - 1) / Bars)).Select(c => c.Max(Math.Abs) / loudest)];
                }
                // Listening tells about a missing one.
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return; }
                Dispatcher.UIThread.Post(() =>
                {
                    _peaks = Read[file];
                    InvalidateVisual();
                });
            });
    }

    public override void Render(DrawingContext dc)
    {
        const double step = 4, wide = 2.4;
        double middle = Bounds.Height / 2;
        int n = Math.Max(1, (int)(Bounds.Width / step));
        for (int i = 0; i < n; i++)
        {
            int from = i * _peaks.Length / n, to = Math.Max(from + 1, (i + 1) * _peaks.Length / n);
            double half = 1;
            for (int k = from; k < to && k < _peaks.Length; k++) half = Math.Max(half, _peaks[k] * (middle - 1));
            dc.DrawRectangle(Color, null, new Rect(i * step, middle - half, wide, 2 * half), 1.2, 1.2);
        }
    }
}

/// <summary>A large wave of what is listened to. It moves while listening, and the names of what was heard move with it.</summary>
sealed class LiveWave : Control
{
    const double Step = 5, Wide = 3, Seconds = 10;
    static readonly IBrush Back = new SolidColorBrush(Color.Parse("#111316")).ToImmutable(), Green = new SolidColorBrush(Color.Parse("#3CCB7F")).ToImmutable(), Ink = Brushes.White;
    static readonly IPen Mark = new Pen(Green, 2).ToImmutable();

    readonly Listener _listener;
    readonly IBrush _bar, _rest;

    /// <param name="color">The color of the part.</param>
    public LiveWave(Listener listener, string color)
    {
        _listener = listener;
        var c = Color.Parse(color);
        (_bar, _rest) = (new SolidColorBrush(c).ToImmutable(), new SolidColorBrush(c, 0.35).ToImmutable());
        ClipToBounds = true;
        SightTimer.For(this, 33, () => { if (IsEffectivelyVisible && listener.State == ListenState.On) InvalidateVisual(); });
        listener.StateChanged += () => Dispatcher.UIThread.Post(InvalidateVisual);
    }

    static FormattedText Text(string s, IBrush color) => new(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 12, color);

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Back, null, new Rect(Bounds.Size), 8, 8);
        double middle = Bounds.Height / 2, most = middle - 8, width = Bounds.Width;
        bool on = _listener.State == ListenState.On;
        var now = on ? _listener.Trail.Get() : new(0, [], []);
        // Every bar keeps the same points as it moves, or it would flicker.
        int each = Math.Max(1, (int)Math.Round(Seconds * SoundTrail.PerSecond * Step / Math.Max(Step, width)));
        long newest = now.Count / each;
        double late = (double)(now.Count % each) / each * Step;
        double X(long bar) => width - late - (newest - bar) * Step;
        for (long bar = newest; X(bar) > -Step; bar--)
        {
            float peak = 0;
            for (long at = bar * each; at < (bar + 1) * each; at++)
                if (at - (now.Count - now.Peaks.Length) is >= 0 and var i && i < now.Peaks.Length) peak = Math.Max(peak, now.Peaks[i]);
            // Quiet sounds can be seen too.
            double half = Math.Max(1.5, Math.Sqrt(Math.Min(1, peak)) * most);
            dc.DrawRectangle(half > 1.5 ? _bar : _rest, null, new Rect(X(bar), middle - half, Wide, 2 * half), 1.5, 1.5);
        }
        if (!on)
        {
            if (_listener.State != ListenState.Off) return;
            var hint = Text("The sound moves here while listening", Ui.DarkMuted);
            var at = new Point((width - hint.Width) / 2, middle - hint.Height / 2);
            dc.DrawRectangle(Back, null, new Rect(at.X - 10, at.Y - 2, hint.Width + 20, hint.Height + 4));
            dc.DrawText(hint, at);
            return;
        }
        double free = double.PositiveInfinity;
        // The newest name is always whole, and an older one shows when it has room.
        foreach (var (at, name) in now.Marks.Reverse())
        {
            double x = width - (double)(now.Count - at) / each * Step;
            dc.DrawLine(Mark, new(x, 4), new(x, Bounds.Height - 4));
            var text = Text(name.Length > 24 ? name[..23] + "…" : name, Ink);
            double left = Math.Min(x + 5, width - text.Width - 8);
            if (left + text.Width + 8 > free) continue;
            free = left;
            dc.DrawRectangle(Back, Mark, new Rect(left - 1, 5, text.Width + 10, text.Height + 4), 5, 5);
            dc.DrawText(text, new(left + 4, 7));
        }
    }
}
