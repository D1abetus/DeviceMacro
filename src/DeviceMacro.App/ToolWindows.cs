using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.App;

/// <summary>The abbreviations and what comes in their place.</summary>
public sealed class AbbreviationsWindow : Dialog
{
    readonly AppModel _model;
    readonly StackPanel _rows = new() { Spacing = 8 };
    readonly TextBlock _note = Ui.Hint("");

    public AbbreviationsWindow(AppModel model) : base("Text abbreviations", false, "Close")
    {
        _model = model;
        var on = new CheckBox { Content = "Use abbreviations", IsChecked = model.Config.AbbreviationsOn, FontWeight = FontWeight.SemiBold };
        on.IsCheckedChanged += (_, _) => { model.Config.AbbreviationsOn = on.IsChecked == true; Changed(); };
        _note.Foreground = Ui.Warning;
        var body = Ui.Column(on,
            Ui.Hint("When this is on, DeviceMacro sees the keys that you press in every program, to know when an abbreviation is complete. Nothing that you type is saved or sent. When this is off, typing is not followed at all."),
            new ScrollViewer { Content = _rows, MaxHeight = 360 }, _note, Ui.Button("Add an abbreviation", () => { model.Config.Abbreviations.Add(new()); Draw(); }),
            Ui.Hint("Begin with a sign that you do not use otherwise, such as ;address. One that begins with a letter works only at the beginning of a word. In a text, a variable in braces such as {name} gets its value."));
        body.Width = 760;
        SetBody(body);
        Draw();
        // Nothing turns into a text while it is written here.
        var aside = model.Recorder.StepAside();
        Closed += (_, _) => aside.Dispose();
    }

    void Changed()
    {
        var all = _model.Config.Abbreviations;
        var twice = all.Where(a => a.On && a.Short.Length > 0).GroupBy(a => a.Short).FirstOrDefault(g => g.Count() > 1);
        _note.Text = twice != null ? $"{twice.Key} is here twice." : all.Any(a => a.Short.Length == 1 && char.IsLetterOrDigit(a.Short[0])) ? "An abbreviation of one letter comes also when you mean the letter." : "";
        _note.IsVisible = _note.Text.Length > 0;
        _model.Touch();
    }

    void Draw()
    {
        _rows.Children.Clear();
        var all = _model.Config.Abbreviations;
        if (all.Count == 0) _rows.Children.Add(new TextBlock { Text = "There are no abbreviations yet." });
        foreach (var (i, a) in all.Index())
        {
            var on = new CheckBox { IsChecked = a.On, MinWidth = 0 };
            AutomationProperties.SetName(on, $"Abbreviation {i + 1} in use");
            on.IsCheckedChanged += (_, _) => { a.On = on.IsChecked == true; Changed(); };
            var typed = Ui.Input(a.Short, "Such as ;address", v => { a.Short = v.Trim(); Changed(); });
            (typed.MaxLength, typed.VerticalAlignment) = (Abbreviation.MostLetters, VerticalAlignment.Top);
            AutomationProperties.SetName(typed, $"Abbreviation {i + 1}");
            var what = Ui.Choice<bool>([("Text", false), ("Macro", true)], a.MacroId != null, v => { a.MacroId = v ? a.MacroId ?? "" : null; Changed(); Draw(); });
            what.VerticalAlignment = VerticalAlignment.Top;
            AutomationProperties.SetName(what, $"What abbreviation {i + 1} gives");
            Control gives;
            if (a.MacroId != null) gives = ToolParts.MacroChoice(_model, a.MacroId, id => { a.MacroId = id ?? ""; Changed(); });
            else
            {
                var text = Ui.Input(a.Text, "The text that comes in its place", v => { a.Text = v; Changed(); });
                (text.AcceptsReturn, text.TextWrapping, text.MaxHeight) = (true, TextWrapping.Wrap, 120);
                gives = text;
            }
            AutomationProperties.SetName(gives, $"Result {i + 1}");
            var remove = Ui.Button("✕", () => { all.Remove(a); Changed(); Draw(); }, "Remove from the list");
            remove.VerticalAlignment = VerticalAlignment.Top;
            var g = new Grid { ColumnDefinitions = new("Auto,190,Auto,*,Auto"), ColumnSpacing = 8 };
            foreach (var (n, c) in new Control[] { on, typed, what, gives, remove }.Index())
            {
                Grid.SetColumn(c, n);
                g.Children.Add(c);
            }
            _rows.Children.Add(g);
        }
    }
}

static class ToolParts
{
    /// <summary>A list of every macro, by folder and name, and none.</summary>
    public static ComboBox MacroChoice(AppModel model, string? now, Action<string?> chosen)
    {
        var folders = model.Config.Folders.ToDictionary(f => f.Id, f => f.Name);
        bool many = model.Config.Macros.Select(m => m.Folder).Distinct().Count() > 1;
        (string, string?)[] all = [("None", null), .. model.Config.Macros.OrderBy(m => folders.GetValueOrDefault(m.Folder ?? ""), StringComparer.CurrentCultureIgnoreCase).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(m => (many ? $"{m.Name}  ({folders.GetValueOrDefault(m.Folder ?? "")})" : m.Name, (string?)m.Id))];
        var box = Ui.Choice(all, all.Any(a => a.Item2 == now) ? now : null, chosen);
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        return box;
    }
}

/// <summary>Chooses the macros of the wheel menu and its shortcut.</summary>
public sealed class WheelSettingsWindow : Dialog
{
    static readonly string[] Places = ["Up", "Up and right", "Right", "Down and right", "Down", "Down and left", "Left", "Up and left"];

    public WheelSettingsWindow(AppModel model) : base("Wheel menu", false, "Close")
    {
        var c = model.Config;
        while (c.Wheel.Count < WheelPlace.Count) c.Wheel.Add(null);
        var grid = new Grid { ColumnDefinitions = new("130,*"), ColumnSpacing = 10, RowSpacing = 8 };
        for (int i = 0; i < WheelPlace.Count; i++)
        {
            int place = i;
            grid.RowDefinitions.Add(new(GridLength.Auto));
            var box = ToolParts.MacroChoice(model, c.Wheel[i], id => { c.Wheel[place] = id; model.Touch(); });
            AutomationProperties.SetName(box, Places[i]);
            var name = new TextBlock { Text = Places[i], VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(name, i);
            Grid.SetRow(box, i);
            Grid.SetColumn(box, 1);
            grid.Children.AddRange([name, box]);
        }
        var body = Ui.Column(Ui.Hint("The wheel opens at the mouse. Hold the shortcut down, point at a macro and let go. If you only tap the shortcut, the wheel stays open for a click, and Esc closes it."),
            Ui.Field("Shortcut that opens it", new ShortcutRow(model, HotKeys.Use.Wheel)), grid,
            Ui.Hint("The button of a device opens it with the step Open the wheel menu. The wheel does not show over games in exclusive full screen."));
        body.Width = 520;
        SetBody(body);
    }
}

/// <summary>Clicks again and again without a macro.</summary>
public sealed class AutoClickWindow : Window
{
    readonly AppModel _model;
    readonly Button _start = new() { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Height = 44, FontSize = 16 };
    readonly TextBlock _spot = new() { VerticalAlignment = VerticalAlignment.Center };

    AutoClick S => _model.Config.AutoClick;

    public AutoClickWindow(AppModel model)
    {
        _model = model;
        Title = "Auto clicker";
        (CanResize, SizeToContent, WindowStartupLocation) = (false, SizeToContent.WidthAndHeight, WindowStartupLocation.CenterScreen);
        void Change(Action a) { a(); model.SaveSoon(); }
        var unit = S.Ms % 60_000 == 0 ? 60_000 : S.Ms % 1000 == 0 ? 1000 : 1;
        var time = new ContentControl();
        void DrawTime()
        {
            var n = Ui.Number(S.Ms / unit, 1, AutoClick.MostMs / unit, 1, v => Change(() => S.Ms = v * unit));
            AutomationProperties.SetName(n, "Interval");
            time.Content = n;
        }
        DrawTime();
        var units = Ui.Choice<int>([("milliseconds", 1), ("seconds", 1000), ("minutes", 60_000)], unit, v => { int n = Math.Max(1, S.Ms / unit); unit = v; Change(() => S.Ms = Math.Min(AutoClick.MostMs, n * unit)); DrawTime(); });
        var random = Ui.Number(S.RandomMs, 0, AutoClick.MostMs, 10, v => Change(() => S.RandomMs = v));
        AutomationProperties.SetName(random, "Randomness");
        var many = Ui.Number(S.Count, 0, 1_000_000, 1, v => Change(() => S.Count = v));
        AutomationProperties.SetName(many, "Clicks");
        var twice = new CheckBox { Content = "Double click", IsChecked = S.Double };
        twice.IsCheckedChanged += (_, _) => Change(() => S.Double = twice.IsChecked == true);
        var body = Ui.Column(
            Ui.Field("Button", Ui.Row(Ui.Choice<MouseButton>([("Left", MouseButton.Left), ("Right", MouseButton.Right), ("Middle", MouseButton.Middle)], S.Button, v => Change(() => S.Button = v)), twice)),
            Ui.Field("Click every", Ui.Row(time, units)),
            Ui.Field("Randomness", Ui.Row(new TextBlock { Text = "up to" }, random, Ui.Hint("ms longer"))),
            Ui.Field("How many clicks", Ui.Row(many, Ui.Hint("0 = until stopped"))),
            Ui.Field("Where", Ui.Row(_spot, Ui.Button("Choose a spot", Pick, "Point at the spot and press F2"), Ui.Button("Where the mouse is", () => { Change(() => S.X = S.Y = null); Show(); }))),
            Ui.Field("Shortcut for start and stop, while this window is open", new ShortcutRow(model, HotKeys.Use.AutoClick)), _start);
        body.Width = 400;
        Content = new Border { Padding = new(18), Child = body };
        Show();
        _start.Click += (_, _) => { if (_model.Clicks) _model.StopClicks(); else _model.StartClicks(); };
        void Told() => Dispatcher.UIThread.Post(Show);
        model.MacrosRunningChanged += Told;
        model.Changed += Show;
        Closed += (_, _) => { model.MacrosRunningChanged -= Told; model.Changed -= Show; };
    }

    async void Pick()
    {
        if (await ScreenPick.Color(this, _model) is not var (x, y, _)) return;
        (S.X, S.Y) = (x, y);
        _model.SaveSoon();
        Show();
    }

    new void Show()
    {
        bool on = _model.Clicks;
        _spot.Text = S.X is { } x ? $"X {x}, Y {S.Y ?? 0}" : "Where the mouse is";
        _start.Content = Shortcuts.With(on ? "Stop" : "Start", S.Keys);
        _start.Classes.Set("accent", !on);
    }
}
