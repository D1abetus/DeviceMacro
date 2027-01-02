using Avalonia.Controls;
using Avalonia.Input;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Asks for the shortcut that plays a macro, and how it plays it. Nothing changes before OK.</summary>
public sealed class MacroShortcutWindow : Dialog
{
    readonly AppModel _model;
    readonly Macro _macro;
    readonly ShortcutPicker _picker;
    readonly TextBlock _note = Ui.Hint("");
    List<string> _keys;
    /// <summary>Takes the chosen keys from what has them now. Null when nothing was chosen here.</summary>
    Action? _room;
    bool _repeats;
    int _delay;

    public MacroShortcutWindow(AppModel model, Macro macro) : base($"Shortcut for \"{macro.Name}\"")
    {
        (_model, _macro) = (model, macro);
        (_keys, _repeats, _delay) = ([.. macro.HotKey?.Keys ?? []], macro.HotKey?.Repeats ?? false, macro.HotKey?.RepeatDelayMs ?? 50);
        _picker = new ShortcutPicker(_keys, keys => { _keys = keys; Check(); },
            async keys => await Shortcuts.MakeRoom(model.Config, this, keys, macro.HotKey?.Keys ?? []) is { } room && (_room = room) != null);
        Control how;
        if (macro.CanRepeat)
        {
            var pause = Ui.Row(Ui.Hint("Pause"), Ui.Number(_delay, 10, 60000, 10, v => _delay = v), Ui.Hint("ms"));
            pause.IsVisible = _repeats;
            var choice = Ui.Choice([("Once per press", false), ("Press to start, press to stop", true)], _repeats, v => pause.IsVisible = _repeats = v);
            Avalonia.Automation.AutomationProperties.SetName(choice, "How the shortcut plays it");
            how = Ui.Row(choice, pause);
        }
        else how = Ui.Hint("Plays once per press, because it opens or prints something.");
        var hint = Ui.Hint("Works in every program and game while DeviceMacro is running, also from the tray. The other program does not get the keys. Clear removes the shortcut.");
        (hint.Width, _note.Width) = (530, 530);
        SetBody(Ui.Column(Ui.Field("Keys", _picker), _note, Ui.Field("When pressed", how), hint));
        Check();
        // The shortcut that is chosen here must not start anything yet.
        var aside = model.Recorder.StepAside();
        _picker.HearAll(model, this);
        Closed += (_, _) =>
        {
            _picker.Stop();
            aside.Dispose();
        };
    }

    void Check()
    {
        string problem = _room != null ? Shortcuts.Shape(_keys) : Shortcuts.Problem(_model.Config, _keys, _macro.HotKey?.Keys ?? _keys);
        OkButton.IsEnabled = problem.Length == 0;
        _note.Foreground = problem.Length > 0 ? Ui.Warning : Ui.Muted;
        _note.Text = problem.Length > 0 ? problem : Types(_keys) ? $"{MacroText.Keys(_keys)} then only plays the macro and can't be used for typing. Adding Ctrl or Alt avoids that." : "";
    }

    /// <summary>True for keys that are needed for writing, unlike F6 or Ctrl + M.</summary>
    static bool Types(List<string> keys) =>
        HotKeys.Parse(keys) is { Modifiers: 0 or 4 } && keys.Any(k => k.StartsWith("Key") || k.StartsWith("Digit") || k is "Space" or "Enter" or "Backspace" or "Tab" or "Comma" or "Period" or "Minus");

    protected override bool Accept()
    {
        _room?.Invoke();
        _macro.HotKey = _keys.Count == 0 ? null : new() { Keys = _keys, Repeats = _repeats && _macro.CanRepeat, RepeatDelayMs = _delay };
        _model.Touch();
        return true;
    }

    protected override void OnKey(KeyEventArgs e, bool down) => _picker.OnKey(e, down);
}
