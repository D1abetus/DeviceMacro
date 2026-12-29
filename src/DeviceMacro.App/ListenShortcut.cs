using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The shortcut that starts and stops VoiceMacro or SoundMacro: on or off, and a button to change it.</summary>
public sealed class ListenShortcut : UserControl
{
    readonly AppModel _model;
    readonly bool _voice;
    readonly CheckBox _on = new();
    readonly TextBlock _clash = ShortcutRow.Clash();

    public ListenShortcut(AppModel model, bool voice)
    {
        (_model, _voice) = (model, voice);
        ToolTip.SetTip(_on, "It works also inside a game. Other programs don't get the key then.");
        _on.IsCheckedChanged += (_, _) =>
        {
            bool on = _on.IsChecked == true;
            if (on == IsOn(model.Config, voice)) return;
            if (voice) model.Config.VoiceKey = on;
            else model.Config.SoundKey = on;
            model.Touch();
        };
        Content = Ui.Row(_on, ChangeButton(model, voice, "Change"), _clash);
        Show();
        AttachedToVisualTree += (_, _) => { model.Changed += Show; Show(); };
        DetachedFromVisualTree += (_, _) => model.Changed -= Show;
    }

    /// <summary>Opens the window where the shortcut is changed.</summary>
    public static Button ChangeButton(AppModel model, bool voice, string text)
    {
        var change = new Button { Content = text };
        Avalonia.Automation.AutomationProperties.SetName(change, $"Change the {PartName(voice)} shortcut");
        change.Click += (_, _) => _ = new ListenShortcutWindow(model, voice).Open(change);
        return change;
    }

    public static string PartName(bool voice) => voice ? "VoiceMacro" : "SoundMacro";
    public static List<string> Keys(Config c, bool voice) => voice ? c.VoiceKeys : c.SoundKeys;
    static bool IsOn(Config c, bool voice) => voice ? c.VoiceKey : c.SoundKey;

    /// <summary>The shortcut in words, or null when there is none in use.</summary>
    public static string? InUse(Config c, bool voice) => IsOn(c, voice) && HotKeys.Parse(Keys(c, voice)) != null ? MacroText.Keys(Keys(c, voice)) : null;

    void Show()
    {
        var keys = Keys(_model.Config, _voice);
        _on.Content = keys.Count == 0 ? "No shortcut" : $"{MacroText.Keys(keys)} starts and stops";
        _on.IsEnabled = keys.Count > 0;
        _on.IsChecked = IsOn(_model.Config, _voice);
        _clash.Text = IsOn(_model.Config, _voice) ? Problem(_model.Config, keys, keys, true) : "";
    }

    /// <summary>What is wrong with a shortcut, or nothing.</summary>
    /// <param name="mine">The keys that the same action has now, which are not a clash.</param>
    /// <param name="inUse">Leaves out those of VoiceMacro and SoundMacro that are turned off.</param>
    public static string Problem(Config c, IReadOnlyList<string> keys, IReadOnlyList<string> mine, bool inUse = false)
    {
        if (keys.Count == 0) return "";
        if (HotKeys.Parse(keys) is not { } wanted) return "A shortcut needs one key, and Ctrl, Shift, Alt or Win can be with it.";
        (string Name, List<string> Keys)[] all = [("VoiceMacro", inUse && !c.VoiceKey ? [] : c.VoiceKeys), ("SoundMacro", inUse && !c.SoundKey ? [] : c.SoundKeys), ("Record in the Macro Recorder", c.Recorder.RecordKeys), ("Play in the Macro Recorder", c.Recorder.PlayKeys), ("Stop all macros", c.Recorder.StopAllKeys),
            .. c.Macros.Where(m => m.HotKey != null).Select(m => ($"the macro \"{m.Name}\"", m.HotKey!.Keys))];
        return all.FirstOrDefault(a => !ReferenceEquals(a.Keys, mine) && HotKeys.Parse(a.Keys) == wanted).Name is { } other ? $"This shortcut is already used for: {other}." : "";
    }
}

/// <summary>One of the Macro Recorder's shortcuts, and a button to change it.</summary>
public sealed class ShortcutRow : UserControl
{
    public ShortcutRow(AppModel model, HotKeys.Use use)
    {
        var now = new TextBlock { MinWidth = 90, FontWeight = FontWeight.SemiBold };
        var clash = Clash();
        var change = new Button { Content = "Change" };
        Avalonia.Automation.AutomationProperties.SetName(change, $"Change the shortcut: {NameOf(use)}");
        change.Click += (_, _) => _ = new ShortcutWindow(model, NameOf(use), () => Keys(model.Config, use), keys => Set(model.Config, use, keys), use == HotKeys.Use.StopAll
            ? "Works always, also inside a game. The key does not reach other programs."
            : "Works while a macro is open in the Macro Recorder, also inside another program. The other program does not get the key then.").Open(change);
        Content = Ui.Row(now, change, clash);
        void Show()
        {
            var keys = Keys(model.Config, use);
            now.Text = keys.Count == 0 ? "No shortcut" : MacroText.Keys(keys);
            clash.Text = ListenShortcut.Problem(model.Config, keys, keys, true);
        }
        Show();
        AttachedToVisualTree += (_, _) => { model.Changed += Show; Show(); };
        DetachedFromVisualTree += (_, _) => model.Changed -= Show;
    }

    internal static TextBlock Clash() => new() { Foreground = new SolidColorBrush(Color.Parse("#E0A030")), TextWrapping = TextWrapping.Wrap, MaxWidth = 430 };

    public static string NameOf(HotKeys.Use use) => use switch { HotKeys.Use.Record => "Record, and stop recording", HotKeys.Use.Play => "Play, and stop playing", _ => "Stop all macros" };

    public static List<string> Keys(Config c, HotKeys.Use use) => use switch { HotKeys.Use.Record => c.Recorder.RecordKeys, HotKeys.Use.Play => c.Recorder.PlayKeys, _ => c.Recorder.StopAllKeys };

    /// <summary>The answer is what else changed because of it, or nothing.</summary>
    public static string Set(Config c, HotKeys.Use use, List<string> keys)
    {
        var s = c.Recorder;
        if (use == HotKeys.Use.Record) s.RecordKeys = keys;
        else if (use == HotKeys.Use.StopAll) s.StopAllKeys = keys;
        else
        {
            s.PlayKeys = keys;
            if (!s.BlockKeyboard && !s.BlockMouse) return "";
            // The new one has not been tested.
            s.BlockKeyboard = s.BlockMouse = false;
            return "Blocking was turned off, because the shortcut changed.";
        }
        return "";
    }
}

/// <summary>Asks for one shortcut. It is kept as it is chosen.</summary>
public class ShortcutWindow : Dialog
{
    readonly ShortcutPicker _picker;

    /// <param name="set">Takes the new keys, and answers what else changed because of them, or nothing.</param>
    public ShortcutWindow(AppModel model, string label, Func<List<string>> now, Func<List<string>, string> set, string about, string? title = null) : base(title ?? "Macro Recorder shortcut", false, "Close")
    {
        var problem = Ui.Hint("");
        _picker = new ShortcutPicker(now(), keys =>
        {
            string clash = ListenShortcut.Problem(model.Config, keys, now());
            problem.Text = $"{clash} {set(keys)}".Trim();
            model.Touch();
        });
        var hint = Ui.Hint(about);
        (hint.Width, problem.Width) = (530, 530);
        SetBody(Ui.Column(Ui.Field(label, _picker), problem, hint));
        // The shortcut that is chosen here must not start anything yet.
        var aside = model.Recorder.StepAside();
        Closed += (_, _) =>
        {
            _picker.Stop();
            aside.Dispose();
        };
    }

    protected override void OnKey(KeyEventArgs e, bool down) => _picker.OnKey(e, down);
}

/// <summary>Asks for the shortcut of VoiceMacro or SoundMacro.</summary>
public sealed class ListenShortcutWindow(AppModel model, bool voice) : ShortcutWindow(model, $"Start and stop {ListenShortcut.PartName(voice)}", () => ListenShortcut.Keys(model.Config, voice), keys =>
{
    var c = model.Config;
    // Someone who chooses a key wants to use it, also when the shortcut had been turned off.
    if (voice) (c.VoiceKeys, c.VoiceKey) = (keys, c.VoiceKey || keys.Count > 0);
    else (c.SoundKeys, c.SoundKey) = (keys, c.SoundKey || keys.Count > 0);
    return "";
}, "Starts and stops listening, also inside a game. The key does not reach other programs while there is something to listen for.", $"{ListenShortcut.PartName(voice)} shortcut");
