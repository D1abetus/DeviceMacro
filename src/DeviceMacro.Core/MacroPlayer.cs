namespace DeviceMacro.Core;

public interface IInputSender
{
    void Key(InputKey key, bool down);
    void Text(string text);
    void Mouse(MouseButton button, bool down);
    void MoveMouse(int x, int y);
    void Media(MediaAction action);
    void Launch(string target, string arguments);
    /// <summary>Brings a window of the program to the front, or throws if there is none.</summary>
    void Focus(string program, string title);
}

/// <summary>Plays macros, one at a time per G-key, and always releases any key or button it pressed.</summary>
public sealed class MacroPlayer(IInputSender sender) : IDisposable
{
    sealed class Run
    {
        public readonly CancellationTokenSource Stop = new();
        public required RepeatMode Mode;
        public Task Task = Task.CompletedTask;
    }

    readonly Dictionary<int, Run> _runs = [];
    readonly Lock _lock = new();
    bool _disposed;

    /// <summary>Raised when a macro fails, for example because a program was not found.</summary>
    public event Action<int, string>? Failed;

    public void Press(int slot, Macro macro)
    {
        lock (_lock)
        {
            if (_disposed) return;
            if (_runs.TryGetValue(slot, out var old) && !old.Task.IsCompleted)
            {
                // A second press stops a toggled macro. Other macros finish before they can start again.
                if (old.Mode == RepeatMode.Toggle) old.Stop.Cancel();
                return;
            }
            if (macro.Steps.Count == 0) return;
            var run = new Run { Mode = macro.CanRepeat ? macro.Repeat : RepeatMode.Once };
            _runs[slot] = run;
            run.Task = Task.Run(() => Play(slot, macro, run));
        }
    }

    public void Release(int slot)
    {
        lock (_lock)
            if (_runs.TryGetValue(slot, out var run) && run.Mode == RepeatMode.WhileHeld) run.Stop.Cancel();
    }

    public void StopAll()
    {
        Task[] tasks;
        lock (_lock)
        {
            foreach (var r in _runs.Values) r.Stop.Cancel();
            tasks = _runs.Values.Select(r => r.Task).ToArray();
        }
        Task.WaitAll(tasks, 1000);
    }

    async Task Play(int slot, Macro m, Run run)
    {
        var down = new Held(sender);
        var stop = run.Stop.Token;
        try
        {
            do
            {
                await PlayOnce(m, down, stop);
                down.ReleaseAll();
                if (run.Mode != RepeatMode.Once) await Task.Delay(Math.Max(10, m.RepeatDelayMs), stop);
            } while (run.Mode != RepeatMode.Once && !stop.IsCancellationRequested);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Failed?.Invoke(slot, e.Message); }
        finally { down.ReleaseAll(); }
    }

    /// <summary>The keys (InputKey) and mouse buttons (MouseButton) that a macro has down now.</summary>
    sealed class Held(IInputSender sender)
    {
        readonly List<object> _down = [];

        void Send(object what, bool down)
        {
            if (what is InputKey k) sender.Key(k, down);
            else sender.Mouse((MouseButton)what, down);
        }

        public void Down(object what)
        {
            Send(what, true);
            if (!_down.Contains(what)) _down.Add(what);
        }

        public void Up(object what)
        {
            Send(what, false);
            _down.Remove(what);
        }

        public async Task Hold(object what, int ms, CancellationToken stop)
        {
            Down(what);
            await Task.Delay(ms, stop);
            Up(what);
        }

        public void ReleaseAll()
        {
            for (int i = _down.Count - 1; i >= 0; i--) Send(_down[i], false);
            _down.Clear();
        }
    }

    async Task PlayOnce(Macro m, Held held, CancellationToken stop)
    {
        // Games poll the keyboard, so a key must stay down for a moment to be seen.
        const int tap = 30;
        foreach (var s in m.Steps)
        {
            stop.ThrowIfCancellationRequested();
            var key = InputKeys.Find(s.Key);
            var button = s.Button ?? MouseButton.Left;
            int ms = Math.Clamp(s.Ms ?? 0, 0, 600_000);
            switch (s.Kind)
            {
                case StepKind.KeyPress when key != null: await held.Hold(key, tap, stop); break;
                case StepKind.KeyDown when key != null && ms > 0: await held.Hold(key, ms, stop); break;
                case StepKind.KeyDown when key != null: held.Down(key); break;
                case StepKind.KeyUp when key != null: held.Up(key); break;
                case StepKind.Click: await held.Hold(button, tap, stop); break;
                case StepKind.MouseDown when ms > 0: await held.Hold(button, ms, stop); break;
                case StepKind.MouseDown: held.Down(button); break;
                case StepKind.MouseUp: held.Up(button); break;
                case StepKind.MouseMove: sender.MoveMouse(s.X ?? 0, s.Y ?? 0); break;
                case StepKind.Shortcut:
                    var keys = (s.Shortcut ?? []).Select(InputKeys.Find).OfType<InputKey>().ToList();
                    foreach (var k in keys) held.Down(k);
                    await Task.Delay(tap, stop);
                    foreach (var k in Enumerable.Reverse(keys)) held.Up(k);
                    break;
                case StepKind.Text: sender.Text(s.Text ?? ""); break;
                case StepKind.Wait: await Task.Delay(ms, stop); break;
                case StepKind.Launch: sender.Launch(s.Target ?? "", s.Arguments ?? ""); break;
                case StepKind.Focus: sender.Focus(s.Target ?? "", s.Title ?? ""); break;
                case StepKind.Media: sender.Media(s.Media ?? MediaAction.PlayPause); break;
            }
        }
    }

    public void Dispose()
    {
        lock (_lock) _disposed = true;
        StopAll();
    }
}
