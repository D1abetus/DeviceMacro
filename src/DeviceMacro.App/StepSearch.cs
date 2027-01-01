using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace DeviceMacro.App;

/// <summary>A step that the search found, with the menus it is in.</summary>
public sealed record FoundStep(StepChoice Choice, IReadOnlyList<StepGroup> Groups)
{
    public string Menus { get; } = string.Join(", ", Groups.Select(g => g.Name));
}

/// <summary>Finds steps from all the menus on the left edge of the recorder.</summary>
public static class StepSearch
{
    /// <summary>Other words that people use for a step, or that are only in its settings window.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Also = new Dictionary<string, string>
    {
        ["Mouse click"] = "left right middle double press button hold release",
        ["Move mouse"] = "cursor pointer position drag",
        ["Mouse wheel"] = "scroll",
        ["Change DPI"] = "sensitivity speed",
        ["Press key"] = "button hold release",
        ["Shortcut"] = "hotkey key combination ctrl alt shift",
        ["Press a controller button"] = "gamepad xbox playstation joystick trigger",
        ["Move a stick"] = "gamepad xbox playstation joystick",
        ["Wait"] = "delay pause sleep random time",
        ["Wait for a program"] = "process application app exe",
        ["Wait for a clock time"] = "schedule timer hour",
        ["Wait for user input"] = "key click press",
        ["Ask for a text"] = "input box prompt question password",
        ["Ask Yes or No"] = "question confirm prompt message box",
        ["Wait for user voice command"] = "speech microphone say listen",
        ["Voice command Yes or No"] = "speech microphone say listen question",
        ["Open a file or program"] = "launch start run exe application app folder",
        ["Copy, move or delete a file"] = "remove rename folder",
        ["Activate or close a window"] = "focus front switch",
        ["Move or resize a window"] = "position size place",
        ["Minimize or maximize a window"] = "restore hide full",
        ["Keep a window always on top"] = "pin front",
        ["Make a window see-through"] = "transparent opacity",
        ["Shut down"] = "power off",
        ["Restart"] = "reboot power",
        ["Sleep"] = "power",
        ["Lock"] = "screen",
        ["Log out"] = "sign off",
        ["Virtual desktop"] = "switch",
        ["Print a file"] = "printer paper",
        ["Print page"] = "printer paper",
        ["Run PowerShell command"] = "script cmd terminal",
        ["Set the clipboard text"] = "copy",
        ["Type text"] = "write",
        ["Type date or time"] = "write clock day",
        ["Find an image"] = "picture search screen",
        ["Find a text (OCR)"] = "search read screen",
        ["Scan text (OCR)"] = "read screen",
        ["Take a screenshot"] = "capture picture save",
        ["Open a web address"] = "url link website browser internet page",
        ["Ping server"] = "network internet connection online",
        ["IF program is running"] = "process application app exe open",
        ["IF battery level"] = "charge percent low empty mouse headset keyboard laptop",
        ["IF battery is charging"] = "charger plugged power mouse headset keyboard laptop",
        ["IF network is connected"] = "internet wi-fi wifi cable ethernet online offline connection",
        ["IF computer is idle"] = "away unused inactive afk time",
        ["DNS check"] = "network internet domain ip address",
        ["Play a sound"] = "music song mp3 wav file",
        ["Stop sounds"] = "music silence quiet",
        ["Text to speech"] = "speak say read voice tts",
        ["Media button"] = "music play pause next previous track mute volume",
        ["App volume"] = "mute sound louder quieter program",
        ["Record sound"] = "microphone clip",
        ["Create a variable"] = "value",
        ["Set a variable"] = "value change",
        ["Calculate"] = "math number sum plus minus",
        ["Data list"] = "table csv excel rows",
        ["Show a message"] = "notification popup box alert",
        ["Comment"] = "note",
        ["Stop this macro"] = "end exit quit",
        ["Run another macro"] = "start play call",
        ["ELSE"] = "otherwise condition",
        ["REPEAT"] = "loop times",
        ["REPEAT IF"] = "loop while",
        ["REPEAT UNTIL"] = "loop while",
        ["REPEAT for each line"] = "loop file list",
        ["Leave the REPEAT"] = "loop break exit stop",
        ["Label"] = "goto jump",
        ["Go to label"] = "goto jump"
    };

    /// <summary>Every step once, in the order of the menus. Some are in many of them.</summary>
    static IReadOnlyList<FoundStep> All => field ??=
        [.. StepCatalog.Groups.SelectMany(g => g.Choices, (g, c) => (Group: g, Choice: c)).GroupBy(p => p.Choice, p => p.Group, ReferenceEqualityComparer.Instance)
            .Select(p => new FoundStep((StepChoice)p.Key!, [.. p]))];

    /// <summary>The steps that have every word of the text, the best ones first. Without a text, all of them.</summary>
    public static IReadOnlyList<FoundStep> Find(string text)
    {
        var words = Words(text);
        return [.. All.Select(f => (Step: f, Rank: words.Length == 0 ? 0 : words.Max(w => Rank(f, w)))).Where(f => f.Rank < None).OrderBy(f => f.Rank).Select(f => f.Step)];
    }

    const int None = 5;

    static int Rank(FoundStep f, string word)
    {
        bool Starts(string text) => Words(text).Any(w => w.StartsWith(word, StringComparison.OrdinalIgnoreCase));
        string name = f.Choice.Name;
        return name.StartsWith(word, StringComparison.OrdinalIgnoreCase) ? 0 : Starts(name) ? 1 : name.Contains(word, StringComparison.OrdinalIgnoreCase) ? 2
            : f.Groups.Any(g => Starts(g.Name)) ? 3 : Also.TryGetValue(name, out var also) && Starts(also) ? 4 : None;
    }

    static string[] Words(string text) => text.Split([' ', ',', '/', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>The search above the menus of the recorder: a text field, and under it the steps that it finds.</summary>
sealed class StepSearchBox : DockPanel
{
    readonly Action<StepChoice> _picked;
    readonly TextBox _text = new() { Watermark = "Search all steps, such as click", Margin = new Thickness(0, 0, 0, 8) };
    readonly ListBox _list;
    readonly TextBlock _none = Ui.Hint("Nothing was found.");

    public StepSearchBox(Action<StepChoice> picked)
    {
        _picked = picked;
        // The popup is never wider than 456 with its edges.
        (Width, Height) = (428, 420);
        AutomationProperties.SetName(_text, "Search all steps");
        _list = new()
        {
            Background = Brushes.Transparent, Padding = new Thickness(0), Focusable = false,
            ItemTemplate = new FuncDataTemplate<FoundStep>((f, _) => f == null ? null : Row(f)), ItemContainerTheme = MacroEditor.RowTheme()
        };
        _none.Margin = new Thickness(6);
        SetDock(_text, Dock.Top);
        Children.AddRange([_text, new Panel { Children = { _none, _list } }]);
        _text.TextChanged += (_, _) => Fill();
        // Before the text field, which would take the arrows for itself. The focus stays in it all the time.
        _text.AddHandler(KeyDownEvent, Pressed, RoutingStrategies.Tunnel);
        _list.Tapped += (_, e) => { if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext is FoundStep f) _picked(f.Choice); };
        Fill();
    }

    /// <summary>Ready for a new search.</summary>
    public void Start()
    {
        _text.Text = "";
        Fill();
        _text.Focus();
    }

    void Fill()
    {
        var found = StepSearch.Find(_text.Text ?? "");
        _list.ItemsSource = found;
        _none.IsVisible = found.Count == 0;
        Select(0);
    }

    void Select(int i)
    {
        if (_list.ItemCount == 0) return;
        _list.SelectedIndex = Math.Clamp(i, 0, _list.ItemCount - 1);
        _list.ScrollIntoView(_list.SelectedIndex);
    }

    void Pressed(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return;
        switch (e.Key)
        {
            case Key.Down: Select(_list.SelectedIndex + 1); break;
            case Key.Up: Select(_list.SelectedIndex - 1); break;
            case Key.PageDown: Select(_list.SelectedIndex + 10); break;
            case Key.PageUp: Select(_list.SelectedIndex - 10); break;
            case Key.Enter: if (_list.SelectedItem is FoundStep f) _picked(f.Choice); break;
            default: return;
        }
        e.Handled = true;
    }

    static Control Row(FoundStep f)
    {
        var g = f.Groups[0];
        var menus = new TextBlock { Text = f.Menus, Foreground = Ui.Muted, FontSize = 12, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var icon = new MacroEditor.Icon(g.Shape, g.Brush, 18) { Margin = new Thickness(0, 0, 8, 0) };
        SetDock(menus, Dock.Right);
        SetDock(icon, Dock.Left);
        var name = new TextBlock { Text = f.Choice.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        return new Border { Background = Brushes.Transparent, Padding = new Thickness(8, 6, 16, 6), Child = new DockPanel { Children = { menus, icon, name } } };
    }
}
