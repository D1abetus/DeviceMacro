using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeviceMacro.Core;
using MouseButton = DeviceMacro.Core.MouseButton;

namespace DeviceMacro.App;

/// <summary>Edits what one G-key does.</summary>
public sealed class MacroPanel : UserControl
{
    enum Capture { None, Shortcut, Record }

    static readonly (string, MacroKind)[] Kinds =
    [
        ("Nothing", MacroKind.None), ("Type text", MacroKind.Text), ("Press a shortcut", MacroKind.Shortcut),
        ("Play a sequence", MacroKind.Sequence), ("Open a program, file or website", MacroKind.Launch), ("Media control", MacroKind.Media)
    ];
    static readonly (string, RepeatMode)[] Repeats =
        [("Once per press", RepeatMode.Once), ("Repeat while held", RepeatMode.WhileHeld), ("Press to start, press to stop", RepeatMode.Toggle)];
    static readonly (string, MediaAction)[] MediaActions =
    [
        ("Play or pause", MediaAction.PlayPause), ("Next track", MediaAction.Next), ("Previous track", MediaAction.Previous),
        ("Stop", MediaAction.Stop), ("Mute", MediaAction.Mute), ("Volume up", MediaAction.VolumeUp), ("Volume down", MediaAction.VolumeDown)
    ];

    readonly AppModel _model;
    readonly StackPanel _keys = new() { Spacing = 6, Width = 250 };
    readonly StackPanel _editor = new() { Spacing = 12 };
    readonly Stopwatch _sinceLast = new();
    readonly HashSet<string> _held = [];
    Capture _capture;
    bool _recordPauses = true;
    int _slot;

    public event Action<int>? SlotChanged;
    Macro Macro => _model.Profile.GKeys[_slot];

    public MacroPanel(AppModel model)
    {
        _model = model;
        var grid = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 14, Children = { Ui.Card(_keys), Ui.Card(_editor) } };
        Grid.SetColumn(grid.Children[1], 1);
        Content = grid;
        Load();
    }

    public void Pick(int slot)
    {
        if (slot == _slot) return;
        _slot = slot;
        StopCapture();
        Load();
        SlotChanged?.Invoke(slot);
    }

    public int Slot => _slot;

    public void Load()
    {
        ShowKeys();
        ShowEditor();
    }

    void Changed()
    {
        _model.Touch();
        ShowKeys();
    }

    static string Describe(Macro m) => m.Name.Length > 0 ? m.Name : m.Kind switch
    {
        MacroKind.Text => m.Text.Length == 0 ? "Type text" : $"Type \"{m.Text.ReplaceLineEndings(" ")}\"",
        MacroKind.Shortcut => m.Shortcut.Count == 0 ? "Shortcut" : string.Join(" + ", m.Shortcut.Select(InputKeys.Label)),
        MacroKind.Sequence => m.Steps.Count == 1 ? "1 step" : $"{m.Steps.Count} steps",
        MacroKind.Launch => m.Target.Length == 0 ? "Open something" : $"Open {(m.Target.Contains("://") ? m.Target : Path.GetFileName(m.Target.TrimEnd('\\')))}",
        MacroKind.Media => MediaActions.First(a => a.Item2 == m.Media).Item1,
        _ => "Nothing set"
    };

    void ShowKeys()
    {
        _keys.Children.Clear();
        for (int i = 0; i < KeyMap.GKeyCount; i++)
        {
            int slot = i;
            var m = _model.Profile.GKeys[i];
            var what = new TextBlock { Text = Describe(m), TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, MaxWidth = 180 };
            if (m.Kind == MacroKind.None) what.Foreground = Ui.Muted;
            var b = Ui.Button("", () => Pick(slot));
            b.Content = Ui.Row(new TextBlock { Text = $"G{i + 1}", Width = 26, FontWeight = Avalonia.Media.FontWeight.SemiBold }, what);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            if (i == _slot) b.Classes.Add("accent");
            _keys.Children.Add(b);
        }
    }

    void ShowEditor()
    {
        var m = Macro;
        _editor.Children.Clear();
        var kind = Ui.Choice(Kinds, m.Kind, v => { StopCapture(); m.Kind = v; Changed(); ShowEditor(); });
        kind.MinWidth = 260;
        var name = Ui.Input(m.Name, "Optional", v => { m.Name = v; Changed(); });
        name.Width = 220;
        var top = Ui.Row(Ui.Field($"When I press G{_slot + 1}", kind));
        if (m.Kind != MacroKind.None) top.Children.Add(Ui.Field("Name", name));
        if (m.Kind is not (MacroKind.None or MacroKind.Launch))
            top.Children.Add(Ui.Field("Repeat", Ui.Choice(Repeats, m.Repeat, v => { m.Repeat = v; Changed(); ShowEditor(); })));
        if (m.Repeat != RepeatMode.Once && m.Kind is not (MacroKind.None or MacroKind.Launch))
            top.Children.Add(Ui.Field("Pause between (ms)", Ui.Number(m.RepeatDelayMs, 10, 60000, 10, v => { m.RepeatDelayMs = v; Changed(); })));
        _editor.Children.Add(top);

        switch (m.Kind)
        {
            case MacroKind.None:
                _editor.Children.Add(Ui.Hint("Choose what this key should do."));
                return;
            case MacroKind.Text:
                var text = Ui.Input(m.Text, "Text to type", v => { m.Text = v; Changed(); });
                text.AcceptsReturn = true;
                text.MinHeight = 110;
                text.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
                _editor.Children.Add(text);
                _editor.Children.Add(Ui.Hint("Saved as plain text on this PC, so don't use it for passwords."));
                break;
            case MacroKind.Shortcut: ShowShortcut(m); break;
            case MacroKind.Sequence: ShowSequence(m); break;
            case MacroKind.Launch: ShowLaunch(m); break;
            case MacroKind.Media:
                _editor.Children.Add(Ui.Field("Action", Ui.Choice(MediaActions, m.Media, v => { m.Media = v; Changed(); })));
                break;
        }
        _editor.Children.Add(TestButton());
    }

    Control TestButton()
    {
        int slot = _slot;
        var b = new Button { Content = "Try it in 3 seconds" };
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

    Control KeyChooser(string prompt, Action<string> chosen)
    {
        var keys = InputKeys.All.ToArray();
        var box = new ComboBox { PlaceholderText = prompt, MinWidth = 150, ItemsSource = keys.Select(k => k.Label).ToArray() };
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) chosen(keys[box.SelectedIndex].Id); };
        return box;
    }

    void ShowShortcut(Macro m)
    {
        string now = m.Shortcut.Count == 0 ? "No keys yet" : string.Join(" + ", m.Shortcut.Select(InputKeys.Label));
        _editor.Children.Add(new TextBlock { Text = _capture == Capture.Shortcut ? "Press the keys together now" : now, FontSize = 22 });
        _editor.Children.Add(Ui.Row(
            Ui.Button(_capture == Capture.Shortcut ? "Cancel" : "Set by pressing keys", () =>
            {
                if (_capture == Capture.Shortcut) StopCapture(); else StartCapture(Capture.Shortcut);
                ShowEditor();
            }),
            KeyChooser("Add a key", id => { if (!m.Shortcut.Contains(id)) m.Shortcut.Add(id); Changed(); ShowEditor(); }),
            Ui.Button("Clear", () => { m.Shortcut.Clear(); Changed(); ShowEditor(); })));
        _editor.Children.Add(Ui.Hint("Windows keeps some keys for itself, such as Win and Print Screen. Add those from the list."));
    }

    void ShowLaunch(Macro m)
    {
        var target = Ui.Input(m.Target, "C:\\Games\\game.exe or https://example.com", v => { m.Target = v; Changed(); });
        target.Width = 460;
        async Task Browse()
        {
            var top = TopLevel.GetTopLevel(this);
            if (top == null) return;
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose what to open" });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) target.Text = path;
        }
        _editor.Children.Add(Ui.Field("Program, file or web address", Ui.Row(target, Ui.Button("Browse", () => _ = Browse()))));
        var args = Ui.Input(m.Arguments, "Optional", v => { m.Arguments = v; Changed(); });
        args.Width = 460;
        args.HorizontalAlignment = HorizontalAlignment.Left;
        _editor.Children.Add(Ui.Field("Arguments", args));
    }

    void ShowSequence(Macro m)
    {
        void Add(MacroStep s) { m.Steps.Add(s); Changed(); ShowEditor(); }
        bool recording = _capture == Capture.Record;
        var pauses = new CheckBox { Content = "Record pauses", IsChecked = _recordPauses };
        pauses.IsCheckedChanged += (_, _) => _recordPauses = pauses.IsChecked == true;
        var record = Ui.Button(recording ? "Stop recording" : "Record keys", () =>
        {
            if (recording) StopCapture(); else StartCapture(Capture.Record);
            ShowEditor();
        });
        if (recording) record.Classes.Add("accent");
        _editor.Children.Add(Ui.Row(record, pauses,
            KeyChooser("Add key", id => Add(new() { Kind = StepKind.KeyPress, Key = id })),
            Ui.Button("Add text", () => Add(new() { Kind = StepKind.Text, Text = "" })),
            Ui.Button("Add pause", () => Add(new() { Kind = StepKind.Wait, Ms = 100 })),
            Ui.Button("Add click", () => Add(new() { Kind = StepKind.Click })),
            Ui.Button("Clear", () => { m.Steps.Clear(); Changed(); ShowEditor(); })));

        var list = new StackPanel { Spacing = 4 };
        for (int i = 0; i < m.Steps.Count; i++) list.Children.Add(StepRow(m, i));
        if (m.Steps.Count == 0) list.Children.Add(Ui.Hint(recording ? "Type now. Each key shows up here." : "No steps yet. Record some keys or add steps one by one."));
        var scroll = new ScrollViewer { Content = list, MaxHeight = 190 };
        _editor.Children.Add(scroll);
        if (recording) Dispatcher.UIThread.Post(scroll.ScrollToEnd, DispatcherPriority.Background);
    }

    Control StepRow(Macro m, int i)
    {
        var s = m.Steps[i];
        Control what = s.Kind switch
        {
            StepKind.KeyDown => new TextBlock { Text = $"Hold {InputKeys.Label(s.Key)}" },
            StepKind.KeyUp => new TextBlock { Text = $"Let go of {InputKeys.Label(s.Key)}" },
            StepKind.KeyPress => new TextBlock { Text = $"Press {InputKeys.Label(s.Key)}" },
            StepKind.Text => Wide(Ui.Input(s.Text ?? "", "Text to type", v => { s.Text = v; Changed(); })),
            StepKind.Wait => Ui.Row(new TextBlock { Text = "Pause" }, Ui.Number(s.Ms, 0, 600000, 10, v => { s.Ms = v; Changed(); }), new TextBlock { Text = "ms" }),
            _ => Ui.Row(new TextBlock { Text = "Mouse click" }, Ui.Choice<MouseButton>(
                [("Left", MouseButton.Left), ("Right", MouseButton.Right), ("Middle", MouseButton.Middle)], s.Button, v => { s.Button = v; Changed(); }))
        };
        static Control Wide(TextBox t) { t.Width = 260; t.HorizontalAlignment = HorizontalAlignment.Left; return t; }

        void Move(int by)
        {
            int to = i + by;
            if (to < 0 || to >= m.Steps.Count) return;
            (m.Steps[i], m.Steps[to]) = (m.Steps[to], m.Steps[i]);
            Changed();
            ShowEditor();
        }
        var number = new TextBlock { Text = $"{i + 1}", Width = 28, Foreground = Ui.Muted };
        var holder = new Border { Width = 330, Child = what };
        what.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Row(number, holder, Ui.Button("Up", () => Move(-1)), Ui.Button("Down", () => Move(1)),
            Ui.Button("Remove", () => { m.Steps.RemoveAt(i); Changed(); ShowEditor(); }));
    }

    void StartCapture(Capture what)
    {
        _capture = what;
        _held.Clear();
        _sinceLast.Reset();
        if (what == Capture.Shortcut) { Macro.Shortcut.Clear(); }
    }

    public void StopCapture()
    {
        if (_capture == Capture.Record && _held.Count > 0)
        {
            foreach (var id in _held) Macro.Steps.Add(new() { Kind = StepKind.KeyUp, Key = id });
            Changed();
        }
        _capture = Capture.None;
        _held.Clear();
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
        if (down ? !_held.Add(id) : !_held.Remove(id)) return;

        if (_capture == Capture.Shortcut)
        {
            if (down)
            {
                Macro.Shortcut.Add(id);
                Macro.Shortcut = Macro.Shortcut.OrderBy(k => InputKeys.IsModifier(k) ? 0 : 1).ToList();
            }
            else if (_held.Count == 0) _capture = Capture.None;
        }
        else
        {
            int gap = (int)_sinceLast.ElapsedMilliseconds;
            if (_recordPauses && _sinceLast.IsRunning && gap > 0) Macro.Steps.Add(new() { Kind = StepKind.Wait, Ms = gap });
            _sinceLast.Restart();
            Macro.Steps.Add(new() { Kind = down ? StepKind.KeyDown : StepKind.KeyUp, Key = id });
        }
        Changed();
        ShowEditor();
    }
}
