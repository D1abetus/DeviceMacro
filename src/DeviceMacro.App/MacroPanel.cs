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

/// <summary>Edits the steps that one G-key plays.</summary>
public sealed class MacroPanel : UserControl
{
    enum Capture { None, Shortcut, Record }

    static readonly (string, RepeatMode)[] Repeats =
        [("Once per press", RepeatMode.Once), ("Repeat while held", RepeatMode.WhileHeld), ("Press to start, press to stop", RepeatMode.Toggle)];
    static readonly (string Name, MediaAction Value)[] MediaActions =
    [
        ("Play or pause", MediaAction.PlayPause), ("Next track", MediaAction.Next), ("Previous track", MediaAction.Previous),
        ("Stop", MediaAction.Stop), ("Mute", MediaAction.Mute), ("Volume up", MediaAction.VolumeUp), ("Volume down", MediaAction.VolumeDown)
    ];
    static readonly (string Name, string[] Keys)[] ReadyShortcuts =
    [
        ("Select all", ["ControlLeft", "KeyA"]), ("Copy", ["ControlLeft", "KeyC"]), ("Paste", ["ControlLeft", "KeyV"]),
        ("Cut", ["ControlLeft", "KeyX"]), ("Undo", ["ControlLeft", "KeyZ"]), ("Save", ["ControlLeft", "KeyS"])
    ];

    static readonly IBrush RowBrush = new SolidColorBrush(Color.Parse("#282C32"));
    static readonly IBrush SelectedBrush = new SolidColorBrush(Color.Parse("#27507A"));

    readonly AppModel _model;
    readonly Stopwatch _sinceLast = new();
    readonly HashSet<string> _held = [];
    readonly List<Border> _rows = [];
    Button? _remove, _up, _down;
    Capture _capture;
    MacroStep? _capturing;
    bool _recordPauses = true;
    int _slot, _selected = -1;

    public event Action<int>? SlotChanged;
    public int Slot => _slot;
    Macro Macro => _model.Profile.GKeys[_slot];

    public MacroPanel(AppModel model)
    {
        _model = model;
        Load();
    }

    public void Pick(int slot)
    {
        if (slot == _slot) return;
        StopCapture();
        _slot = slot;
        _selected = -1;
        Load();
        SlotChanged?.Invoke(slot);
    }

    static string Keys(List<string>? ids) => ids is { Count: > 0 } ? string.Join(" + ", ids.Select(KeyLabels.InMacro)) : "No keys yet";

    /// <summary>One line on what a macro does, for the keyboard picture.</summary>
    public static string Describe(Macro m)
    {
        if (m.Name.Length > 0) return m.Name;
        if (m.Steps.Count == 0) return "No macro";
        return string.Join(", ", m.Steps.Take(4).Select(Describe)) + (m.Steps.Count > 4 ? $" and {m.Steps.Count - 4} more" : "");
    }

    static string Describe(MacroStep s) => s.Kind switch
    {
        StepKind.KeyDown => $"hold {KeyLabels.InMacro(s.Key)}",
        StepKind.KeyUp => $"let go of {KeyLabels.InMacro(s.Key)}",
        StepKind.KeyPress => $"press {KeyLabels.InMacro(s.Key)}",
        StepKind.Shortcut => Keys(s.Shortcut),
        StepKind.Text => $"type \"{s.Text}\"",
        StepKind.Wait => $"wait {s.Ms} ms",
        StepKind.Click => "mouse click",
        StepKind.MouseDown => "hold mouse button",
        StepKind.MouseUp => "let go of mouse button",
        StepKind.MouseMove => $"move mouse to {s.X}, {s.Y}",
        StepKind.Launch => $"open {s.Target}",
        StepKind.Focus => $"bring {(string.IsNullOrEmpty(s.Target) ? s.Title : s.Target)} to the front",
        _ => MediaActions.First(a => a.Value == (s.Media ?? MediaAction.PlayPause)).Name.ToLowerInvariant()
    };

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
        Rebuild(() => { Macro.Steps.Insert(at, s); _selected = at; });
    }

    void Remove()
    {
        if (_selected < 0 || _selected >= Macro.Steps.Count) return;
        StopCapture();
        Rebuild(() => { Macro.Steps.RemoveAt(_selected); _selected = Math.Min(_selected, Macro.Steps.Count - 1); });
    }

    void Move(int by)
    {
        int to = _selected + by;
        var steps = Macro.Steps;
        if (_selected < 0 || to < 0 || to >= steps.Count) return;
        Rebuild(() => { (steps[_selected], steps[to]) = (steps[to], steps[_selected]); _selected = to; });
    }

    void SelectRow(int i)
    {
        _selected = i;
        for (int r = 0; r < _rows.Count; r++) _rows[r].Background = r == i ? SelectedBrush : RowBrush;
        if (_remove != null) _remove.IsEnabled = i >= 0;
        if (_up != null) _up.IsEnabled = i > 0;
        if (_down != null) _down.IsEnabled = i >= 0 && i < _rows.Count - 1;
    }

    public void Load()
    {
        var m = Macro;
        var name = Ui.Input(m.Name, "Name (optional)", v => Changed(() => m.Name = v));
        name.Width = 200;
        var top = Ui.Row(new TextBlock { Text = $"G{_slot + 1}", FontSize = 24, FontWeight = FontWeight.SemiBold, Width = 44 }, name);
        if (m.CanRepeat)
        {
            top.Children.Add(Ui.Choice(Repeats, m.Repeat, v => Rebuild(() => m.Repeat = v)));
            if (m.Repeat != RepeatMode.Once)
                top.Children.Add(Ui.Row(Ui.Hint("Pause between"), Ui.Number(m.RepeatDelayMs, 10, 60000, 10, v => Changed(() => m.RepeatDelayMs = v)), Ui.Hint("ms")));
        }
        top.Children.Add(TestButton());

        bool recording = _capture == Capture.Record;
        var add = new Button { Content = "Add", Flyout = AddMenu() };
        add.Classes.Add("accent");
        _remove = Ui.Button("Remove", Remove, "Removes the selected step");
        _up = Ui.Button("↑", () => Move(-1), "Moves the selected step up");
        _down = Ui.Button("↓", () => Move(1), "Moves the selected step down");
        var record = Ui.Button(recording ? "Stop recording" : "Record keys", () =>
        {
            if (recording) StopCapture();
            else { StopCapture(); _capture = Capture.Record; _selected = -1; }
            Load();
        });
        if (recording) record.Classes.Add("accent");
        var pauses = new CheckBox { Content = "Record pauses", IsChecked = _recordPauses };
        pauses.IsCheckedChanged += (_, _) => _recordPauses = pauses.IsChecked == true;
        var tools = Ui.Row(add, _remove, _up, _down, new Border { Width = 16 }, record, pauses);

        _rows.Clear();
        var list = new StackPanel { Spacing = 4 };
        for (int i = 0; i < m.Steps.Count; i++)
        {
            var row = StepRow(m.Steps[i], i);
            _rows.Add(row);
            list.Children.Add(row);
        }
        if (m.Steps.Count == 0)
            list.Children.Add(Ui.Hint(recording ? "Type now. Each key shows up here."
                : "No steps yet. Press Add, or record some keys. To edit another G-key, click it on the keyboard above."));
        SelectRow(Math.Min(_selected, m.Steps.Count - 1));

        Content = Ui.Card(new StackPanel { Spacing = 12, Children = { top, tools, list } });
        int show = recording ? _rows.Count - 1 : _selected;
        Dispatcher.UIThread.Post(() => { if (show >= 0 && show < _rows.Count) _rows[show].BringIntoView(); }, DispatcherPriority.Background);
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
        var ready = new MenuItem { Header = "Ready-made shortcut" };
        foreach (var (text, keys) in ReadyShortcuts)
            ready.Items.Add(Item($"{text} ({Keys([.. keys])})", () => new() { Kind = StepKind.Shortcut, Shortcut = [.. keys] }));
        object[] items =
        [
            Item("Key", () => new() { Kind = StepKind.KeyPress, Key = "KeyA" }),
            Item("Shortcut", () => new() { Kind = StepKind.Shortcut, Shortcut = [] }),
            ready,
            Item("Type text", () => new() { Kind = StepKind.Text, Text = "" }),
            Item("Wait", () => new() { Kind = StepKind.Wait, Ms = 100 }),
            Item("Mouse click", () => new() { Kind = StepKind.Click, Button = MouseButton.Left }),
            Item("Move mouse", () => new() { Kind = StepKind.MouseMove, X = 0, Y = 0 }),
            new Separator(),
            Item("Bring a window to the front", () => new() { Kind = StepKind.Focus, Target = "", Title = "" }),
            Item("Open a program, file or website", () => new() { Kind = StepKind.Launch, Target = "", Arguments = "" }),
            Item("Media control", () => new() { Kind = StepKind.Media, Media = MediaAction.PlayPause })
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

        Control what = s.Kind switch
        {
            StepKind.KeyDown or StepKind.KeyUp or StepKind.KeyPress => Ui.Row(
                Label("Key"),
                HowChoice(s, StepKind.KeyPress, StepKind.KeyDown, StepKind.KeyUp),
                Ui.Choice(InputKeys.All.Select(k => (KeyLabels.InMacro(k.Id), k.Id)), s.Key ?? "", v => Changed(() => s.Key = v)),
                Duration(s, StepKind.KeyDown)),
            StepKind.Shortcut => ShortcutRow(s, Label("Shortcut")),
            StepKind.Text => Ui.Row(Label("Type text"), Multiline(Box(s.Text, "Text to type. Saved as plain text, so no passwords.", 520, v => s.Text = v))),
            StepKind.Wait => Ui.Row(Label("Wait"), Ui.Number(s.Ms ?? 0, 0, 600000, 10, v => Changed(() => s.Ms = v)), Ui.Hint("ms")),
            StepKind.Click or StepKind.MouseDown or StepKind.MouseUp => Ui.Row(
                Label("Mouse click"),
                HowChoice(s, StepKind.Click, StepKind.MouseDown, StepKind.MouseUp),
                Ui.Choice<MouseButton>([("Left", MouseButton.Left), ("Right", MouseButton.Right), ("Middle", MouseButton.Middle)],
                    s.Button ?? MouseButton.Left, v => Changed(() => s.Button = v)),
                Duration(s, StepKind.MouseDown)),
            StepKind.MouseMove => MoveRow(s, Label("Move mouse")),
            StepKind.Launch => LaunchRow(s, Label("Open"), Box),
            StepKind.Focus => FocusRow(s, Label("Bring to front"), Box),
            _ => Ui.Row(Label("Media"), Ui.Choice(MediaActions, s.Media ?? MediaAction.PlayPause, v => Changed(() => s.Media = v)))
        };
        static TextBox Multiline(TextBox t)
        {
            t.AcceptsReturn = true;
            t.TextWrapping = TextWrapping.Wrap;
            return t;
        }

        var row = new Border
        {
            CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6), Background = RowBrush, MinHeight = 44,
            Child = Ui.Row(new TextBlock { Text = $"{i + 1}", Width = 24, Foreground = Ui.Muted }, what)
        };
        // Also when the click lands in a text box or list inside the row.
        row.AddHandler(PointerPressedEvent, (_, _) => SelectRow(i), RoutingStrategies.Tunnel, true);
        row.AddHandler(GotFocusEvent, (_, _) => SelectRow(i), RoutingStrategies.Bubble, true);
        return row;
    }

    Control HowChoice(MacroStep s, StepKind press, StepKind hold, StepKind letGo) =>
        Ui.Choice<StepKind>([("Press", press), ("Hold down", hold), ("Let go", letGo)], s.Kind,
            v => Rebuild(() => { s.Kind = v; s.Ms = v == hold ? s.Ms ?? 500 : null; }));

    /// <summary>Shown only for a hold. Zero keeps it down until a "Let go" step or the end of the macro.</summary>
    Control Duration(MacroStep s, StepKind hold)
    {
        var row = Ui.Row(Ui.Hint("for"), Ui.Number(s.Ms ?? 0, 0, 600000, 50, v => Changed(() => s.Ms = v)), Ui.Hint("ms (0 = until Let go)"));
        row.IsVisible = s.Kind == hold;
        return row;
    }

    Control MoveRow(MacroStep s, Control label)
    {
        const string idle = "Read position in 3 s";
        var x = Ui.Number(s.X ?? 0, -100000, 100000, 1, v => Changed(() => s.X = v));
        var y = Ui.Number(s.Y ?? 0, -100000, 100000, 1, v => Changed(() => s.Y = v));
        var read = new Button { Content = idle };
        ToolTip.SetTip(read, "Move the mouse to the right spot and leave it there until the countdown ends");
        read.Click += async (_, _) =>
        {
            read.IsEnabled = false;
            for (int i = 3; i > 0; i--)
            {
                read.Content = $"Reading in {i}";
                await Task.Delay(1000);
            }
            if (WindowsInput.MousePosition() is { } at) (x.Value, y.Value) = (at.X, at.Y);
            read.Content = idle;
            read.IsEnabled = true;
        };
        return Ui.Row(label, Ui.Hint("X"), x, Ui.Hint("Y"), y, read);
    }

    Control ShortcutRow(MacroStep s, Control label)
    {
        bool now = _capture == Capture.Shortcut && _capturing == s;
        var ids = InputKeys.All.Select(k => k.Id).ToArray();
        var more = new ComboBox { PlaceholderText = "Add a key", MinWidth = 130, ItemsSource = ids.Select(KeyLabels.InMacro).ToArray() };
        ToolTip.SetTip(more, "For keys that Windows keeps for itself, such as Win and Print Screen");
        more.SelectionChanged += (_, _) =>
        {
            if (more.SelectedIndex < 0 || (s.Shortcut ??= []).Contains(ids[more.SelectedIndex])) return;
            Rebuild(() => s.Shortcut = Sorted(s.Shortcut.Append(ids[more.SelectedIndex])));
        };
        return Ui.Row(label,
            new TextBlock { Text = now ? "Press the keys together now" : Keys(s.Shortcut), FontWeight = FontWeight.SemiBold, MinWidth = 180 },
            Ui.Button(now ? "Cancel" : "Set by pressing keys", () =>
            {
                StopCapture();
                if (!now) { _capture = Capture.Shortcut; _capturing = s; }
                Load();
            }),
            more,
            Ui.Button("Clear", () => Rebuild(() => s.Shortcut = [])));
    }

    Control LaunchRow(MacroStep s, Control label, Func<string?, string, double, Action<string>, TextBox> box)
    {
        var target = box(s.Target, "Program, file or web address", 380, v => s.Target = v);
        async Task Browse()
        {
            if (TopLevel.GetTopLevel(this) is not { } top) return;
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose what to open" });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) target.Text = path;
        }
        return Ui.Row(label, target, Ui.Button("Browse", () => _ = Browse()), box(s.Arguments, "Arguments (optional)", 180, v => s.Arguments = v));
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
        int slot = _slot;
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
            _model.Test(slot);
            b.Content = "Try it in 3 seconds";
            b.IsEnabled = true;
        };
        return b;
    }

    static List<string> Sorted(IEnumerable<string> keys) => keys.OrderBy(k => InputKeys.IsModifier(k) ? 0 : 1).ToList();

    public void StopCapture()
    {
        if (_capture == Capture.Record && _held.Count > 0)
            Changed(() => { foreach (var id in _held) Macro.Steps.Add(new() { Kind = StepKind.KeyUp, Key = id }); });
        _capture = Capture.None;
        _capturing = null;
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
        if (_capture == Capture.None) return;
        e.Handled = true;
        string id = KeyId(e.PhysicalKey);
        if (InputKeys.Find(id) == null) return;
        if (_capture == Capture.Shortcut && down && _held.Count == 0) _capturing!.Shortcut = [];
        if (down ? !_held.Add(id) : !_held.Remove(id)) return;

        Rebuild(() =>
        {
            if (_capture == Capture.Shortcut)
            {
                if (down) _capturing!.Shortcut = Sorted(_capturing.Shortcut!.Append(id));
                else if (_held.Count == 0) { _capture = Capture.None; _capturing = null; }
                return;
            }
            int gap = (int)_sinceLast.ElapsedMilliseconds;
            if (_recordPauses && _sinceLast.IsRunning && gap > 0) Macro.Steps.Add(new() { Kind = StepKind.Wait, Ms = gap });
            _sinceLast.Restart();
            Macro.Steps.Add(new() { Kind = down ? StepKind.KeyDown : StepKind.KeyUp, Key = id });
        });
    }
}
