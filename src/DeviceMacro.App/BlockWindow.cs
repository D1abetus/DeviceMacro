using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Asked before the keyboard or mouse is blocked during Play: a warning, the shortcut that stops the macro, and a test of it.
/// Nothing changes before the last button, which waits for the test.</summary>
public sealed class BlockWindow : Dialog
{
    static readonly TimeSpan Time = TimeSpan.FromSeconds(10);

    readonly AppModel _model;
    readonly ShortcutPicker _picker;
    readonly Button _test;
    readonly TextBlock _note = Ui.Hint("");
    readonly HotKeys.Use _use;
    List<string> _keys;
    /// <summary>Takes the chosen keys from what has them now. Null when nothing was chosen here.</summary>
    Action? _room;
    /// <summary>Changes when a running test no longer matters.</summary>
    int _round;

    public BlockWindow(AppModel model, bool mouse) : base($"Block the {(mouse ? "mouse" : "keyboard")}", ok: $"Block the {(mouse ? "mouse" : "keyboard")}")
    {
        _model = model;
        _use = Shortcuts.BlockStop(model.Config.Recorder);
        _keys = [.. Shortcuts.Keys(model.Config, _use)];
        // Enter must not say yes to this.
        OkButton.IsDefault = false;
        TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Width = 530 };
        var title = Line(mouse ? "⚠ Warning: your mouse won't work while the macro plays" : "⚠ Warning: your keyboard won't work while the macro plays");
        (title.FontSize, title.FontWeight, title.Foreground) = (17, FontWeight.Bold, Ui.Warning);
        var text = Line((mouse
            ? "You can't move the mouse, click or scroll in any program until the macro ends. That also means you can't click Stop."
            : "Nothing you type reaches Windows or any program until the macro ends. The only keys that get through are those of the shortcut below, which stops the macro.")
            + "\n\nIf the macro repeats until stopped and the shortcut does not work, you can't use the " + (mouse ? "mouse" : "keyboard") + ". That is why the shortcut has to be tested first.");
        _picker = new ShortcutPicker(_keys, keys => { _keys = keys; Untested(); },
            async keys => await Shortcuts.MakeRoom(model.Config, this, keys, Shortcuts.Keys(model.Config, _use)) is { } room && (_room = room) != null);
        _test = Ui.Button("Test the shortcut", () => _ = Test());
        _note.Width = 530;
        SetBody(Ui.Column(title, text, Ui.Field(_use == HotKeys.Use.Play ? "1. Shortcut that plays and stops the macro" : "1. Shortcut that stops the macro", _picker), Ui.Field("2. Test it", _test), _note));
        Untested();
        Closed += (_, _) =>
        {
            _round++;
            _picker.Stop();
            _model.Recorder.EndStopKeyTest();
        };
    }

    void Say(string text, IBrush color) => (_note.Text, _note.Foreground) = (text, color);

    /// <summary>The shortcut as it is now has not been seen to work.</summary>
    void Untested()
    {
        _round++;
        _model.Recorder.EndStopKeyTest();
        OkButton.IsEnabled = false;
        string problem = _room != null ? Shortcuts.Shape(_keys) : Shortcuts.Problem(_model.Config, _keys, Shortcuts.Keys(_model.Config, _use));
        _test.IsEnabled = _keys.Count > 0 && problem == "";
        if (_keys.Count == 0) Say("Set a shortcut first. Without it nothing could stop the macro.", Ui.Warning);
        else if (problem != "") Say(problem, Ui.Warning);
        else Say("You can continue after the test.", Ui.Muted);
    }

    async Task Test()
    {
        _picker.Stop();
        int round = ++_round;
        string keys = MacroText.Keys(_keys);
        OkButton.IsEnabled = _test.IsEnabled = false;
        Say($"Press {keys} now. You have {Time.TotalSeconds:0} seconds.", Ui.Warning);
        bool works = await _model.Recorder.TestStopKey(_keys, Time);
        if (round != _round) return;
        _test.IsEnabled = true;
        OkButton.IsEnabled = works;
        if (works) Say($"✓ {keys} works. Remember it: it stops the macro.", Ui.Good);
        else Say($"{keys} did not come through. Another program may be using it. Try again or choose another shortcut.", Ui.Warning);
    }

    protected override bool Accept()
    {
        _room?.Invoke();
        // They have been tested, so what is blocked already stays so.
        var s = _model.Config.Recorder;
        var (keyboard, mouse) = (s.BlockKeyboard, s.BlockMouse);
        Shortcuts.Set(_model.Config, _use, _keys);
        (s.BlockKeyboard, s.BlockMouse) = (keyboard, mouse);
        return true;
    }

    protected override void OnKey(KeyEventArgs e, bool down) => _picker.OnKey(e, down);
}
