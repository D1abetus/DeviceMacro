using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>
/// Draws the way of the mouse on one screen while the Macro Recorder plays. The mouse goes through it, it never takes the keyboard,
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
        static readonly Color Orange = Color.Parse("#F59E42");
        static readonly IBrush Fill = new SolidColorBrush(Orange), Inside = new SolidColorBrush(Orange, 0.35);
        // The dark edge keeps the path in sight on light and orange backgrounds too.
        static readonly IPen Edge = Round("#A0000000", 6), Line = Round("#F59E42", 3);

        static Pen Round(string color, double width) => new(new SolidColorBrush(Color.Parse(color)), width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

        public PathPoint[] Points = [];

        public override void Render(DrawingContext dc)
        {
            if (Points.Length == 0) return;
            Point At(PathPoint p) => window.PointToClient(new PixelPoint(p.X, p.Y));
            var way = new StreamGeometry();
            using (var g = way.Open())
            {
                g.BeginFigure(At(Points[0]), false);
                foreach (var p in Points.AsSpan(1)) g.LineTo(At(p));
                g.EndFigure(false);
            }
            dc.DrawGeometry(null, Edge, way);
            dc.DrawGeometry(null, Line, way);
            foreach (var p in Points)
            {
                if (!p.Click) continue;
                dc.DrawEllipse(null, Edge, At(p), 11, 11);
                dc.DrawEllipse(Inside, Line, At(p), 11, 11);
            }
            dc.DrawEllipse(Fill, null, At(Points[^1]), 5, 5);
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

    void Draw(PathPoint[] points)
    {
        _sheet.Points = points;
        _sheet.InvalidateVisual();
    }

    /// <summary>Draws on every screen where the path has been. False when this computer can't show it.</summary>
    internal static bool Draw(List<MousePathOverlay> open, PathPoint[] points, Action<MousePathOverlay>? shown = null)
    {
        foreach (var w in open) w.Draw(points);
        if (points.All(p => open.Any(w => w._screen.Contains(new PixelPoint(p.X, p.Y))))) return true;
        // Only a window can tell which screens there are.
        var asks = new Window();
        var screens = asks.Screens.All.Where(s => open.All(w => w._screen != s.Bounds) && points.Any(p => s.Bounds.Contains(new PixelPoint(p.X, p.Y)))).ToList();
        asks.Close();
        foreach (var s in screens)
        {
            var w = new MousePathOverlay(s.Bounds, s.Scaling);
            if (!w.Prepare())
            {
                w.Close();
                return false;
            }
            open.Add(w);
            w.Draw(points);
            w.Show();
            shown?.Invoke(w);
        }
        return true;
    }

    /// <summary>Shows the path of what the Macro Recorder plays, when its settings ask for it.</summary>
    public static void Watch(AppModel model, Action<MousePathOverlay>? shown = null)
    {
        var open = new List<MousePathOverlay>();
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
                if (!Draw(open, path.Points, shown))
                {
                    End();
                    model.Say("The Mouse Path Overlay can't be shown on this computer. It needs Windows 10 version 2004 or newer.");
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
            End();
            if (model.Recorder.State != RecorderState.Playing || model.Recorder.Path is not { } next) return;
            (path, version, ended) = (next, 0, null);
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
        Must(Draw(open, [new(120, 200), new(400, 200), new(400, 300, true)]), "it can't be shown");
        await Task.Delay(1500);
        Must(open.Count == 1, "no window");
        var area = new Area(110, 110, 300, 200);
        bool Seen(string color) => desk.Look(area).Find(Rgb.TryParse(color, out var c) ? c : default, 12) != null;
        Must(Seen("#0000FF"), "what is behind it is not seen");
        Must(!Seen("#F59E42"), "reading the screen sees it");
        Must(open[0].HideFromScreenReading(false), "it can't be brought into sight");
        await Task.Delay(1000);
        Must(Seen("#F59E42"), "it is not drawn");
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
