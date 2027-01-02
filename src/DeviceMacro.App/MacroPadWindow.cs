using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using DeviceMacro.Core;
using MouseButton = Avalonia.Input.MouseButton;

namespace DeviceMacro.App;

/// <summary>The pads of MacroPad that are on the screen: one window for each that the profile shows.</summary>
public sealed class PadScreen
{
    readonly AppModel _model;
    readonly Dictionary<string, PadWindow> _open = [];
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    bool _watching;

    internal IReadOnlyDictionary<string, PadWindow> Open => _open;
    /// <summary>The person wants to change this key.</summary>
    public event Action<DeckPlace>? Asked;
    public event Action<string>? Pressed;

    internal PadScreen(AppModel model)
    {
        _model = model;
        // Only moving pictures need it.
        _timer.Tick += (_, _) => { foreach (var w in _open.Values) w.Update(); };
    }

    /// <summary>Opens and closes the windows as the settings and the profile change.</summary>
    public void Watch()
    {
        if (_watching) return;
        _watching = true;
        _model.Changed += Look;
        _model.Reloaded += Look;
        _model.LayoutChanged += Look;
        _model.MacrosRunningChanged += () => Dispatcher.UIThread.Post(() => { foreach (var w in _open.Values) w.Update(); });
        Look();
    }

    public DeckFace FaceOf(DeckPlace p)
    {
        var face = _model.ProfileOf(DeviceIds.MacroPad).FloatFaceOf(p, id => MacroText.Describe(_model.Config, DeviceIds.MacroPad, id, ""));
        return face.Image is { } image ? face with { Frame = _model.DeckPainter.FrameOf(image, Environment.TickCount64) } : face;
    }

    void Look()
    {
        var wanted = _model.ProfileOf(DeviceIds.MacroPad).FloatingPads.Where(p => p.Shown).ToList();
        foreach (var (id, w) in _open.Where(o => wanted.All(p => p.Id != o.Key)).ToList())
        {
            _open.Remove(id);
            w.Close();
        }
        foreach (var pad in wanted)
        {
            if (_open.TryGetValue(pad.Id, out var w))
            {
                w.Use(pad);
                continue;
            }
            w = new PadWindow(_model.DeckPainter, pad, key => FaceOf(new(pad.Id, key)), key => _model.PadRuns(new DeckPlace(pad.Id, key).Id));
            w.Pressed += key =>
            {
                string button = new DeckPlace(pad.Id, key).Id;
                Pressed?.Invoke(button);
                _model.PressPad(button);
            };
            w.Released += key => _model.ReleasePad(new DeckPlace(pad.Id, key).Id);
            w.Asked += key => Asked?.Invoke(new(pad.Id, key));
            w.Moved += _model.Touch;
            w.PutInPlace(_open.Values);
            _open[pad.Id] = w;
            w.Show();
        }
        _timer.IsEnabled = _open.Values.Any(w => w.Moves);
    }
}

public sealed partial class AppModel
{
    /// <summary>The pads of MacroPad on the screen.</summary>
    public PadScreen Pads => field ??= new(this);

    internal bool PadRuns(string id) => _player.IsRunning(MacroPlayer.Slot(DeviceIds.MacroPad, id));

    internal void PressPad(string id)
    {
        // While a window asks for keys, nothing starts, as with shortcuts.
        if (_disposed || Recorder.Aside || Config.SetupFor(DeviceIds.MacroPad).Buttons.GetValueOrDefault(id) is not { } macro) return;
        _player.Press(MacroPlayer.Slot(DeviceIds.MacroPad, id), macro, pad: true);
    }

    internal void ReleasePad(string id) => _player.Release(MacroPlayer.Slot(DeviceIds.MacroPad, id));
}

/// <summary>
/// A button or a grid of them on top of the other windows. It never takes the keyboard, so what a macro types goes to the program in front.
/// The left mouse button presses a key. The right one moves the whole pad, or opens the settings of the key when it is not moved. What reads the screen does not see it.
/// </summary>
public sealed class PadWindow : Window
{
    const double DragStart = 5, Inset = 4, PlateInset = 12;

    /// <summary>The keys and the plate under them.</summary>
    sealed class Sheet : Control
    {
        static readonly IPen Edge = new Pen(new SolidColorBrush(Color.Parse("#40FFFFFF")), 1), Over = new Pen(new SolidColorBrush(Color.Parse("#B0FFFFFF")), 2);
        static readonly IBrush Down = new SolidColorBrush(Color.Parse("#40FFFFFF"));
        readonly PadWindow _pad;
        readonly Dictionary<(DeckFace, int), Bitmap> _images = [];

        public Sheet(PadWindow pad)
        {
            _pad = pad;
            RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        }

        Bitmap ImageOf(DeckFace face, int side)
        {
            if (_images.TryGetValue((face, side), out var known)) return known;
            // Bitmaps that are still drawn somewhere must not be disposed, so the collector takes the old ones.
            if (_images.Count > 400) _images.Clear();
            using var b = _pad._painter.Draw(face, side, side);
            return _images[(face, side)] = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, b.GetPixels(), new PixelSize(b.Width, b.Height), new Vector(96, 96), b.RowBytes);
        }

        public override void Render(DrawingContext dc)
        {
            var pad = _pad.Pad;
            // Windows gives the clicks on what is fully see-through to the window behind, and then the pad could not be moved from between its keys.
            dc.DrawRectangle(new SolidColorBrush(Color.Parse(pad.Plate), Math.Max(0.01, 1 - pad.PlateClear / 100.0)), null, new Rect(Bounds.Size), 14, 14);
            int side = (int)Math.Ceiling(pad.Size * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1));
            foreach (string key in pad.Places)
            {
                var area = _pad.AreaOf(key);
                bool down = _pad._pressed == key;
                if (down) area = area.Deflate(pad.Size * 0.03);
                double round = pad.Size * 0.16;
                using var _ = dc.PushOpacity(1 - (pad.Keys.GetValueOrDefault(key)?.Clear ?? 0) / 100.0);
                using (dc.PushClip(new RoundedRect(area, round))) dc.DrawImage(ImageOf(_pad._face(key), side), area);
                dc.DrawRectangle(down ? Down : null, _pad._over == key ? Over : Edge, area.Deflate(0.5), round, round);
                if (_pad._runs(key)) SortLook.Glow(dc, area, round, ButtonLife.Green, 1);
            }
        }
    }

    readonly DeckPainter _painter;
    readonly Func<string, DeckFace> _face;
    readonly Func<string, bool> _runs;
    readonly Sheet _sheet;
    string? _pressed, _over;
    /// <summary>Where the mouse and the window were when the moving began, in pixels of the screen.</summary>
    (PixelPoint Mouse, PixelPoint Window)? _from;
    bool _moved;

    public FloatingPad Pad { get; private set; }
    /// <summary>A click that a macro of this app makes does not press a key, because it could start itself over and over. Only the check of the finished program changes this.</summary>
    internal static bool TakesOwnClicks { get; set; }

    public event Action<string>? Pressed, Released, Asked;
    public event Action? Moved;

    public PadWindow(DeckPainter painter, FloatingPad pad, Func<string, DeckFace> face, Func<string, bool> runs)
    {
        (_painter, _face, _runs, Pad) = (painter, face, runs, pad);
        SystemDecorations = SystemDecorations.None;
        (Topmost, ShowActivated, ShowInTaskbar, CanResize, Focusable, WindowStartupLocation, Background) = (true, false, false, false, false, WindowStartupLocation.Manual, Brushes.Transparent);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        const uint noActivate = 0x08000000, toolWindow = 0x80;
        if (OperatingSystem.IsWindows()) Win32Properties.AddWindowStylesCallback(this, (style, extended) => (style, extended | noActivate | toolWindow));
        // Windows asks before a click whether the window wants to be active. It would throw the click away if the answer was yes and the window then stayed as it was.
        if (OperatingSystem.IsWindows()) Win32Properties.AddWndProcHookCallback(this, (nint _, uint message, nint _, nint _, ref bool handled) =>
        {
            const uint mouseActivate = 0x21;
            const int noActivating = 3;
            if (message != mouseActivate) return 0;
            handled = true;
            return noActivating;
        });
        Content = _sheet = new Sheet(this);
        // Otherwise a macro that looks for an image or a color would find the pad instead of what is under it.
        nint window = 0;
        Opened += (_, _) =>
        {
            if (TryGetPlatformHandle() is not { HandleDescriptor: "HWND", Handle: var handle }) return;
            window = handle;
            Windows.HideFromScreenReading(handle, true);
            Windows.NeverTakesKeyboard(handle, true);
        };
        // A screen can be unplugged.
        Screens.Changed += KeepInSight;
        Closed += (_, _) =>
        {
            Screens.Changed -= KeepInSight;
            if (window != 0) Windows.NeverTakesKeyboard(window, false);
            Let();
        };
        Use(pad);
    }

    double Margins => Pad.PlateClear < 100 ? PlateInset : Inset;

    Rect AreaOf(string key) => new DeckPlace("", key).Cell is var (x, y) ? new(Margins + x * (Pad.Size + Pad.Gap), Margins + y * (Pad.Size + Pad.Gap), Pad.Size, Pad.Size) : default;

    /// <summary>The middle of a key in this window.</summary>
    internal Point PointOf(string key) => AreaOf(key).Center;

    string? Hit(Point p) => Pad.Places.FirstOrDefault(k => AreaOf(k).Contains(p));

    /// <summary>The same pad with other settings.</summary>
    public void Use(FloatingPad pad)
    {
        Pad = pad;
        Title = $"MacroPad: {pad.Name}";
        AutomationProperties.SetName(this, Title);
        if (_pressed is { } p && !pad.Has(p)) Let();
        (Width, Height) = (2 * Margins + pad.Columns * (pad.Size + pad.Gap) - pad.Gap, 2 * Margins + pad.Rows * (pad.Size + pad.Gap) - pad.Gap);
        Update();
    }

    public void Update() => _sheet.InvalidateVisual();

    /// <summary>Some key has a moving picture.</summary>
    internal bool Moves => Pad.Places.Any(k => _face(k).Frame != null);

    PixelRect Around(PixelPoint at, double scale) => new(at, new PixelSize((int)Math.Ceiling(Width * scale), (int)Math.Ceiling(Height * scale)));

    /// <summary>Goes where the person left it, or beside the others when it is new.</summary>
    internal void PutInPlace(IEnumerable<PadWindow> others)
    {
        if (Pad is { X: { } x, Y: { } y })
        {
            Position = new(x, y);
            KeepInSight();
            return;
        }
        const int edge = 40, gap = 16;
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen) return;
        var (area, taken) = (screen.WorkingArea, others.Select(o => o.Around(o.Position, screen.Scaling)).ToList());
        var size = Around(default, screen.Scaling).Size;
        // Down from the right top corner, and then the next column to the left.
        for (int right = area.Right - edge; ; right -= size.Width + gap)
        {
            bool last = right - size.Width < area.X;
            var at = new PixelRect(new PixelPoint(last ? area.X + edge : right - size.Width, area.Y + edge), size);
            while (!last && taken.FirstOrDefault(t => t.Intersects(at)) is { Width: > 0 } other) at = at.WithY(other.Bottom + gap);
            if (!last && at.Bottom > area.Bottom && at.Y > area.Y + edge) continue;
            Position = at.Position;
            break;
        }
        (Pad.X, Pad.Y) = (Position.X, Position.Y);
    }

    void KeepInSight(object? sender, EventArgs e) => KeepInSight();

    /// <summary>A pad whose screen is gone comes to the nearest one. Its own place stays in the settings for the time when the screen is back.</summary>
    void KeepInSight()
    {
        const int least = 24;
        var wanted = Pad is { X: { } x, Y: { } y } ? new PixelPoint(x, y) : Position;
        var screens = Screens.All;
        if (screens.Count == 0) return;
        var near = screens.MinBy(s => Distance(s.WorkingArea, wanted))!;
        var (all, here) = (near.WorkingArea, Around(wanted, near.Scaling));
        var seen = all.Intersect(here);
        Position = seen.Width >= Math.Min(least, here.Width) && seen.Height >= Math.Min(least, here.Height) ? wanted
            : new(Math.Clamp(wanted.X, all.X, Math.Max(all.X, all.Right - here.Width)), Math.Clamp(wanted.Y, all.Y, Math.Max(all.Y, all.Bottom - here.Height)));

        static long Distance(PixelRect r, PixelPoint p)
        {
            long dx = Math.Max(0, Math.Max(r.X - p.X, p.X - r.Right)), dy = Math.Max(0, Math.Max(r.Y - p.Y, p.Y - r.Bottom));
            return dx * dx + dy * dy;
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!TakesOwnClicks && Windows.IsOwnClick()) return;
        var (at, how) = (e.GetPosition(this), e.GetCurrentPoint(this).Properties.PointerUpdateKind);
        string? key = Hit(at);
        if (how == PointerUpdateKind.LeftButtonPressed && key != null)
        {
            if (_pressed != null || _from != null) return;
            _pressed = key;
            Update();
            Pressed?.Invoke(key);
        }
        else if (how is PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.RightButtonPressed && _pressed == null) (_from, _moved) = ((this.PointToScreen(at), Position), false);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (_from is var (mouse, window))
        {
            if (Pad.Locked) return;
            var by = this.PointToScreen(at) - mouse;
            if (!_moved && Math.Abs(by.X) < DragStart && Math.Abs(by.Y) < DragStart) return;
            _moved = true;
            Position = window + by;
            return;
        }
        Hover(Hit(at));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton == MouseButton.Left && _pressed != null)
        {
            Let();
            return;
        }
        if (_from == null) return;
        bool moved = _moved;
        EndMove();
        if (!moved && e.InitialPressMouseButton == MouseButton.Right) Asked?.Invoke(Hit(e.GetPosition(this)) ?? "0,0");
    }

    void EndMove()
    {
        bool moved = _moved;
        (_from, _moved) = (null, false);
        if (!moved) return;
        (Pad.X, Pad.Y) = (Position.X, Position.Y);
        Moved?.Invoke();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        Let();
        EndMove();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover(null);
    }

    void Hover(string? key)
    {
        if (key == _over) return;
        _over = key;
        Update();
    }

    void Let()
    {
        if (_pressed is not { } key) return;
        _pressed = null;
        Update();
        Released?.Invoke(key);
    }

    /// <summary>Tries a pad on real Windows: a click presses its key, the keyboard stays in the window in front, and what reads the screen sees what is behind.</summary>
    internal static async Task Check()
    {
        void Must(bool so, string what) { if (!so) throw new InvalidOperationException($"MacroPad: {what}"); }
        var (send, desk) = (new WindowsInput(), new WindowsDesktop());
        var front = new Window { WindowStartupLocation = WindowStartupLocation.Manual, SystemDecorations = SystemDecorations.None, Topmost = true, Position = new(100, 100), Width = 400, Height = 300, Background = Brushes.Blue };
        front.Show();
        front.Activate();
        await Task.Delay(1000);
        nint before = Windows.Front();
        var pad = new FloatingPad { Id = "check", Name = "check", Columns = 2, Size = 80, Gap = 10, X = 150, Y = 150, Keys = { ["0,0"] = new() { Color = "#FF0000" } } };
        int pressed = 0, released = 0, asked = 0;
        var w = new PadWindow(new DeckPainter(), pad, key => new("", pad.Keys.GetValueOrDefault(key)?.Color ?? FloatLook.FirstColor), _ => false);
        w.Pressed += _ => pressed++;
        w.Released += _ => released++;
        w.Asked += _ => asked++;
        w.PutInPlace([]);
        w.Show();
        await Task.Delay(1000);
        var area = new Area(150, 150, 90, 80);
        bool Seen(string color) => desk.Look(area).Find(Rgb.TryParse(color, out var c) ? c : default, 12) != null;
        Must(Windows.Front() == before, "opening it took the keyboard");
        Must(Seen("#0000FF") && !Seen("#FF0000"), "what reads the screen sees it");
        var spot = w.PointToScreen(w.PointOf("0,0"));
        async Task Click(DeviceMacro.Core.MouseButton button)
        {
            send.MoveMouse(spot.X, spot.Y);
            await Task.Delay(200);
            send.Mouse(button, true);
            await Task.Delay(50);
            send.Mouse(button, false);
            await Task.Delay(500);
        }
        await Click(DeviceMacro.Core.MouseButton.Left);
        Must(pressed == 0, "a click of a macro pressed it");
        TakesOwnClicks = true;
        try
        {
            await Click(DeviceMacro.Core.MouseButton.Left);
            Must((pressed, released) == (1, 1), $"a click pressed it {pressed} times and let go {released} times, with the style {Windows.StyleOf(w.TryGetPlatformHandle()?.Handle ?? 0):x}");
            await Click(DeviceMacro.Core.MouseButton.Right);
            Must(asked == 1, "the right button did not ask for the settings");
            send.MoveMouse(spot.X, spot.Y);
            await Task.Delay(200);
            send.Mouse(DeviceMacro.Core.MouseButton.Right, true);
            await Task.Delay(50);
            for (int i = 1; i <= 4; i++)
            {
                send.MoveMouse(spot.X + 10 * i, spot.Y + 5 * i);
                await Task.Delay(50);
            }
            send.Mouse(DeviceMacro.Core.MouseButton.Right, false);
            await Task.Delay(300);
            Must(Math.Abs(w.Position.X - 190) <= 2 && Math.Abs(w.Position.Y - 170) <= 2 && asked == 1, $"it was moved to {w.Position}");
            Must(Windows.Front() == before, "a click took the keyboard");
            // The same with what was in front before this check, which is usually another program.
            front.Close();
            await Task.Delay(500);
            before = Windows.Front();
            spot = w.PointToScreen(w.PointOf("0,0"));
            await Click(DeviceMacro.Core.MouseButton.Left);
            Must(pressed == 2, "a click did not press it over another program");
            Must(Windows.Front() == before, "a click took the keyboard of another program");
        }
        finally { TakesOwnClicks = false; }
        Log.Write($"Check: MacroPad works, also over {desk.ProgramInFront()?.Program ?? "nothing"}");
        w.Close();
    }
}
