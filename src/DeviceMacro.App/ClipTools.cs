using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace DeviceMacro.App;

/// <summary>The picture buttons of ClipMacro, placed as in other sound editors. The macro editor has some of them too.</summary>
static class ClipTools
{
    // Drawn on 20 by 20. The filled ones have no lines.
    public const string Play = "M4,2 L18,10 L4,18 Z", PlayPart = "M7,4 L16,10 L7,16 Z M1,2 H3 V18 H1 Z M17,2 H19 V18 H17 Z", Stop = "M3,3 H17 V17 H3 Z", Pause = "M4,3 H8 V17 H4 Z M12,3 H16 V17 H12 Z",
        Start = "M2,2 H5 V18 H2 Z M18,2 V18 L6,10 Z", End = "M15,2 H18 V18 H15 Z M2,2 V18 L14,10 Z", Record = "M10,2 A8,8 0 1 1 9.99,2 Z", Last = "M10,1.5 A8.5,8.5 0 1 1 2.2,6.7 L4.1,7.5 A6.5,6.5 0 1 0 10,3.5 V6 L5.8,2.8 L10,-0.4 Z M9,7 H11 V10.6 L13.6,12.6 L12.4,14.2 L9,11.6 Z",
        Cut = "M6,2 L13,13 M14,2 L7,13 M7,15.5 A2.5,2.5 0 1 1 2,15.5 A2.5,2.5 0 1 1 7,15.5 M18,15.5 A2.5,2.5 0 1 1 13,15.5 A2.5,2.5 0 1 1 18,15.5",
        Copy = "M7,6 H17 V18 H7 Z M13,6 V2 H3 V14 H7", Paste = "M7,3 H4 V18 H16 V3 H13 M7,1.5 H13 V5 H7 Z M7.5,9.5 H12.5 M7.5,13 H12.5", Delete = "M3,5 H17 M8,5 V2 H12 V5 M5,5 L6,18 H14 L15,5 M8.5,8.5 V14.5 M11.5,8.5 V14.5",
        Keep = "M1,10 H3 M17,10 H19 M6,2 V18 M14,2 V18 M8.5,7 V13 M11.5,5 V15", Silence = "M1,7 V13 M4,4 V16 M7,10 H13 M16,4 V16 M19,7 V13",
        Edit = "M2.5,17.5 L3.5,13 L13,3.5 A1.4,1.4 0 0 1 15,3.5 L16.5,5 A1.4,1.4 0 0 1 16.5,7 L7,16.5 Z M11,5.5 L14.5,9", SelectAll = "M2,5 V2 H5 M8.5,2 H11.5 M15,2 H18 V5 M18,8.5 V11.5 M18,15 V18 H15 M11.5,18 H8.5 M5,18 H2 V15 M2,11.5 V8.5 M6,7 H14 M6,10 H14 M6,13 H14",
        Undo = "M7,3 L2.5,7.5 L7,12 M3,7.5 H12 A4.5,4.5 0 0 1 12,16.5 H7", Redo = "M13,3 L17.5,7.5 L13,12 M17,7.5 H8 A4.5,4.5 0 0 0 8,16.5 H13",
        Label = "M4,18 V3 H17 L14,7 L17,11 H4", AutoLevel = "M2,3 H18 M2,17 H18 M6,14 V6 M3.5,8.5 L6,6 L8.5,8.5 M14,6 V14 M11.5,11.5 L14,14 L16.5,11.5", RemoveSilence = "M1,15 H19 M5.5,6.5 H14.5", Longer = "M2,3 V17 M18,3 V17 M5,10 H15 M7.5,7 L4.5,10 L7.5,13 M12.5,7 L15.5,10 L12.5,13 M10,5 V15", SelectTool = "M7,2 H9 M11,2 H13 M10,3 V17 M7,18 H9 M11,18 H13 M8,2 L10,3.5 L12,2 M8,18 L10,16.5 L12,18", Envelope = "M2,14 L8,6 L13,11 L18,4 M6.5,4.5 H9.5 V7.5 H6.5 Z M11.5,9.5 H14.5 V12.5 H11.5 Z M2,18 H18",
        ZoomIn = "M14,8 A6,6 0 1 1 2,8 A6,6 0 1 1 14,8 M12.5,12.5 L18,18 M5,8 H11 M8,5 V11", ZoomOut = "M14,8 A6,6 0 1 1 2,8 A6,6 0 1 1 14,8 M12.5,12.5 L18,18 M5,8 H11",
        ZoomPart = "M2,3 V17 M18,3 V17 M5,10 H15 M8,7 L5,10 L8,13 M12,7 L15,10 L12,13", ZoomAll = "M2,7 V2 H7 M13,2 H18 V7 M18,13 V18 H13 M7,18 H2 V13";

    static readonly IBrush Picture = Themes.Tone("#DDE3EA");

    /// <param name="big">With its name below the picture.</param>
    public static Button Tool(string name, string shape, string tip, Action click, bool big = false, IBrush? fill = null)
    {
        double size = big ? 20 : 15;
        var picture = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(shape), Width = size, Height = size, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
        if (big) picture.Fill = fill ?? Picture;
        else (picture.Stroke, picture.StrokeThickness, picture.StrokeLineCap, picture.StrokeJoin) = (Picture, 1.5, PenLineCap.Round, PenLineJoin.Round);
        var b = new Button
        {
            Width = big ? 54 : 32, Height = big ? 66 : 31, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Content = big ? new StackPanel { Spacing = 7, Children = { picture, new TextBlock { Text = name, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center } } } : picture
        };
        // The pictures have colors of their own, so they do not turn grey by themselves.
        b.PropertyChanged += (_, e) => { if (e.Property == InputElementEnabled) picture.Opacity = b.IsEffectivelyEnabled ? 1 : 0.35; };
        AutomationProperties.SetName(b, name);
        ToolTip.SetTip(b, $"{name}. {tip}");
        ToolTip.SetShowOnDisabled(b, true);
        b.Click += (_, _) => click();
        return b;
    }

    static readonly AvaloniaProperty InputElementEnabled = Avalonia.Input.InputElement.IsEffectivelyEnabledProperty;

    /// <summary>Small buttons in two rows, filled row by row.</summary>
    public static Grid TwoRows(params Button[] buttons)
    {
        int columns = (buttons.Length + 1) / 2;
        var g = new Grid { RowDefinitions = new("Auto,Auto"), ColumnDefinitions = new(string.Join(',', Enumerable.Repeat("Auto", columns))), RowSpacing = 4, ColumnSpacing = 4 };
        foreach (var (i, b) in buttons.Index())
        {
            Grid.SetRow(b, i / columns);
            Grid.SetColumn(b, i % columns);
            g.Children.Add(b);
        }
        return g;
    }
}

/// <summary>The loudest moment of about the last second before and after the boost, so that the numbers can be read.</summary>
public sealed class BoostLevels
{
    const int Kept = 30;
    readonly Queue<(float Before, float After)> _last = new();

    public void Clear() => _last.Clear();

    public void Add(float before, float after)
    {
        _last.Enqueue((before, after));
        if (_last.Count > Kept) _last.Dequeue();
    }

    public float Before => _last.Count == 0 ? 0 : _last.Max(l => l.Before);
    public float After => _last.Count == 0 ? 0 : _last.Max(l => l.After);

    /// <summary>Anything quieter than this is called silence.</summary>
    const double Silence = -90;
    static double Decibels(float level) => 20 * Math.Log10(Math.Max(level, 1e-9));
    public static string Text(float level) => Decibels(level) < Silence ? "silent" : string.Create(CultureInfo.InvariantCulture, $"{Math.Round(Decibels(level)) + 0.0:0} dB");

    /// <summary>What the levels mean, in words.</summary>
    /// <param name="boost">The boost that is chosen, in decibels.</param>
    public string About(int boost)
    {
        if (_last.Count == 0) return "Listening";
        if (Decibels(Before) < Silence) return "No sound comes from this device. Check that something plays, and that Record from is right.";
        double raised = Decibels(After) - Decibels(Before);
        string works = boost == 0 ? "Volume boost is off." : raised < boost - 1.5 ? $"Volume boost works. It raises the sound by {Math.Max(0, Math.Round(raised)):0} dB now, because louder would break up." : $"Volume boost works. It raises the sound by {boost} dB.";
        return Decibels(After) < -30 ? $"{works} The recording would still be quiet{(boost < DeviceMacro.Core.Boost.Most ? ", so raise Volume boost" : "")}." : $"{works} The recording is loud enough.";
    }
}

/// <summary>How loud the sound is now, on a scale of decibels. A thin line stays at the loudest moment for a while.</summary>
public sealed class LevelMeter : Control
{
    const double Quietest = -60;
    static readonly IBrush Back = new SolidColorBrush(Color.Parse("#111316")), Green = new SolidColorBrush(Color.Parse("#3CCB7F")), Yellow = new SolidColorBrush(Color.Parse("#E8C547")), Red = new SolidColorBrush(Color.Parse("#EF5350"));
    static readonly IPen Top = new Pen(Brushes.White, 1.5);
    float[] _now = [0];
    float[] _top = [0];
    long _since;

    readonly bool _numbers;

    /// <param name="numbers">The decibels are below the bar. Without them it is a thin bar.</param>
    public LevelMeter(bool numbers = true)
    {
        _numbers = numbers;
        Height = numbers ? 31 : Thin;
    }

    const double Thin = 11;

    /// <summary>Shows nothing at once, without falling.</summary>
    public void Clear()
    {
        (_now, _top) = ([0], [0]);
        InvalidateVisual();
    }

    /// <param name="levels">The loudest sample of each channel, or nothing when nothing is heard.</param>
    public void Show(params float[] levels)
    {
        if (levels.Length == 0)
        {
            if (_now.All(v => v == 0) && _top.All(v => v == 0)) return;
            levels = new float[_now.Length];
            if (Environment.TickCount64 - _since > 1500) _top = [0];
        }
        if (_top.Length != levels.Length) _top = new float[levels.Length];
        // It falls gently, because a bar that only jumps can't be read.
        _now = [.. levels.Select((v, i) => Math.Max(v, i < _now.Length && _now[i] > 0.001f ? _now[i] * 0.85f : 0))];
        bool old = Environment.TickCount64 - _since > 1500;
        for (int i = 0; i < levels.Length; i++)
            if (levels[i] >= _top[i] || old) (_top[i], _since) = (levels[i], Environment.TickCount64);
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        double width = Bounds.Width, bars = _numbers ? 15 : Thin;
        using var round = dc.PushClip(new RoundedRect(new Rect(Bounds.Size), _numbers ? 0 : Thin / 2));
        double X(double level) => width * Math.Clamp(1 - 20 * Math.Log10(Math.Max(level, 1e-6)) / Quietest, 0, 1);
        double each = (bars - (_now.Length - 1)) / _now.Length;
        for (int c = 0; c < _now.Length; c++)
        {
            double y = c * (each + 1), at = X(_now[c]);
            dc.FillRectangle(Back, new Rect(0, y, width, each));
            foreach (var (from, to, brush) in new[] { (Quietest, -12, Green), (-12, -3, Yellow), (-3, 0, Red) })
            {
                double a = width * (1 - from / Quietest), b = Math.Min(at, width * (1 - to / Quietest));
                if (b > a) dc.FillRectangle(brush, new Rect(a, y, b - a, each));
            }
            if (_top[c] > 0.001f) dc.DrawLine(Top, new(X(_top[c]), y), new(X(_top[c]), y + each));
        }
        if (!_numbers) return;
        for (int db = -54; db <= 0; db += width > 200 ? 6 : 12)
        {
            var text = new FormattedText($"{db}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 10, Ui.DarkMuted);
            dc.DrawText(text, new(Math.Min(width - text.Width, width * (1 - db / Quietest) - text.Width / 2), bars + 2));
        }
    }
}
