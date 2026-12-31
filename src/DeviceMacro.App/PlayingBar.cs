using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>What the <see cref="PlayingBar"/> shows and stops.</summary>
public interface IRunningMacros
{
    IReadOnlyList<RunningMacro> Running { get; }
    /// <summary>A macro started or ended. Raised on any thread.</summary>
    event Action? MacrosRunningChanged;
    /// <summary>What started a macro and what runs.</summary>
    string RunTitle(RunningMacro r);
    void StopMacro(RunningMacro macro);
    /// <summary>The shortcut that stops this one, or null.</summary>
    IReadOnlyCollection<string>? StopKeys(RunningMacro r);
}

/// <summary>A small bar at the top of the screen while macros run or their sounds play, with what started them, their rounds and a Stop for each. It never takes the keyboard from the program in front.</summary>
public sealed class PlayingBar : Window
{
    internal const int UsualWait = 3000;
    /// <summary>For how many milliseconds a macro runs before it is shown, so that short ones do not flash.</summary>
    internal static int Wait { get; set; } = UsualWait;

    sealed record Line(Control View, TextBlock Count, Button Stop);

    readonly IRunningMacros _model;
    readonly StackPanel _list = new() { Spacing = 6 };
    readonly Dictionary<(string, string, string), Line> _lines = [];
    IReadOnlyList<RunningMacro> _shown = [];
    bool _open, _dragged;

    /// <summary>Opens and closes the bar as macros start and end.</summary>
    public static void Watch(IRunningMacros model, Action<PlayingBar>? shown = null)
    {
        PlayingBar? open = null;
        var told = new Dictionary<(string, string, string), string>();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        void Look()
        {
            var all = model.Running;
            timer.IsEnabled = all.Count > 0;
            long now = Environment.TickCount64;
            List<RunningMacro> lasting = [.. all.Where(r => now - r.Since >= Wait)];
            Tell(model, told, lasting);
            if (lasting.Count == 0)
            {
                open?.Close();
                return;
            }
            bool isNew = open == null;
            if (open == null)
            {
                open = new PlayingBar(model);
                open.Closed += (_, _) => open = null;
            }
            open.Show(lasting);
            if (!isNew) return;
            open.Show();
            shown?.Invoke(open);
        }
        timer.Tick += (_, _) => Look();
        model.MacrosRunningChanged += () => Dispatcher.UIThread.Post(Look);
    }

    static (string, string, string) Key(RunningMacro r) => (r.Slot, r.Id, r.Name);

    /// <summary>Writes to the log what is on for long, so that it can be found out later what started it.</summary>
    static void Tell(IRunningMacros model, Dictionary<(string, string, string), string> told, List<RunningMacro> lasting)
    {
        foreach (var key in told.Keys.Except(lasting.Select(Key)).ToList())
        {
            Log.Write($"Ended: {told[key]}");
            told.Remove(key);
        }
        foreach (var r in lasting)
            if (!told.ContainsKey(Key(r))) Log.Write($"Running: {told[Key(r)] = model.RunTitle(r)}");
    }

    PlayingBar(IRunningMacros model)
    {
        _model = model;
        Title = "DeviceMacro: running macros";
        SystemDecorations = SystemDecorations.None;
        (Topmost, ShowActivated, ShowInTaskbar, CanResize, SizeToContent, WindowStartupLocation) = (true, false, false, false, SizeToContent.WidthAndHeight, WindowStartupLocation.Manual);
        Background = Ui.Panel;
        // A click on Stop must not take the keyboard from a game either.
        const uint noActivate = 0x08000000, toolWindow = 0x80;
        if (OperatingSystem.IsWindows()) Win32Properties.AddWindowStylesCallback(this, (style, extended) => (style, extended | noActivate | toolWindow));
        Content = new Border { BorderBrush = Ui.Muted, BorderThickness = new Thickness(1), Padding = new Thickness(14, 8), Child = _list };
        Opened += (_, _) => { _open = true; Place(); };
        SizeChanged += (_, _) => Place();
        PointerPressed += (_, e) => { _dragged = true; BeginMoveDrag(e); };
    }

    void Show(IReadOnlyList<RunningMacro> running)
    {
        foreach (var key in _lines.Keys.Except(running.Select(Key)).ToList())
        {
            _list.Children.Remove(_lines[key].View);
            _lines.Remove(key);
        }
        foreach (var r in running)
        {
            if (!_lines.TryGetValue(Key(r), out var line)) _list.Children.Add((_lines[Key(r)] = line = NewLine(r)).View);
            // A macro that plays once has no rounds to count.
            line.Count.Text = r.OnlySound ? "Sound" : r.Round == 0 || r.Rounds == 1 ? "" : r.Rounds > 0 ? $"Round {r.Round} / {r.Rounds}" : $"Round {r.Round}";
            line.Count.IsVisible = line.Count.Text.Length > 0;
            string stop = _model.StopKeys(r) is { Count: > 0 } keys ? $"Stop ({MacroText.Keys(keys)})" : "Stop";
            if (line.Stop.Content as string != stop) line.Stop.Content = stop;
        }
        bool moved = !_shown.SelectMany(r => r.Spots).SequenceEqual(running.SelectMany(r => r.Spots));
        _shown = running;
        if (moved) Place();
    }

    Line NewLine(RunningMacro r)
    {
        string name = _model.RunTitle(r);
        var dot = new Ellipse { Width = 12, Height = 12, Fill = new SolidColorBrush(Color.Parse("#F59E42")), VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock { Text = name, FontWeight = FontWeight.SemiBold, MaxWidth = 520, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var count = Ui.Hint("");
        (count.MinWidth, count.VerticalAlignment) = (84, VerticalAlignment.Center);
        var stop = new Button { Content = "Stop", Focusable = false };
        AutomationProperties.SetName(stop, $"Stop {name}");
        stop.Click += (_, _) => _model.StopMacro(r);
        var line = new DockPanel { HorizontalSpacing = 10 };
        DockPanel.SetDock(stop, Dock.Right);
        DockPanel.SetDock(dot, Dock.Left);
        DockPanel.SetDock(count, Dock.Right);
        line.Children.AddRange([stop, dot, count, title]);
        return new(line, count, stop);
    }

    /// <summary>In the middle, or in a corner when a macro clicks or looks there.</summary>
    void Place()
    {
        if (!_open || _dragged || (Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen) return;
        var area = screen.WorkingArea;
        Position = Spot(area, new((int)Math.Ceiling(Bounds.Width * screen.Scaling), (int)Math.Ceiling(Bounds.Height * screen.Scaling)), _shown.SelectMany(r => r.Spots));
    }

    internal static PixelPoint Spot(PixelRect area, PixelSize size, IEnumerable<(int X, int Y)> used)
    {
        const int gap = 8;
        var spots = used.ToList();
        PixelPoint[] places = [new(area.X + (area.Width - size.Width) / 2, area.Y + gap), new(area.Right - size.Width - gap, area.Y + gap), new(area.X + gap, area.Y + gap)];
        foreach (var p in places)
            if (!spots.Any(s => new PixelRect(p, size).Inflate(gap).Contains(new PixelPoint(s.X, s.Y)))) return p;
        return places[0];
    }
}

static class PixelRects
{
    public static PixelRect Inflate(this PixelRect r, int by) => new(r.X - by, r.Y - by, r.Width + 2 * by, r.Height + 2 * by);
}
