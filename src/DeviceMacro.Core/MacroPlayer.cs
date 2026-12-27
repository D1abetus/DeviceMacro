namespace DeviceMacro.Core;

public interface IInputSender
{
    void Key(InputKey key, bool down);
    void Text(string text);
    void Click(MouseButton button);
    void Media(MediaAction action);
    void Launch(string target, string arguments);
}

/// <summary>Plays macros, one at a time per G-key, and always releases any key it pressed.</summary>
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
            if (macro.Kind == MacroKind.None) return;
            // Opening a program over and over is never what someone wants.
            var run = new Run { Mode = macro.Kind == MacroKind.Launch ? RepeatMode.Once : macro.Repeat };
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
        var down = new List<InputKey>();
        var stop = run.Stop.Token;
        try
        {
            do
            {
                await PlayOnce(m, down, stop);
                ReleaseKeys(down);
                if (run.Mode != RepeatMode.Once) await Task.Delay(Math.Max(10, m.RepeatDelayMs), stop);
            } while (run.Mode != RepeatMode.Once && !stop.IsCancellationRequested);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Failed?.Invoke(slot, e.Message); }
        finally { ReleaseKeys(down); }
    }

    void ReleaseKeys(List<InputKey> down)
    {
        for (int i = down.Count - 1; i >= 0; i--) sender.Key(down[i], false);
        down.Clear();
    }

    async Task PlayOnce(Macro m, List<InputKey> down, CancellationToken stop)
    {
        void Down(InputKey k) { sender.Key(k, true); if (!down.Contains(k)) down.Add(k); }
        void Up(InputKey k) { sender.Key(k, false); down.Remove(k); }

        switch (m.Kind)
        {
            case MacroKind.Text:
                sender.Text(m.Text);
                break;
            case MacroKind.Media:
                sender.Media(m.Media);
                break;
            case MacroKind.Launch:
                sender.Launch(m.Target, m.Arguments);
                break;
            case MacroKind.Shortcut:
                foreach (var id in m.Shortcut)
                    if (InputKeys.Find(id) is { } k) Down(k);
                // Games poll the keyboard, so a key must stay down for a moment to be seen.
                await Task.Delay(30, stop);
                break;
            case MacroKind.Sequence:
                foreach (var s in m.Steps)
                {
                    stop.ThrowIfCancellationRequested();
                    var key = InputKeys.Find(s.Key);
                    switch (s.Kind)
                    {
                        case StepKind.KeyDown when key != null: Down(key); break;
                        case StepKind.KeyUp when key != null: Up(key); break;
                        case StepKind.KeyPress when key != null:
                            Down(key);
                            await Task.Delay(30, stop);
                            Up(key);
                            break;
                        case StepKind.Text: sender.Text(s.Text ?? ""); break;
                        case StepKind.Click: sender.Click(s.Button); break;
                        case StepKind.Wait: await Task.Delay(Math.Clamp(s.Ms, 0, 600_000), stop); break;
                    }
                }
                break;
        }
    }

    public void Dispose()
    {
        lock (_lock) _disposed = true;
        StopAll();
    }
}
