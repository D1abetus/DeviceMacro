using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>A circle of macros at the mouse. Pointing at one and letting go of the shortcut plays it. It never takes the keyboard from the program in front.</summary>
public sealed class WheelWindow : Window
{
    const double Side = 440, Outer = 212, Hole = 52;
    /// <summary>A shortcut that was only tapped leaves the wheel open for a click.</summary>
    const int Tap = 250;

    readonly Circle _circle;
    readonly (int X, int Y) _middle;
    readonly IDesktop _desktop;
    readonly Func<bool>? _held;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(15) };
    readonly long _opened = Environment.TickCount64;
    readonly IDisposable? _watch;
    bool _waits, _done;

    /// <summary>The place that was chosen, or null when none was. Called once.</summary>
    public event Action<int?>? Chosen;
    internal int? Pointed => _circle.Pointed;

    /// <param name="at">Where the mouse is.</param>
    /// <param name="held">Whether the shortcut is still down. Null waits for a click.</param>
    public WheelWindow(IReadOnlyList<string?> names, (int X, int Y) at, IDesktop desktop, IInputWatcher? watcher, Func<bool>? held)
    {
        (_middle, _desktop, _held, _waits) = (at, desktop, held, held == null);
        Title = "DeviceMacro: wheel menu";
        SystemDecorations = SystemDecorations.None;
        (Topmost, ShowActivated, ShowInTaskbar, CanResize, WindowStartupLocation, Background) = (true, false, false, false, WindowStartupLocation.Manual, Brushes.Transparent);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        (Width, Height) = (Side, Side);
        const uint toolWindow = 0x80, noActivate = 0x08000000;
        if (OperatingSystem.IsWindows()) Win32Properties.AddWindowStylesCallback(this, (style, extended) => (style, extended | toolWindow | noActivate));
        Content = _circle = new Circle(names);
        Place();
        Opened += (_, _) => Place();
        _timer.Tick += (_, _) => Look();
        _timer.Start();
        // The click chooses, so the program under the wheel must not get it.
        _watch = watcher?.Watch(true, true, e =>
        {
            if (e.Ours || !_waits) return false;
            if (e is { Kind: SeenKind.Button, Button: Core.MouseButton.Left })
            {
                if (!e.Down) Dispatcher.UIThread.Post(() => End(true));
                return true;
            }
            if (e is { Kind: SeenKind.Button, Down: true } or { Kind: SeenKind.Key, Down: true, Key: "Escape" })
            {
                Dispatcher.UIThread.Post(() => End(false));
                return e.Kind == SeenKind.Key;
            }
            return false;
        });
        Closed += (_, _) => End(false);
    }

    double Scale => Screens.ScreenFromPoint(new(_middle.X, _middle.Y))?.Scaling ?? 1;

    void Place()
    {
        int half = (int)(Side / 2 * Scale);
        Position = new(_middle.X - half, _middle.Y - half);
    }

    internal void Look()
    {
        if (_done || _desktop.MousePosition() is not var (x, y)) return;
        int? now = WheelPlace.At((x - _middle.X) / Scale, (y - _middle.Y) / Scale, Hole);
        if (now != _circle.Pointed)
        {
            _circle.Pointed = now;
            _circle.InvalidateVisual();
        }
        if (_waits || _held!()) return;
        if (now == null && Environment.TickCount64 - _opened < Tap) _waits = true;
        else End(true);
    }

    void End(bool choose)
    {
        if (_done) return;
        _done = true;
        _timer.Stop();
        _watch?.Dispose();
        int? place = choose ? _circle.Pointed : null;
        Close();
        Chosen?.Invoke(place);
    }

    sealed class Circle(IReadOnlyList<string?> names) : Control
    {
        public int? Pointed;

        public override void Render(DrawingContext dc)
        {
            var middle = new Point(Side / 2, Side / 2);
            var (panel, line) = (new SolidColorBrush(Color.FromArgb(238, 24, 26, 30)), new Pen(new SolidColorBrush(Color.Parse("#4A515B")), 1.5));
            for (int i = 0; i < WheelPlace.Count; i++)
            {
                double from = (i - 0.5) * Math.Tau / WheelPlace.Count, to = from + Math.Tau / WheelPlace.Count;
                Point At(double angle, double far) => new(middle.X + Math.Sin(angle) * far, middle.Y - Math.Cos(angle) * far);
                var shape = new StreamGeometry();
                using (var g = shape.Open())
                {
                    g.BeginFigure(At(from, Hole), true);
                    g.LineTo(At(from, Outer));
                    g.ArcTo(At(to, Outer), new(Outer, Outer), 0, false, SweepDirection.Clockwise);
                    g.LineTo(At(to, Hole));
                    g.ArcTo(At(from, Hole), new(Hole, Hole), 0, false, SweepDirection.CounterClockwise);
                    g.EndFigure(true);
                }
                bool here = i == Pointed && names[i] != null;
                dc.DrawGeometry(here ? Ui.DarkAccent : panel, line, shape);
                if (names[i] is not { } name) continue;
                var text = new FormattedText(name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new(FontFamily, FontStyle.Normal, here ? FontWeight.SemiBold : FontWeight.Normal), 14, Brushes.White)
                    { MaxTextWidth = 104, MaxLineCount = 3, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center };
                var at = At(i * Math.Tau / WheelPlace.Count, (Hole + Outer) / 2 + 12);
                dc.DrawText(text, new(at.X - 52, at.Y - text.Height / 2));
            }
        }

        static FontFamily FontFamily => Avalonia.Media.FontFamily.Default;
    }
}
