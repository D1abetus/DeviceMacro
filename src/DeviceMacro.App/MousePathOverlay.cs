using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>
/// Draws the way of the mouse on one screen while the Macro Recorder plays, or before that when the person asks: blue where it is going to go, and orange over it where it has been. The mouse goes through it, it never takes the keyboard,
/// and what reads the screen does not see it, so that a macro never finds its own path instead of an image, text or color.
/// </summary>
public sealed partial class MousePathOverlay : Window
{
    /// <summary>For how many milliseconds the path stays after the macro has ended.</summary>
    internal static int Linger { get; set; } = 2000;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetLayeredWindowAttributes(nint window, uint color, byte alpha, uint what);

    sealed class Sheet(MousePathOverlay window) : Control
    {
        const string Blue = "#3D9BE9";
        static readonly Color Orange = Color.Parse("#F59E42");
        static readonly IBrush Fill = new SolidColorBrush(Orange), Inside = new SolidColorBrush(Orange, 0.35), InsideAhead = new SolidColorBrush(Color.Parse(Blue), 0.25), Random = new SolidColorBrush(Color.Parse(Blue), 0.3);
        // The dark edge keeps the path in sight on light and orange backgrounds too.
        static readonly IPen Edge = Round("#A0000000", 6), Line = Round("#F59E42", 3), LineAhead = Round(Blue, 3);

        static Pen Round(string color, double width) => new(new SolidColorBrush(Color.Parse(color)), width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

        public PathPoint[] Points = [];
        public PathAhead Ahead = PathAhead.None;

        public override void Render(DrawingContext dc)
        {
            dc.DrawGeometry(Random, null, Shape(Ahead.Areas, true));
            Way(dc, Ahead.Lines, LineAhead, InsideAhead);
            Way(dc, [Points], Line, Inside);
            if (Points.Length > 0) dc.DrawEllipse(Fill, null, At(Points[^1]), 5, 5);
        }

        Point At(PathPoint p) => window.PointToClient(new PixelPoint(p.X, p.Y));

        StreamGeometry Shape(PathPoint[][] lines, bool filled)
        {
            var shape = new StreamGeometry();
            using var g = shape.Open();
            // Areas on top of each other are one area.
            g.SetFillRule(FillRule.NonZero);
            foreach (var line in lines)
            {
                if (line.Length == 0) continue;
                g.BeginFigure(At(line[0]), filled);
                foreach (var p in line.AsSpan(1)) g.LineTo(At(p));
                g.EndFigure(filled);
            }
            return shape;
        }

        void Way(DrawingContext dc, PathPoint[][] lines, IPen pen, IBrush inside)
        {
            var way = Shape(lines, false);
            dc.DrawGeometry(null, Edge, way);
            dc.DrawGeometry(null, pen, way);
            foreach (var p in lines.SelectMany(l => l))
            {
                if (!p.Click) continue;
                dc.DrawEllipse(null, Edge, At(p), 11, 11);
                dc.DrawEllipse(inside, pen, At(p), 11, 11);
            }
        }
    }

    readonly Sheet _sheet;
    readonly PixelRect _screen;

    MousePathOverlay(PixelRect screen, double scale)
    {
        _screen = screen;
        Title = "DeviceMacro: mouse path";
        SystemDecorations = SystemDecorations.None;
        (Topmost, ShowActivated, ShowInTaskbar, CanResize, IsHitTestVisible, WindowStartupLocation, Background) = (true, false, false, false, false, WindowStartupLocation.Manual, Brushes.Transparent);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        // One row short of the whole screen, because Windows takes a window of the full size for a full screen game.
        (Position, Width, Height) = (screen.Position, screen.Width / scale, (screen.Height - 1) / scale);
        const uint letsMouseThrough = 0x20, toolWindow = 0x80, layered = 0x80000, noActivate = 0x08000000;
        if (OperatingSystem.IsWindows()) Win32Properties.AddWindowStylesCallback(this, (style, extended) => (style, extended | letsMouseThrough | toolWindow | layered | noActivate));
        Content = _sheet = new Sheet(this);
    }

    /// <summary>Before it is shown. False when it would cover the screen or be seen by what reads the screen, which Windows before version 2004 can't prevent.</summary>
    bool Prepare()
    {
        if (!OperatingSystem.IsWindows()) return true;
        const uint opaque = 2;
        if (TryGetPlatformHandle() is not { Handle: var handle } its) return false;
        // The windows of the tests are not real ones.
        if (its.HandleDescriptor != "HWND") return true;
        if (ActualTransparencyLevel != WindowTransparencyLevel.Transparent) return false;
        // A layered window stays unseen until it is told how see-through it is.
        SetLayeredWindowAttributes(handle, 0, 255, opaque);
        return HideFromScreenReading(true);
    }

    internal bool HideFromScreenReading(bool hide) => TryGetPlatformHandle()?.Handle is { } handle && Windows.HideFromScreenReading(handle, hide);

    internal PathPoint[] Drawn => _sheet.Points;

    internal PathAhead DrawnAhead => _sheet.Ahead;

    void Draw(PathPoint[] points, PathAhead ahead)
    {
        (_sheet.Points, _sheet.Ahead) = (points, ahead);
        _sheet.InvalidateVisual();
    }

    internal static List<Screen> AllScreens()
    {
        // Only a window can tell which screens there are.
        var asks = new Window();
        List<Screen> all = [.. asks.Screens.All];
        asks.Close();
        return all;
    }

    /// <summary>Draws on every screen where the path has been or is going to go. False when this computer can't show it.</summary>
    static bool Draw(List<MousePathOverlay> open, List<Screen> screens, PathPoint[] points, PathAhead ahead, Action<MousePathOverlay>? shown = null)
    {
        foreach (var w in open) w.Draw(points, ahead);
        foreach (var s in screens)
        {
            bool On(PathPoint p) => s.Bounds.Contains(new PixelPoint(p.X, p.Y));
            if (open.Any(w => w._screen == s.Bounds) || !points.Any(On) && !ahead.Lines.Concat(ahead.Areas).Any(l => l.Any(On))) continue;
            var w = new MousePathOverlay(s.Bounds, s.Scaling);
            if (!w.Prepare())
            {
                w.Close();
                return false;
            }
            open.Add(w);
            w.Draw(points, ahead);
            w.Show();
            shown?.Invoke(w);
        }
        return true;
    }

    const string TooOld = "The Mouse Path Overlay can't be shown on this computer. It needs Windows 10 version 2004 or newer.";

    /// <summary>All the movements of a macro that is not playing.</summary>
    internal sealed class Preview(AppModel model, Action<MousePathOverlay>? shown = null)
    {
        readonly List<MousePathOverlay> _open = [];

        /// <summary>Draws the macro as it is now. What is wrong, or an empty text.</summary>
        public string Show(Macro macro)
        {
            // Nothing is played, so it is not known which window would be in front or where the mouse would begin.
            var ahead = PathPlan.Of(macro, model.Config.Macros.Append(macro).DistinctBy(m => m.Id).ToDictionary(m => m.Id), null, null);
            if (ahead.Lines.Length == 0)
            {
                Hide();
                return "This macro has no mouse movements that are known before it plays.";
            }
            if (Draw(_open, AllScreens(), [], ahead, shown)) return "";
            Hide();
            return TooOld;
        }

        public void Hide()
        {
            foreach (var w in _open) w.Close();
            _open.Clear();
        }
    }

    /// <summary>Shows the path of what the Macro Recorder plays, when its settings ask for it.</summary>
    public static void Watch(AppModel model, Action<MousePathOverlay>? shown = null)
    {
        var open = new List<MousePathOverlay>();
        List<Screen> screens = [];
        MousePath? path = null;
        int version = 0;
        long? ended = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        void End()
        {
            timer.Stop();
            foreach (var w in open) w.Close();
            open.Clear();
            path = null;
        }
        timer.Tick += (_, _) =>
        {
            if (path == null) return;
            if (path.Version is var now && now != version)
            {
                version = now;
                if (!Draw(open, screens, path.Points, path.Ahead, shown))
                {
                    End();
                    model.Say(TooOld);
                    return;
                }
            }
            if (ended is { } since && Environment.TickCount64 - since >= Linger) End();
        };
        model.Recorder.StateChanged += () =>
        {
            if (model.Recorder.State == RecorderState.Idle)
            {
                ended = Environment.TickCount64;
                return;
            }
            // Another window started or ended something.
            if (path != null && ended == null && model.Recorder.Path == path) return;
            End();
            if (model.Recorder.State != RecorderState.Playing || model.Recorder.Path is not { } next) return;
            (path, version, ended, screens) = (next, 0, null, AllScreens());
            timer.Start();
        };
    }

    /// <summary>Used when a version is built: tries on a real Windows that the path is seen, that the mouse goes through it and that reading the screen leaves it out.</summary>
    internal static async Task Check()
    {
        void Must(bool so, string what) { if (!so) throw new InvalidOperationException($"Mouse path: {what}"); }
        var desk = new WindowsDesktop();
        int presses = 0;
        var behind = new Window
        {
            SystemDecorations = SystemDecorations.None, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual, Position = new(100, 100), Width = 400, Height = 300, Background = Brushes.Blue
        };
        behind.PointerPressed += (_, _) => presses++;
        behind.Show();
        await Task.Delay(1000);
        var open = new List<MousePathOverlay>();
        Must(Draw(open, AllScreens(), [new(120, 200), new(400, 200), new(400, 300, true)], new([[new(120, 200), new(400, 200)], [new(120, 260), new(390, 260)]], [])), "it can't be shown");
        await Task.Delay(1500);
        Must(open.Count == 1, "no window");
        var area = new Area(110, 110, 300, 200);
        bool Seen(string color) => desk.Look(area).Find(Rgb.TryParse(color, out var c) ? c : default, 12) != null;
        Must(Seen("#0000FF"), "what is behind it is not seen");
        Must(!Seen("#F59E42") && !Seen("#3D9BE9"), "reading the screen sees it");
        Must(open[0].HideFromScreenReading(false), "it can't be brought into sight");
        await Task.Delay(1000);
        Must(Seen("#F59E42"), "it is not drawn");
        Must(Seen("#3D9BE9"), "what comes next is not drawn");
        Must(Seen("#0000FF"), "it covers the screen");
        var send = new WindowsInput();
        send.MoveMouse(300, 200);
        await Task.Delay(200);
        send.Mouse(MouseButton.Left, true);
        send.Mouse(MouseButton.Left, false);
        await Task.Delay(500);
        Must(presses == 1, $"the window behind it got {presses} clicks instead of one");
        // Reading text blacks out the app's own windows, but not everything below this one.
        behind.Close();
        await Task.Delay(300);
        byte[] pixels = new byte[area.Width * area.Height * 4];
        pixels.AsSpan().Fill(255);
        Windows.HideOurs(area, pixels);
        Must(pixels.All(p => p == 255), "it hides the screen from reading text");
        foreach (var w in open) w.Close();
        Log.Write("Check: mouse path works");
        await CheckLetThrough();
    }

    /// <summary>The same for an ordinary window, which the Macro Recorder can keep in sight while it plays.</summary>
    static async Task CheckLetThrough()
    {
        void Must(bool so, string what) { if (!so) throw new InvalidOperationException($"Window in sight: {what}"); }
        var desk = new WindowsDesktop();
        var send = new WindowsInput();
        var area = new Area(150, 180, 200, 100);
        int behindPresses = 0, frontPresses = 0;
        var behind = new Window { SystemDecorations = SystemDecorations.None, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual, Position = new(100, 100), Width = 400, Height = 300, Background = Brushes.Blue };
        var front = new Window { Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual, Position = new(100, 100), Width = 400, Height = 300, Background = Brushes.Lime };
        behind.PointerPressed += (_, _) => behindPresses++;
        front.PointerPressed += (_, _) => frontPresses++;
        behind.Show();
        await Task.Delay(500);
        front.Show();
        await Task.Delay(1000);
        bool Seen(string color) => desk.Look(area).Find(Rgb.TryParse(color, out var c) ? c : default, 12) != null;
        async Task Click()
        {
            send.MoveMouse(250, 230);
            await Task.Delay(200);
            send.Mouse(MouseButton.Left, true);
            send.Mouse(MouseButton.Left, false);
            await Task.Delay(500);
        }
        Must(Seen("#00FF00") && !Seen("#0000FF"), "it is not in front");
        nint handle = front.TryGetPlatformHandle()!.Handle;
        Windows.LetThrough(handle, true);
        await Task.Delay(1000);
        Must(Seen("#0000FF") && !Seen("#00FF00"), "reading the screen does not see through it");
        // Seen by the reading for a moment, which tells that people see it all the time.
        Must(Windows.HideFromScreenReading(handle, false), "it can't be brought into sight");
        await Task.Delay(1000);
        Must(Seen("#00FF00") && !Seen("#0000FF"), "it is not drawn");
        await Click();
        Must((behindPresses, frontPresses) == (1, 0), $"a click went {behindPresses} times to the window behind it and {frontPresses} times to it");
        // The click brought the other window to the front.
        front.Topmost = false;
        front.Topmost = true;
        Windows.LetThrough(handle, false);
        await Task.Delay(1000);
        Must(Seen("#00FF00") && !Seen("#0000FF"), "it is not drawn afterwards");
        await Click();
        Must((behindPresses, frontPresses) == (1, 1), $"afterwards a click went {behindPresses - 1} times to the window behind it and {frontPresses} times to it");
        front.Close();
        behind.Close();
        Log.Write("Check: window in sight works");
    }
}
