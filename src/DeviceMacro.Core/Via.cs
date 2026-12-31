using System.Globalization;

namespace DeviceMacro.Core;

/// <summary>
/// Keyboards whose keys can be changed with the VIA program (https://www.caniusevia.com/docs/specification), such as those of Keychron and Lemokey.
/// Only the commands that read and write the stored keys are used. No input or output here.
/// </summary>
public static class Via
{
    public const int Keychron = 0x3434, Lemokey = 0x362D, Gmmk = 0x320F, GmmkNumpad = 0x5088;
    public const int UsagePage = 0xFF60, Length = 32, SlotCount = 12;
    /// <summary>The keys of one layer are at most this many bytes. What is after the last key is read as zeros.</summary>
    const int MostLayer = 6 * 24 * 2, MostLayers = 10;
    const int MostRead = 28, UsageF13 = 0x68;
    const byte Version = 0x01, LayerCount = 0x11, ReadKeys = 0x12, WriteKeys = 0x13;

    /// <summary>Places for keys that the person picks. By themselves they are none.</summary>
    public static readonly IReadOnlyList<BoxControl> Controls = [.. Enumerable.Range(1, SlotCount).Select(i => new BoxControl($"Key{i}", $"Key {i}"))];
    public static BoxControl Find(string id) => Controls.First(c => c.Id == id);

    static byte[] Report(params byte[] start)
    {
        var r = new byte[1 + Length];
        start.CopyTo(r, 1);
        return r;
    }

    public static byte[] AskVersion() => Report(Version);
    public static byte[] AskLayers() => Report(LayerCount);
    public static byte[] Read(int at, int count) => Report(ReadKeys, (byte)(at >> 8), (byte)at, (byte)count);
    public static byte[] Write(int at, int code) => Report(WriteKeys, (byte)(at >> 8), (byte)at, 2, (byte)(code >> 8), (byte)code);
    /// <summary>The key that a place types while it is in use, from F13 to F24. Keyboards have no such keys.</summary>
    public static int CodeOf(int slot) => UsageF13 + slot;
    /// <summary>A stored code of a plain key is its number in the USB tables.</summary>
    public static IReadOnlyList<int> CodesOf(string key) => Usages.GetValueOrDefault(key) ?? [];
    public static string? KeyOf(int code) => Usages.FirstOrDefault(u => u.Value.Contains(code)).Key;

    static readonly Dictionary<string, int[]> Usages = Build();

    static Dictionary<string, int[]> Build()
    {
        var m = new Dictionary<string, int[]>();
        for (int i = 0; i < 26; i++) m[$"Key{(char)('A' + i)}"] = [0x04 + i];
        for (int i = 1; i <= 10; i++) m[$"Digit{i % 10}"] = [0x1D + i];
        for (int i = 1; i <= 12; i++) m[$"F{i}"] = [0x39 + i];
        for (int i = 1; i <= 10; i++) m[$"NumPad{i % 10}"] = [0x58 + i];
        void Run(int first, params string[] keys)
        {
            foreach (var (i, k) in keys.Index()) m[k] = [first + i];
        }
        Run(0x28, "Enter", "Escape", "Backspace", "Tab", "Space", "Minus", "Equal", "BracketLeft", "BracketRight");
        // European keyboards use another number for the key beside Enter.
        m["Backslash"] = [0x31, 0x32];
        Run(0x33, "Semicolon", "Quote", "Backquote", "Comma", "Period", "Slash", "CapsLock");
        Run(0x46, "PrintScreen", "ScrollLock", "Pause", "Insert", "Home", "PageUp", "Delete", "End", "PageDown", "ArrowRight", "ArrowLeft", "ArrowDown", "ArrowUp", "NumLock",
            "NumPadDivide", "NumPadMultiply", "NumPadSubtract", "NumPadAdd", "NumPadEnter");
        Run(0x63, "NumPadDecimal", "IntlBackslash", "ContextMenu");
        Run(0xE0, "ControlLeft", "ShiftLeft", "AltLeft", "MetaLeft", "ControlRight", "ShiftRight", "AltRight", "MetaRight");
        return m;
    }

    /// <summary>Asks and checks that the answer belongs to the question.</summary>
    internal static byte[] Ask(IAskLink link, byte[] report)
    {
        for (int attempt = 0; attempt < 3; attempt++)
            if (link.Ask(report) is { Length: >= Length } a && a[0] == report[1]) return a;
        throw new IOException("The keyboard did not answer.");
    }

    /// <summary>All stored keys of all layers, two bytes each.</summary>
    internal static byte[] ReadAll(IAskLink link)
    {
        int version = Ask(link, AskVersion()) is var v ? v[1] << 8 | v[2] : 0;
        if (version is < 9 or > 0xFF) throw new IOException($"The keyboard has an unknown version of VIA ({version}).");
        int layers = Ask(link, AskLayers())[1];
        if (layers is < 1 or > 32) throw new IOException("The keyboard does not tell its keys.");
        var all = new byte[Math.Min(layers, MostLayers) * MostLayer];
        for (int at = 0; at < all.Length; at += MostRead)
        {
            int count = Math.Min(MostRead, all.Length - at);
            var a = Ask(link, Read(at, count));
            if ((a[1] << 8 | a[2]) != at) throw new IOException("The keyboard told about other keys than it was asked about.");
            a.AsSpan(4, count).CopyTo(all.AsSpan(at));
        }
        return all;
    }

    /// <summary>Where a code is stored.</summary>
    internal static List<int> PlacesOf(byte[] all, IReadOnlyList<int> codes)
    {
        var places = new List<int>();
        for (int at = 0; at + 1 < all.Length; at += 2)
            if (codes.Contains(all[at] << 8 | all[at + 1])) places.Add(at);
        return places;
    }
}

/// <summary>A key that types another one now: where it is stored in the keyboard and what was there.</summary>
public sealed record ViaKey(string Key, IReadOnlyList<(int At, int Code)> Before);

/// <summary>What the keys of one keyboard were before this app changed them, in a small text file.</summary>
public sealed class ViaBackup(string file)
{
    readonly Dictionary<int, ViaKey> _keys = [];
    public IReadOnlyDictionary<int, ViaKey> Keys => _keys;

    public static ViaBackup Load(string file)
    {
        var b = new ViaBackup(file);
        if (!File.Exists(file)) return b;
        foreach (string line in File.ReadAllLines(file))
        {
            // Such as "3=F5 001C:003E 0120:003E"
            var p = line.Split('=', ' ');
            if (p.Length < 3 || !int.TryParse(p[0], out int slot) || slot is < 0 or >= Via.SlotCount || Via.CodesOf(p[1]).Count == 0) continue;
            var before = new List<(int, int)>();
            foreach (string place in p[2..])
                if (place.Split(':') is [var at, var code] && int.TryParse(at, NumberStyles.HexNumber, null, out int a) && int.TryParse(code, NumberStyles.HexNumber, null, out int c)) before.Add((a, c));
            if (before.Count == p.Length - 2) b._keys[slot] = new(p[1], before);
        }
        return b;
    }

    public void Keep(int slot, ViaKey? key)
    {
        if (key == null) _keys.Remove(slot);
        else _keys[slot] = key;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        string temp = file + ".tmp";
        File.WriteAllLines(temp, _keys.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value.Key} {string.Join(' ', k.Value.Before.Select(b => $"{b.At:X4}:{b.Code:X4}"))}"));
        File.Move(temp, file, true);
    }
}

/// <summary>
/// Keeps a keyboard with VIA connected. Windows does not tell a program which keyboard a key is from. So when the person picks a key, the keyboard
/// stores one of the keys F13 to F24 on it, and those are taken from all keyboards. Nothing is written before that.
/// </summary>
/// <param name="folder">Where the copies of the changed keys are kept.</param>
public sealed class ViaSession(IBoxFinder finder, MacroPlayer player, IInputWatcher? watcher, DeviceSetup setup, string folder, string device = DeviceIds.Via)
    : BoxSession(finder, player, setup, device, "keyboard", "Keychron keyboard not found. Check its cable or receiver.")
{
    readonly Lock _lock = new();
    readonly Queue<Action<IAskLink>> _jobs = new();
    IDisposable? _heard, _picking;
    ViaBackup? _backup;
    volatile IReadOnlyDictionary<int, ViaKey> _keys = new Dictionary<int, ViaKey>();
    string _name = "Keychron";
    /// <summary>Keys that type themselves now. Used by the hook's thread while it is there.</summary>
    readonly HashSet<string> _typing = [];

    public string Name => _name;
    /// <summary>The keys that have been picked, by their place from 0.</summary>
    public IReadOnlyDictionary<int, ViaKey> Keys => _keys;
    /// <summary>The place that waits for a key to be pressed, or null.</summary>
    public int? Picking { get; private set; }
    public bool Busy { get { lock (_lock) return _jobs.Count > 0; } }
    /// <summary>Which other device uses this key from F13 to F24, or null.</summary>
    public Func<string, string?>? UsedBy { get; init; }

    /// <summary><see cref="Keys"/>, <see cref="Picking"/> or <see cref="Busy"/> changed.</summary>
    public event Action? Changed;
    /// <summary>The person has to know this.</summary>
    public event Action<string>? Problem;

    protected override string Title(int product) => _name;

    protected override void Begin(IBoxLink link)
    {
        var talks = (IAskLink)link;
        _name = talks.Name;
        lock (_lock) _jobs.Clear();
        var all = Via.ReadAll(talks);
        _backup = ViaBackup.Load(Path.Combine(folder, $"via-{link.Product:x4}-{string.Concat(_name.ToLowerInvariant().Where(char.IsAsciiLetterOrDigit))}.txt"));
        Say($"{_name}: {link.Product:X4}, {_backup.Keys.Count} keys were changed before");
        Know(all);
    }

    /// <summary>Only keys that still are as this app left them, because VIA may have changed them since.</summary>
    void Know(byte[] all)
    {
        _keys = _backup!.Keys.Where(k => k.Value.Before.All(b => b.At + 1 < all.Length && (all[b.At] << 8 | all[b.At + 1]) == Via.CodeOf(k.Key))).ToDictionary();
        if (_keys.Count > 0) _heard ??= watcher?.Watch(true, false, Hear);
        else StopHearing();
        Changed?.Invoke();
    }

    void StopHearing()
    {
        _heard?.Dispose();
        _heard = null;
    }

    protected override void Released()
    {
        StopPicking();
        StopHearing();
        _typing.Clear();
        lock (_lock) _jobs.Clear();
        _keys = new Dictionary<int, ViaKey>();
        Changed?.Invoke();
    }

    // --- picking -----------------------------------------------------------------------

    /// <summary>The next key that is pressed becomes the one at this place.</summary>
    public void Pick(int slot)
    {
        StopPicking();
        if (!Status.Connected || _keys.ContainsKey(slot)) return;
        if (UsedBy?.Invoke($"F{13 + slot}") is { } other)
        {
            Problem?.Invoke($"{Via.Controls[slot].Name} can't be used, because the {other} uses the same hidden key F{13 + slot}.");
            return;
        }
        Picking = slot;
        string? pressed = null;
        _picking = watcher?.Watch(true, false, e =>
        {
            if (e.Ours || e.Made || e.Key == null) return false;
            // The whole press belongs to the picking, so that the key does nothing else meanwhile.
            if (e.Down) pressed ??= e.Key;
            else if (e.Key == pressed) Run(link => Take(link, slot, pressed));
            return true;
        });
        Changed?.Invoke();
    }

    public void StopPicking()
    {
        var watch = _picking;
        (_picking, Picking) = (null, null);
        watch?.Dispose();
        if (watch != null) Changed?.Invoke();
    }

    /// <summary>Puts back what a key was.</summary>
    public void GiveBack(int slot) => Run(link => Return(link, slot));

    void Run(Action<IAskLink> job)
    {
        lock (_lock) _jobs.Enqueue(job);
        Changed?.Invoke();
        Wake();
    }

    protected override void Work(IBoxLink link)
    {
        while (true)
        {
            Action<IAskLink>? job;
            lock (_lock) if (!_jobs.TryPeek(out job)) return;
            try { job((IAskLink)link); }
            finally
            {
                lock (_lock) _jobs.TryDequeue(out _);
                Changed?.Invoke();
            }
        }
    }

    void Take(IAskLink link, int slot, string key)
    {
        StopPicking();
        if (_keys.ContainsKey(slot)) return;
        if (Naga.ButtonOf(key) >= 0)
        {
            Problem?.Invoke("That key is in use already. Pick another one.");
            return;
        }
        var all = Via.ReadAll(link);
        int code = Via.CodeOf(slot);
        if (Via.PlacesOf(all, [code]).Count > 0)
        {
            Problem?.Invoke($"{Via.Controls[slot].Name} can't be used, because some key of the keyboard types F{13 + slot} already.");
            return;
        }
        var places = Via.PlacesOf(all, Via.CodesOf(key));
        if (places.Count == 0)
        {
            Problem?.Invoke($"The key {InputKeys.Label(key)} was not found in the {_name}. Press a key of that keyboard, and one that does a single thing.");
            return;
        }
        var mine = new ViaKey(key, [.. places.Select(at => (at, all[at] << 8 | all[at + 1]))]);
        // The copy comes first, so that the key can always be put back.
        _backup!.Keep(slot, mine);
        try
        {
            foreach (int at in places) Put(link, at, code);
        }
        catch (IOException e)
        {
            bool back = true;
            foreach (var (at, old) in mine.Before)
                try { Put(link, at, old); }
                catch (IOException) { back = false; }
            if (back) _backup.Keep(slot, null);
            Say($"{_name}: {key} was not changed: {e.Message}");
            Problem?.Invoke(back ? $"The key was not changed. {e.Message}" : $"Changing the key stopped half way. Check the cable and press Reconnect. {e.Message}");
        }
        Know(Via.ReadAll(link));
    }

    void Return(IAskLink link, int slot)
    {
        if (!_keys.TryGetValue(slot, out var mine)) return;
        try
        {
            foreach (var (at, old) in mine.Before) Put(link, at, old);
            _backup!.Keep(slot, null);
        }
        catch (IOException e) { Problem?.Invoke($"The key was not put back. Try again. {e.Message}"); }
        Know(Via.ReadAll(link));
    }

    /// <summary>Writes a key and reads it back, because a locked keyboard says yes and keeps the old one.</summary>
    static void Put(IAskLink link, int at, int code)
    {
        Via.Ask(link, Via.Write(at, code));
        var a = Via.Ask(link, Via.Read(at, 2));
        if ((a[4] << 8 | a[5]) != code) throw new IOException("The keyboard kept what it had.");
    }

    // --- pressing ----------------------------------------------------------------------

    /// <summary>Runs on the thread of the keyboard hook, which must not wait.</summary>
    bool Hear(SeenInput e)
    {
        if (e.Ours || e.Made || Naga.ButtonOf(e.Key) is not (>= 0 and var slot) || !_keys.TryGetValue(slot, out var mine)) return false;
        string id = Via.Controls[slot].Id;
        // A key with nothing set types what it always has. The player leaves a macro that is running alone when Windows repeats the key.
        if (e.Down && !Setup.Buttons.ContainsKey(id) && !_typing.Contains(id))
        {
            _typing.Add(id);
            Player.Press(MacroPlayer.Slot(Device, id), Macro.Holding(new() { Kind = StepKind.KeyDown, Key = mine.Key }));
        }
        else if (!e.Down) _typing.Remove(id);
        Hold(id, e.Down);
        return true;
    }

    protected override IEnumerable<(string Id, bool Down)> Read(BoxValue value, Func<string, bool> wasDown) => [];
}
