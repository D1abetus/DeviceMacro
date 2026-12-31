namespace DeviceMacro.Core;

/// <summary>The channel that Razer's mice, and others that answer to each command, take commands on.</summary>
public interface IRazerLink : IDisposable
{
    int Product { get; }
    /// <summary>False once the mouse or its receiver has been unplugged.</summary>
    bool Present { get; }
    /// <summary>Hands over a command. Razer's are 90 bytes.</summary>
    void Send(byte[] command);
    /// <summary>What the mouse has ready as its answer. Empty when nothing came.</summary>
    byte[] Receive();
}

public interface IRazerFinder
{
    IRazerLink? Open(out string problem);
}

/// <param name="silent">The mouse did not answer, because it is asleep or off.</param>
public sealed class RazerException(string message, bool silent = false) : Exception(message)
{
    public bool Silent => silent;
}

/// <summary>
/// The Razer Naga Epic Chroma. Its speed, lights and battery are known from the OpenRazer project. The command for the side buttons
/// is known from newer Nagas (https://insider.razer.com, topic 93533), so the mouse is always asked first whether it has it.
/// </summary>
public static class Naga
{
    public const string Name = "Naga Epic Chroma";
    public const int Vendor = 0x1532, Cable = 0x003E, Wireless = 0x003F, Length = 90, SideCount = 12;
    public const int LeastDpi = 100, MostDpi = 8200, DpiStep = 50, StandardDpi = 1800;
    const byte FirstSide = 0x40, KeyAction = 0x02, UsageF13 = 0x68;
    /// <summary>The numbers that go with commands. The mouse takes its lights with another one than the rest.</summary>
    const byte Plain = 0xFF, Lit = 0x3F;
    const byte Stored = 1, WheelLight = 1, SideLight = 5;

    static readonly string[] Keys = ["Digit1", "Digit2", "Digit3", "Digit4", "Digit5", "Digit6", "Digit7", "Digit8", "Digit9", "Digit0", "Minus", "Equal"];
    static readonly string[] KeyNames = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "Key after 0", "Second key after 0"];
    static readonly byte[] KeyUsages = [0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x2D, 0x2E];

    /// <summary>The side buttons. By themselves they type the number row of a keyboard.</summary>
    public static readonly IReadOnlyList<BoxControl> Controls = [.. Enumerable.Range(0, SideCount).Select(i => new BoxControl($"Side{i + 1}", $"Side button {i + 1}", KeyNames[i]))];
    public static BoxControl Find(string id) => Controls.First(c => c.Id == id);
    public static string OwnKey(int button) => Keys[button];

    /// <summary>Which side button this key means after <see cref="Taken"/> has been stored: F13 is the first. -1 for other keys.</summary>
    public static int ButtonOf(string? key) => key is ['F', _, _] && int.TryParse(key.AsSpan(1), out int n) && n is >= 13 and < 13 + SideCount ? n - 13 : -1;

    public static int Speed(int dpi) => Math.Clamp((dpi + DpiStep / 2) / DpiStep * DpiStep, LeastDpi, MostDpi);

    internal static byte[] Command(byte group, byte id, byte size, byte sender, params byte[] values)
    {
        var p = new byte[Length];
        (p[1], p[5], p[6], p[7]) = (sender, size, group, id);
        values.CopyTo(p, 8);
        for (int i = 2; i < 88; i++) p[88] ^= p[i];
        return p;
    }

    public static byte[] AskFirmware() => Command(0x00, 0x81, 2, Plain);
    public static byte[] AskBattery() => Command(0x07, 0x80, 2, Plain);
    public static byte[] AskCharging() => Command(0x07, 0x84, 2, Plain);
    public static byte[] AskDpi() => Command(0x04, 0x85, 7, Plain);
    public static byte[] SetDpi(int dpi) => Command(0x04, 0x05, 7, Plain, Stored, (byte)(dpi >> 8), (byte)dpi, (byte)(dpi >> 8), (byte)dpi);

    /// <summary>Asks what a side button does. The answer is the ten bytes that <see cref="SetButton"/> writes.</summary>
    public static byte[] AskButton(int button) => Command(0x02, 0x8C, 10, Plain, 1, (byte)(FirstSide + button), 0);
    public static byte[] SetButton(byte[] record) => Command(0x02, 0x0C, 10, Plain, record);
    public static bool IsRecordOf(int button, ReadOnlySpan<byte> record) => record.Length == 10 && record[0] == 1 && record[1] == FirstSide + button;
    static byte[] Key(int button, byte usage) => [1, (byte)(FirstSide + button), 0, KeyAction, 2, 0, usage, 0, 0, 0];
    /// <summary>The button sends a key that keyboards don't have, from F13 to F24.</summary>
    public static byte[] Taken(int button) => Key(button, (byte)(UsageF13 + button));
    public static byte[] Factory(int button) => Key(button, KeyUsages[button]);
    /// <summary>Whether two records do the same. The third byte is left out, because mice don't always tell it right.</summary>
    public static bool Same(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) => a[3..].SequenceEqual(b[3..]);

    /// <summary>The commands for the wheel and the side buttons, each with the question whose answer tells that it is not needed.</summary>
    public static IEnumerable<(byte[] Ask, byte[] Set, int Values)> Light(MouseLight l)
    {
        Rgb.TryParse(l.Color, out var c);
        foreach (byte led in new[] { WheelLight, SideLight })
        {
            (byte[], byte[], int) One(byte id, byte sender, params byte[] values) =>
                (Command(0x03, (byte)(id | 0x80), (byte)(2 + values.Length), sender, Stored, led), Command(0x03, id, (byte)(2 + values.Length), sender, [Stored, led, .. values]), values.Length);
            yield return One(0x00, Lit, (byte)(l.Effect == MouseLightEffect.Off ? 0 : 1));
            if (l.Effect == MouseLightEffect.Off) continue;
            if (l.Effect != MouseLightEffect.Cycle) yield return One(0x01, Lit, c.R, c.G, c.B);
            yield return One(0x02, Lit, (byte)(l.Effect switch { MouseLightEffect.Breathing => 2, MouseLightEffect.Cycle => 4, _ => 0 }));
            yield return One(0x03, Plain, (byte)Math.Round(l.Brightness * 2.55));
        }
    }
}

/// <summary>What the mouse had before this app changed it, in a small text file.</summary>
public sealed class NagaBackup(string file)
{
    public int? Dpi { get; private set; }
    public IReadOnlyList<byte[]>? Buttons { get; private set; }

    public static NagaBackup Load(string file)
    {
        var b = new NagaBackup(file);
        if (!File.Exists(file)) return b;
        var records = new List<byte[]>();
        foreach (string line in File.ReadAllLines(file))
        {
            var p = line.Split('=', 2);
            if (p.Length != 2) continue;
            if (p[0] == "dpi" && int.TryParse(p[1], out int dpi) && dpi is >= Naga.LeastDpi and <= Naga.MostDpi) b.Dpi = dpi;
            else if (p[0] == "button")
                try { records.Add(Convert.FromHexString(p[1])); }
                catch (FormatException) { } // a damaged line makes the list too short, and then it is not used
        }
        if (records.Count == Naga.SideCount && records.Select((r, i) => Naga.IsRecordOf(i, r)).All(ok => ok)) b.Buttons = records;
        return b;
    }

    public void Keep(int dpi) => Save(dpi, Buttons);
    public void Keep(IReadOnlyList<byte[]> buttons) => Save(Dpi, buttons);

    void Save(int? dpi, IReadOnlyList<byte[]>? buttons)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        string temp = file + ".tmp";
        File.WriteAllLines(temp, [.. dpi is { } d ? [$"dpi={d}"] : Array.Empty<string>(), .. (buttons ?? []).Select(r => $"button={Convert.ToHexString(r)}")]);
        File.Move(temp, file, true);
        (Dpi, Buttons) = (dpi, buttons);
    }
}

/// <summary>Whether the side buttons can have macros.</summary>
public enum NagaButtons { Unknown, Refused, Ready, Taken }

/// <summary>
/// Keeps a Naga Epic Chroma connected. The side buttons type numbers like a keyboard, and Windows does not let a program take keys from one
/// keyboard only. So when the person asks for it, the mouse stores the keys F13 to F24 on them, and those are taken from all keyboards.
/// </summary>
public sealed class NagaSession(IRazerFinder finder, MacroPlayer player, IInputWatcher? watcher, DeviceSetup setup, string backupFile) : IDeviceSession, IDisposable
{
    readonly AutoResetEvent _wake = new(false);
    readonly HashSet<string> _down = [];
    static readonly Macro[] Own = [.. Enumerable.Range(0, Naga.SideCount).Select(i => Macro.Holding(new() { Kind = StepKind.KeyDown, Key = Naga.OwnKey(i) }))];
    Thread? _thread;
    volatile DeviceSetup _setup = setup;
    volatile bool _quit, _again, _off, _changed;
    /// <summary>What the person asked for: true to take the side buttons, false to give them back.</summary>
    volatile object? _wanted;
    NagaBackup? _backup;
    IDisposable? _keys;

    /// <summary>For how many milliseconds a charge that was read is good enough.</summary>
    internal static long BatteryEvery { get; set; } = 10 * 60 * 1000;
    /// <summary>Changes are sent when they have settled, because the mouse stores each of them.</summary>
    internal static int SettleMs { get; set; } = 400;
    internal static int RetryMs { get; set; } = 3000;

    public string Device => DeviceIds.Naga;
    public SessionStatus Status { get; private set; } = new(false, "Looking for the Naga", false);
    public BatteryLevel? Battery { get; private set; }
    public NagaButtons Buttons { get; private set; }
    /// <summary>The side buttons are being written.</summary>
    public bool Busy => _wanted != null;
    /// <summary>The speed that the mouse has now.</summary>
    public int? DpiNow { get; private set; }
    public bool Off
    {
        get => _off;
        set { _off = value; _wake.Set(); }
    }

    public event Action<SessionStatus>? StatusChanged;
    public event Action<string>? ButtonPressed;
    public event Action? BatteryChanged;
    /// <summary><see cref="Buttons"/>, <see cref="Busy"/> or <see cref="DpiNow"/> changed.</summary>
    public event Action? Changed;
    /// <summary>The person has to know this.</summary>
    public event Action<string>? Problem;
    /// <summary>Technical details for the log.</summary>
    public event Action<string>? Detail;

    public void Start()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "Naga" };
        _thread.Start();
    }

    public void LookNow() => _wake.Set();

    public void Reconnect()
    {
        _again = true;
        _wake.Set();
    }

    public void SetUp(DeviceSetup now)
    {
        var old = _setup;
        _setup = now;
        if (old.Dpi == now.Dpi && Same(old.Light, now.Light)) return;
        _changed = true;
        _wake.Set();
    }

    static bool Same(MouseLight? a, MouseLight? b) => a == null ? b == null : b != null && (a.Effect, a.Color, a.Brightness) == (b.Effect, b.Color, b.Brightness);

    /// <summary>Stores F13 to F24 on the side buttons, or what was on them before.</summary>
    public void Take(bool on)
    {
        if (!Status.Connected || Busy) return;
        _wanted = on;
        Changed?.Invoke();
        _wake.Set();
    }

    void SetStatus(SessionStatus s)
    {
        if (s == Status) return;
        Status = s;
        StatusChanged?.Invoke(s);
    }

    void SetButtons(NagaButtons now)
    {
        Buttons = now;
        bool listen = now == NagaButtons.Taken;
        if (listen && _keys == null)
        {
            if (FarKeys.Take(this)) _keys = watcher?.Watch(true, false, Hear);
            else Problem?.Invoke("Another mouse is using the keys F13 to F24, so the side buttons of the Naga do nothing now. Unplug the other one and press Reconnect.");
        }
        else if (!listen && _keys != null)
        {
            _keys.Dispose();
            _keys = null;
            FarKeys.Leave(this);
            LetGo();
        }
        Changed?.Invoke();
    }

    void Loop()
    {
        while (!_quit)
        {
            if (_off)
            {
                SetStatus(new(false, SessionStatus.OffText, true));
                _wake.WaitOne();
                continue;
            }
            _again = false;
            try
            {
                using var link = finder.Open(out string problem);
                if (link == null) SetStatus(new(false, problem.Length > 0 ? problem : "Naga not found. Check its cable or receiver.", problem.Length > 0));
                else Use(link);
            }
            catch (RazerException e) when (e.Silent) { SetStatus(new(false, "The Naga is asleep or off. Move it to wake it up.", true)); }
            catch (Exception e)
            {
                Detail?.Invoke($"Naga: {e.Message}");
                SetStatus(new(false, $"Lost the Naga: {e.Message}", false));
            }
            finally
            {
                _wanted = null;
                SetButtons(NagaButtons.Unknown);
                SetBattery(null);
            }
            if (!_quit && !_again && !_off) _wake.WaitOne(RetryMs);
        }
    }

    void Use(IRazerLink link)
    {
        _backup = NagaBackup.Load(backupFile);
        var version = Ask(link, Naga.AskFirmware());
        Detail?.Invoke($"Naga: {link.Product:X4}, firmware {version[0]}.{version[1]}");
        ReadDpi(link);
        var level = ReadBattery(link);
        LookAtButtons(link);
        _changed = true;
        SetStatus(new(true, $"{Naga.Name}, {(link.Product == Naga.Cable ? "cable" : "wireless")}", true));
        SetBattery(level);
        long read = Environment.TickCount64;
        while (!_quit && !_off && !_again)
        {
            if (!link.Present)
            {
                SetStatus(new(false, "The Naga was disconnected", false));
                return;
            }
            if (_wanted is bool take)
            {
                try { Write(link, take); }
                finally
                {
                    _wanted = null;
                    Changed?.Invoke();
                }
            }
            if (_changed)
            {
                // A slider that is being dragged changes many times.
                do _changed = false; while (_wake.WaitOne(SettleMs) && !_quit);
                Apply(link);
                continue;
            }
            if (Environment.TickCount64 - read > BatteryEvery)
            {
                read = Environment.TickCount64;
                // A mouse that sleeps goes on being connected, because its keys work as soon as it wakes up.
                try { SetBattery(ReadBattery(link)); }
                catch (RazerException e) when (e.Silent) { }
            }
            _wake.WaitOne(1000);
        }
    }

    /// <summary>Sends a command and waits for its answer, without the head.</summary>
    internal static byte[] Ask(IRazerLink link, byte[] command)
    {
        const byte busy = 1, good = 2, failed = 3, unknown = 5;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            link.Send(command);
            for (int i = 0; i < 12; i++)
            {
                Thread.Sleep(i < 4 ? 2 : 15);
                var a = link.Receive();
                // The answer to an earlier question can still be there.
                if (a.Length < Naga.Length || a[6] != command[6] || a[7] != command[7]) continue;
                if (a[0] == good) return a[8..88];
                if (a[0] is failed or unknown) throw new RazerException($"The device does not take the command {command[6]:X2}/{command[7]:X2}.");
                if (a[0] != busy && i > 6) break;
            }
        }
        throw new RazerException("The device did not answer.", true);
    }

    void ReadDpi(IRazerLink link)
    {
        var d = Ask(link, Naga.AskDpi());
        DpiNow = (d[1] << 8 | d[2]) is >= Naga.LeastDpi and <= Naga.MostDpi and var dpi ? dpi : null;
        Changed?.Invoke();
    }

    BatteryLevel? ReadBattery(IRazerLink link)
    {
        try
        {
            int charge = Ask(link, Naga.AskBattery())[1];
            return charge == 0 ? null : new((int)Math.Round(charge / 2.55), Ask(link, Naga.AskCharging())[1] != 0);
        }
        catch (RazerException e) when (!e.Silent)
        {
            Detail?.Invoke($"Naga battery: {e.Message}");
            return null;
        }
    }

    void SetBattery(BatteryLevel? now)
    {
        if (now == Battery) return;
        Battery = now;
        BatteryChanged?.Invoke();
    }

    static byte[] ReadButton(IRazerLink link, int button)
    {
        var record = Ask(link, Naga.AskButton(button))[..10];
        return Naga.IsRecordOf(button, record) ? record : throw new RazerException("The mouse told about another button than the one it was asked about.");
    }

    static byte[][] ReadButtons(IRazerLink link) => [.. Enumerable.Range(0, Naga.SideCount).Select(i => ReadButton(link, i))];
    static bool AreTaken(byte[][] records) => records.Select((r, i) => Naga.Same(r, Naga.Taken(i))).All(same => same);

    /// <summary>Only reads. A mouse without the command says so, and is then left alone.</summary>
    void LookAtButtons(IRazerLink link)
    {
        try
        {
            var records = ReadButtons(link);
            Detail?.Invoke($"Naga side buttons: {string.Join(' ', records.Select(Convert.ToHexString))}");
            SetButtons(AreTaken(records) ? NagaButtons.Taken : NagaButtons.Ready);
        }
        catch (RazerException e)
        {
            // Some mice are silent instead of refusing. One that does not answer this either has fallen asleep.
            if (e.Silent) Ask(link, Naga.AskFirmware());
            Detail?.Invoke($"Naga side buttons: {e.Message}");
            SetButtons(NagaButtons.Refused);
        }
    }

    void Write(IRazerLink link, bool take)
    {
        byte[][]? before = null;
        int written = 0;
        try
        {
            before = ReadButtons(link);
            // The keys of this app are never kept as what the person had.
            if (take && !before.Where((r, i) => Naga.Same(r, Naga.Taken(i))).Any()) _backup!.Keep(before);
            for (int i = 0; i < Naga.SideCount; i++)
            {
                byte[] record = take ? Naga.Taken(i) : _backup!.Buttons?[i] is { } old && !Naga.Same(old, Naga.Taken(i)) ? [.. old] : Naga.Factory(i);
                record[2] = 0;
                written = i + 1;
                Put(link, i, record);
            }
            SetButtons(take ? NagaButtons.Taken : NagaButtons.Ready);
        }
        catch (Exception e)
        {
            Detail?.Invoke($"Naga side buttons were not written: {e}");
            bool back = true;
            for (int i = 0; i < written; i++)
                try { Put(link, i, [before![i][0], before[i][1], 0, .. before[i][3..]]); }
                catch (Exception x)
                {
                    back = false;
                    Detail?.Invoke($"Naga side button {i + 1} was not put back: {x.Message}");
                }
            Problem?.Invoke(back ? $"The side buttons of the Naga were not changed. {e.Message}"
                : $"Changing the side buttons of the Naga stopped half way. Move the mouse and try again. {e.Message}");
            if (back) SetButtons(AreTaken(before!) ? NagaButtons.Taken : NagaButtons.Ready);
            else SetButtons(NagaButtons.Ready);
        }
    }

    /// <summary>Writes a button and reads it back, because a mouse can say yes and keep the old one.</summary>
    static void Put(IRazerLink link, int button, byte[] record)
    {
        Ask(link, Naga.SetButton(record));
        if (!Naga.Same(ReadButton(link, button), record)) throw new RazerException("The mouse kept what it had.");
    }

    void Apply(IRazerLink link)
    {
        var s = _setup;
        try
        {
            // The mouse's own speed is remembered the first time it is changed.
            if ((s.Dpi ?? _backup!.Dpi) is { } dpi && dpi != DpiNow)
            {
                if (_backup!.Dpi == null && DpiNow is { } own) _backup.Keep(own);
                Ask(link, Naga.SetDpi(dpi));
                ReadDpi(link);
            }
            if (s.Light is { } light)
                foreach (var (ask, set, values) in Naga.Light(light))
                    if (!Has(link, ask, set, values)) Ask(link, set);
        }
        catch (RazerException e) when (e.Silent)
        {
            // Asleep. It is tried again when it is awake.
            _changed = true;
            _wake.WaitOne(1000);
        }
        catch (RazerException e) { Detail?.Invoke($"Naga settings: {e.Message}"); }
    }

    static bool Has(IRazerLink link, byte[] ask, byte[] set, int values)
    {
        try { return Ask(link, ask).AsSpan(2, values).SequenceEqual(set.AsSpan(10, values)); }
        catch (RazerException e) when (!e.Silent) { return false; }
    }

    /// <summary>Runs on the thread of the keyboard hook, which must not wait.</summary>
    bool Hear(SeenInput e)
    {
        if (e.Ours || e.Made || Naga.ButtonOf(e.Key) is not (>= 0 and var i)) return false;
        string id = Naga.Controls[i].Id, slot = MacroPlayer.Slot(Device, id);
        lock (_down)
            if (e.Down ? !_down.Add(id) : !_down.Remove(id)) return true;
        if (!e.Down)
        {
            player.Release(slot);
            return true;
        }
        ButtonPressed?.Invoke(id);
        if (!_setup.Buttons.TryGetValue(id, out var macro)) macro = Own[i];
        if (macro != null) player.Press(slot, macro);
        return true;
    }

    void LetGo()
    {
        lock (_down) _down.Clear();
        player.StopAll(Device);
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread is { IsAlive: true }) _thread.Join(3000);
    }
}
