using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Draws the keyboard with its live lights. Click or drag to select keys.</summary>
public sealed class KeyboardView : Control, IButtonPicture, ILivePicture
{
    static readonly IBrush Cap = PictureTone.Shade("#333941", "#1F2328", "#FFFFFF", "#F0F3F6"), Plain = PictureTone.Shade("#2C3138", "#1B1E23", "#FBFCFD", "#E6EAEE"), Under = Themes.Brush(t => t.Light ? "#30000000" : "#90000000"), Quiet = PictureTone.Ink("#A3ABB5");
    static readonly IPen PlainEdge = new Pen(Themes.Brush(t => t.Light ? "#BCC4CD" : "#3C434C"), 1);
    static readonly IPen SelectedPen = new Pen(Themes.Brush(t => t.Light ? "#1B6FB8" : "#FFFFFF"), 2);
    static readonly IPen MarqueePen = new Pen(Themes.Brush(t => t.Light ? "#AA1B6FB8" : "#AAFFFFFF"), 1, DashStyle.Dash);
    static readonly IBrush MarqueeFill = Themes.Brush(t => t.Light ? "#221B6FB8" : "#22FFFFFF");
    static readonly Typeface Face = new("Inter");

    /// <summary>A little lighter at the top, like something that the light falls on.</summary>
    internal static IBrush Shade(string top, string bottom) => new LinearGradientBrush
    {
        StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(0, 1, RelativeUnit.Relative), GradientStops = { new(Color.Parse(top), 0), new(Color.Parse(bottom), 1) }
    }.ToImmutable();

    static readonly IBrush BackShade = Shade("#22262C", "#121417");
    static readonly IPen BackEdge = new Pen(new SolidColorBrush(Color.Parse("#3A4048")), 1.5).ToImmutable();
    static readonly IBrush Table = PictureTone.Shade("#22262C", "#121417", "#FFFFFF", "#E9EDF1");
    static readonly IPen TableEdge = new Pen(Themes.Brush(t => t.Light ? "#C5CCD4" : "#3A4048"), 1.5);
    /// <summary>The dark base under a picture that is dark in every theme.</summary>
    internal static void DrawDarkBase(DrawingContext dc, Rect area) => dc.DrawRectangle(BackShade, BackEdge, area.Deflate(0.75), 14, 14);
    /// <summary>The base under the picture of a keyboard or a mouse.</summary>
    internal static void DrawBase(DrawingContext dc, Rect area) => dc.DrawRectangle(Table, TableEdge, area.Deflate(0.75), 14, 14);

    readonly Rgb[] _leds = new Rgb[Protocol.LedCount];
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    readonly Dictionary<string, string> _labels = [];
    readonly Dictionary<(string Label, double Size), TextLayout> _texts = [];
    IReadOnlyList<KeyInfo> _keys = [];
    Point? _dragStart;
    Point _dragNow;

    public HashSet<string> Selected { get; } = [];
    /// <summary>The keys chosen to be set, which can be all of them.</summary>
    public IReadOnlyList<string> Group => OneKey ? [.. _keys.Where(k => !k.IsLightBar && Selected.Contains(k.Id)).Select(k => k.Id)] : [];
    public void SelectAll() => SelectWhere(k => !k.IsLightBar);
    public event Action<Point>? MenuAsked;
    public Func<Lighting>? Lighting { get; set; }
    /// <summary>When true, keys are picked one at a time to choose what they do, and those with something set stand out.</summary>
    public bool OneKey { get; set; }
    /// <summary>Which keys the keyboard has, when it is not a K95 Platinum.</summary>
    /// <summary>True when the lights show faintly also while keys are chosen to be set.</summary>
    public Func<bool>? LightsToo { get; set; }
    public Func<KeyInfo, bool> Shows { get => _shows; init { _shows = value; SetLayout(true); } }
    readonly Func<KeyInfo, bool> _shows = _ => true;
    /// <summary>The rings of the ripple effect, which the keyboard shows too.</summary>
    public Ripples? Ripples { get; set; }
    /// <summary>What the lights show of the computer, and what macros have done to them.</summary>
    public ILightFeed? Feed { get; set; }
    public LightPaint? Paint { get; set; }
    public event Action? SelectionChanged;
    /// <summary>A key was clicked to choose what it does, also when it was chosen already. Carries the point beside it.</summary>
    public event Action<string, Point>? KeyClicked;
    /// <summary>What to show when the mouse rests on a key with nothing set.</summary>
    Func<string, string>? _describe;
    public event Action<string?, Rect>? Hovered;
    string? _hovered;

    public ButtonLife? Life
    {
        get;
        set
        {
            field = value;
            if (value != null) value.Changed += InvalidateVisual;
        }
    }

    /// <summary>Shows what the keys of a device do.</summary>
    public void Follow(AppModel model, ButtonLife life)
    {
        string device = life.Device;
        Life = life;
        _describe = id => KeyMap.IsKey(id) ? OrdinaryKeys.Button(id) is var k && MacroText.Describe(model.Config, device, id, k.Default) is var does && does != k.Name ? $"{k.Name}: {does}" : k.Name
            : $"{id}: {MacroText.Describe(model.Config, device, id, "Nothing set")}";
        model.Changed += InvalidateVisual;
        model.Reloaded += InvalidateVisual;
    }

    KeyInfo? KeyUnder(Point p) => _keys.FirstOrDefault(k => (OneKey && !k.IsLightBar || k.GNumber > 0) && KeyRect(k).Contains(p));

    public KeyboardView()
    {
        Focusable = true;
        ClipToBounds = true;
        PictureTone.Redraw(this);
        SetLayout(true);
        SightTimer.For(this, 40, () => { if (IsEffectivelyVisible && Lighting != null && (!OneKey || LightsToo?.Invoke() == true) && LightRenderer.Changes(Lighting(), Ripples, Paint)) InvalidateVisual(); });
    }

    public void SetLayout(bool iso)
    {
        _keys = [.. KeyMap.ForLayout(iso).Where(_shows)];
        _labels.Clear();
        foreach (var k in _keys)
            if (k.W == 1 && k.Label.Length == 1 && !k.Id.StartsWith("NumPad"))
                _labels[k.Id] = KeyLabels.OnKey(k);
        InvalidateVisual();
    }

    public void Select(IEnumerable<string> ids)
    {
        Selected.Clear();
        Selected.UnionWith(ids);
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    public void SelectWhere(Func<KeyInfo, bool> which) => Select(_keys.Where(which).Select(k => k.Id));

    const double Pad = 18;

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? 1100 : available.Width;
        double h = Unit(w) * KeyMap.Height * (double.IsInfinity(available.Height) ? 1 : MostHigh) + 2 * Pad;
        if (h > available.Height) h = available.Height;
        return new(w, h);
    }

    /// <summary>In a high window the keys are this much higher than wide at most.</summary>
    const double MostHigh = 1.25;

    static double Unit(double width) => (width - 2 * Pad) / KeyMap.Width;
    double Scale => Math.Max(0, Math.Min(Unit(Bounds.Width), (Bounds.Height - 2 * Pad) / KeyMap.Height));
    /// <summary>The height of a usual key.</summary>
    double Tall => Math.Clamp((Bounds.Height - 2 * Pad) / KeyMap.Height, Scale, Scale * MostHigh);
    double Left => (Bounds.Width - Scale * KeyMap.Width) / 2;

    Rect KeyRect(KeyInfo k)
    {
        double u = Scale, gap = u * 0.045, v = Tall;
        return new Rect(Left + k.X * u, Pad + k.Y * v, k.W * u, k.H * v).Deflate(k.IsLightBar ? new Thickness(0, 0) : new Thickness(gap));
    }

    /// <summary>The middle of a key in this control.</summary>
    public Point PointOf(string id) => KeyRect(_keys.First(k => k.Id == id)).Center;

    public override void Render(DrawingContext dc)
    {
        double u = Scale;
        if (u <= 0) return;
        DrawBase(dc, new Rect(Left - Pad, 0, u * KeyMap.Width + 2 * Pad, Tall * KeyMap.Height + 2 * Pad));
        if (Lighting == null) return;
        LightRenderer.Render(Lighting(), _clock.Elapsed.TotalSeconds, _leds, Ripples, Feed, Paint);

        bool dim = OneKey && LightsToo?.Invoke() == true;
        foreach (var k in _keys)
        {
            var c = _leds[k.Led];
            var color = Color.FromRgb(c.R, c.G, c.B);
            var r = KeyRect(k);
            if (k.IsLightBar)
            {
                bool lit = Math.Max(c.R, Math.Max(c.G, c.B)) > 20;
                dc.DrawRectangle(new ImmutableSolidColorBrush(color), Selected.Contains(k.Id) ? SelectedPen : null, r.Deflate(new Thickness(0, 1)), 0, 0,
                    lit ? new BoxShadows(new BoxShadow { Blur = 12, Color = Color.FromArgb(0x70, c.R, c.G, c.B) }) : default);
                continue;
            }
            double corner = u * 0.13;
            dc.DrawRectangle(Under, null, r.Translate(new(0, u * 0.045)), corner, corner);
            if (OneKey) DrawSetKey(dc, k, r, corner, u, dim && Math.Max(c.R, Math.Max(c.G, c.B)) > 20 ? color : null);
            else DrawLitKey(dc, k, r, corner, u, color);
            if (Selected.Contains(k.Id)) dc.DrawRectangle(null, SelectedPen, r, corner, corner);
        }
        if (_dragStart is { } s && !OneKey) dc.DrawRectangle(MarqueeFill, MarqueePen, new Rect(s, _dragNow).Normalize());
    }

    string LabelOf(KeyInfo k) => _labels.GetValueOrDefault(k.Id, k.Label);
    static double SizeOf(string label, KeyInfo k, double u) => Math.Max(7, u * (label.Length == 1 ? 0.36 : k.GNumber > 0 ? 0.32 : 0.23));

    /// <summary>A key in the color of its light.</summary>
    void DrawLitKey(DrawingContext dc, KeyInfo k, Rect r, double corner, double u, Color color)
    {
        dc.DrawRectangle(new ImmutableSolidColorBrush(color, 0.9), null, r, corner, corner);
        dc.DrawRectangle(Cap, null, r.Deflate(u * 0.05), corner * 0.8, corner * 0.8);
        string label = LabelOf(k);
        DrawLabel(dc, label, SizeOf(label, k, u), r.Center, new ImmutableSolidColorBrush(PictureTone.Legend(color)));
    }

    /// <summary>A key in the color of what it does.</summary>
    /// <param name="light">The light under it, when it shows faintly.</param>
    void DrawSetKey(DrawingContext dc, KeyInfo k, Rect r, double corner, double u, Color? light)
    {
        if (light is { } under) dc.DrawRectangle(new ImmutableSolidColorBrush(under, 0.4), null, r.Inflate(u * 0.045), corner * 1.2, corner * 1.2);
        var look = Life?.LookOf(k.Id);
        if (Life?.Runs(k.Id) == true) SortLook.Glow(dc, r, corner, ButtonLife.Green, 1);
        dc.DrawRectangle(look == null ? Plain : Cap, look == null ? PlainEdge : null, r, corner, corner);
        if (light is { } faint && look == null) dc.DrawRectangle(new ImmutableSolidColorBrush(faint, 0.14), null, r, corner, corner);
        if (look != null) dc.DrawRectangle(look.Tint, look.DarkEdge, r.Deflate(1), corner, corner);
        string label = LabelOf(k);
        double size = SizeOf(label, k, u);
        // On a small picture there is no room for both, and the color tells enough.
        bool both = look != null && u > 26;
        DrawLabel(dc, label, both ? Math.Min(size, u * 0.28) : size, both ? r.Center + new Point(0, u * 0.18) : r.Center, look?.PictureInk ?? Quiet);
        if (both) look!.DrawShape(dc, r.Center - new Point(0, u * 0.18), u * 0.34, true);
        if (Life?.Flash(k.Id) is > 0 and var flash)
        {
            SortLook.Glow(dc, r, corner, Colors.White, flash);
            dc.DrawRectangle(new ImmutableSolidColorBrush(Colors.White, flash * 0.6), null, r, corner, corner);
        }
    }

    /// <summary>A moving effect draws every key 25 times a second. Only the colors change, so the letters are formed once for each size.</summary>
    void DrawLabel(DrawingContext dc, string label, double size, Point middle, IBrush ink)
    {
        if (!_texts.TryGetValue((label, size), out var text))
        {
            // The window is being resized, or the layout changed.
            if (_texts.Count > 400) ForgetTexts();
            _texts[(label, size)] = text = new TextLayout(label, Face, size, null);
        }
        var line = text.TextLines[0];
        double x = middle.X - line.Width / 2, y = middle.Y - line.Height / 2 + line.Baseline;
        foreach (var run in line.TextRuns.OfType<ShapedTextRun>())
        {
            using (dc.PushTransform(Matrix.CreateTranslation(x, y - run.Baseline))) dc.DrawGlyphRun(ink, run.GlyphRun);
            x += run.Size.Width;
        }
    }

    void ForgetTexts()
    {
        foreach (var t in _texts.Values) t.Dispose();
        _texts.Clear();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var p = e.GetPosition(this);
        if (OneKey)
        {
            // Among many chosen keys, the right mouse button keeps them.
            if (KeyUnder(p) is { } one && (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !Selected.Contains(one.Id))) Select([one.Id]);
            return;
        }
        _dragStart = _dragNow = p;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_dragStart == null)
        {
            var over = KeyUnder(e.GetPosition(this));
            if (_hovered != over?.Id) Hovered?.Invoke(_hovered = over?.Id, over == null ? default : KeyRect(over));
            // A key with something set has a card instead.
            string? tip = over != null && Life?.SortOf(over.Id) == null ? _describe?.Invoke(over.Id) : null;
            if (ToolTip.GetTip(this) as string != tip) ToolTip.SetTip(this, tip);
            return;
        }
        _dragNow = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hovered != null) Hovered?.Invoke(_hovered = null, default);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (OneKey && KeyUnder(e.GetPosition(this)) is { } one && Selected.Contains(one.Id))
        {
            if (e.InitialPressMouseButton == Avalonia.Input.MouseButton.Right) MenuAsked?.Invoke(e.GetPosition(this));
            else KeyClicked?.Invoke(one.Id, KeyRect(one).TopRight + new Point(6, 0));
        }
        if (_dragStart is not { } start) return;
        _dragStart = null;
        e.Pointer.Capture(null);
        var area = new Rect(start, _dragNow).Normalize();
        bool click = area.Width < 4 && area.Height < 4;
        var hit = _keys.Where(k => click ? KeyRect(k).Contains(start) : KeyRect(k).Intersects(area)).Select(k => k.Id).ToList();
        bool add = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift)) != 0;
        if (!add) Select(hit);
        else if (click && hit.Count == 1 && Selected.Contains(hit[0])) Select(Selected.Where(k => k != hit[0]).ToList());
        else Select(Selected.Concat(hit).ToList());
    }
}
