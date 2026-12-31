using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

public enum RecorderState { Idle, Recording, Playing }

/// <summary>Records and plays for the macro that is open in the editor, also while another program is in front. Used from the UI thread.</summary>
public sealed class Recorder
{
    public const string Slot = "recorder:play";

    readonly AppModel _model;
    readonly MacroPlayer _player;
    readonly HotKeys _keys;
    readonly IInputWatcher? _watcher;
    readonly Lock _lock = new();
    MacroEditor? _editor;
    MacroRecorder? _recording;
    IDisposable? _watch;
    TaskCompletionSource<bool>? _test;
    List<string> _testKeys = [];
    bool _shown = true;
    int _captures, _asides;
    string _played = "";

    /// <summary>The way of the mouse in what is played, or null when the settings do not ask for it.</summary>
    public MousePath? Path { get; private set; }

    public RecorderState State { get; private set; }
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
    public bool Blocks { get; private set; }

    public RecorderSettings Settings => _model.Config.Recorder;
    public int Recorded { get { lock (_lock) return _recording?.Count ?? 0; } }

    public Recorder(AppModel model, MacroPlayer player, HotKeys keys, IInputWatcher? watcher)
    {
        (_model, _player, _keys, _watcher) = (model, player, keys, watcher);
        player.Started += _ => Dispatcher.UIThread.Post(() => RunningChanged?.Invoke());
        player.Ended += _ => Dispatcher.UIThread.Post(() => RunningChanged?.Invoke());
        player.SoundEnded += () => Dispatcher.UIThread.Post(() => RunningChanged?.Invoke());
        player.Ended += slot => { if (slot == Slot) Dispatcher.UIThread.Post(() => { if (State == RecorderState.Playing && !_player.IsRunning(Slot)) Set(RecorderState.Idle); }); };
    }

    public void OnHotKey(HotKeys.Use use)
    {
        switch (use)
        {
            case HotKeys.Use.Capture: CapturePressed?.Invoke(); break;
            case HotKeys.Use.StopAll: _model.StopMacros(); break;
            case HotKeys.Use.Play when _test != null: _test.TrySetResult(true); break;
            case HotKeys.Use.Play when State == RecorderState.Recording: StopRecording(); break;
            case HotKeys.Use.Play when State == RecorderState.Playing: StopPlaying(); break;
            case HotKeys.Use.Play when _editor is { } open && IsRunning(open.Macro): Stop(open.Macro); break;
            case HotKeys.Use.Play: _editor?.Play(); break;
            case HotKeys.Use.Record when State == RecorderState.Recording: StopRecording(); break;
            case HotKeys.Use.Record when State == RecorderState.Idle: _editor?.Record(); break;
        }
    }

    void Set(RecorderState state)
    {
        if (State == state) return;
        State = state;
        Blocks = state == RecorderState.Playing && (Settings.BlockKeyboard || Settings.BlockMouse);
        _model.SetHotKeys();
        StateChanged?.Invoke();
    }

    /// <summary>The keys are left to other programs unless a macro is open.</summary>
    public void SetKeys()
    {
        bool on = (_editor != null && _shown || State != RecorderState.Idle) && _asides == 0;
        _keys.Set(HotKeys.Use.Record, on && CanRecord ? Settings.RecordKeys : null);
        _keys.Set(HotKeys.Use.Play, _test != null ? _testKeys : on ? Settings.PlayKeys : null);
        _keys.Set(HotKeys.Use.StopAll, _asides == 0 ? Settings.StopAllKeys : null);
        _keys.Set(HotKeys.Use.Capture, _captures > 0 ? ["F2"] : null);
    }

    /// <summary>A window asks for keys itself.</summary>
    public bool Aside => _asides > 0;

    public bool IsOpen(MacroEditor editor) => _editor == editor;

    public void Open(MacroEditor editor)
    {
        _editor = editor;
        _shown = true;
        SetKeys();
    }

    public void Close(MacroEditor editor)
    {
        if (_editor != editor) return;
        if (State == RecorderState.Recording) StopRecording();
        StopPlaying();
        _editor = null;
        SetKeys();
    }

    public void WindowShown(bool shown)
    {
        _shown = shown;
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

    public void StartRecording()
    {
        if (State != RecorderState.Idle || _watcher == null) return;
        var settings = Settings;
        if (!settings.RecordKeyboard && !settings.RecordMouse)
        {
            _model.Say("Nothing is recorded, because both the keyboard and the mouse are off in the recorder's settings.");
            return;
        }
        var ignored = settings.RecordKeys.Concat(settings.PlayKeys).Where(k => !InputKeys.IsModifier(k)).ToList();
        lock (_lock) _recording = new MacroRecorder(settings, ignored);
        _watch = _watcher.Watch(settings.RecordKeyboard, settings.RecordMouse, e =>
        {
            if (e.Kind == SeenKind.Button && OnOwnBar(e.X, e.Y)) return false;
            lock (_lock) _recording?.Add(e);
            return false;
        });
        Set(RecorderState.Recording);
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
        Set(RecorderState.Idle);
        _editor?.AddRecorded(steps);
    }

    // --- playing -----------------------------------------------------------------------

    public void StartPlaying(Macro macro)
    {
        if (State != RecorderState.Idle || macro.Steps.Count == 0) return;
        var s = Settings;
        _model.LendMacros(macro);
        _played = macro.Id;
        Path = s.ShowMousePath ? new() : null;
        Set(RecorderState.Playing);
        _player.Press(Slot, macro.Copy(), options: new(s.Repeat, RecorderSettings.PauseFactor(s.Speed), s.BlockKeyboard, s.BlockMouse, s.PauseOnMouse, s.RestoreMouse, [.. s.PlayKeys], Path));
    }

    public void StopPlaying()
    {
        if (State != RecorderState.Playing) return;
        _player.Stop(Slot);
        // Its sounds too.
        _player.StopMacro(_played);
    }

    /// <summary>True while Play here plays the macro, so that the Play shortcut stops it.</summary>
    public bool Plays(string macro) => State == RecorderState.Playing && _played == macro;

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
