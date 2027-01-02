namespace DeviceMacro.Core;

/// <summary>Turns what the person does into steps. Fed with events in the order they happen.</summary>
/// <param name="front">Tells where the window in front is, for the setting <see cref="RecorderSettings.RecordInWindow"/>.</param>
/// <param name="look">Takes a picture of an area of the screen, for <see cref="RecorderSettings.RecordPictures"/>. Null when it can't.</param>
public sealed class MacroRecorder(RecorderSettings settings, IReadOnlyCollection<string> ignoredKeys, Func<Area?>? front = null, Func<Area, (Area Area, Picture Picture)?>? look = null)
{
    /// <summary>The size of the picture around a click. It has to show a part of the button with its text, and little of what is around it.</summary>
    public const int PictureWidth = 84, PictureHeight = 34;
    /// <summary>How long a recorded click waits for its button to appear.</summary>
    public const int PictureWait = 5000;

    const int ClickTime = 500, ClickShake = 6, SamplePause = 15;

    readonly List<MacroStep> _steps = [];
    readonly HashSet<string> _keys = [];
    readonly HashSet<MouseButton> _buttons = [];
    readonly List<TrailPoint> _trail = [];
    long _last = -1, _trailLast;
    /// <summary>Where the last button went down on the screen.</summary>
    (int X, int Y) _downAt;

    public int Count => _steps.Count + (_trail.Count > 0 ? 1 : 0);

    public bool Paused { get; private set; }
    /// <summary>How long nothing had happened when the pause began.</summary>
    long _gap;

    /// <summary>What happens during a pause is not recorded, and its time is left out.</summary>
    /// <param name="now">The time, by the clock of the events.</param>
    public void Pause(bool on, long now)
    {
        if (on == Paused) return;
        Paused = on;
        if (!on)
        {
            if (_last >= 0) _last = _trailLast = now - _gap;
            return;
        }
        LetGo();
        _gap = Math.Max(0, now - _last);
    }

    public void Add(SeenInput e)
    {
        if (e.Ours || Paused) return;
        if (_last < 0) _last = _trailLast = e.Time;
        switch (e.Kind)
        {
            case SeenKind.Key when settings.RecordKeyboard && e.Key is { } key && !ignoredKeys.Contains(key):
                if (e.Down ? !_keys.Add(key) : !_keys.Remove(key)) return;
                Pause(e.Time);
                _steps.Add(new() { Kind = e.Down ? StepKind.KeyDown : StepKind.KeyUp, Key = key });
                break;
            case SeenKind.Button when settings.RecordMouse:
                if (e.Down ? !_buttons.Add(e.Button) : !_buttons.Remove(e.Button)) return;
                if (e.Down) Pause(e.Time);
                else if (IsClick(e))
                {
                    _steps[^1].Kind = StepKind.Click;
                    _trail.Clear();
                    // Playing a click takes a moment too, so the time of this one is not added to the next pause.
                    _last = _trailLast = e.Time;
                    return;
                }
                else Pause(e.Time);
                if (e.Down) _downAt = (e.X, e.Y);
                var step = new MacroStep { Kind = e.Down ? StepKind.MouseDown : StepKind.MouseUp, Button = e.Button, X = e.X, Y = e.Y, Wander = settings.Mouse == MouseRecording.Paths ? settings.Wander : null };
                if (settings.RecordInWindow && front?.Invoke() is { IsEmpty: false } window) (step.X, step.Y, step.InWindow) = (e.X - window.X, e.Y - window.Y, true);
                if (e.Down && settings.RecordPictures) TakePicture(step, e);
                _steps.Add(step);
                break;
            case SeenKind.Wheel when settings.RecordMouse:
                Wheel(e);
                break;
            case SeenKind.Move when settings.RecordMouse && settings.Mouse == MouseRecording.Movement && e.Time - _trailLast >= SamplePause:
                _trail.Add(new(e.X, e.Y, (int)(e.Time - _trailLast)));
                _trailLast = e.Time;
                break;
        }
    }

    void TakePicture(MacroStep step, SeenInput e)
    {
        if (look?.Invoke(new(e.X - PictureWidth / 2, e.Y - PictureHeight / 2, PictureWidth, PictureHeight)) is not var (area, picture) || area.Width < 16 || area.Height < 16) return;
        // One color could be found anywhere.
        if (!SizeSearch.HasShape(picture)) return;
        (step.Image, step.Aim, step.Tolerance, step.TimeoutMs, step.GoOn) = (picture.ToText(), [e.X - area.X, e.Y - area.Y], 24, PictureWait, true);
    }

    /// <summary>Down and up in the same place, quickly and with nothing between.</summary>
    bool IsClick(SeenInput up) =>
        _steps is [.., { Kind: StepKind.MouseDown } down] && down.Button == up.Button && up.Time - _last <= ClickTime
        && Math.Abs(up.X - _downAt.X) <= ClickShake && Math.Abs(up.Y - _downAt.Y) <= ClickShake;

    void Wheel(SeenInput e)
    {
        int notches = e.Amount / 120 is var n && n != 0 ? n : Math.Sign(e.Amount);
        if (notches == 0) return;
        // Notches that follow each other are one step.
        if (_trail.Count == 0 && e.Time - _last < 400 && _steps is [.., { Kind: StepKind.Scroll } s] && (s.Sideways == true) == e.Sideways && Math.Sign(s.Y!.Value) == Math.Sign(notches))
        {
            s.Y += notches;
            _last = _trailLast = e.Time;
            return;
        }
        Pause(e.Time);
        _steps.Add(new() { Kind = StepKind.Scroll, Y = notches, Sideways = e.Sideways ? true : null });
    }

    /// <summary>Adds what happened since the last step: the way of the mouse, or a plain wait.</summary>
    void Pause(long now)
    {
        if (_trail.Count > 0)
        {
            var points = settings.RecordPauses ? _trail : [.. _trail.Select(p => p with { Ms = Math.Min(p.Ms, 30) })];
            _steps.Add(new() { Kind = StepKind.MousePath, Trail = MouseTrail.ToText(points) });
            _trail.Clear();
            _last = _trailLast;
        }
        int gap = (int)Math.Min(now - _last, 3_600_000);
        if (settings.RecordPauses && gap > 0 && _steps.Count > 0) _steps.Add(new() { Kind = StepKind.Wait, Ms = gap });
        _last = _trailLast = now;
    }

    /// <summary>Ends the recording. Nothing stays pressed.</summary>
    public List<MacroStep> Finish()
    {
        LetGo();
        return _steps;
    }

    void LetGo()
    {
        if (_trail.Count > 0) Pause(_trailLast);
        // The beginning of the shortcut that ended or paused the recording is not part of it.
        while (_steps is [.., { Kind: StepKind.KeyDown } last] && InputKeys.IsModifier(last.Key!) && _keys.Remove(last.Key!)) DropLast();
        // The button that ended it was pressed, but never let go here.
        while (_steps is [.., { Kind: StepKind.MouseDown } last] && _buttons.Remove(last.Button!.Value)) DropLast();
        foreach (string k in _keys) _steps.Add(new() { Kind = StepKind.KeyUp, Key = k });
        foreach (var b in _buttons) _steps.Add(new() { Kind = StepKind.MouseUp, Button = b });
        _keys.Clear();
        _buttons.Clear();
    }

    void DropLast()
    {
        _steps.RemoveAt(_steps.Count - 1);
        if (_steps is not [.., { Kind: StepKind.Wait, Ms: var ms }]) return;
        _steps.RemoveAt(_steps.Count - 1);
        // After a pause the recording goes on, and this time is a part of its next wait.
        _last -= ms ?? 0;
    }
}
