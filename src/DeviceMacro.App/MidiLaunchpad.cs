using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The MIDI functions built into Windows (winmm). No driver or other library is needed.</summary>
static unsafe partial class WinMidi
{
    public const int Allocated = 4, StillPlaying = 65;
    public const uint UseFunction = 0x30000, MessageArrived = 0x3C3, HeaderDone = 1;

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
    [LibraryImport("winmm.dll")] public static partial int midiOutOpen(out nint handle, uint id, nuint function, nuint user, uint flags);
    [LibraryImport("winmm.dll")] public static partial int midiOutShortMsg(nint handle, uint message);
    [LibraryImport("winmm.dll")] public static partial int midiOutLongMsg(nint handle, Header* header, uint size);
    [LibraryImport("winmm.dll")] public static partial int midiOutPrepareHeader(nint handle, Header* header, uint size);
    [LibraryImport("winmm.dll")] public static partial int midiOutUnprepareHeader(nint handle, Header* header, uint size);
    [LibraryImport("winmm.dll")] public static partial int midiOutReset(nint handle);
    [LibraryImport("winmm.dll")] public static partial int midiOutClose(nint handle);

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
public sealed class MidiLaunchpadFinder : ILaunchpadFinder
{
    string _described = "";

    /// <summary>Connected Launchpads, for the list of devices.</summary>
    public static List<string> Names() =>
        [.. WinMidi.Inputs().Select(LaunchpadModel.Identify).OfType<LaunchpadModel>().Select(m => m.Name).Distinct()];

    public ILaunchpadLink? Open(out string problem)
    {
        problem = "";
        List<string> inputs = WinMidi.Inputs(), outputs = WinMidi.Outputs();
        if (LaunchpadModel.All.FirstOrDefault(m => inputs.Any(n => LaunchpadModel.Identify(n) == m)) is not { } model) return null;
        string all = $"MIDI in: {string.Join(", ", inputs)}; out: {string.Join(", ", outputs)}";
        if (all != _described) Log.Write(_described = all);
        int input = model.ChoosePort(inputs), output = model.ChoosePort(outputs);
        if (output < 0)
        {
            problem = "The Launchpad is there, but its lights can't be reached. Unplug it and plug it back in.";
            return null;
        }
        try { return new MidiLaunchpadLink(model, (uint)input, inputs[input], (uint)output); }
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
    readonly string _name;
    nint _in, _out;

    public LaunchpadModel Model { get; }
    public bool Present => WinMidi.Inputs().Contains(_name);
    public event Action<byte, byte, byte>? Message;

    public MidiLaunchpadLink(LaunchpadModel model, uint input, string name, uint output)
    {
        (Model, _name) = (model, name);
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
            if (kind == WinMidi.MessageArrived && Open.TryGetValue(number, out var link))
                link.Message?.Invoke((byte)message, (byte)(message >> 8), (byte)(message >> 16));
        }
        catch (Exception) { }
    }

    public void Start() => Check(WinMidi.midiInStart(_in), "Listening to the pads");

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
