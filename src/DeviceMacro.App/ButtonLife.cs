using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>What a button does, in a few kinds that each have a color and a small picture.</summary>
public enum ButtonSort { Macro, Sound, Key, Other, Disabled }

/// <summary>How one kind of button looks. The brushes with the word dark are for the pictures of devices, which are dark in every theme.</summary>
sealed class SortLook
{
    public string Name { get; }
    public Geometry Shape { get; }
    public Color Color { get; }
    /// <summary>For texts and lines in windows. Follows the theme.</summary>
    public IBrush Tone { get; }
    public IBrush Tint { get; }
    public IBrush DarkInk { get; }
    public IPen DarkEdge { get; }
    /// <summary>For a picture that follows the theme.</summary>
    public IBrush PictureInk { get; }
    public IPen DarkLine { get; }
    readonly IPen PictureLine;

    SortLook(string name, string color, string shape)
    {
        (Name, Color, Shape, Tone) = (name, Color.Parse(color), Geometry.Parse(shape), Themes.Tone(color));
        Tint = new SolidColorBrush(Color, 0.2).ToImmutable();
        static byte Lift(byte v) => (byte)(v + (255 - v) * 0.35);
        DarkInk = new SolidColorBrush(Color.FromRgb(Lift(Color.R), Lift(Color.G), Lift(Color.B))).ToImmutable();
        DarkEdge = new Pen(new SolidColorBrush(Color), 2).ToImmutable();
        DarkLine = new Pen(DarkInk, 2.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round).ToImmutable();
        string lifted = Color.FromRgb(Lift(Color.R), Lift(Color.G), Lift(Color.B)).ToString(), dark = PictureTone.Legend(Color, true).ToString();
        PictureInk = Themes.Brush(t => t.Light ? dark : lifted);
        PictureLine = new Pen(PictureInk, 2.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    }

    const string Play = "M7.5,5 L18.5,12 L7.5,19 Z";
    static readonly SortLook[] All =
    [
        new("Macro", "#9B5CF0", Play),
        new("Sound", "#F2933A", "M4,9.5 h3.5 l5,-4.5 v14 l-5,-4.5 h-3.5 Z M16,9 q2.5,3 0,6 M18.5,6.5 q5,5.5 0,11"),
        new("Key or shortcut", "#3D9BE9", "M3,6 h18 v12 h-18 Z M7,10 h.1 M12,10 h.1 M17,10 h.1 M8,14.5 h8"),
        new("Other action", "#2EC4D6", "M13,3 l-8,11 h6 l-1,7 l8,-11 h-6 Z"),
        new("Disabled", "#8D96A1", "M12,4 a8,8 0 1 0 .01,0 Z M6.5,6.5 l11,11")
    ];
    /// <summary>A button whose macro plays now, whatever kind it is.</summary>
    public static readonly SortLook Playing = new("Playing now", "#3CCB7F", Play);

    public static SortLook Of(ButtonSort sort) => All[(int)sort];

    /// <summary>Null when nothing is set, also when the macro has been deleted.</summary>
    public static ButtonSort? SortOf(Config config, ButtonAction? a)
    {
        static bool Sounds(StepKind k) => k is StepKind.Sound or StepKind.StopSounds or StepKind.PlayClip or StepKind.SaveLast or StepKind.Record or StepKind.AppVolume or StepKind.Media;
        return a?.Kind switch
        {
            ActionKind.Default when a.Ways is { } ways => ways.Values.Select(w => SortOf(config, w)).FirstOrDefault(s => s != null),
            null or ActionKind.Default => null,
            ActionKind.Disabled => ButtonSort.Disabled,
            ActionKind.Macro => config.FindMacro(a.MacroId) is not { } m ? null : m.AllSteps.Any() && m.AllSteps.All(s => s.Kind == StepKind.Sound) ? ButtonSort.Sound : ButtonSort.Macro,
            ActionKind.Media => ButtonSort.Sound,
            ActionKind.Key or ActionKind.Shortcut or ActionKind.Click => ButtonSort.Key,
            ActionKind.Step when a.Step is { } s && Sounds(s.Kind) => ButtonSort.Sound,
            _ => ButtonSort.Other
        };
    }

    /// <summary>The second line about a button, such as "3 steps · 2sec".</summary>
    public static string Detail(Config config, ButtonAction a) => a.Ways is not { } ways ? DetailOf(config, a)
        : a.Kind == ActionKind.Default ? "Plain press as usual" : $"{DetailOf(config, a)} · +{ways.Count} {(ways.Count == 1 ? "way" : "ways")}";

    static string DetailOf(Config config, ButtonAction a) => a.Kind switch
    {
        ActionKind.Macro when config.FindMacro(a.MacroId) is { } m => m.AllSteps.Count() is > 0 and var n ? AppModel.Count(n, "step") + ($"{MacroTime.Of(m, id => config.FindMacro(id))}" is not "0ms" and var time ? $" · {time}" : "") : "No steps yet",
        ActionKind.Disabled => "Does nothing",
        ActionKind.Shortcut => MacroText.Keys(a.Shortcut),
        ActionKind.Key => "Key",
        ActionKind.Click => "Mouse button",
        ActionKind.Media => "Media button",
        ActionKind.Axis => "Game controller",
        ActionKind.Midi => "MIDI",
        ActionKind.Page => "Page",
        ActionKind.Layer => "While held",
        ActionKind.Step => a.Step?.Kind switch { StepKind.Obs => "OBS", StepKind.Discord => "Discord", StepKind.Record or StepKind.PlayClip or StepKind.SaveLast => "ClipMacro", StepKind.RecordScreen => "VideoMacro", StepKind.AppVolume => "Volume", _ => "Action" },
        _ => "Shown on the key"
    };

    /// <summary>A soft light around a button in a picture.</summary>
    public static void Glow(DrawingContext dc, Rect area, double corner, Color color, double strength)
    {
        if (strength > 0) dc.DrawRectangle(Brushes.Transparent, null, area, corner, corner, new BoxShadows(new BoxShadow { Blur = 16, Spread = 2, Color = Color.FromArgb((byte)(strength * 220), color.R, color.G, color.B) }));
    }

    /// <summary>Draws the small picture in a square around a point.</summary>
    /// <param name="onPicture">On a picture that follows the theme, and not on a dark one.</param>
    public void DrawShape(DrawingContext dc, Point middle, double size, bool onPicture = false)
    {
        using var _ = dc.PushTransform(Matrix.CreateScale(size / 24, size / 24) * Matrix.CreateTranslation(middle.X - size / 2, middle.Y - size / 2));
        dc.DrawGeometry(null, onPicture ? PictureLine : DarkLine, Shape);
    }

    static readonly IBrush Badge = new SolidColorBrush(Color.Parse("#16181B")).ToImmutable();
    /// <summary>A round sign in the corner of a pad or key that has a look of its own.</summary>
    public void DrawBadge(DrawingContext dc, Rect area)
    {
        double size = Math.Clamp(area.Width * 0.3, 12, 24);
        var middle = area.BottomRight - new Point(size * 0.62, size * 0.62);
        dc.DrawEllipse(Badge, DarkEdge, middle, size / 2, size / 2);
        DrawShape(dc, middle, size * 0.66);
    }
}

/// <summary>What the pictures of one device show of its buttons as they are now: what each does, which was just pressed and whose macro plays.</summary>
public sealed class ButtonLife
{
    const int FlashMs = 450;
    public static readonly Color Green = Color.Parse("#3CCB7F");

    readonly AppModel _model;
    readonly Dictionary<string, ButtonSort?> _sorts = [];
    readonly Dictionary<string, long> _pressed = [];
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    HashSet<string> _runs = [];

    public string Device { get; }
    /// <summary>Something looks different now.</summary>
    public event Action? Changed;

    public ButtonLife(AppModel model, string device)
    {
        (_model, Device) = (model, device);
        model.Changed += Forget;
        model.Reloaded += Forget;
        model.MacrosRunningChanged += () => Dispatcher.UIThread.Post(LookAtMacros);
        _timer.Tick += (_, _) =>
        {
            long now = Environment.TickCount64;
            foreach (string id in _pressed.Where(p => now - p.Value >= FlashMs).Select(p => p.Key).ToList()) _pressed.Remove(id);
            _timer.IsEnabled = _pressed.Count > 0;
            Changed?.Invoke();
        };
    }

    void Forget()
    {
        _sorts.Clear();
        Changed?.Invoke();
    }

    void LookAtMacros()
    {
        string start = MacroPlayer.Slot(Device, "");
        var now = _model.Running.Where(r => r.Slot.StartsWith(start)).Select(r => MacroPlayer.PlainSlot(r.Slot)[start.Length..]).ToHashSet();
        if (now.SetEquals(_runs)) return;
        _runs = now;
        Changed?.Invoke();
    }

    public ButtonAction? ActionOf(string id) => _model.ProfileOf(Device).ActionOf(Device, id);
    /// <summary>Null when nothing is set.</summary>
    public ButtonSort? SortOf(string id) => _sorts.TryGetValue(id, out var sort) ? sort : _sorts[id] = SortLook.SortOf(_model.Config, ActionOf(id));
    public bool Runs(string id) => _runs.Contains(id);
    public RunningMacro? RunOf(string id) => _model.Running.FirstOrDefault(r => MacroPlayer.PlainSlot(r.Slot) == MacroPlayer.Slot(Device, id));
    internal SortLook? LookOf(string id) => Runs(id) ? SortLook.Playing : SortOf(id) is { } s ? SortLook.Of(s) : null;

    /// <summary>From 1, right after the real button was pressed, down to 0.</summary>
    public double Flash(string id) => _pressed.TryGetValue(id, out long at) ? Math.Clamp(1 - (Environment.TickCount64 - at) / (double)FlashMs, 0, 1) : 0;

    /// <summary>The real button was pressed. Can be called from any thread.</summary>
    public void Press(string id) => Dispatcher.UIThread.Post(() =>
    {
        _pressed[id] = Environment.TickCount64;
        _timer.Start();
        Changed?.Invoke();
    });
}

/// <summary>A picture that shows what its buttons do and how they live.</summary>
public interface ILivePicture
{
    ButtonLife? Life { get; set; }
    /// <summary>The mouse came over a button, or left them all. The id is the one in the settings.</summary>
    event Action<string?, Rect>? Hovered;
}

/// <summary>A small card beside the button under the mouse: what it does, the first steps of its macro, and Play.</summary>
sealed class HoverCard
{
    const int MostSteps = 4;
    static readonly TimeSpan Wait = TimeSpan.FromMilliseconds(350), Linger = TimeSpan.FromMilliseconds(300);

    readonly AppModel _model;
    readonly ButtonLife _life;
    readonly Control _picture;
    readonly Func<string, string> _name;
    readonly CardPlayer _player;
    readonly DispatcherTimer _timer = new();
    readonly Popup _popup;
    string? _over, _shown;
    Rect _place;

    /// <param name="name">What a button is called, such as "G2".</param>
    /// <param name="ready">False while something else than the picture is being used, such as the menu of a button.</param>
    public HoverCard(AppModel model, ButtonLife life, Control picture, Func<string, string> name, Func<bool> ready)
    {
        (_model, _life, _picture, _name, _player) = (model, life, picture, name, new(model));
        _popup = new Popup { PlacementTarget = picture, Placement = PlacementMode.AnchorAndGravity, PlacementAnchor = PopupAnchor.BottomRight, PlacementGravity = PopupGravity.BottomRight, IsLightDismissEnabled = false };
        ((ISetLogicalParent)_popup).SetParent(picture);
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            if (_over is { } id && ready() && TopLevel.GetTopLevel(picture) is Window { IsActive: true }) Show(id);
            else Hide();
        };
        ((ILivePicture)picture).Hovered += Over;
        picture.PointerPressed += (_, _) => Hide();
        picture.DetachedFromVisualTree += (_, _) => Hide();
        life.Changed += () => { if (_shown is { } id) Fill(id); };
        model.Recorder.StateChanged += () => { _player.Look(); if (_shown is { } id) Fill(id); };
    }

    internal string? Shown => _shown;
    internal Control? Content => _popup.Child;

    void Over(string? id, Rect place)
    {
        if (id != null && _life.SortOf(id) == null) id = null;
        if (id == _over) return;
        (_over, _place) = (id, place);
        if (id != null && id == _shown) _timer.Stop();
        else if (id != null || _shown != null) Start(id == null ? Linger : Wait);
        else _timer.Stop();
    }

    void Start(TimeSpan time)
    {
        _timer.Stop();
        _timer.Interval = time;
        _timer.Start();
    }

    public void Hide()
    {
        _timer.Stop();
        (_over, _shown, _popup.IsOpen) = (null, null, false);
    }

    void Show(string id)
    {
        _popup.IsOpen = false;
        _shown = id;
        Fill(id);
        if (_shown == null) return;
        _popup.PlacementRect = _place.Inflate(2);
        _popup.IsOpen = true;
    }

    void Fill(string id)
    {
        if (_life.ActionOf(id) is not { } a || _life.LookOf(id) is not { } look)
        {
            Hide();
            return;
        }
        var macro = a.Kind == ActionKind.Macro ? _model.Config.FindMacro(a.MacroId) : null;
        bool runs = macro != null && _player.Runs(macro);
        Control sign = new MacroEditor.Icon(look.Shape, look.Tone, 20) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (macro != null)
        {
            var play = new Button
            {
                Width = 36, Height = 36, CornerRadius = new(18), Padding = new(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Background = SortLook.Playing.Tint, IsEnabled = macro.AllSteps.Any(),
                Content = new MacroEditor.Icon(runs ? Square : SortLook.Playing.Shape, SortLook.Playing.Tone, 20)
            };
            AutomationProperties.SetName(play, runs ? $"Stop {macro.Name}" : $"Play {macro.Name}");
            ToolTip.SetTip(play, runs ? "Stop" : "Play once. The window goes out of the way.");
            play.Click += (_, _) =>
            {
                var w = TopLevel.GetTopLevel(_picture) as Window;
                Hide();
                _player.Toggle(macro, w);
            };
            sign = play;
        }
        else sign = new Border { Width = 36, Height = 36, CornerRadius = new(18), Background = look.Tint, Child = sign };
        string title = MacroText.Describe(_model.Config, _life.Device, id, ""), sort = _life.SortOf(id) is { } s ? SortLook.Of(s).Name : "";
        var head = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = runs ? $"Playing · {_name(id)}" : $"{sort} · {_name(id)}", Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis }
            }
        };
        Grid.SetColumn(head, 1);
        var rows = new StackPanel { Spacing = 5, Children = { new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 10, Margin = new(0, 0, 0, 4), Children = { sign, head } } } };
        void Line(string text, IBrush color) => rows.Children.Add(new TextBlock { Text = text, FontSize = 13, Foreground = color, TextTrimming = TextTrimming.CharacterEllipsis });
        if (macro != null)
        {
            foreach (var (i, step) in macro.AllSteps.Take(MostSteps).Index()) Line($"{i + 1}. {MacroText.Describe(step)}", Ui.Ink);
            if (macro.AllSteps.Count() is > MostSteps and var all) Line($"and {all - MostSteps} more", Ui.Muted);
            else if (!macro.AllSteps.Any()) Line("No steps yet", Ui.Muted);
        }
        foreach (var (way, does) in a.Kind == ActionKind.Default ? [] : a.Ways ?? []) Line($"{MacroText.Way(way)}: {MacroText.Describe(_model.Config, does, "")}", Ui.Ink);
        Line("Click the button to change it", Ui.Accent);
        var card = new Border { Width = 260, Background = Ui.Panel, BorderBrush = Ui.Edge, BorderThickness = new(1), CornerRadius = new(10), Padding = new(14, 12), Child = rows };
        // The mouse can come here to press Play.
        card.PointerEntered += (_, _) => _timer.Stop();
        card.PointerExited += (_, _) => { _over = null; Start(Linger); };
        _popup.Child = card;
    }

    static readonly Geometry Square = Geometry.Parse("M7,7 h10 v10 h-10 Z");
}

/// <summary>What a button is called in the list under the picture.</summary>
/// <param name="Short">Fits on the picture of a key, such as "G1". Null for a button with a long name only.</param>
/// <param name="Order">The place in the list.</param>
public sealed record ButtonLabel(string Name, string? Short, int Order)
{
    /// <summary>After all G-keys, and in the order they have on the keyboard.</summary>
    static readonly Dictionary<string, int> Keys = KeyMap.ForLayout(true).Select((k, i) => (k.Id, i)).ToDictionary(k => k.Id, k => 1000 + k.i);

    /// <summary>G1, M2 and the like, which are short as they are.</summary>
    static string? ShortOf(string id) => id.Length is 2 or 3 && char.IsAsciiLetterUpper(id[0]) && id[1..].All(char.IsAsciiDigit) ? id : null;

    public static ButtonLabel OfKey(string id) => !KeyMap.IsKey(id) ? new($"{id} key", ShortOf(id), id[^1] - '0')
        : new(OrdinaryKeys.Button(id).Name, KeyMap.ForLayout(true).Concat(KeyMap.ForLayout(false)).FirstOrDefault(k => k.Id == id) is { } k ? KeyLabels.OnKey(k) : null, Keys.GetValueOrDefault(id, 2000));

    /// <summary>Null when the button is not among these.</summary>
    public static ButtonLabel? In(IEnumerable<DeviceButton> buttons, string id) =>
        buttons.Index().FirstOrDefault(b => b.Item.Id == id) is { Item: { } button, Index: var i } ? new(button.Name, ShortOf(id), i) : null;
}

/// <summary>Every button that has something set, under the picture of the device. A click chooses it in the picture.</summary>
sealed class SetList : Border
{
    readonly AppModel _model;
    readonly ButtonLife _life;
    readonly Func<string, ButtonLabel?> _label;
    readonly Action<string> _pick;
    readonly string _unit;
    readonly CardGrid _cards;
    readonly TextBlock _count = new() { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center }, _none;
    readonly StackPanel _legend = new() { Orientation = Orientation.Horizontal, Spacing = 14, VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly List<(string Id, TextBlock Detail, string Usual)> _lines = [];
    (string Id, string Title, string Detail, ButtonLabel Label, ButtonSort Sort, bool Runs)[]? _shown;
    bool _here;

    /// <param name="where">Such as "this keyboard".</param>
    /// <param name="unit">One button, such as "key".</param>
    /// <param name="label">Null for a button that is not in the picture now.</param>
    /// <param name="legend">Tells what the colors mean. False where there is no room.</param>
    public SetList(AppModel model, ButtonLife life, string where, string unit, Func<string, ButtonLabel?> label, Action<string> pick, bool legend = true)
    {
        (_model, _life, _label, _pick, _unit, _cards) = (model, life, label, pick, unit, new(legend ? 210 : 150));
        (Background, CornerRadius, Padding, BorderBrush, BorderThickness) = (Ui.Panel, new(12), new(16, 12), Ui.Line, new(1));
        _none = Ui.Hint($"Nothing is set yet. Click a {unit} in the picture to choose what it does.");
        _legend.IsVisible = legend;
        DockPanel.SetDock(_legend, Dock.Right);
        var head = new DockPanel { LastChildFill = false, Margin = new(0, 0, 0, 10), Children = { _legend, Ui.Row(Ui.Heading($"Set on {where}"), _count) } };
        DockPanel.SetDock(head, Dock.Top);
        Child = new DockPanel { Children = { head, new ScrollViewer { Content = new Panel { Children = { _none, _cards } } } } };
        life.Changed += Load;
        model.LayoutChanged += Load;
        _timer.Tick += (_, _) => ShowTimes();
        AttachedToVisualTree += (_, _) => { _here = true; Load(); };
        DetachedFromVisualTree += (_, _) => { _here = false; _timer.Stop(); };
    }

    /// <summary>Another page or model is in the picture.</summary>
    public void Load()
    {
        if (!_here) return;
        var buttons = _model.ProfileOf(_life.Device).ButtonsOf(_life.Device);
        (string Id, string, string, ButtonLabel Label, ButtonSort, bool)[] now =
            [.. from b in buttons where _life.SortOf(b.Key) != null let label = _label(b.Key) where label != null orderby label.Order
                let title = MacroText.Describe(_model.Config, _life.Device, b.Key, "") let detail = SortLook.Detail(_model.Config, b.Value)
                // Some shortcuts have a name, and the others are their keys.
                select (b.Key, title, detail == title ? "Shortcut" : detail, label, _life.SortOf(b.Key)!.Value, _life.Runs(b.Key))];
        // A card that is the same stays, so that a click on it is not lost.
        if (_shown != null && now.SequenceEqual(_shown)) return;
        _shown = now;
        _cards.Children.Clear();
        _lines.Clear();
        foreach (var (id, title, detail, label, sort, runs) in _shown) _cards.Children.Add(Card(id, title, detail, label, runs ? SortLook.Playing : SortLook.Of(sort)));
        _none.IsVisible = now.Length == 0;
        _count.Text = now.Length == 0 ? "" : AppModel.Count(now.Length, _unit);
        ShowLegend();
        ShowTimes();
        _timer.IsEnabled = _shown.Any(s => s.Runs);
    }

    void ShowLegend()
    {
        _legend.Children.Clear();
        var sorts = Enum.GetValues<ButtonSort>().Where(s => s < ButtonSort.Other || _shown!.Any(x => x.Sort == s)).Select(SortLook.Of).Append(SortLook.Playing);
        foreach (var s in sorts)
            _legend.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new Border { Width = 10, Height = 10, CornerRadius = new(2), Background = s.Tone, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = s.Name, Foreground = Ui.Muted, FontSize = 13 } } });
    }

    void ShowTimes()
    {
        foreach (var (id, text, usual) in _lines) text.Text = _life.Runs(id) && _life.RunOf(id) is { } r ? $"Playing · {RunningCard.Time(Environment.TickCount64 - r.Since)}" : usual;
    }

    HomeCard Card(string id, string title, string detail, ButtonLabel label, SortLook look)
    {
        Control sign = label.Short is { } text
            ? new TextBlock { Text = text, Foreground = look.Tone, FontWeight = FontWeight.SemiBold, FontSize = text.Length > 3 ? 10 : 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            : new MacroEditor.Icon(look.Shape, look.Tone, 20) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var tile = new Border { MinWidth = 40, Height = 36, Padding = new(4, 0), CornerRadius = new(6), Background = look.Tint, BorderBrush = look.Tone, BorderThickness = new(1.5), Child = sign };
        if (label.Short == null) detail = $"{label.Name} · {detail}";
        var below = new TextBlock { Text = detail, Foreground = Ui.Muted, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        _lines.Add((id, below, detail));
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis }, below } };
        Grid.SetColumn(words, 1);
        var card = new HomeCard(new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 10, Children = { tile, words } }, $"{label.Name}: {title}", look.Tone, () => _pick(id), padding: new(9, 7));
        ToolTip.SetTip(card, $"{label.Name}: {title}\n{detail}");
        return card;
    }
}

/// <summary>A soft light behind the page of a device, in the color of the device's own lights.</summary>
sealed class LightGlow : Control
{
    const int PerSecond = 10;
    readonly AppModel _model;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(1000 / PerSecond) };
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    Func<double, Color?>? _color;
    Window? _window;

    public LightGlow(AppModel model)
    {
        _model = model;
        (IsHitTestVisible, ClipToBounds) = (false, true);
        _timer.Tick += (_, _) => { if (IsEffectivelyVisible) InvalidateVisual(); };
        AttachedToVisualTree += (_, _) =>
        {
            _window = TopLevel.GetTopLevel(this) as Window;
            if (_window != null)
            {
                _window.Activated += OnWindow;
                _window.Deactivated += OnWindow;
            }
            model.Changed += Look;
            Look();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            if (_window != null)
            {
                _window.Activated -= OnWindow;
                _window.Deactivated -= OnWindow;
            }
            _window = null;
            model.Changed -= Look;
            _timer.Stop();
        };
    }

    void OnWindow(object? sender, EventArgs e) => Look();

    /// <summary>The color now, and nothing for a device without lights.</summary>
    internal Color? Now => _model.Config.PlainDevices ? null : _color?.Invoke(_clock.Elapsed.TotalSeconds);
    internal bool Moves => _timer.IsEnabled;

    /// <param name="color">Tells the color at a moment, which is in seconds.</param>
    public void Follow(Func<double, Color?>? color)
    {
        _color = color;
        Look();
    }

    void Look()
    {
        // Only colors that change need more than one picture.
        _timer.IsEnabled = _window?.IsActive == true && !_model.Config.PlainDevices && _color?.Invoke(0) != _color?.Invoke(1.3);
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        if (Now is not { } c) return;
        double w = Bounds.Width, h = Bounds.Height, strength = Themes.Now.Light ? 1.3 : 1;
        IBrush Light(byte alpha) => new RadialGradientBrush { GradientStops = { new(Color.FromArgb((byte)(alpha * strength * c.A / 255), c.R, c.G, c.B), 0), new(Color.FromArgb(0, c.R, c.G, c.B), 1) } }.ToImmutable();
        dc.DrawEllipse(Light(0x50), null, new Point(w * 0.45, h * 0.3), w * 0.62, h * 0.62);
        dc.DrawEllipse(Light(0x30), null, new Point(w, h), w * 0.45, h * 0.55);
    }

    static Color? Of(string hex, int brightness) => Rgb.TryParse(hex, out var c) && Math.Max(c.R, Math.Max(c.G, c.B)) > 24 && brightness > 0 ? Color.FromArgb((byte)(80 + 175 * Math.Min(brightness, 100) / 100), c.R, c.G, c.B) : null;

    static Color Turning(double seconds, double round) => Rgb.FromHue(seconds / Math.Max(0.5, round)) is var c ? Color.FromRgb(c.R, c.G, c.B) : default;

    /// <summary>The color that most keys have. A moving effect goes round the colors, and breathing stays calm.</summary>
    public static Color? Of(Lighting l, double seconds) => l.Effect switch
    {
        LightEffect.Off => null,
        LightEffect.Wave or LightEffect.Cycle => l.Brightness > 0 ? Turning(seconds, l.Seconds) : null,
        LightEffect.Fire => Of("#FF5A00", l.Brightness),
        LightEffect.Rain or LightEffect.Stars => Of(l.SecondColor, l.Brightness),
        LightEffect.Gradient or LightEffect.Music => Of(l.BaseColor, l.Brightness),
        _ => Of(l.Keys.Count * 2 > KeyMap.ForLayout(true).Count ? l.Keys.Values.GroupBy(k => k).MaxBy(g => g.Count())!.Key : l.BaseColor, l.Brightness)
    };

    public static Color? Of(MouseLight? l, double seconds) => l?.Effect switch
    {
        null or MouseLightEffect.Off => null,
        MouseLightEffect.Cycle => Turning(seconds, 8),
        _ => Of(l.Color, l.Brightness)
    };

    /// <summary>The color that most of these have.</summary>
    public static Color? Of(IEnumerable<string> lights) => lights.GroupBy(c => c.ToUpperInvariant()).MaxBy(g => g.Count())?.Key is { } most ? Of(most, 100) : null;
}
