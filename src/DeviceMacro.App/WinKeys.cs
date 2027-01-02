using System.Runtime.InteropServices;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>
/// Shortcuts with the Win key that Windows uses itself, such as Win + Shift + S. Windows does not give them to anyone, so they are taken from the keyboard before it sees them.
/// Win + L and Ctrl + Alt + Delete can't be taken in any way.
/// </summary>
public sealed partial class WinKeys(IInputWatcher watcher, Action<int> pressed) : IDisposable
{
    readonly Lock _lock = new();
    readonly Dictionary<int, (uint Modifiers, uint Key)> _all = [];
    /// <summary>Keys that went down here, and when they were last heard. They repeat while they are down.</summary>
    readonly Dictionary<string, long> _down = [];
    IDisposable? _watch;

    /// <summary>Alt is 1, Ctrl 2, Shift 4 and Win 8, as in Windows' own shortcuts.</summary>
    internal static Func<uint> Modifiers { get; set; } = () =>
    {
        if (!OperatingSystem.IsWindows()) return 0;
        uint Of(int key, uint is1) => GetAsyncKeyState(key) < 0 ? is1 : 0;
        return Of(0x12, 1) | Of(0x11, 2) | Of(0x10, 4) | Of(0x5B, 8) | Of(0x5C, 8);
    };

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    /// <summary>Null lets the shortcut go. The keyboard is watched only while there is something to take.</summary>
    public void Set(int id, (uint Modifiers, uint Key)? keys)
    {
        lock (_lock)
        {
            if (keys is { } k) _all[id] = k;
            else if (!_all.Remove(id)) return;
            if (_all.Count > 0) _watch ??= watcher.Watch(true, false, Seen);
            else Dispose();
        }
    }

    bool Seen(SeenInput e)
    {
        if (e.Key is not { } key || InputKeys.IsModifier(key)) return false;
        lock (_lock)
        {
            if (!e.Down) return _down.Remove(key);
            // One that is let go on the lock screen is not heard, so an old one does not count.
            bool repeats = _down.TryGetValue(key, out long last) && e.Time - last < 1500;
            if (repeats)
            {
                _down[key] = e.Time;
                return true;
            }
            uint held = Modifiers(), code = (uint)WindowsInput.CodeOf(key);
            var mine = _all.Where(a => a.Value == (held, code)).Select(a => (int?)a.Key).FirstOrDefault();
            if (mine is not { } id) return false;
            _down[key] = e.Time;
            // Nothing slow is done here, because the whole keyboard waits.
            Task.Run(() =>
            {
                // Or the Start menu opens when Win goes up, as if it had been pressed alone.
                if (OperatingSystem.IsWindows()) WindowsInput.Mask();
                pressed(id);
            });
            return true;
        }
    }

    public void Dispose()
    {
        _watch?.Dispose();
        _watch = null;
    }
}
