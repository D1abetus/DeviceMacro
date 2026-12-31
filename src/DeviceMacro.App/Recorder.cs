using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

public enum RecorderState { Idle, Recording, Playing }

/// <summary>Records and plays for the macros that are open in editors, also while another program is in front. Many can play at once, and one is recorded at a time. Used from the UI thread.</summary>
public sealed class Recorder
{
    const string Slot = "recorder";
    static string SlotOf(string macro) => MacroPlayer.Slot(Slot, macro);
    /// <summary>Whether Play in an editor started what runs under this name.</summary>
    public static bool IsSlot(string slot) => slot.StartsWith(SlotOf(""));

    sealed record Playing(string Macro, bool Blocks, MousePath? Path);

    readonly AppModel _model;
    readonly MacroPlayer _player;
    readonly HotKeys _keys;
    readonly IInputWatcher? _watcher;
    readonly Lock _lock = new();
    /// <summary>The open editors, the one that was used last at the end.</summary>
    readonly List<MacroEditor> _editors = [];
    /// <summary>Those whose window is in the tray.</summary>
    readonly HashSet<MacroEditor> _hidden = [];
    /// <summary>What plays now, the newest last.</summary>
    readonly List<Playing> _playing = [];
    /// <summary>The one that the shortcuts are for.</summary>
    MacroEditor? Editor => _editors.LastOrDefault(e => !_hidden.Contains(e));
    /// <summary>The one that gets what is being recorded.</summary>
    MacroEditor? _recordingFor;
    MacroRecorder? _recording;
    IDisposable? _watch;
    TaskCompletionSource<bool>? _test;
    List<string> _testKeys = [];
    int _captures, _asides;

    /// <summary>The way of the mouse in what is played, or null when the settings do not ask for it.</summary>
    public MousePath? Path => _playing.LastOrDefault()?.Path;

    /// <summary>What goes on in any of the editors.</summary>
    public RecorderState State => _recording != null ? RecorderState.Recording : _playing.Count > 0 ? RecorderState.Playing : RecorderState.Idle;
    /// <summary>Recording needs Windows.</summary>
    public bool CanRecord => _watcher != null;
    public event Action? StateChanged;
    /// <summary>Some macro has started or ended, whatever started it.</summary>
    public event Action? RunningChanged;
    /// <summary>F2 was pressed while a window asked for it.</summary>
    public event Action? CapturePressed;
    /// <summary>True for spots on the app's own bar, whose clicks are not part of a recording. Asked from the hook's thread.</summary>
    public Func<int, int, bool> OnOwnBar { get; set; } = (_, _) => false;

    /// <summary>What plays keeps the person's keyboard or mouse from working, so its shortcut is the only way to stop it.</summary>
    public bool Blocks => _playing.Any(p => p.Blocks);

    public RecorderSettings Settings => _model.Config.Recorder;
    public int Recorded { get { lock (_lock) return _recording?.Count ?? 0; } }

    public Recorder(AppModel model, MacroPlayer player, HotKeys keys, IInputWatcher? watcher)
    {
        (_model, _player, _keys, _watcher) = (model, player, keys, watcher);
        player.Started += _ => Dispatcher.UIThread.Post(() => RunningChanged?.Invoke());
        player.Ended += _ => Dispatcher.UIThread.Post(() => RunningChanged?.Invoke());
        player.SoundEnded += () => Dispatcher.UIThread.Post(() => RunningChanged?.Invoke());
        player.Ended += slot => { if (IsSlot(slot)) Dispatcher.UIThread.Post(() => { if (_playing.RemoveAll(p => SlotOf(p.Macro) == slot && !_player.IsRunning(slot)) > 0) Tell(); }); };
    }

    public void OnHotKey(HotKeys.Use use)
    {
        switch (use)
        {
            case HotKeys.Use.Capture: CapturePressed?.Invoke(); break;
            case HotKeys.Use.StopAll: _model.StopMacros(); break;
            case HotKeys.Use.Play when _test != null: _test.TrySetResult(true); break;
            case HotKeys.Use.Play when State == RecorderState.Recording: StopRecording(); break;
            case HotKeys.Use.Play when Editor is { } open && Plays(open.Macro.Id): StopPlaying(open.Macro.Id); break;
            case HotKeys.Use.Play when Blocks || Editor == null: StopPlaying(); break;
            case HotKeys.Use.Play when IsRunning(Editor.Macro): Stop(Editor.Macro); break;
            case HotKeys.Use.Play: Editor.Play(); break;
            case HotKeys.Use.Record when State == RecorderState.Recording: StopRecording(); break;
            case HotKeys.Use.Record when State == RecorderState.Idle: Editor?.Record(); break;
        }
    }

    void Tell()
    {
        _model.SetHotKeys();
        StateChanged?.Invoke();
    }

    /// <summary>The keys are left to other programs unless a macro is open.</summary>
    public void SetKeys()
    {
        bool on = (Editor != null || State != RecorderState.Idle) && _asides == 0;
        _keys.Set(HotKeys.Use.Record, on && CanRecord ? Settings.RecordKeys : null);
        _keys.Set(HotKeys.Use.Play, _test != null ? _testKeys : on ? Settings.PlayKeys : null);
        _keys.Set(HotKeys.Use.StopAll, _asides == 0 ? Settings.StopAllKeys : null);
        _keys.Set(HotKeys.Use.Capture, _captures > 0 ? ["F2"] : null);
    }

    /// <summary>A window asks for keys itself.</summary>
    public bool Aside => _asides > 0;

    /// <summary>The editor that has this macro open, in any window.</summary>
    public MacroEditor? EditorOf(Macro macro) => _editors.LastOrDefault(e => e.Macro == macro);

    /// <summary>An editor came into sight or is used now, so the shortcuts are for it.</summary>
    public void Open(MacroEditor editor)
    {
        if (Editor == editor) return;
        _editors.Remove(editor);
        _editors.Add(editor);
        SetKeys();
    }

    public void Close(MacroEditor editor)
    {
        if (_recordingFor == editor) StopRecording();
        if (_editors.Remove(editor) && _editors.All(e => e.Macro != editor.Macro)) StopPlaying(editor.Macro.Id);
        _hidden.Remove(editor);
        SetKeys();
    }

    /// <summary>The window of the editor went to the tray or came from there.</summary>
    public void WindowShown(MacroEditor editor, bool shown)
    {
        if (shown) _hidden.Remove(editor);
        else _hidden.Add(editor);
        SetKeys();
    }

    /// <summary>Uses F2 until the result is disposed.</summary>
    public IDisposable UseCaptureKey()
    {
        _captures++;
        SetKeys();
        return new Ending(() => { _captures--; SetKeys(); });
    }

    /// <summary>Leaves the shortcuts alone until the result is disposed, for windows that ask for keys themselves.</summary>
    public IDisposable StepAside()
    {
        _asides++;
        _model.SetHotKeys();
        return new Ending(() => { _asides--; _model.SetHotKeys(); });
    }

    internal sealed class Ending(Action end) : IDisposable
    {
        Action? _end = end;
        public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
    }

    // --- recording ---------------------------------------------------------------------

    public void StartRecording(MacroEditor editor)
    {
        if (State != RecorderState.Idle || _watcher == null) return;
        var settings = Settings;
        if (!settings.RecordKeyboard && !settings.RecordMouse)
        {
            _model.Say("Nothing is recorded, because both the keyboard and the mouse are off in the recorder's settings.");
            return;
        }
        var ignored = settings.RecordKeys.Concat(settings.PlayKeys).Where(k => !InputKeys.IsModifier(k)).ToList();
        _recordingFor = editor;
        lock (_lock) _recording = new MacroRecorder(settings, ignored);
        _watch = _watcher.Watch(settings.RecordKeyboard, settings.RecordMouse, e =>
        {
            if (e.Kind == SeenKind.Button && OnOwnBar(e.X, e.Y)) return false;
            lock (_lock) _recording?.Add(e);
            return false;
        });
        Tell();
    }

    public void StopRecording()
    {
        if (State != RecorderState.Recording) return;
        _watch?.Dispose();
        _watch = null;
        List<MacroStep> steps;
        lock (_lock)
        {
            steps = _recording!.Finish();
            _recording = null;
        }
        var editor = _recordingFor;
        _recordingFor = null;
        Tell();
        editor?.AddRecorded(steps);
    }

    public bool RecordsFor(MacroEditor editor) => _recordingFor == editor;

    // --- playing -----------------------------------------------------------------------

    public void StartPlaying(Macro macro)
    {
        if (State == RecorderState.Recording || Plays(macro.Id) || macro.Steps.Count == 0) return;
        var s = Settings;
        _model.LendMacros(macro);
        var path = s.ShowMousePath ? new MousePath() : null;
        _playing.Add(new(macro.Id, s.BlockKeyboard || s.BlockMouse, path));
        Tell();
        _player.Press(SlotOf(macro.Id), macro.Copy(), options: new(s.Repeat, RecorderSettings.PauseFactor(s.Speed), s.BlockKeyboard, s.BlockMouse, s.PauseOnMouse, s.RestoreMouse, [.. s.PlayKeys], path));
    }

    /// <param name="macro">Null is all that Play has started.</param>
    public void StopPlaying(string? macro = null)
    {
        foreach (var p in _playing.Where(p => macro == null || p.Macro == macro).ToList())
        {
            _player.Stop(SlotOf(p.Macro));
            // Its sounds too.
            _player.StopMacro(p.Macro);
        }
    }

    /// <summary>True while Play in an editor plays the macro.</summary>
    public bool Plays(string macro) => _playing.Any(p => p.Macro == macro);

    /// <summary>True when the Play shortcut stops this macro now. It is for the editor that was used last.</summary>
    public bool KeyStops(string macro) => Plays(macro) && (Editor is { } open && Plays(open.Macro.Id) ? open.Macro.Id == macro : Blocks || Editor == null);

    /// <summary>True while the macro runs or its sound plays: from Play here, a shortcut, a device's button, a word or a sound.</summary>
    public bool IsRunning(Macro macro) => _player.IsMacroRunning(macro.Id);

    /// <summary>Stops the macro, whatever started it.</summary>
    public void Stop(Macro macro) => _player.StopMacro(macro.Id);

    /// <summary>Ends the test that is waiting for a key, as not passed.</summary>
    public void EndStopKeyTest() => _test?.TrySetResult(false);

    /// <summary>True when the person presses these keys, which are to stop playing, within the time.</summary>
    public async Task<bool> TestStopKey(List<string> keys, TimeSpan time)
    {
        if (keys.Count == 0) return false;
        EndStopKeyTest();
        _testKeys = keys;
        var test = _test = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SetKeys();
        await Task.WhenAny(test.Task, Task.Delay(time));
        if (_test == test) _test = null;
        SetKeys();
        return test.Task is { IsCompletedSuccessfully: true, Result: true };
    }
}
