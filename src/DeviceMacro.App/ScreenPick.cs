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

    /// <summary>The person draws an area while a macro waits. What the macro types next goes to the same program as before.</summary>
    public static async Task<Area?> ForMacro(IDesktop desk, int timeout, CancellationToken stop)
    {
        nint before = Windows.Front();
        try { return await Dispatcher.UIThread.InvokeAsync(() => AreaCover.Draw(desk, timeout, stop)); }
        finally { await Task.Run(() => Windows.GiveFront(before), CancellationToken.None); }
    }

    const string ScrollText = "Drag over the part that scrolls. Then leave the mouse alone until the image is ready.\nEsc or moving the mouse stops it and keeps what was captured.";

    /// <summary>For a shortcut that was pressed in any program. Nothing is moved out of the way: what is on the screen is what the person wants.</summary>
    /// <param name="stays">The program in front stays there also after a capture.</param>
    /// <returns>The picture, and what the person should know about it. Null when they gave up.</returns>
    public static async Task<(Picture Picture, string Tells)?> Anywhere(AppModel model, HotKeys.Use use, bool stays)
    {
        if (model.Desktop is not { } desk) return null;
        var all = desk.Screens();
        // As it was when the shortcut was pressed. An open menu closes when the cover comes.
        var picture = await Task.Run(() => desk.Look(all));
        if (use == HotKeys.Use.ScreenAll) return (picture, "");
        bool scrolls = use == HotKeys.Use.ScreenScroll;
        nint before = Windows.Front();
        if (await AreaCover.Draw(desk, 0, CancellationToken.None, scrolls ? ScrollText : "Drag over the area. Esc cancels.") is { } drawn && drawn.Within(all) is { IsEmpty: false } area)
        {
            (Picture, string)? taken = null;
            if (!scrolls) taken = (picture.Cut(area with { X = area.X - all.X, Y = area.Y - all.Y }), "");
            else if (area.Width >= 20 && area.Height >= 60 && await Scroll(model, desk, area) is var (p, why)) taken = (p, Images.ImagePart.AfterScroll(p, why));
            if (taken != null && !stays) return taken;
            await Task.Run(() => Windows.GiveFront(before));
            return taken;
        }
        await Task.Run(() => Windows.GiveFront(before));
        return null;
    }

    static async Task<(Picture Picture, Images.ScrollCapture.End Why)> Scroll(AppModel model, IDesktop desk, Area area)
    {
        // With Shift the wheel goes sideways, and with Ctrl it zooms.
        for (int i = 0; i < 300 && HotKeys.ModifiersDown(); i++) await Task.Delay(10);
        return await Task.Run(() => Images.ScrollCapture.Take(desk, model.Input, model.Watcher, area));
    }

    /// <summary>The person drags over a place that scrolls, and it is captured from there to its end.</summary>
    public static Task<(Picture Picture, Images.ScrollCapture.End Why)?> Scrolling(Control from, AppModel model) => Behind<(Picture, Images.ScrollCapture.End)?>(from, async () =>
    {
        if (model.Desktop is not { } desk || TopLevel.GetTopLevel(from) is not { Screens: { } screens }) return null;
        if (await AreaCover.Drag(screens, desk, ScrollText) is not { } area) return null;
        area = area.Within(desk.Screens());
        if (area.Width < 20 || area.Height < 60) return null;
        // The dark cover goes away first.
        await Task.Delay(Settle);
        return await Scroll(model, desk, area);
    });

    /// <summary>The person drags over an area. Null when they gave up.</summary>
    public static Task<(Area Area, Picture Picture)?> Area(Control from, AppModel model) => Behind<(Area, Picture)?>(from, async () =>
    {
        if (model.Desktop is not { } desk || TopLevel.GetTopLevel(from) is not { Screens: { } screens }) return null;
        // Taken before the dark cover is on top of it.
        var all = desk.Screens();
        Picture picture;
        try { picture = desk.Look(all); }
        // Windows does not let the screen be read while it is locked, for example.
        catch (Exception e) when (e is ExternalException or InvalidOperationException)
        {
            Log.Write($"The screen could not be read: {e.Message}");
            return null;
        }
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
        Rgb c;
        try { c = desk.Look(spot)[0, 0]; }
        // Windows does not let the screen be read while it is locked or asks for the administrator's permission.
        catch (Exception e) when (e is ExternalException or InvalidOperationException) { return; }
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
        public string Text = "Drag over the area. Esc cancels.";
        public override void Render(DrawingContext dc)
        {
            dc.DrawRectangle(Shade, null, new Rect(Bounds.Size));
            if (Marked is { } r) dc.DrawRectangle(Inside, new Pen(Ui.Accent, 2), r);
            else dc.DrawText(new FormattedText(Text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Inter"), 22, Brushes.White), new Point(40, 40));
        }
    }

    readonly Sheet _sheet = new();
    bool _dragging;

    AreaCover(PixelRect screen, double scale, IDesktop desk, Action<Area?> done)
    {
        SystemDecorations = SystemDecorations.None;
        (Topmost, ShowInTaskbar, CanResize, WindowStartupLocation, Background) = (true, false, false, WindowStartupLocation.Manual, Brushes.Transparent);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        (Position, Width, Height, Cursor) = (screen.Position, screen.Width / scale, screen.Height / scale, new Cursor(StandardCursorType.Cross));
        var sheet = _sheet;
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
            _dragging = true;
        };
        PointerMoved += (_, e) =>
        {
            if (start == null) return;
            sheet.Marked = new Rect(from, e.GetPosition(sheet)).Normalize();
            sheet.InvalidateVisual();
        };
        PointerCaptureLost += (_, _) => _dragging = false;
        PointerReleased += (_, _) =>
        {
            _dragging = false;
            if (start is not var (x, y) || desk.MousePosition() is not var (x2, y2)) return;
            start = null;
            done(new Area(Math.Min(x, x2), Math.Min(y, y2), Math.Abs(x2 - x), Math.Abs(y2 - y)));
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) done(null); };
    }

    /// <summary>Two macros can't have the screen at the same time.</summary>
    static readonly SemaphoreSlim One = new(1);
    /// <summary>The sheets that are on the screens for a macro now.</summary>
    internal static IReadOnlyList<AreaCover> Shown { get; private set; } = [];

    /// <summary>For a macro: the person draws an area. Null when they gave up or did not begin in time. What was begun in time can be finished.</summary>
    /// <param name="timeout">In milliseconds. 0 is without a limit.</param>
    /// <param name="tells">What the person reads on it, or null for the text about a macro.</param>
    public static async Task<Area?> Draw(IDesktop desk, int timeout, CancellationToken stop, string? tells = null)
    {
        await One.WaitAsync(stop);
        List<AreaCover> covers = [];
        try
        {
            var done = new TaskCompletionSource<Area?>(TaskCreationOptions.RunContinuationsAsynchronously);
            // A click without dragging is not an area, and the person can try again.
            Shown = covers = [.. MousePathOverlay.AllScreens().Select(s => new AreaCover(s.Bounds, s.Scaling, desk, a =>
            {
                if (a is not { Width: < 4 } and not { Height: < 4 }) done.TrySetResult(a);
            }))];
            if (covers.Count == 0) return null;
            long start = Environment.TickCount64;
            void Tick()
            {
                long left = timeout - (Environment.TickCount64 - start);
                if (timeout > 0 && left <= 0 && !covers.Any(c => c._dragging)) done.TrySetResult(null);
                string text = (tells ?? "Drag over the area for the macro. Esc or a right click gives up.") + (timeout > 0 && left > 0 ? $"\nTime left: {MacroText.Time((int)((left + 999) / 1000 * 1000))}" : "");
                foreach (var c in covers.Where(c => c._sheet.Text != text))
                {
                    c._sheet.Text = text;
                    c._sheet.InvalidateVisual();
                }
            }
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (_, _) => Tick();
            using var stops = stop.Register(() => done.TrySetResult(null));
            Tick();
            foreach (var c in covers)
            {
                c.Closed += (_, _) => done.TrySetResult(null);
                c.Show();
            }
            covers[0].Activate();
            // Another program is in front, and Windows would leave the keyboard to it. Then Esc would go there too.
            if (covers[0].TryGetPlatformHandle() is { Handle: var sheet }) _ = Task.Run(() => Windows.GiveFront(sheet), CancellationToken.None);
            timer.Start();
            try { return await done.Task; }
            finally { timer.Stop(); }
        }
        finally
        {
            foreach (var c in covers) c.Close();
            Shown = [];
            // The sheets must be gone from the screen before it is read.
            if (covers.Count > 0) await Task.Delay(ScreenPick.Settle, CancellationToken.None);
            One.Release();
        }
    }

    /// <param name="text">What the person reads on it, or null for the usual.</param>
    public static async Task<Area?> Drag(Screens screens, IDesktop desk, string? text = null)
    {
        var done = new TaskCompletionSource<Area?>();
        var covers = screens.All.Select(s => new AreaCover(s.Bounds, s.Scaling, desk, a => done.TrySetResult(a))).ToList();
        foreach (var c in covers)
        {
            if (text != null) c._sheet.Text = text;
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
