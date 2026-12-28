using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.App;

/// <summary>The macro tool: edits the steps of one macro.</summary>
public sealed class MacroEditor : UserControl
{
    static readonly (string, RepeatMode)[] Repeats =
        [("Once per press", RepeatMode.Once), ("Repeat while held", RepeatMode.WhileHeld), ("Press to start, press to stop", RepeatMode.Toggle),
            ("Keep keys down while held", RepeatMode.Hold)];
    enum Press { Once, Down, Up, Hold }

    readonly AppModel _model;
    readonly Stopwatch _sinceLast = new();
    readonly HashSet<string> _held = [];
    readonly List<Border> _rows = [];
    Button? _delete, _edit, _up, _down;
    ShortcutPicker? _shortcut;
    bool _recording, _recordPauses = true, _editing;
    int _selected = -1;

    /// <summary>The person is done with this macro.</summary>
    public event Action? Closed;
    public Macro Macro { get; }

    public MacroEditor(AppModel model, Macro macro)
    {
        _model = model;
        Macro = macro;
        Load();
    }

    void Changed(Action change)
    {
        change();
        _model.Touch();
    }

    void Rebuild(Action change)
    {
        Changed(change);
        Load();
    }

    /// <summary>New steps go below the selected one, so a macro can be filled in from the middle.</summary>
    void Add(MacroStep s)
    {
        StopCapture();
        int at = _selected >= 0 && _selected < Macro.Steps.Count ? _selected + 1 : Macro.Steps.Count;
        Rebuild(() => { Macro.Steps.Insert(at, s); _selected = at; _editing = true; });
    }

    void Delete()
    {
        if (_selected < 0 || _selected >= Macro.Steps.Count) return;
        StopCapture();
        Rebuild(() => { Macro.Steps.RemoveAt(_selected); _selected = Math.Min(_selected, Macro.Steps.Count - 1); _editing = false; });
    }

    void Move(int by)
    {
        int to = _selected + by;
        var steps = Macro.Steps;
        if (_selected < 0 || to < 0 || to >= steps.Count) return;
        Rebuild(() => { (steps[_selected], steps[to]) = (steps[to], steps[_selected]); _selected = to; });
    }

    /// <summary>A click on another step closes the one being edited.</summary>
    void PickRow(int i)
    {
        if (i == _selected) return;
        bool reload = _editing;
        _editing = false;
        SelectRow(i);
        // Not right away, because the click is still on its way to the old row.
        if (reload) Dispatcher.UIThread.Post(Load);
    }

    void ToggleEdit()
    {
        StopCapture();
        _editing = !_editing;
        Load();
    }

    void SelectRow(int i)
    {
        _selected = i;
        for (int r = 0; r < _rows.Count; r++) _rows[r].Background = r == i ? Ui.Chosen : Ui.Line;
        if (_delete != null) _delete.IsEnabled = i >= 0;
        if (_edit != null) _edit.IsEnabled = i >= 0;
        if (_up != null) _up.IsEnabled = i > 0;
        if (_down != null) _down.IsEnabled = i >= 0 && i < _rows.Count - 1;
    }

    public void Load()
    {
        var m = Macro;
        var name = Ui.Input(m.Name, "Name", v => Changed(() => m.Name = v));
        name.Width = 240;
        // An empty name would leave a blank line in the macro list.
        name.LostFocus += (_, _) => { if (string.IsNullOrWhiteSpace(m.Name)) { Changed(() => m.Name = _model.Config.FreeMacroName("Macro")); name.Text = m.Name; } };
        var top = Ui.Row(Ui.Button("← Back", Close), name);
        if (m.CanRepeat)
        {
            top.Children.Add(Ui.Choice(Repeats, m.Repeat, v => Rebuild(() => m.Repeat = v)));
            if (m.Repeat is RepeatMode.WhileHeld or RepeatMode.Toggle)
                top.Children.Add(Ui.Row(Ui.Hint("Pause between"), Ui.Number(m.RepeatDelayMs, 10, 60000, 10, v => Changed(() => m.RepeatDelayMs = v)), Ui.Hint("ms")));
        }
        top.Children.Add(TestButton());

        bool recording = _recording;
        _shortcut = null;
        var add = new Button { Content = "Add", Flyout = AddMenu() };
        add.Classes.Add("accent");
        _delete = Ui.Button("Delete", Delete, "Deletes the selected step");
        _edit = Ui.Button(_editing ? "Close step" : "Edit", ToggleEdit, "Shows the settings of the selected step. A double-click does the same.");
        _up = Ui.Button("↑", () => Move(-1), "Moves the selected step up");
        _down = Ui.Button("↓", () => Move(1), "Moves the selected step down");
        var record = Ui.Button(recording ? "Stop recording" : "Record keys", () =>
        {
            if (recording) StopCapture();
            else { StopCapture(); _recording = true; _selected = -1; _editing = false; }
            Load();
        });
        if (recording) record.Classes.Add("accent");
        var pauses = new CheckBox { Content = "Record pauses", IsChecked = _recordPauses };
        pauses.IsCheckedChanged += (_, _) => _recordPauses = pauses.IsChecked == true;
        var tools = Ui.Row(add, _delete, _edit, _up, _down, new Border { Width = 16 }, record, pauses);

        _rows.Clear();
        _editing &= _selected >= 0 && _selected < m.Steps.Count;
        var list = new StackPanel { Spacing = 4 };
        for (int i = 0; i < m.Steps.Count; i++)
        {
            var row = StepRow(m.Steps[i], i);
            _rows.Add(row);
            list.Children.Add(row);
        }
        if (m.Steps.Count == 0)
            list.Children.Add(Ui.Hint(recording ? "Type now. Each key shows up here." : "No steps yet. Press Add, or record some keys."));
        SelectRow(Math.Min(_selected, m.Steps.Count - 1));

        var grid = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 12, Children = { top, new ScrollViewer { Content = list }, tools } };
        for (int i = 0; i < 3; i++) Grid.SetRow(grid.Children[i], i);
        Content = Ui.Card(grid);
        int show = recording ? _rows.Count - 1 : _selected;
        Dispatcher.UIThread.Post(() => { if (show >= 0 && show < _rows.Count) _rows[show].BringIntoView(); }, DispatcherPriority.Background);
    }

    void Close()
    {
        StopCapture();
        Closed?.Invoke();
    }

    MenuFlyout AddMenu()
    {
        var menu = new MenuFlyout();
        MenuItem Item(string text, Func<MacroStep> step)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => Add(step());
            return item;
        }
        object[] items =
        [
            Item("Key", () => new() { Kind = StepKind.KeyPress, Key = "KeyA" }),
            Item("Mouse click", () => new() { Kind = StepKind.Click, Button = MouseButton.Left }),
            Item("Mouse move", () => new() { Kind = StepKind.MouseMove, X = 0, Y = 0 }),
            Item("Activate window", () => new() { Kind = StepKind.Focus, Target = "", Title = "" }),
            Item("Open file", () => new() { Kind = StepKind.Launch, Target = "", Arguments = "" }),
            Item("Open URL", () => new() { Kind = StepKind.Url, Target = "" }),
            Item("Type text", () => new() { Kind = StepKind.Text, Text = "", Ms = 0 }),
            Item("Media button", () => new() { Kind = StepKind.Media, Media = MediaAction.PlayPause }),
            Item("Mouse wheel", () => new() { Kind = StepKind.Scroll, Y = 1 }),
            Item("Play sound", () => new() { Kind = StepKind.Sound, Target = "", Volume = 100 }),
            Item("Stop sounds", () => new() { Kind = StepKind.StopSounds }),
            new MenuItem { Header = "Launchpad", ItemsSource = new[]
            {
                Item("Change pad color", () => new() { Kind = StepKind.PadColor, Color = "#EF4444", Effect = PadEffect.Steady }),
                Item("Go to page", () => new() { Kind = StepKind.PadPage, Page = _model.Profile.PadPages[0].Id }),
                Item("Stealth on or off", () => new() { Kind = StepKind.PadStealth })
            } },
            new Separator(),
            Item("Shortcut", () => new() { Kind = StepKind.Shortcut, Shortcut = [] }),
            Item("Wait", () => new() { Kind = StepKind.Wait, Ms = 100 })
        ];
        foreach (var i in items) menu.Items.Add(i);
        return menu;
    }

    Border StepRow(MacroStep s, int i)
    {
        TextBox Box(string? value, string hint, double width, Action<string> set)
        {
            var t = Ui.Input(value ?? "", hint, v => Changed(() => set(v)));
            t.Width = width;
            return t;
        }
        static TextBlock Label(string text) => new() { Text = text, Width = 110 };

        Control what = !(_editing && i == _selected)
            ? new TextBlock { Text = MacroText.Describe(s), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 960 } : s.Kind switch
        {
            StepKind.KeyDown or StepKind.KeyUp or StepKind.KeyPress => Ui.Row(
                Label("Key"),
                PressChoice(s, StepKind.KeyPress, StepKind.KeyDown, StepKind.KeyUp),
                Ui.Choice(InputKeys.All.Select(k => (KeyLabels.InMacro(k.Id), k.Id)), s.Key ?? "", v => Changed(() => s.Key = v)),
                Duration(s, StepKind.KeyDown)),
            StepKind.Shortcut => Ui.Row(Label("Shortcut"), _shortcut = new ShortcutPicker(s.Shortcut, v => Changed(() => s.Shortcut = v))),
            StepKind.Text => Ui.Row(Label("Type text"), Multiline(Box(s.Text, "Text to type. Saved as plain text, so no passwords.", 460, v => s.Text = v)),
                Ui.Hint("Speed"), Ui.Number(s.Ms ?? 0, 0, 5000, 10, v => Changed(() => s.Ms = v)), Ui.Hint("ms per letter (0 = fastest)")),
            StepKind.Wait => Ui.Row(Label("Wait"), Ui.Number(s.Ms ?? 0, 0, 3600000, 10, v => Changed(() => s.Ms = v)), Ui.Hint("ms")),
            StepKind.Click or StepKind.MouseDown or StepKind.MouseUp => Ui.Row(
                Label("Mouse click"),
                PressChoice(s, StepKind.Click, StepKind.MouseDown, StepKind.MouseUp),
                Ui.Choice<MouseButton>([("Left", MouseButton.Left), ("Right", MouseButton.Right), ("Middle", MouseButton.Middle)],
                    s.Button ?? MouseButton.Left, v => Changed(() => s.Button = v)),
                Duration(s, StepKind.MouseDown)),
            StepKind.MouseMove => MoveRow(s, Label("Mouse move")),
            StepKind.Launch => LaunchRow(s, Label("Open file"), Box),
            StepKind.Url => Ui.Row(Label("Open URL"), Box(s.Target, "Web address, such as youtube.com", 480, v => s.Target = v)),
            StepKind.Focus => FocusRow(s, Label("Activate window"), Box),
            StepKind.Scroll => Ui.Row(Label("Mouse wheel"),
                Ui.Choice<bool>([("Up", true), ("Down", false)], !(s.Y < 0), v => Changed(() => s.Y = Math.Abs(s.Y ?? 1) * (v ? 1 : -1))),
                Ui.Number(Math.Abs(s.Y ?? 1), 1, 100, 1, v => Changed(() => s.Y = s.Y < 0 ? -v : v)), Ui.Hint("notches")),
            StepKind.Sound => SoundRow(s, Label("Play sound"), Box),
            StepKind.StopSounds => Ui.Row(Label("Stop sounds"), Ui.Hint("Stops every sound that a macro started.")),
            StepKind.PadColor => PadColorRow(s, Label("Pad color")),
            StepKind.PadPage => Ui.Row(Label("Go to page"), Ui.Choice(_model.Profile.PadPages.Select(p => (p.Name, p.Id)), s.Page ?? "", v => Changed(() => s.Page = v)),
                Ui.Hint("Page of the Launchpad in this profile")),
            StepKind.PadStealth => Ui.Row(Label("Stealth"), Ui.Hint("Turns all lights of the Launchpad off, or back on. The pads keep working.")),
            _ => Ui.Row(Label("Media button"), Ui.Choice(MacroText.MediaActions, s.Media ?? MediaAction.PlayPause, v => Changed(() => s.Media = v)))
        };
        static TextBox Multiline(TextBox t)
        {
            t.AcceptsReturn = true;
            t.TextWrapping = TextWrapping.Wrap;
            return t;
        }

        var row = new Border
        {
            CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6), Background = Ui.Line, MinHeight = 44,
            Child = Ui.Row(new TextBlock { Text = $"{i + 1}", Width = 24, Foreground = Ui.Muted }, what)
        };
        // Also when the click lands in a text box or list inside the row.
        row.AddHandler(PointerPressedEvent, (_, _) => PickRow(i), RoutingStrategies.Tunnel, true);
        row.DoubleTapped += (_, _) => { if (!_editing) { SelectRow(i); ToggleEdit(); } };
        return row;
    }

    Control PressChoice(MacroStep s, StepKind press, StepKind down, StepKind up)
    {
        var now = s.Kind == press ? Press.Once : s.Kind == up ? Press.Up : s.Ms > 0 ? Press.Hold : Press.Down;
        return Ui.Choice<Press>([("Press", Press.Once), ("Press down", Press.Down), ("Up", Press.Up), ("Hold for a time", Press.Hold)], now, v => Rebuild(() =>
        {
            s.Kind = v == Press.Once ? press : v == Press.Up ? up : down;
            s.Ms = v == Press.Hold ? 500 : null;
        }));
    }

    /// <summary>Shown only for a hold with a time. "Press down" lasts until an "Up" step or the end of the macro.</summary>
    Control Duration(MacroStep s, StepKind down)
    {
        var row = Ui.Row(Ui.Hint("for"), Ui.Number(s.Ms ?? 500, 1, 600000, 50, v => Changed(() => s.Ms = v)), Ui.Hint("ms"));
        row.IsVisible = s.Kind == down && s.Ms > 0;
        return row;
    }

    Control MoveRow(MacroStep s, Control label)
    {
                var x = Ui.Number(s.X ?? 0, -100000, 100000, 1, v => Changed(() => s.X = v));
        var y = Ui.Number(s.Y ?? 0, -100000, 100000, 1, v => Changed(() => s.Y = v));
        var read = new Button { Content = "Check position in 3 s" };
        ToolTip.SetTip(read, "Move the mouse to the right spot and leave it there until the countdown ends");
        read.Click += async (_, _) =>
        {
            read.IsEnabled = false;
            for (int i = 3; i > 0; i--)
            {
                read.Content = $"Reading in {i}";
                await Task.Delay(1000);
            }
            // Pointing at another window has redrawn this row meanwhile, so it is drawn again with the result.
            Rebuild(() => { if (WindowsInput.MousePosition() is { } at) (s.X, s.Y) = (at.X, at.Y); });
        };
        return Ui.Row(label, Ui.Hint("X"), x, Ui.Hint("Y"), y, read);
    }

    async Task Browse(TextBox into, string title, params FilePickerFileType[] types)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = types.Length > 0 ? types : null });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) into.Text = path;
    }

    Control SoundRow(MacroStep s, Control label, Func<string?, string, double, Action<string>, TextBox> box)
    {
        var file = box(s.Target, "Sound file", 380, v => s.Target = v);
        var sounds = new FilePickerFileType("Sounds") { Patterns = ["*.wav", "*.mp3", "*.flac", "*.ogg", "*.m4a", "*.wma"] };
        return Ui.Row(label, file, Ui.Button("Browse", () => _ = Browse(file, "Choose a sound", sounds)),
            Ui.Hint("Volume"), Ui.Number(s.Volume ?? 100, 0, 100, 5, v => Changed(() => s.Volume = v)), Ui.Hint("%"));
    }

    /// <summary>The pad keeps the look until a macro changes it back.</summary>
    Control PadColorRow(MacroStep s, Control label)
    {
        PadEffect? now = s.Color == null ? null : s.Effect ?? PadEffect.Steady;
        var row = Ui.Row(label, Ui.Choice<PadEffect?>([("Back to its own look", null), .. MacroText.PadEffects.Select(e => (e.Name, (PadEffect?)e.Value))], now,
            v => Rebuild(() => (s.Color, s.Effect) = v == null ? (null, null) : (s.Color ?? "#EF4444", v))));
        if (now is PadEffect.Steady or PadEffect.Pulse or PadEffect.Blink) row.Children.Add(Ui.PickColor(s.Color!, v => Changed(() => s.Color = v)));
        if (now != null) row.Children.Add(Ui.Row(Ui.Hint("If the pad looks like this already, it changes back.")));
        return row;
    }

    Control LaunchRow(MacroStep s, Control label, Func<string?, string, double, Action<string>, TextBox> box)
    {
        var target = box(s.Target, "Program or file", 380, v => s.Target = v);
        return Ui.Row(label, target, Ui.Button("Browse", () => _ = Browse(target, "Choose what to open")), box(s.Arguments, "Arguments (optional)", 180, v => s.Arguments = v));
    }

    Control FocusRow(MacroStep s, Control label, Func<string?, string, double, Action<string>, TextBox> box)
    {
        var pick = new Button { Content = "Choose an open window" };
        pick.Click += (_, _) =>
        {
            var menu = new MenuFlyout();
            foreach (var w in Windows.List())
            {
                string title = w.Title.Length > 70 ? w.Title[..70] + "…" : w.Title;
                // A plain text block, because a menu header would swallow underscores.
                var item = new MenuItem { Header = new TextBlock { Text = $"{w.Program}: {title}" } };
                item.Click += (_, _) => Rebuild(() => { s.Target = w.Program; s.Title = ""; });
                menu.Items.Add(item);
            }
            if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "No open windows found", IsEnabled = false });
            menu.ShowAt(pick);
        };
        return Ui.Row(label, pick, box(s.Target, "Program, such as chrome", 200, v => s.Target = v),
            box(s.Title, "Title contains (optional)", 220, v => s.Title = v));
    }

    Button TestButton()
    {
        var b = new Button { Content = "Try it in 3 seconds", IsEnabled = Macro.Steps.Count > 0 };
        ToolTip.SetTip(b, "Click into another window first, and the macro will play there");
        b.Click += async (_, _) =>
        {
            b.IsEnabled = false;
            for (int i = 3; i > 0; i--)
            {
                b.Content = $"Playing in {i}";
                await Task.Delay(1000);
            }
            _model.Test(Macro);
            b.Content = "Try it in 3 seconds";
            b.IsEnabled = true;
        };
        return b;
    }

    public void StopCapture()
    {
        if (_recording && _held.Count > 0)
            Changed(() => { foreach (var id in _held) Macro.Steps.Add(new() { Kind = StepKind.KeyUp, Key = id }); });
        _recording = false;
        _shortcut?.Stop();
        _held.Clear();
        _sinceLast.Reset();
    }

    /// <summary>Letters are "A" in Avalonia and "KeyA" here; every other name is the same.</summary>
    public static string KeyId(PhysicalKey key)
    {
        string name = key.ToString();
        return name.Length == 1 ? "Key" + name : name;
    }

    /// <summary>Called by the window before any control sees the key.</summary>
    public void OnKey(KeyEventArgs e, bool down)
    {
        _shortcut?.OnKey(e, down);
        if (!_recording) return;
        e.Handled = true;
        string id = KeyId(e.PhysicalKey);
        if (InputKeys.Find(id) == null) return;
        if (down ? !_held.Add(id) : !_held.Remove(id)) return;

        Rebuild(() =>
        {
            int gap = (int)_sinceLast.ElapsedMilliseconds;
            if (_recordPauses && _sinceLast.IsRunning && gap > 0) Macro.Steps.Add(new() { Kind = StepKind.Wait, Ms = gap });
            _sinceLast.Restart();
            Macro.Steps.Add(new() { Kind = down ? StepKind.KeyDown : StepKind.KeyUp, Key = id });
        });
    }
}
