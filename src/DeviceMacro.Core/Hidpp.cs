using System.Collections.Concurrent;

namespace DeviceMacro.Core;

/// <summary>An open connection to a Logitech mouse or its receiver. Reports start with their id and arrive on background threads.</summary>
public interface IHidppLink : IDisposable
{
    /// <summary>A receiver passes messages on to the mouse; without one the mouse is on its cable.</summary>
    bool IsReceiver { get; }
    /// <summary>The USB or Bluetooth id of what is connected, or 0 when it is not known.</summary>
    int Product => 0;
    /// <summary>The USB plug, which tells two of the same product apart.</summary>
    string Plug => "";
    /// <summary>The only place of the receiver that may be used, or null when all may.</summary>
    byte? Place => null;
    event Action<byte[]>? Report;
    event Action? Lost;
    void Start();
    void Write(byte[] report);
}

/// <summary>The mouse did not answer, or refused.</summary>
public sealed class HidppException(string message, bool unreachable) : Exception(message)
{
    /// <summary>True when the mouse is asleep, off or out of range.</summary>
    public bool Unreachable => unreachable;
}

/// <summary>
/// Logitech's HID++ 2.0 message format: a device offers numbered features, and each feature has functions.
/// Known from the Solaar, libratbag and hidpp projects.
/// </summary>
public sealed class HidppChannel(IHidppLink link, byte device, int timeoutMs = 1000)
{
    public const byte Short = 0x10, Long = 0x11, Cable = 0xFF;
    public const int ShortLength = 7, LongLength = 20;
    // Marks our questions, so that answers to other programs are left alone.
    const byte Us = 0x0B;

    readonly BlockingCollection<byte[]> _answers = [];
    readonly Lock _one = new();

    public byte Device => device;
    /// <summary>The USB id of what the messages go through, or 0 when it is not known.</summary>
    public int Product => link.Product;
    public string Plug => link.Plug;

    /// <summary>Something the device reports by itself: feature index, event number and data.</summary>
    public event Action<byte, int, byte[]>? Event;
    /// <summary>The receiver says that the mouse came (true) or went (false).</summary>
    public event Action<bool>? LinkChanged;

    public void OnReport(byte[] r)
    {
        if (r.Length < ShortLength || r[0] is not (Short or Long) || r[1] != device && !(r[1] == Cable && _asksReceiver)) return;
        if (r[0] == Short && r[2] == 0x41 && r[1] == device && device != Cable) LinkChanged?.Invoke((r[4] & 0x40) == 0);
        else if (r[0] == Short && r[2] == 0x06 && device != Cable && r[3] != Us) ExtraButtons?.Invoke(r[3] | r[4] << 8);
        else if (r[2] is 0x8F or 0xFF or 0x83 or 0x80 or 0x81 || (r[3] & 0x0F) == Us) _answers.Add(r);
        else if ((r[3] & 0x0F) == 0) Event?.Invoke(r[2], r[3] >> 4, r[4..]);
    }

    volatile bool _asksReceiver;

    byte[] Ask(byte[] question, Func<byte[], bool> isAnswer, byte sub, byte address)
    {
        lock (_one)
        {
            while (_answers.TryTake(out _)) { }
            link.Write(question);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (_answers.TryTake(out var r, Math.Max(0, timeoutMs - (int)clock.ElapsedMilliseconds)))
            {
                if (isAnswer(r)) return r;
                if (r[3] != sub || r[4] != address) continue;
                if (r[2] == 0x8F) throw new HidppException($"The mouse can't be reached (code {r[5]}).", true);
                if (r[2] == 0xFF) throw new HidppException($"The mouse refused a command (feature {sub}, function {address >> 4}, code {r[5]}).", false);
            }
            throw new HidppException("The mouse did not answer.", true);
        }
    }

    /// <summary>Calls a function and returns its 16 bytes of result.</summary>
    public byte[] Call(byte feature, int function, params byte[] arguments)
    {
        var q = new byte[LongLength];
        byte address = (byte)(function << 4 | Us);
        (q[0], q[1], q[2], q[3]) = (Long, device, feature, address);
        arguments.CopyTo(q, 4);
        var r = Ask(q, a => a[2] == feature && a[3] == address, feature, address);
        var result = new byte[16];
        r.AsSpan(4, Math.Min(16, r.Length - 4)).CopyTo(result);
        return result;
    }

    /// <summary>Where this device keeps a feature, or 0 when it does not have it.</summary>
    public byte FeatureIndex(ushort feature) => Call(0, 0, (byte)(feature >> 8), (byte)feature)[0];

    public string ReadName()
    {
        byte f = FeatureIndex(0x0005);
        if (f == 0) return "";
        int length = Math.Min(Call(f, 0)[0], (byte)64);
        var name = new List<byte>();
        while (name.Count < length) name.AddRange(Call(f, 1, (byte)name.Count));
        return System.Text.Encoding.ASCII.GetString([.. name.Take(length)]).Trim('\0', ' ');
    }

    /// <summary>The highest speed of a mouse, from the list that its speed feature (0x2201) gives. Null when it won't say.</summary>
    public int? MostDpi(byte feature)
    {
        try
        {
            var list = Call(feature, 1, 0);
            int most = 0;
            for (int i = 1; i + 1 < list.Length && (list[i] << 8 | list[i + 1]) is not 0 and var v; i += 2)
                if (v >> 13 != 7) most = Math.Max(most, v); // the others are steps between two speeds
            return most > 0 ? most : null;
        }
        catch (HidppException e) when (!e.Unreachable) { return null; }
    }

    /// <summary>Reads a register of a device from before HID++ 2.0. It has three bytes.</summary>
    public byte[] ReadRegister(byte register) => Register(0x81, register, [0, 0, 0])[4..7];

    public void WriteRegister(byte register, byte[] value) => Register(0x80, register, value);

    byte[] Register(byte kind, byte register, byte[] value) =>
        Ask([Short, device, kind, register, .. value], r => r[2] == kind && r[3] == register, kind, register);

    /// <summary>Which extra buttons of an old mouse are down, one bit for each.</summary>
    public event Action<int>? ExtraButtons;

    /// <summary>Asks the receiver which model is paired in this place. Works while the mouse sleeps. Null when it won't say.</summary>
    public int? PairedModel() => Pairing((byte)(0x20 + device - 1)) is { } r ? r[7] << 8 | r[8] : null;

    /// <summary>The same from a Bolt receiver, which also tells what kind of device it is: 1 is a keyboard, 2 a mouse.</summary>
    public (int Model, int Kind)? BoltModel() => Pairing((byte)(0x50 + device)) is { } r ? (r[7] << 8 | r[6], r[5] & 0x0F) : null;

    /// <summary>The number that no other device has, from the receiver. Works while the device sleeps. Null when it won't say.</summary>
    public string? ReadSerial(bool bolt = false) =>
        bolt ? Pairing((byte)(0x50 + device)) is { Length: >= 13 } b ? Unique(b.AsSpan(9, 4)) : null : Pairing((byte)(0x30 + device - 1)) is { } r ? Unique(r.AsSpan(5, 4)) : null;

    /// <summary>The same number from the device itself, or null when it has none.</summary>
    public string? ReadUnit() => FeatureIndex(0x0003) is > 0 and var f ? Unique(Call(f, 0).AsSpan(1, 4)) : null;

    static string? Unique(ReadOnlySpan<byte> number) => number.ContainsAnyExcept((byte)0) && number.ContainsAnyExcept((byte)0xFF) ? Convert.ToHexString(number) : null;

    byte[]? Pairing(byte place)
    {
        _asksReceiver = true;
        try
        {
            return Ask([Short, Cable, 0x83, 0xB5, place, 0, 0], a => a[2] == 0x83 && a[3] == 0xB5 && a[4] == place && a.Length >= 9, 0x83, 0xB5);
        }
        catch (HidppException) { return null; }
        finally { _asksReceiver = false; }
    }
}
