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
        ["Open the wheel menu"] = "radial circle pie choose macros",
        ["Mouse wheel"] = "scroll",
        ["Drag with the mouse"] = "drop move slide select pull",
        ["Type a hidden text"] = "password secret encrypted login pin",
        ["Make a QR code"] = "barcode create generate link",
        ["Take a picture with the camera"] = "webcam photo photograph",
        ["Read a file to a variable"] = "text csv json load open",
        ["List the files of a folder"] = "directory names search",
        ["Make a folder"] = "create new directory",
        ["Zip or unzip"] = "compress extract archive pack unpack",
        ["Read or write Excel"] = "cell row sheet xlsx table spreadsheet",
        ["Screen brightness"] = "dim light monitor display",
        ["Turn the screen off"] = "monitor display black sleep",
        ["Dark mode on or off"] = "light theme night windows",
        ["Keep the computer awake"] = "sleep caffeine prevent idle screen saver",
        ["Send an e-mail"] = "mail message gmail outlook smtp",
        ["Change the computer's volume"] = "master system loud quiet mute sound",
        ["Mute or unmute the microphone"] = "mic silence",
        ["Mute the computer's microphone"] = "mic silence unmute",
        ["Change the sound device"] = "headphones speakers output input switch default microphone",
        ["Send a message to a Discord channel"] = "webhook text screenshot post",
        ["Change a text"] = "replace split find regex pattern upper lower case trim substring cut length",
        ["Change mouse speed (DPI)"] = "sensitivity speed",
        ["Press key"] = "button hold release",
        ["Press a shortcut"] = "hotkey key combination ctrl alt shift",
        ["Press a controller button"] = "gamepad xbox playstation joystick trigger",
        ["Move a controller stick"] = "gamepad xbox playstation joystick",
        ["Wait"] = "delay pause sleep random time",
        ["Start branch"] = "fork multi parallel same time at once thread fiber split simultaneous",
        ["Wait for a branch to end"] = "fork join fiber stopped parallel",
        ["Stop a branch"] = "fork end fiber parallel",
        ["Catch failures"] = "error exception problem try",
        ["Run another macro"] = "subroutine call flow start parallel beside",
        ["Start another macro beside this one"] = "flow start parallel multi at once",
        ["Stop another macro"] = "flow stop end",
        ["Write to the log"] = "append line file",
        ["Wait for a program"] = "process application app exe",
        ["Wait for a clock time"] = "schedule timer hour await date day weekday time zone",
        ["Wait for a key or mouse button"] = "user input click press",
        ["Ask for a text"] = "input box prompt question password user",
        ["Ask Yes or No"] = "question confirm prompt message box",
        ["Wait for a voice command"] = "speech microphone say listen",
        ["Ask Yes or No by voice"] = "speech microphone say listen question command",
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
        ["Change virtual desktop"] = "switch",
        ["Save the Wi-Fi signal strength"] = "wireless bars rssi level",
        ["Wi-Fi signal strength"] = "wireless bars rssi level",
        ["Wait for Wi-Fi signal strength"] = "wireless bars rssi level",
        ["IF Wi-Fi signal strength"] = "wireless bars rssi level",
        ["Find Wi-Fi networks"] = "scan nearby ssid range discover search",
        ["Scan for Wi-Fi networks"] = "find nearby ssid range discover search",
        ["IF Wi-Fi network is found"] = "scan nearby ssid range discover",
        ["Find Bluetooth devices"] = "scan nearby range discover search",
        ["Scan for Bluetooth devices"] = "find nearby range discover search",
        ["IF Bluetooth device is found"] = "scan nearby range discover",
        ["Set wallpaper"] = "background desktop picture theme image screen",
        ["On-Screen Keyboard on or off"] = "osk virtual touch accessibility show hide type",
        ["Print a file"] = "printer paper",
        ["Print page"] = "printer paper",
        ["Run PowerShell command"] = "script cmd terminal",
        ["Set the clipboard text"] = "copy",
        ["Type text"] = "write",
        ["Type date or time"] = "write clock day",
        ["Find an image"] = "picture search screen",
        ["Find a text (OCR)"] = "search read screen",
        ["Read all text (OCR)"] = "scan read screen",
        ["Take a screenshot"] = "user capture picture save draw area",
        ["Open a web address"] = "url link website browser internet page",
        ["IF server answers (ping)"] = "network internet connection online check",
        ["IF program is running"] = "process application app exe open",
        ["IF battery level"] = "charge percent low empty mouse headset keyboard laptop",
        ["IF battery is charging"] = "charger plugged power mouse headset keyboard laptop",
        ["Save CPU, GPU or RAM to a variable"] = "processor graphics card memory load usage percent temperature temp heat task manager",
        ["IF CPU, GPU or RAM"] = "processor graphics card memory load usage percent temperature temp heat task manager",
        ["IF network is connected"] = "internet wi-fi wifi cable ethernet online offline connection",
        ["IF computer is idle"] = "away unused inactive afk time",
        ["IF time or day"] = "window clock hour date weekday month schedule between",
        ["Save the time zone"] = "get utc gmt offset clock",
        ["Choose a duration"] = "pick time length hours minutes seconds timer",
        ["Choose a date or time"] = "pick calendar clock day",
        ["IF DNS gives an address"] = "network internet domain ip address check",
        ["Play a sound"] = "music song mp3 wav file",
        ["Stop sounds"] = "music silence quiet",
        ["Text to speech"] = "speak say read voice tts",
        ["Media and volume keys"] = "music play pause next previous track mute button",
        ["Change app volume"] = "mute sound louder quieter program",
        ["Record the screen"] = "video capture film game screen recording VideoMacro",
        ["Record sound"] = "microphone clip",
        ["Create a variable"] = "value",
        ["Set a variable"] = "value change",
        ["Calculate"] = "math number sum plus minus",
        ["Next line of a list"] = "table csv excel rows data",
        ["Show a message"] = "notification popup box alert",
        ["Comment"] = "note",
        ["Stop this macro"] = "end exit quit",
        ["Run another macro"] = "start play call",
        ["ELSE"] = "otherwise condition",
        ["REPEAT"] = "loop times",
        ["REPEAT IF"] = "loop while",
        ["REPEAT UNTIL"] = "loop while",
        ["REPEAT for each line"] = "loop file list",
        ["Stop repeating (leave the REPEAT)"] = "loop break exit stop",
        ["Label"] = "goto jump",
        ["Go to label"] = "goto jump",
        ["Paste from the clipboard"] = "insert ctrl",
        ["Save what you say to a file"] = "speak write notes word excel dictate speech microphone docx xlsx",
        ["Save what you say to a variable"] = "dictate speech microphone talk write",
        ["Speech to text"] = "dictate voice microphone talk write type say",
        ["Type what you say"] = "dictate voice speech microphone talk write",
        ["Read barcode / QR code from an area"] = "scan",
        ["Object recognition"] = "recognize objects ai what",
        ["Show a Windows notification"] = "popup alert toast",
        ["Change Launchpad page"] = "next previous go to",
        ["Change Stream Deck page"] = "next previous go to",
        ["Change the lights of the keyboard"] = "color rgb flash blink key led",
        ["Play a light show on the Launchpad"] = "animation pads colors",
        ["Sticks move the mouse, on or off"] = "gamepad xbox playstation joystick pointer cursor scroll",
        ["Launchpad stealth on or off"] = "lights dark",
        ["Stream Deck stealth on or off"] = "displays dark",
        ["Save a variable"] = "file clipboard write",
        ["Start or stop the OBS recording"] = "record video",
        ["Start or stop the stream"] = "live streaming"
    };

    /// <summary>The steps of all menus, each once. With the ways of joined steps, a way can be found on its own, such as Restart.</summary>
    static IReadOnlyList<FoundStep> All(bool ways) =>
        [.. StepCatalog.Subjects.SelectMany(g => g.Choices.SelectMany(c => ways ? [c, .. c.Ways.Select(w => w.Choice)] : new[] { c }), (g, c) => (Group: g, Choice: c)).GroupBy(p => p.Choice.Name)
            // What is in a menu as it is comes before a way that has the same name, because it opens all the ways.
            .Select(p => new FoundStep(p.First().Choice, [.. p.Select(x => x.Group).Distinct()]))];
    static IReadOnlyList<FoundStep> Menus => field ??= All(false);
    static IReadOnlyList<FoundStep> Ways => field ??= All(true);

    /// <summary>The steps that have every word of the text, the best ones first. Without a text, all that are in the menus.</summary>
    public static IReadOnlyList<FoundStep> Find(string text)
    {
        var words = Words(text);
        return words.Length == 0 ? Menus : [.. Ways.Select(f => (Step: f, Rank: words.Max(w => Rank(f, w)))).Where(f => f.Rank < None).OrderBy(f => f.Rank)
            // A name that is exactly what was written comes before longer ones.
            .ThenBy(f => Words(f.Step.Choice.Name).Length == words.Length ? 0 : 1).Select(f => f.Step)];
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
            ItemTemplate = new FuncDataTemplate<FoundStep>((f, _) => f == null ? null : Row(f)), ItemContainerTheme = StepsPane.RowTheme()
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
