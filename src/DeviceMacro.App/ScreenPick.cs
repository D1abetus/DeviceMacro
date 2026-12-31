using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Picks colors and areas from the screen. The app's own window is out of the way meanwhile.</summary>
static class ScreenPick
{
    /// <summary>Time for Windows to finish the animation of a window that goes away.</summary>
    public static TimeSpan Settle { get; set; } = TimeSpan.FromMilliseconds(400);

    public static WriteableBitmap ToBitmap(Picture p)
    {
        var b = new WriteableBitmap(new PixelSize(p.Width, p.Height), new Vector(96, 96), PixelFormat.Bgra8888, p.HasHoles ? AlphaFormat.Unpremul : AlphaFormat.Opaque);
        using var f = b.Lock();
        for (int y = 0; y < p.Height; y++) Marshal.Copy(p.Pixels, y * p.Width * 4, f.Address + y * f.RowBytes, p.Width * 4);
        return b;
    }

    /// <summary>Does something while the window and its dialogs are minimized.</summary>
    public static async Task<T> Behind<T>(Control from, Func<Task<T>> work)
    {
        if (TopLevel.GetTopLevel(from) is not Window dialog) return await work();
        Window top = dialog;
        while (top.Owner is Window owner) top = owner;
        var state = top.WindowState;
        top.WindowState = WindowState.Minimized;
        try
        {
            await Task.Delay(Settle);
            return await work();
        }
        finally
        {
            top.WindowState = state;
            dialog.Activate();
        }
    }

    /// <summary>A small window follows the mouse with the color under it, until F2.</summary>
    public static Task<(int X, int Y, Rgb Color)?> Color(Control from, AppModel model) => Behind(from, () => new ColorProbe(model).Pick());

    /// <summary>The person drags over an area. Null when they gave up.</summary>
    public static Task<(Area Area, Picture Picture)?> Area(Control from, AppModel model) => Behind<(Area, Picture)?>(from, async () =>
    {
        if (model.Desktop is not { } desk || TopLevel.GetTopLevel(from) is not { Screens: { } screens }) return null;
        // Taken before the dark cover is on top of it.
        var all = desk.Screens();
        var picture = desk.Look(all);
        if (await AreaCover.Drag(screens, desk) is not { } area) return null;
        area = area.Within(all);
        return area.IsEmpty ? null : (area, picture.Cut(area with { X = area.X - all.X, Y = area.Y - all.Y }));
    });
}

sealed class ColorProbe : Window
{
    readonly AppModel _model;
    readonly TextBlock _place = new() { FontSize = 14 }, _code = new() { FontSize = 14 };
    readonly Border _patch = new() { Height = 54, BorderBrush = Ui.Muted, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) };
    readonly TaskCompletionSource<(int, int, Rgb)?> _done = new();
    (int X, int Y, Rgb Color)? _now;

    public ColorProbe(AppModel model)
    {
        _model = model;
        Title = "Color picker";
        (Width, SizeToContent, CanResize, Topmost, ShowActivated, WindowStartupLocation) = (250, SizeToContent.Height, false, true, false, WindowStartupLocation.CenterScreen);
        Content = new StackPanel { Margin = new Thickness(16), Spacing = 10, Children = { _place, _patch, _code, Ui.Hint("Press F2 when done") } };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += (_, _) => Look();
        var key = model.Recorder.UseCaptureKey();
        void Take()
        {
            Look();
            _done.TrySetResult(_now);
            Close();
        }
        // Without Windows' own shortcut the key still works while this window is in front.
        KeyDown += (_, e) => { if (e.Key == Key.F2) Take(); else if (e.Key == Key.Escape) Close(); };
        model.Recorder.CapturePressed += Take;
        Opened += (_, _) => { Look(); timer.Start(); };
        Closed += (_, _) =>
        {
            timer.Stop();
            model.Recorder.CapturePressed -= Take;
            key.Dispose();
            _done.TrySetResult(null);
        };
    }

    void Look()
    {
        if (_model.Desktop is not { } desk || desk.MousePosition() is not var (x, y)) return;
        var spot = new Area(x, y, 1, 1).Within(desk.Screens());
        if (spot.IsEmpty) return;
        var c = desk.Look(spot)[0, 0];
        _now = (x, y, c);
        _place.Text = $"X: {x}    Y: {y}";
        _code.Text = c.ToHex();
        _patch.Background = new SolidColorBrush(Avalonia.Media.Color.FromRgb(c.R, c.G, c.B));
    }

    public Task<(int X, int Y, Rgb Color)?> Pick()
    {
        Show();
        return _done.Task!;
    }
}

/// <summary>A dark sheet over each screen, on which an area is dragged.</summary>
sealed class AreaCover : Window
{
    static readonly IBrush Shade = new SolidColorBrush(Color.Parse("#66000000")), Inside = new SolidColorBrush(Color.Parse("#333D9BE9"));

    sealed class Sheet : Control
    {
        public Rect? Marked;
        public override void Render(DrawingContext dc)
        {
            dc.DrawRectangle(Shade, null, new Rect(Bounds.Size));
            if (Marked is { } r) dc.DrawRectangle(Inside, new Pen(Ui.Accent, 2), r);
            else dc.DrawText(new FormattedText("Drag over the area. Esc cancels.", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Inter"), 22, Brushes.White), new Point(40, 40));
        }
    }

    AreaCover(PixelRect screen, double scale, IDesktop desk, Action<Area?> done)
    {
        SystemDecorations = SystemDecorations.None;
        (Topmost, ShowInTaskbar, CanResize, WindowStartupLocation, Background) = (true, false, false, WindowStartupLocation.Manual, Brushes.Transparent);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        (Position, Width, Height, Cursor) = (screen.Position, screen.Width / scale, screen.Height / scale, new Cursor(StandardCursorType.Cross));
        var sheet = new Sheet();
        Content = sheet;
        (int X, int Y)? start = null;
        Point from = default;
        // Real pixels come from Windows, because every screen can have its own scale.
        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                done(null);
                return;
            }
            (start, from) = (desk.MousePosition(), e.GetPosition(sheet));
        };
        PointerMoved += (_, e) =>
        {
            if (start == null) return;
            sheet.Marked = new Rect(from, e.GetPosition(sheet)).Normalize();
            sheet.InvalidateVisual();
        };
        PointerReleased += (_, _) =>
        {
            if (start is not var (x, y) || desk.MousePosition() is not var (x2, y2)) return;
            start = null;
            done(new Area(Math.Min(x, x2), Math.Min(y, y2), Math.Abs(x2 - x), Math.Abs(y2 - y)));
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) done(null); };
    }

    public static async Task<Area?> Drag(Screens screens, IDesktop desk)
    {
        var done = new TaskCompletionSource<Area?>();
        var covers = screens.All.Select(s => new AreaCover(s.Bounds, s.Scaling, desk, a => done.TrySetResult(a))).ToList();
        foreach (var c in covers)
        {
            c.Closed += (_, _) => done.TrySetResult(null);
            c.Show();
        }
        covers.FirstOrDefault()?.Activate();
        if (covers.Count == 0) return null;
        var area = await done.Task;
        foreach (var c in covers) c.Close();
        return area;
    }
}
