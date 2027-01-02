using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Where a debugged macro is, the values of the variables, and the buttons to go on. It never takes the keyboard from the program that the macro types into.</summary>
public sealed class DebugWindow : Window
{
    const int MostShown = 300, MostInTip = 2000;

    readonly AppModel _model;
    readonly Macro _macro;
    readonly MacroDebugger _debug;
    readonly BigButton _step = new(), _go = new() { TextWidth = 92 }, _stop = new() { TextWidth = 56 };
    readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock _before = Line(), _at = Line(), _problem = new() { Foreground = Ui.Warning, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    readonly StackPanel _list = new() { Spacing = 2 };
    readonly TextBlock _none = Ui.Hint("There are no variables yet.");
    /// <summary>Values can also change in the middle of a step, and in macros that something else started.</summary>
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    /// <summary>What the list shows now.</summary>
    List<(string Name, string? Value, bool Changed)> _shown = [];
    bool _placed, _dragged;
    internal MacroDebugger Debugger => _debug;

    static TextBlock Line() => new() { TextTrimming = TextTrimming.CharacterEllipsis };

    public DebugWindow(AppModel model, Macro macro, MacroDebugger debug)
    {
        (_model, _macro, _debug) = (model, macro, debug);
        Title = "DeviceMacro: debug";
        SystemDecorations = SystemDecorations.None;
        (Topmost, ShowActivated, ShowInTaskbar, CanResize, SizeToContent, WindowStartupLocation) = (true, false, false, false, SizeToContent.Height, WindowStartupLocation.Manual);
        (Width, Background) = (520 * TextZoom.Chosen, Ui.Panel);
        // After a click on Step the keyboard must still be with the program in front.
        const uint noActivate = 0x08000000, toolWindow = 0x80;
        if (OperatingSystem.IsWindows()) Win32Properties.AddWindowStylesCallback(this, (style, extended) => (style, extended | noActivate | toolWindow));

        var r = model.Recorder;
        foreach (var b in new[] { _step, _go, _stop }) b.Focusable = false;
        _step.Click += (_, _) => r.Step(macro.Id);
        _go.Click += (_, _) => { if (r.IsPaused(macro.Id)) r.ContinuePlaying(macro.Id); else r.PausePlaying(macro.Id); };
        _stop.Click += (_, _) => { if (_debug.Now.Ended) Close(); else r.StopPlaying(macro.Id); };

        var steps = new Border { Background = Ui.Well, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8), Child = new StackPanel { Spacing = 4, Children = { _before, _at, _problem } } };
        var values = new Border
        {
            Background = Ui.Well, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8),
            Child = new ScrollViewer { MaxHeight = 260, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = new Panel { Children = { _none, _list } } }
        };
        Content = new TextZoom(new Border
        {
            BorderBrush = Ui.Muted, BorderThickness = new Thickness(1), Padding = new Thickness(14, 12),
            Child = Ui.Column(_title, Ui.Row(_step, _go, _stop), steps, new TextBlock { Text = "Variables", Foreground = Ui.Muted, FontSize = 12 }, values)
        }, new(520, 1));

        void Later() => Dispatcher.UIThread.Post(Refresh);
        _debug.Changed += Later;
        r.RunningChanged += Refresh;
        r.StateChanged += Refresh;
        model.Changed += Refresh;
        _timer.Tick += (_, _) => ShowValues();
        Opened += (_, _) => { _placed = true; Place(); Refresh(); };
        SizeChanged += (_, _) => Place();
        PointerPressed += (_, e) => { _dragged = true; BeginMoveDrag(e); };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _debug.Changed -= Later;
            r.RunningChanged -= Refresh;
            r.StateChanged -= Refresh;
            model.Changed -= Refresh;
        };
        _timer.Start();
        Refresh();
    }

    /// <summary>The step with its line number, and with the name of its macro when that is not the one that is debugged.</summary>
    string TextOf(MacroDebugger.Place p) => $"{(p.Macro == _macro.Id ? "" : $"{p.Name}: ")}{p.Index + 1}. {MacroText.Describe(p.Step)}";

    void Refresh()
    {
        var (r, c, now) = (_model.Recorder, _model.Config, _debug.Now);
        bool waits = !now.Ended && r.IsPaused(_macro.Id);
        _title.Text = $"{_macro.Name}: {(!now.Ended ? waits ? "waiting" : "playing" : now.Error != null ? "could not go on" : now.Stopped ? "stopped" : "finished")}";
        _step.Show(BigSign.Step, "STEP", Shortcuts.First(c, HotKeys.Use.Step), now.Doing ? "Finishes this step and stops before the next one" : "Does the next step and stops before the one after it");
        _step.IsEnabled = waits;
        if (waits || now.Ended) _go.Show(BigSign.Play, "RESUME", Shortcuts.ForPlay(c, true), "Plays on without stopping, until you press Pause");
        else _go.Show(BigSign.Pause, "PAUSE", Shortcuts.ForPause(c, false), "Pauses the macro. From there you can go on one step at a time.");
        _go.IsEnabled = !now.Ended;
        _stop.Show(BigSign.Stop, now.Ended ? "CLOSE" : "STOP", now.Ended ? null : Shortcuts.ForStop(c, false), now.Ended ? "Closes this window" : "Stops the macro");

        // When all is done, the last step is one that was done too.
        bool over = now is { Ended: true, Error: null, Stopped: false };
        var (before, at) = over ? (now.At, null) : (now.Before, now.At);
        Put(_before, "Done", before, Ui.Muted, FontWeight.Normal);
        Put(_at, now.Error != null ? "Failed" : now.Ended ? now.Doing ? "Stopped during" : "Not done" : now.Doing ? "Now" : "Next", at, Ui.Ink, FontWeight.SemiBold);
        _problem.Text = now.Error;
        _problem.IsVisible = now.Error != null;
        ShowValues();
        if (waits || now.Ended) _ = Hide(false);

        void Put(TextBlock line, string what, MacroDebugger.Place? p, IBrush brush, FontWeight weight)
        {
            (line.Text, line.Foreground, line.FontWeight, line.IsVisible) = (p == null ? "" : $"{what}: {TextOf(p)}", brush, weight, p != null);
            ToolTip.SetTip(line, p == null ? null : TextOf(p));
        }
    }

    /// <summary>Those of this macro first, also when they have no value yet, and then the others. The ones that the last step changed stand out.</summary>
    void ShowValues()
    {
        var (values, old) = (_model.Recorder.Variables, _debug.Now.Values);
        var its = MacroVariables.Of(_macro.AllSteps);
        List<(string Name, string? Value, bool Changed)> all = [.. its.Concat(values.Keys.Except(its, StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
            .Select(n => (n, values.GetValueOrDefault(n), old != null && values.GetValueOrDefault(n) != old.GetValueOrDefault(n)))];
        if (all.SequenceEqual(_shown) && all.Count > 0) return;
        _shown = all;
        _none.IsVisible = all.Count == 0;
        _list.Children.Clear();
        foreach (var (name, value, changed) in all)
        {
            var key = new TextBlock { Text = name, Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
            var text = new TextBlock
            {
                Text = value == null ? "no value yet" : value.Length == 0 ? "empty" : (value.Length > MostShown ? value[..MostShown] + "…" : value).ReplaceLineEndings(" ⏎ "),
                TextTrimming = TextTrimming.CharacterEllipsis, FontStyle = string.IsNullOrEmpty(value) ? FontStyle.Italic : FontStyle.Normal,
                Foreground = changed ? BigButton.Orange : string.IsNullOrEmpty(value) ? Ui.Muted : Ui.Ink, FontWeight = changed ? FontWeight.Bold : FontWeight.Normal
            };
            AutomationProperties.SetName(text, $"{name}: {text.Text}");
            if (!string.IsNullOrEmpty(value)) ToolTip.SetTip(text, (value.Length > MostInTip ? value[..MostInTip] + "…" : value) + (changed ? $"\n\nBefore this step: {(old!.GetValueOrDefault(name) is { } was ? was.Length > MostShown ? was[..MostShown] + "…" : was : "no value")}" : ""));
            Grid.SetColumn(text, 1);
            _list.Children.Add(new Grid { ColumnDefinitions = new("150,*"), ColumnSpacing = 10, Children = { key, text } });
        }
    }

    bool _hidden;

    /// <summary>While a step is done, what reads the screen must see what is behind this window. At other times the window can be seen in the person's own screenshots.</summary>
    internal async Task Hide(bool on)
    {
        if (_hidden == on || TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } its) return;
        _hidden = on;
        Windows.HideFromScreenReading(its.Handle, on);
        // Until the screen has been drawn without it.
        if (on) await Task.Delay(50);
    }

    /// <summary>In a corner that the macro does not use.</summary>
    void Place()
    {
        if (!_placed || _dragged || (Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen) return;
        Position = Corner(screen.WorkingArea, new((int)Math.Ceiling(Bounds.Width * screen.Scaling), (int)Math.Ceiling(Bounds.Height * screen.Scaling)), _spots ??= _model.Recorder.SpotsOf(_macro.Id));
    }

    IReadOnlyList<(int X, int Y)>? _spots;

    internal static PixelPoint Corner(PixelRect area, PixelSize size, IReadOnlyList<(int X, int Y)> used)
    {
        const int gap = 8;
        int left = area.X + gap, right = area.Right - size.Width - gap, top = area.Y + gap, bottom = area.Bottom - size.Height - gap;
        PixelPoint[] places = [new(right, top), new(right, bottom), new(left, top), new(left, bottom)];
        foreach (var p in places) if (!used.Any(s => new PixelRect(p, size).Inflate(gap).Contains(new PixelPoint(s.X, s.Y)))) return p;
        return places[0];
    }
}
