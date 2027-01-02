using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Light shows are drawn here image by image. It covers the pads of the Launchpad's page while it is open.</summary>
sealed class ShowEditor : UserControl
{
    const int MostUndo = 100;
    static readonly string[] Swatches = ["#EF4444", "#F97316", "#EAB308", "#22C55E", "#06B6D4", "#2563EB", "#8B5CF6", "#EC4899", "#FFFFFF"];

    readonly AppModel _model;
    readonly LaunchpadSession _session;
    readonly Border _top = new(), _side = new();
    readonly WrapPanel _strip = new() { ItemSpacing = 8, LineSpacing = 8 };
    readonly Button _play = new() { Content = "Play", MinWidth = 60, HorizontalContentAlignment = HorizontalAlignment.Center };
    readonly Dictionary<string, List<PadShow>> _undo = [];
    string? _id;
    int _at;
    string _color = Swatches[0];
    bool _erase;

    /// <summary>The image that is drawn on.</summary>
    public LaunchpadView View { get; } = new() { MinHeight = 300 };

    public ShowEditor(AppModel model, LaunchpadSession session, Action close)
    {
        (_model, _session) = (model, session);
        DragDrop.SetAllowDrop(View, false);
        View.FaceOf = FaceOf;
        View.Painted = Paint;
        _play.Click += (_, _) => TurnPlaying(!Playing);
        ToolTip.SetTip(_play, "Plays the light show here and on the Launchpad, over and over (Space)");
        var bar = new DockPanel();
        var back = Ui.Button("← Back", close);
        back.Margin = new(0, 0, 12, 0);
        bar.Children.AddRange([back, _top]);
        var strip = Ui.Card(new ScrollViewer { Content = _strip, MaxHeight = 190 });
        _side.Width = 330;
        var grid = new Grid { RowDefinitions = new("Auto,*,Auto"), ColumnDefinitions = new("*,Auto"), RowSpacing = 12, ColumnSpacing = 14, Children = { bar, View, _side, strip } };
        Grid.SetColumnSpan(bar, 2);
        Grid.SetRow(View, 1);
        Grid.SetRow(_side, 1);
        Grid.SetColumn(_side, 1);
        Grid.SetRow(strip, 2);
        Grid.SetColumnSpan(strip, 2);
        Content = grid;
        SightTimer.For(this, 1000 / PadLights.FramesPerSecond, () => { if (Playing) { View.Update(); MarkPlaying(); } });
        DetachedFromVisualTree += (_, _) => TurnPlaying(false);
    }

    PadShow? Show => _model.Config.FindShow(_id);
    Dictionary<string, string>? Image => Show is { } s ? s.Frames[Math.Clamp(_at, 0, s.Frames.Count - 1)] : null;
    bool Playing { get; set; }
    long _since;
    int Now => Playing && Show is { } s ? s.FrameAt(Environment.TickCount64 - _since, 0) ?? 0 : _at;

    public void Open()
    {
        if (Show == null) (_id, _at) = (_model.Config.PadShows.FirstOrDefault()?.Id, 0);
        ShowAll();
    }

    public void Close() => TurnPlaying(false);

    void TurnPlaying(bool on)
    {
        on &= Show != null;
        bool was = Playing || _since != 0;
        Playing = on;
        _play.Content = on ? "Stop" : "Play";
        if (on)
        {
            _since = Environment.TickCount64;
            _session.PlayShow(Show!, 0);
        }
        else if (was)
        {
            _since = 0;
            _session.StopShow(_id);
        }
        View.Update();
        MarkPlaying();
    }

    PadFace FaceOf(int x, int y)
    {
        if (Show is not { } s) return default;
        bool lit = s.Frames[Math.Clamp(Now, 0, s.Frames.Count - 1)].TryGetValue($"{x},{y}", out var hex) && Rgb.TryParse(hex, out _);
        return new("", lit && Rgb.TryParse(hex!, out var c) ? c : Rgb.Black, lit, true);
    }

    // --- drawing -----------------------------------------------------------------------

    void Paint(int x, int y, bool first)
    {
        if (Show == null) return;
        if (Playing) TurnPlaying(false);
        if (first) Remember();
        string key = $"{x},{y}";
        if (_erase || View.Erasing) Image!.Remove(key);
        else Image![key] = _color;
        Changed();
    }

    /// <summary>One whole line of drawing, or one press of a button, is one thing to undo.</summary>
    void Remember()
    {
        if (Show is not { } s) return;
        if (!_undo.TryGetValue(s.Id, out var old)) _undo[s.Id] = old = [];
        old.Add(s.Copy());
        if (old.Count > MostUndo) old.RemoveAt(0);
    }

    void Changed()
    {
        _model.Touch();
        View.Update();
        if (_strip.Children.ElementAtOrDefault(_at) is Button { Content: StackPanel { Children: [ShowThumb thumb, ..] } }) thumb.Image = Image!;
        ShowUndo();
    }

    void Change(Action<PadShow> change)
    {
        if (Show is not { } s) return;
        if (Playing) TurnPlaying(false);
        Remember();
        change(s);
        _at = Math.Clamp(_at, 0, s.Frames.Count - 1);
        _model.Touch();
        View.Update();
        ShowStrip();
        ShowUndo();
    }

    void Undo()
    {
        if (Show is not { } s || !_undo.TryGetValue(s.Id, out var old) || old.Count == 0) return;
        if (Playing) TurnPlaying(false);
        var back = old[^1];
        old.RemoveAt(old.Count - 1);
        (s.Frames, s.FrameMs, s.Over) = (back.Frames, back.FrameMs, back.Over);
        _at = Math.Clamp(_at, 0, s.Frames.Count - 1);
        _model.Touch();
        ShowAll();
    }

    /// <summary>Moves the whole image. What goes over the edge is gone.</summary>
    void Move(int dx, int dy) => Change(s => s.Frames[_at] = Moved(s.Frames[_at], dx, dy));

    static Dictionary<string, string> Moved(Dictionary<string, string> image, int dx, int dy) =>
        image.Select(p => (At: PadPlace.ParseKey(p.Key)!.Value, p.Value)).Select(p => (X: p.At.Item1 + dx, Y: p.At.Item2 + dy, p.Value))
            .Where(p => PadPlace.Exists(p.X, p.Y)).ToDictionary(p => $"{p.X},{p.Y}", p => p.Value);

    void Add(bool copy)
    {
        if (Show is not { Frames.Count: < PadShow.MostFrames }) return;
        Change(s => s.Frames.Insert(++_at, copy ? new(s.Frames[_at - 1]) : []));
    }

    // --- the window --------------------------------------------------------------------

    Button? _undoButton;
    void ShowUndo()
    {
        if (_undoButton != null) _undoButton.IsEnabled = _id != null && _undo.TryGetValue(_id, out var old) && old.Count > 0;
    }

    void ShowAll()
    {
        var config = _model.Config;
        var show = Show;
        var make = Ui.Button("+ New", () =>
        {
            TurnPlaying(false);
            (_id, _at) = (config.AddShow().Id, 0);
            _model.Touch();
            ShowAll();
        });
        View.IsVisible = show != null;
        if (show == null)
        {
            _top.Child = Ui.Row(Ui.Heading("Light shows"), make);
            _side.Child = Ui.Card(Ui.Hint("A light show is a small film on the pads. Press + New, draw the first image by clicking pads, and add more images after it. A pad or a macro then plays it."));
            _strip.Children.Clear();
            return;
        }
        var choice = Ui.Choice(config.PadShows.Select(s => (s.Name, s.Id)), show.Id, id =>
        {
            TurnPlaying(false);
            (_id, _at) = (id, 0);
            ShowAll();
        });
        Button rename = null!, delete = null!;
        rename = Ui.Button("Rename", () => Ui.AskName(rename, show.Name, n => { show.Name = n; _model.Touch(); ShowAll(); }));
        var copy = Ui.Button("Duplicate", () =>
        {
            TurnPlaying(false);
            var c = show.Copy();
            c.Id = config.AddShow().Id;
            config.PadShows[^1] = c;
            for (int i = 2; config.PadShows.Any(s => s != c && s.Name == c.Name); i++) c.Name = $"{show.Name} {i}";
            (_id, _at) = (c.Id, 0);
            _model.Touch();
            ShowAll();
        });
        delete = Ui.Button("Delete", () => Ui.Confirm(delete, $"Delete the light show \"{show.Name}\"? It can't be brought back, and pads and macros that play it then do nothing.", "Delete light show", () =>
        {
            TurnPlaying(false);
            config.PadShows.Remove(show);
            _undo.Remove(show.Id);
            _id = null;
            _model.Touch();
            Open();
        }));
        // It stays the same button, so it is taken out of the old row first.
        (_play.Parent as Panel)?.Children.Remove(_play);
        _top.Child = Ui.Row(Ui.Heading("Light shows"), choice, make, rename, copy, delete, new Border { Width = 12 }, _play);

        var other = Ui.PickColor(_color, v => (_color, _erase) = (v, false));
        var swatches = Ui.Wrap([.. Swatches.Select(hex => Swatch(hex)), other]);
        ToolTip.SetTip(other, "Any other color");
        var erase = new ToggleButton { Content = "Eraser", IsChecked = _erase };
        erase.Click += (_, _) => { _erase = erase.IsChecked == true; ShowAll(); };
        _undoButton = ClipTools.Tool("Undo", ClipTools.Undo, "Ctrl+Z", Undo);
        ShowUndo();
        var over = new CheckBox { Content = "Dark pads keep their own light", IsChecked = show.Over };
        over.IsCheckedChanged += (_, _) => Change(s => s.Over = over.IsChecked == true);
        bool timed = false;
        _side.Child = Ui.Card(new ScrollViewer { Content = new StackPanel { Margin = new(0, 0, 14, 0), Spacing = 14, Children =
        {
            Ui.Field("Color", swatches),
            Ui.Row(erase, Ui.Button("Fill", () => Change(s => { foreach (var (x, y) in PadPlace.All) s.Frames[_at][$"{x},{y}"] = _color; }), "Every pad gets the color"),
                Ui.Button("Empty", () => Change(s => s.Frames[_at].Clear()), "Every pad of this image goes dark"), _undoButton),
            Ui.Field("Move the image", Ui.Row(Ui.Button("←", () => Move(-1, 0)), Ui.Button("→", () => Move(1, 0)), Ui.Button("↑", () => Move(0, -1)), Ui.Button("↓", () => Move(0, 1)))),
            Ui.Row(Ui.Number(show.FrameMs, PadShow.LeastMs, PadShow.MostMs, 50, v =>
            {
                if (v == show.FrameMs) return;
                if (!timed) Remember();
                timed = true;
                show.FrameMs = v;
                _model.Touch();
                if (Playing) TurnPlaying(true);
                ShowUndo();
            }), Ui.Hint("ms for one image")),
            over,
            Ui.Hint("Click a pad or draw over many. The right mouse button erases. To play the show, click a pad on the page and choose Light show, or add the step Play a light show on the Launchpad to a macro.")
        } } });
        ShowStrip();
        View.Update();
    }

    Button Swatch(string hex)
    {
        var b = new Button
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.Parse(hex)),
            BorderBrush = !_erase && _color.Equals(hex, StringComparison.OrdinalIgnoreCase) ? Ui.Ink : Brushes.Transparent, BorderThickness = new Thickness(2)
        };
        Avalonia.Automation.AutomationProperties.SetName(b, hex);
        b.Click += (_, _) => { (_color, _erase) = (hex, false); ShowAll(); };
        return b;
    }

    void ShowStrip()
    {
        _strip.Children.Clear();
        if (Show is not { } s) return;
        foreach (var (i, image) in s.Frames.Index())
        {
            var b = new Button
            {
                Padding = new(6), BorderThickness = new(2), Background = Ui.Line,
                Content = new StackPanel { Spacing = 3, Children = { new ShowThumb { Image = image }, new TextBlock { Text = $"{i + 1}", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center } } }
            };
            b.Click += (_, _) =>
            {
                TurnPlaying(false);
                _at = i;
                MarkPlaying();
                View.Update();
            };
            _strip.Children.Add(b);
        }
        bool full = s.Frames.Count >= PadShow.MostFrames;
        var next = Ui.Button("+ Image", () => Add(true), "Adds an image after this one. It starts as a copy, so only what moves needs to be drawn.");
        var empty = Ui.Button("+ Empty", () => Add(false), "Adds a dark image after this one");
        (next.IsEnabled, empty.IsEnabled) = (!full, !full);
        void Swap(int by) => Change(x =>
        {
            int to = _at + by;
            if (to < 0 || to >= x.Frames.Count) return;
            (x.Frames[_at], x.Frames[to]) = (x.Frames[to], x.Frames[_at]);
            _at = to;
        });
        var remove = ClipTools.Tool("Delete image", ClipTools.Delete, "Delete", () => Change(x => { if (x.Frames.Count > 1) x.Frames.RemoveAt(_at); else x.Frames[0].Clear(); }));
        _strip.Children.Add(new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Children =
        {
            Ui.Row(next, empty), Ui.Row(Ui.Button("←", () => Swap(-1), "Moves this image earlier"), Ui.Button("→", () => Swap(1), "Moves this image later"), remove)
        } });
        MarkPlaying();
    }

    /// <summary>The image that is shown has an edge in the strip.</summary>
    void MarkPlaying()
    {
        int now = Now;
        foreach (var (i, c) in _strip.Children.Index())
            if (c is Button b) b.BorderBrush = i == now ? Ui.Accent : Brushes.Transparent;
    }

    public void OnKey(KeyEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox || Show is not { } s) return;
        switch (e.Key)
        {
            case Key.Space: TurnPlaying(!Playing); break;
            case Key.Z when e.KeyModifiers == KeyModifiers.Control: Undo(); break;
            case Key.Left when !Playing && _at > 0: _at--; break;
            case Key.Right when !Playing && _at < s.Frames.Count - 1: _at++; break;
            default: return;
        }
        MarkPlaying();
        View.Update();
        e.Handled = true;
    }
}

/// <summary>A small picture of one image of a light show.</summary>
sealed class ShowThumb : Control
{
    static readonly IBrush Dark = new SolidColorBrush(Color.Parse("#22262C")).ToImmutable();

    public required Dictionary<string, string> Image { get; set { field = value; InvalidateVisual(); } }

    public ShowThumb() => (Width, Height) = (63, 63);

    public override void Render(DrawingContext dc)
    {
        double cell = Bounds.Width / PadPlace.Size;
        foreach (var (x, y) in PadPlace.All)
        {
            var brush = Image.TryGetValue($"{x},{y}", out var hex) && Color.TryParse(hex, out var c) ? new SolidColorBrush(c) : Dark;
            dc.DrawRectangle(brush, null, new Rect(x * cell, y * cell, cell, cell).Deflate(0.6), 1.5, 1.5);
        }
    }
}
