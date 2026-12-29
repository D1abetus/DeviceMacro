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
        Content = Ui.Row(_on, ChangeButton(model, voice, "Change"));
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
    }

    /// <summary>What is wrong with a shortcut, or nothing.</summary>
    /// <param name="mine">The keys that the same action has now, which are not a clash.</param>
    public static string Problem(Config c, IReadOnlyList<string> keys, IReadOnlyList<string> mine)
    {
        if (keys.Count == 0) return "";
        if (HotKeys.Parse(keys) is not { } wanted) return "A shortcut needs one key, and Ctrl, Shift, Alt or Win can be with it.";
        (string Name, List<string> Keys)[] all = [("VoiceMacro", c.VoiceKeys), ("SoundMacro", c.SoundKeys), ("Record in the Macro Recorder", c.Recorder.RecordKeys), ("Play in the Macro Recorder", c.Recorder.PlayKeys), ("Stop all macros", c.Recorder.StopAllKeys),
            .. c.Macros.Where(m => m.HotKey != null).Select(m => ($"the macro \"{m.Name}\"", m.HotKey!.Keys))];
        return all.FirstOrDefault(a => !ReferenceEquals(a.Keys, mine) && HotKeys.Parse(a.Keys) == wanted).Name is { } other ? $"This shortcut is already used for: {other}." : "";
    }
}

/// <summary>Asks for the shortcut of VoiceMacro or SoundMacro. It is kept as it is chosen.</summary>
public sealed class ListenShortcutWindow : Dialog
{
    readonly ShortcutPicker _picker;

    public ListenShortcutWindow(AppModel model, bool voice) : base($"{ListenShortcut.PartName(voice)} shortcut", false, "Close")
    {
        var problem = Ui.Hint("");
        _picker = new ShortcutPicker(ListenShortcut.Keys(model.Config, voice), keys =>
        {
            problem.Text = ListenShortcut.Problem(model.Config, keys, ListenShortcut.Keys(model.Config, voice));
            if (voice) model.Config.VoiceKeys = keys;
            else model.Config.SoundKeys = keys;
            // Someone who chooses a key wants to use it, also when the shortcut had been turned off.
            if (keys.Count > 0 && voice) model.Config.VoiceKey = true;
            else if (keys.Count > 0) model.Config.SoundKey = true;
            model.Touch();
        });
        var hint = Ui.Hint("Starts and stops listening, also inside a game. The key does not reach other programs while there is something to listen for.");
        (hint.Width, problem.Width) = (530, 530);
        SetBody(Ui.Column(Ui.Field($"Start and stop {ListenShortcut.PartName(voice)}", _picker), problem, hint));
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
