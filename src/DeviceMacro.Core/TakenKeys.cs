namespace DeviceMacro.Core;

/// <summary>
/// Turns ordinary keys into macros on keyboards that can't do it themselves. Windows shows each key press here before other programs get it,
/// but not which keyboard it came from, so a key that is set on one keyboard changes on all of them.
/// Keys are followed only while one is set. When the app is gone, every key types as usual.
/// </summary>
public sealed class TakenKeys(IInputWatcher? watcher, MacroPlayer player) : IDisposable
{
    readonly Lock _lock = new();
    /// <summary>The keys that are down and kept from other programs, with what each started.</summary>
    readonly Dictionary<string, string> _down = [];
    volatile IReadOnlyDictionary<string, (string Device, Macro? Macro)> _keys = new Dictionary<string, (string, Macro?)>();
    IDisposable? _watch;

    /// <summary>Takes the ordinary keys among the buttons of these keyboards, and no others. When two have set the same key, the first one counts.</summary>
    public void Use(IEnumerable<(string Device, IReadOnlyDictionary<string, Macro?> Buttons)> keyboards)
    {
        var now = new Dictionary<string, (string, Macro?)>();
        foreach (var (device, buttons) in keyboards)
            foreach (var (id, macro) in buttons)
                // Windows calls the key beside a tall Enter by the name of the American backslash.
                if (KeyMap.IsKey(id) && !KeyMap.IsSpecial(id)) now.TryAdd(id == "IsoHash" ? "Backslash" : id, (device, macro));
        _keys = now;
        if (now.Count > 0) _watch ??= watcher?.Watch(true, false, Hear);
        else if (_watch != null)
        {
            _watch.Dispose();
            _watch = null;
            LetGo();
        }
    }

    bool Hear(SeenInput e)
    {
        // What macros type goes through, or a macro could never press a key that has a macro.
        if (e.Made || e.Ours) return false;
        // This Ctrl would stay down for as long as the AltGr key that is kept.
        if (e.Other == SeenInput.AltGr) return _keys.ContainsKey("AltRight");
        if ((e.Key ?? e.Other) is not { } key) return false;
        lock (_lock)
        {
            if (!e.Down)
            {
                // A key that went down before it was taken must also come up for other programs.
                if (!_down.Remove(key, out var started)) return false;
                player.Release(started);
                return true;
            }
            // Windows repeats a key that is held.
            if (_down.ContainsKey(key)) return true;
            if (!_keys.TryGetValue(key, out var set)) return false;
            string slot = MacroPlayer.Slot(set.Device, key);
            _down[key] = slot;
            if (set.Macro is { } macro) player.Press(slot, macro);
            return true;
        }
    }

    void LetGo()
    {
        lock (_lock)
        {
            foreach (string slot in _down.Values) player.Release(slot);
            _down.Clear();
        }
    }

    public void Dispose() => Use([]);
}
