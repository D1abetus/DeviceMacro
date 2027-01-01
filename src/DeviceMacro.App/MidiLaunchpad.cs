using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The MIDI functions built into Windows (winmm). No driver or other library is needed.</summary>
static unsafe partial class WinMidi
{
    public const int Allocated = 4, StillPlaying = 65;
    public const uint UseFunction = 0x30000, MessageArrived = 0x3C3, LongArrived = 0x3C4, LongBroken = 0x3C6, HeaderDone = 1;

    // Windows packs these structures tightly, on 64-bit too.
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct InCaps { public ushort Maker, Product; public uint Version; public fixed char Name[32]; public uint Support; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct OutCaps { public ushort Maker, Product; public uint Version; public fixed char Name[32]; public ushort Technology, Voices, Notes, Channels; public uint Support; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct Header
    {
        public byte* Data;
        public uint Length, Recorded;
        public nuint User;
        public uint Flags;
        public Header* Next;
        public nuint Reserved;
        public uint Offset;
        fixed ulong _reserved[8];
    }

    [LibraryImport("winmm.dll")] private static partial uint midiInGetNumDevs();
    [LibraryImport("winmm.dll")] private static partial uint midiOutGetNumDevs();
    [LibraryImport("winmm.dll")] private static partial int midiInGetDevCapsW(nuint id, InCaps* caps, uint size);
    [LibraryImport("winmm.dll")] private static partial int midiOutGetDevCapsW(nuint id, OutCaps* caps, uint size);
    [LibraryImport("winmm.dll")] public static partial int midiInOpen(out nint handle, uint id, delegate* unmanaged<nint, uint, nuint, nuint, nuint, void> function, nuint user, uint flags);
    [LibraryImport("winmm.dll")] public static partial int midiInStart(nint handle);
    [LibraryImport("winmm.dll")] public static partial int midiInStop(nint handle);
    [LibraryImport("winmm.dll")] public static partial int midiInReset(nint handle);
    [LibraryImport("winmm.dll")] public static partial int midiInClose(nint handle);
    [LibraryImport("winmm.dll")] public static partial int midiInPrepareHeader(nint handle, Header* header, uint size);
    [LibraryImport("winmm.dll")] public static partial int midiInUnprepareHeader(nint handle, Header* header, uint size);
    [LibraryImport("winmm.dll")] public static partial int midiInAddBuffer(nint handle, Header* header, uint size);
    [LibraryImport("winmm.dll")] public static partial int midiOutOpen(out nint handle, uint id, nuint function, nuint user, uint flags);
    [LibraryImport("winmm.dll")] public static partial int midiOutShortMsg(nint handle, uint message);
    [LibraryImport("winmm.dll")] public static partial int midiOutLongMsg(nint handle, Header* header, uint size);
    [LibraryImport("winmm.dll")] public static partial int midiOutPrepareHeader(nint handle, Header* header, uint size);
    [LibraryImport("winmm.dll")] public static partial int midiOutUnprepareHeader(nint handle, Header* header, uint size);
    [LibraryImport("winmm.dll")] public static partial int midiOutReset(nint handle);
    [LibraryImport("winmm.dll")] public static partial int midiOutClose(nint handle);

    [LibraryImport("winmm.dll")] private static partial int midiInMessage(nuint id, uint message, nuint one, nuint two);
    [LibraryImport("winmm.dll")] private static partial int midiOutMessage(nuint id, uint message, nuint one, nuint two);

    /// <summary>The path of the device that this port is a part of, or an empty one when Windows does not tell it.</summary>
    public static string PathOf(uint id, bool output)
    {
        const uint askPath = 0x80C, askSize = 0x80D;
        int Ask(uint what, nuint one, nuint two) => output ? midiOutMessage(id, what, one, two) : midiInMessage(id, what, one, two);
        uint size = 0;
        if (Ask(askSize, (nuint)(&size), 0) != 0 || size is < 4 or > 4096) return "";
        var text = new char[size / 2 + 1];
        fixed (char* to = text) return Ask(askPath, (nuint)to, size) == 0 ? new string(to) : "";
    }

    static string Text(char* name) => new ReadOnlySpan<char>(name, 32) is var s && s.IndexOf('\0') is >= 0 and var end ? new(s[..end]) : new(name, 0, 32);

    /// <summary>Names by device number. One that vanishes meanwhile has an empty name.</summary>
    public static List<string> Inputs()
    {
        var names = new List<string>();
        if (!OperatingSystem.IsWindows()) return names;
        for (uint i = 0, n = midiInGetNumDevs(); i < n; i++)
        {
            InCaps c = default;
            names.Add(midiInGetDevCapsW(i, &c, (uint)sizeof(InCaps)) == 0 ? Text(c.Name) : "");
        }
        return names;
    }

    public static List<string> Outputs()
    {
        var names = new List<string>();
        if (!OperatingSystem.IsWindows()) return names;
        for (uint i = 0, n = midiOutGetNumDevs(); i < n; i++)
        {
            OutCaps c = default;
            names.Add(midiOutGetDevCapsW(i, &c, (uint)sizeof(OutCaps)) == 0 ? Text(c.Name) : "");
        }
        return names;
    }
}

/// <summary>Finds a Launchpad among the MIDI devices of Windows.</summary>
public sealed partial class MidiLaunchpadFinder : ILaunchpadFinder
{
    readonly Seen _described = new();

    /// <summary>Connected Launchpads, for the list of devices.</summary>
    public static List<string> Names() =>
        [.. WinMidi.Inputs().Select(LaunchpadModel.Identify).OfType<LaunchpadModel>().Select(m => m.Name).Distinct()];

    /// <summary>Which Launchpad a port belongs to. When Windows does not tell, the number is used that it puts in front of the names of the second one and the next, such as "2- LPMiniMK3 MIDI".</summary>
    static string KeyOf(uint port, string name, bool output) =>
        Containers.Of(WinMidi.PathOf(port, output)) is { } id ? Containers.KeyOf(id) : $"@midi {(Number().Match(name) is { Success: true } m ? m.Groups[1].Value : "1")}";

    [GeneratedRegex(@"\b(\d+)- ")]
    private static partial Regex Number();

    /// <summary>The ports of one Launchpad keep their names, and the others lose theirs.</summary>
    static List<string> Only(string? key, List<string> names, bool output) =>
        key == null ? names : [.. names.Select((n, i) => LaunchpadModel.Identify(n) != null && KeyOf((uint)i, n, output) == key ? n : "")];

    public IReadOnlyList<Unit> Units() =>
        [.. WinMidi.Inputs().Select((n, i) => LaunchpadModel.Identify(n) is { } m ? new Unit(KeyOf((uint)i, n, false), m.Name) : null).OfType<Unit>().DistinctBy(u => u.Key)];

    public ILaunchpadLink? Open(out string problem) => Open(null, out problem);

    public ILaunchpadLink? Open(string? key, out string problem)
    {
        problem = "";
        // With only one of them, nothing depends on what Windows tells about its ports.
        if (Units().Count == 1) key = null;
        List<string> inputs = Only(key, WinMidi.Inputs(), false), outputs = Only(key, WinMidi.Outputs(), true);
        if (LaunchpadModel.All.FirstOrDefault(m => inputs.Any(n => LaunchpadModel.Identify(n) == m)) is not { } model) return null;
        string all = $"MIDI in: {string.Join(", ", inputs)}; out: {string.Join(", ", outputs)}";
        if (_described.Add(all)) Log.Device(all);
        int input = model.ChoosePort(inputs), output = model.ChoosePort(outputs);
        if (output < 0)
        {
            problem = "The Launchpad is there, but its lights can't be reached. Unplug it and plug it back in.";
            return null;
        }
        try { return new MidiLaunchpadLink(model, (uint)input, (uint)output, () => Only(key, WinMidi.Inputs(), false).Contains(inputs[input])); }
        catch (MidiException e)
        {
            Log.Write($"Launchpad not opened: {e.Message}");
            problem = e.Code == WinMidi.Allocated
                ? "Another program is using the Launchpad. Quit Launchpad Macro, Ableton Live or similar, and it connects by itself."
                : $"The Launchpad can't be opened. {e.Message}";
            return null;
        }
    }
}

public sealed class MidiException(string what, int code) : Exception($"{what} failed with Windows MIDI error {code}.")
{
    public int Code => code;
}

public sealed unsafe class MidiLaunchpadLink : ILaunchpadLink
{
    // Windows calls a plain function, so the open link is found by its number.
    static readonly ConcurrentDictionary<nuint, MidiLaunchpadLink> Open = new();
    static int _last;

    readonly nuint _number = (nuint)Interlocked.Increment(ref _last);
    nint _in, _out;

    public LaunchpadModel Model { get; }
    readonly Func<bool> _present;
    public bool Present => _present();
    public event Action<byte, byte, byte>? Message;

    public MidiLaunchpadLink(LaunchpadModel model, uint input, uint output, Func<bool> present)
    {
        (Model, _present) = (model, present);
        Open[_number] = this;
        try
        {
            Check(WinMidi.midiInOpen(out _in, input, &OnMessage, _number, WinMidi.UseFunction), "Opening the pads");
            Check(WinMidi.midiOutOpen(out _out, output, 0, 0, 0), "Opening the lights");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    static void Check(int code, string what)
    {
        if (code != 0) throw new MidiException(what, code);
    }

    [UnmanagedCallersOnly]
    static void OnMessage(nint handle, uint kind, nuint number, nuint message, nuint time)
    {
        // An error that got out of here would end the whole app.
        try
        {
            if (!Open.TryGetValue(number, out var link)) return;
            if (kind == WinMidi.MessageArrived) link.Message?.Invoke((byte)message, (byte)(message >> 8), (byte)(message >> 16));
            else if (kind is WinMidi.LongArrived or WinMidi.LongBroken)
            {
                // Windows does not allow giving the buffer back from here.
                link._filled.Enqueue(((nint)message, kind == WinMidi.LongBroken));
                link._arrived.Set();
            }
        }
        catch (Exception) { }
    }

    // Long messages come in memory that Windows is given for them. A custom mode is less than 1 KB.
    const int BufferSize = 4096, BufferCount = 4;
    readonly List<nint> _buffers = [];
    readonly ConcurrentQueue<(nint Buffer, bool Broken)> _filled = new();
    readonly AutoResetEvent _arrived = new(false);
    readonly List<byte> _part = [];

    public void Start()
    {
        uint size = (uint)sizeof(WinMidi.Header);
        for (int i = 0; i < BufferCount; i++)
        {
            var header = (WinMidi.Header*)NativeMemory.AllocZeroed(size + BufferSize);
            header->Data = (byte*)header + size;
            header->Length = BufferSize;
            int code = WinMidi.midiInPrepareHeader(_in, header, size);
            if (code != 0)
            {
                // The pads work without this. Only their memory can't be read then.
                NativeMemory.Free(header);
                Log.Write($"Launchpad: no room for long messages, Windows MIDI error {code}");
                break;
            }
            _buffers.Add((nint)header);
            WinMidi.midiInAddBuffer(_in, header, size);
        }
        Check(WinMidi.midiInStart(_in), "Listening to the pads");
    }

    public byte[]? Receive(int milliseconds)
    {
        long until = Environment.TickCount64 + milliseconds;
        while (true)
        {
            while (_filled.TryDequeue(out var f))
            {
                var header = (WinMidi.Header*)f.Buffer;
                var data = new ReadOnlySpan<byte>(header->Data, (int)Math.Min(header->Recorded, BufferSize));
                if (f.Broken || data is [0xF0, ..]) _part.Clear();
                if (!f.Broken) _part.AddRange(data);
                header->Recorded = 0;
                WinMidi.midiInAddBuffer(_in, header, (uint)sizeof(WinMidi.Header));
                if (_part is not [0xF0, .., 0xF7]) continue;
                byte[] whole = [.. _part];
                _part.Clear();
                return whole;
            }
            int rest = (int)(until - Environment.TickCount64);
            if (rest <= 0) return null;
            _arrived.WaitOne(rest);
        }
    }

    public void Send(byte[] message)
    {
        if (message[0] != 0xF0)
        {
            Check(WinMidi.midiOutShortMsg(_out, (uint)(message[0] | message[1] << 8 | message[2] << 16)), "Setting a light");
            return;
        }
        // Windows works on this memory until it says it is done, so it must not move or go away before that.
        uint size = (uint)sizeof(WinMidi.Header);
        var header = (WinMidi.Header*)NativeMemory.AllocZeroed(size + (nuint)message.Length);
        header->Data = (byte*)header + size;
        header->Length = header->Recorded = (uint)message.Length;
        message.CopyTo(new Span<byte>(header->Data, message.Length));
        int code = WinMidi.midiOutPrepareHeader(_out, header, size);
        if (code == 0)
        {
            code = WinMidi.midiOutLongMsg(_out, header, size);
            for (int i = 0; code == 0 && i < 1000 && (Volatile.Read(ref header->Flags) & WinMidi.HeaderDone) == 0; i++) Thread.Sleep(i < 5 ? 0 : 1);
            if (code == 0 && (Volatile.Read(ref header->Flags) & WinMidi.HeaderDone) == 0)
            {
                WinMidi.midiOutReset(_out);
                code = WinMidi.StillPlaying;
            }
            // Losing a few bytes is better than freeing memory that Windows still uses.
            if (WinMidi.midiOutUnprepareHeader(_out, header, size) == WinMidi.StillPlaying) header = null;
        }
        NativeMemory.Free(header);
        Check(code, "Setting the lights");
    }

    public void Dispose()
    {
        Open.TryRemove(_number, out _);
        if (_in != 0)
        {
            WinMidi.midiInStop(_in);
            WinMidi.midiInReset(_in);
            foreach (nint b in _buffers)
                // Losing a few bytes is better than freeing memory that Windows still uses.
                if (WinMidi.midiInUnprepareHeader(_in, (WinMidi.Header*)b, (uint)sizeof(WinMidi.Header)) != WinMidi.StillPlaying) NativeMemory.Free((void*)b);
            _buffers.Clear();
            WinMidi.midiInClose(_in);
        }
        if (_out != 0)
        {
            WinMidi.midiOutReset(_out);
            WinMidi.midiOutClose(_out);
        }
        _in = _out = 0;
    }
}
