using Avalonia.Controls;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Abbreviations, the wheel menu and the automatic clicks.</summary>
public sealed partial class AppModel
{
    const string AbbreviationSlot = "abbreviation", WheelSlot = "wheel", ClickSlot = "autoclick";

    IDisposable? _typing;
    TypedWatch? _typed;
    volatile IReadOnlyList<Abbreviation> _abbreviations = [];

    /// <summary>The keyboard is watched only while the person has turned abbreviations on and there are some.</summary>
    void SetAbbreviations()
    {
        _abbreviations = Config.AbbreviationsOn && !_disposed
            ? [.. Config.Abbreviations.Where(a => a.On && a.Short.Length > 0 && (a.MacroId != null ? Config.FindMacro(a.MacroId) != null : a.Text.Length > 0)).Select(a => new Abbreviation { Short = a.Short, Text = a.Text, MacroId = a.MacroId })] : [];
        bool on = _abbreviations.Count > 0 && _watcher != null;
        if (on == (_typing != null)) return;
        if (!on)
        {
            _typing?.Dispose();
            (_typing, _typed) = (null, null);
            return;
        }
        var typed = _typed = new(() => _abbreviations, WindowsInput.Letter, (a, n) => Post(() => Expand(a, n)));
        _typing = _watcher!.Watch(true, false, e =>
        {
            if (!Recorder.Aside && Recorder.State != RecorderState.Recording) return typed.Seen(e);
            typed.Forget();
            return false;
        });
    }

    async void Expand(Abbreviation a, int typed)
    {
        // Shift can still be down from the last letter, and would change what the macro types.
        for (int i = 0; i < 300 && HotKeys.ModifiersDown(); i++) await Task.Delay(10);
        if (_disposed || HotKeys.ModifiersDown()) return;
        var macro = a.MacroId != null ? Config.FindMacro(a.MacroId)?.Copy() : new Macro { Id = AbbreviationSlot, Name = a.Short, Steps = [new() { Kind = StepKind.Text, Text = a.Text }] };
        if (macro == null) return;
        macro.Repeat = RepeatMode.Once;
        macro.Steps.InsertRange(0, Enumerable.Range(0, typed).Select(_ => new MacroStep { Kind = StepKind.KeyPress, Key = "Backspace" }));
        _player.Press(MacroPlayer.Slot(AbbreviationSlot, a.Short), macro);
    }

    WheelWindow? _wheel;

    /// <summary>Opens the wheel menu at the mouse.</summary>
    /// <param name="held">Tells whether the shortcut that opened it is still down. Null waits for a click.</param>
    public void OpenWheel(Func<bool>? held = null)
    {
        if (_wheel != null || Desktop?.MousePosition() is not { } at) return;
        var macros = Config.Wheel.Select(Config.FindMacro).ToList();
        if (macros.All(m => m == null))
        {
            Say("The wheel menu has no macros yet. Choose them in the Macro Recorder: Tools > Wheel menu.");
            return;
        }
        _wheel = new WheelWindow([.. Enumerable.Range(0, WheelPlace.Count).Select(i => macros.ElementAtOrDefault(i)?.Name)], at, Desktop, _watcher, held);
        _wheel.Chosen += i =>
        {
            _wheel = null;
            if (i is not { } place || macros.ElementAtOrDefault(place) is not { } m) return;
            Log.Macro($"Playing \"{m.Name}\" from the wheel menu");
            var copy = m.Copy();
            copy.Repeat = RepeatMode.Once;
            _player.Press(MacroPlayer.Slot(WheelSlot, m.Id), copy);
        };
        _wheel.Show();
    }

    /// <summary>The window for automatic clicks. Its shortcut works while it is open.</summary>
    internal AutoClickWindow? Clicker { get; private set; }

    public void OpenClicker(Window? owner)
    {
        if (Clicker == null)
        {
            // Somebody else can have got the key while the window was closed.
            var keys = Config.AutoClick.Keys;
            if (Shortcuts.Clashes(Config, keys, keys, true).Count > 0)
                Config.AutoClick.Keys = new[] { "F6", "F8", "F7", "F4", "F3", "F2" }.Select(k => new List<string> { k }).FirstOrDefault(k => Shortcuts.Clashes(Config, k, keys, true).Count == 0) ?? [];
            Clicker = new AutoClickWindow(this) { Icon = owner?.Icon };
            Clicker.Closed += (_, _) =>
            {
                StopClicks();
                Clicker = null;
                SetHotKeys();
            };
            Clicker.Show();
            SetHotKeys();
        }
        PartWindow.BringForward(Clicker);
    }

    public bool Clicks => _player.IsRunning(MacroPlayer.Slot(ClickSlot, ""));
    public void StopClicks() => _player.StopSlot(MacroPlayer.Slot(ClickSlot, ""));
    public void StartClicks() => _player.Press(MacroPlayer.Slot(ClickSlot, ""), Config.AutoClick.ToMacro());

    void OnToolKey(HotKeys.Use use)
    {
        if (use == HotKeys.Use.Wheel)
        {
            var keys = Config.WheelKeys.ToList();
            OpenWheel(() => HotKeys.AreDown(keys));
        }
        else if (Clicks) StopClicks();
        else if (Clicker != null) StartClicks();
    }

    void SetToolKeys()
    {
        bool free = !Recorder.Aside && Recorder.State != RecorderState.Recording;
        _keys.Set(HotKeys.Use.Wheel, free && Config.Wheel.Any(w => Config.FindMacro(w) != null) ? Config.WheelKeys : null);
        _keys.Set(HotKeys.Use.AutoClick, free && Clicker != null ? Config.AutoClick.Keys : null);
    }
}
