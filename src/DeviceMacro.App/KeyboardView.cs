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
public sealed class KeyboardView : Control, IButtonPicture
{
    static readonly IBrush Case = new SolidColorBrush(Color.Parse("#0E1012"));
    static readonly IBrush Cap = new SolidColorBrush(Color.Parse("#22262B"));
    static readonly IPen SelectedPen = new Pen(Brushes.White, 2);
    static readonly IPen MarqueePen = new Pen(new SolidColorBrush(Color.Parse("#AAFFFFFF")), 1, DashStyle.Dash);
    static readonly IBrush MarqueeFill = new SolidColorBrush(Color.Parse("#22FFFFFF"));
    static readonly Typeface Face = new("Inter");

    readonly Rgb[] _leds = new Rgb[Protocol.LedCount];
    readonly DispatcherTimer _timer;
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    readonly Dictionary<string, string> _labels = [];
    readonly Dictionary<(string Label, double Size), TextLayout> _texts = [];
    IReadOnlyList<KeyInfo> _keys = [];
    Point? _dragStart;
    Point _dragNow;

    public HashSet<string> Selected { get; } = [];
    /// <summary>The keys chosen to be set, which can be all of them.</summary>
    public IReadOnlyList<string> Group => OneKey && !Locked ? [.. _keys.Where(k => !k.IsLightBar && Selected.Contains(k.Id)).Select(k => k.Id)] : [];
    public void SelectAll() => SelectWhere(k => !k.IsLightBar);
    public event Action<Point>? MenuAsked;
    public Func<Lighting>? Lighting { get; set; }
    /// <summary>When true, keys are picked one at a time to choose what they do, and those with something set stand out.</summary>
    public bool OneKey { get; set; }
    /// <summary>Which keys the keyboard has, when it is not a K95 Platinum.</summary>
    public Func<KeyInfo, bool> Shows { get => _shows; init { _shows = value; SetLayout(true); } }
    readonly Func<KeyInfo, bool> _shows = _ => true;
    /// <summary>Only a picture: nothing can be picked.</summary>
    public bool Locked { get; set; }
    /// <summary>The rings of the ripple effect, which the keyboard shows too.</summary>
    public Ripples? Ripples { get; set; }
    public event Action? SelectionChanged;
    /// <summary>A key was clicked to choose what it does, also when it was chosen already. Carries the point beside it.</summary>
    public event Action<string, Point>? KeyClicked;
    /// <summary>What to show when the mouse rests on a key.</summary>
    Func<string, string>? _describe;
    Func<string, bool>? _isSet;

    /// <summary>Shows what the keys of a device do.</summary>
    public void Follow(AppModel model, string device)
    {
        _describe = id => KeyMap.IsKey(id) ? OrdinaryKeys.Button(id) is var k && MacroText.Describe(model.Config, device, id, k.Default) is var does && does != k.Name ? $"{k.Name}: {does}" : k.Name
            : $"{id}: {MacroText.Describe(model.Config, device, id, "Nothing set")}";
        _isSet = id => model.ProfileOf(device).ActionOf(device, id) != null;
        model.Changed += InvalidateVisual;
        model.Reloaded += InvalidateVisual;
    }

    KeyInfo? KeyUnder(Point p) => _keys.FirstOrDefault(k => (OneKey && !k.IsLightBar || k.GNumber > 0) && KeyRect(k).Contains(p));

    public KeyboardView()
    {
        Focusable = true;
        ClipToBounds = true;
        SetLayout(true);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _timer.Tick += (_, _) => { if (IsEffectivelyVisible && Lighting != null && (LightRenderer.IsMoving(Lighting()) || Ripples is { Any: true })) InvalidateVisual(); };
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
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

    const double Pad = 12;

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? 1100 : available.Width;
        double h = Unit(w) * KeyMap.Height + 2 * Pad;
        if (h > available.Height) h = available.Height;
        return new(w, h);
    }

    static double Unit(double width) => (width - 2 * Pad) / KeyMap.Width;
    double Scale => Math.Min(Unit(Bounds.Width), (Bounds.Height - 2 * Pad) / KeyMap.Height);
    double Left => (Bounds.Width - Scale * KeyMap.Width) / 2;

    Rect KeyRect(KeyInfo k)
    {
        double u = Scale, gap = u * 0.045;
        return new Rect(Left + k.X * u, Pad + k.Y * u, k.W * u, k.H * u).Deflate(k.IsLightBar ? new Thickness(0, 0) : new Thickness(gap));
    }

    /// <summary>The middle of a key in this control.</summary>
    public Point PointOf(string id) => KeyRect(_keys.First(k => k.Id == id)).Center;

    public override void Render(DrawingContext dc)
    {
        double u = Scale;
        dc.DrawRectangle(Case, null, new Rect(Left - Pad, 0, u * KeyMap.Width + 2 * Pad, u * KeyMap.Height + 2 * Pad), 10, 10);
        if (Lighting == null) return;
        LightRenderer.Render(Lighting(), _clock.Elapsed.TotalSeconds, _leds, Ripples);

        foreach (var k in _keys)
        {
            var c = _leds[k.Led];
            var color = Color.FromRgb(c.R, c.G, c.B);
            var r = KeyRect(k);
            if (k.IsLightBar)
            {
                dc.DrawRectangle(new ImmutableSolidColorBrush(color), Selected.Contains(k.Id) ? SelectedPen : null, r.Deflate(new Thickness(0.5, 1)));
                continue;
            }
            bool dim = OneKey && k.GNumber == 0 && _isSet?.Invoke(k.Id) != true;
            double corner = u * 0.1;
            dc.DrawRectangle(new ImmutableSolidColorBrush(color, dim ? 0.3 : 0.9), null, r, corner, corner);
            dc.DrawRectangle(Cap, null, r.Deflate(u * 0.05), corner * 0.8, corner * 0.8);

            string label = _labels.GetValueOrDefault(k.Id, k.Label);
            double size = Math.Max(7, u * (label.Length == 1 ? 0.36 : k.GNumber > 0 ? 0.32 : 0.23));
            // Legends stay readable when a light is dark, off or deep blue.
            double seen = (0.3 * c.R + 0.59 * c.G + 0.11 * c.B) / 255, lift = Math.Max(0, 0.42 - seen);
            byte Lift(byte v) => (byte)(v + (255 - v) * lift);
            var ink = Color.FromRgb(Lift(c.R), Lift(c.G), Lift(c.B));
            DrawLabel(dc, label, size, r.Center, new ImmutableSolidColorBrush(ink, dim ? 0.6 : 1));
            if (Selected.Contains(k.Id)) dc.DrawRectangle(null, SelectedPen, r, corner, corner);
        }
        if (_dragStart is { } s && !OneKey) dc.DrawRectangle(MarqueeFill, MarqueePen, new Rect(s, _dragNow).Normalize());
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
        if (Locked) return;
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
            string? tip = KeyUnder(e.GetPosition(this)) is { } over ? _describe?.Invoke(over.Id) : null;
            if (ToolTip.GetTip(this) as string != tip) ToolTip.SetTip(this, tip);
            return;
        }
        _dragNow = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (!Locked && OneKey && KeyUnder(e.GetPosition(this)) is { } one && Selected.Contains(one.Id))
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
