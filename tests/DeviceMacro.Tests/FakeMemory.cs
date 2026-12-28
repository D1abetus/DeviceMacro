using System.Buffers.Binary;
using System.Text;

namespace DeviceMacro.Tests;

/// <summary>Behaves like the K95 Platinum's memory, as the corsair-protocol notes describe it.</summary>
sealed class FakeMemory
{
    readonly byte[] _reply = new byte[64];
    readonly byte[] _buffer = new byte[300];
    readonly List<byte> _burst = [];
    int _slot, _readAt, _cleared = -1;
    byte _state;
    string? _open;
    bool _writing;

    public readonly Dictionary<string, byte[]>[] Slots = [[], [], []];
    public readonly byte[] Table = new byte[60];
    public byte[] Firmware = Convert.FromHexString("0E01000001010001290300031C1B2D1B01010001C0FF4001");
    /// <summary>Stops answering after this many writes to files.</summary>
    public int FailAfterCommits = int.MaxValue;
    public bool FailOnlyOnceCleared;
    public int Commits;
    public readonly List<string> Sent = [];

    public void Fill(int slot, params (string, byte[])[] files)
    {
        for (int i = 0; i < 16; i++) Table[slot * 20 + i] = (byte)(slot * 16 + i + 1);
        Table[slot * 20 + 19] = 1;
        foreach (var (name, data) in files) Slots[slot][name] = data;
    }

    public byte[]? Handle(byte[] p)
    {
        if (Commits >= FailAfterCommits && (!FailOnlyOnceCleared || Slots[_slot].Count < 6 || Commits > 0)) return null;
        Sent.Add(Convert.ToHexString(p, 0, 4));
        switch (p)
        {
            case [0x0E, 0x01, ..]: Firmware.CopyTo(_reply, 0); return Reply();
            case [0x0E, 0x17, ..]:
                p.AsSpan(0, 4).CopyTo(_reply);
                switch (p[2])
                {
                    case 1: BinaryPrimitives.WriteUInt16LittleEndian(_reply.AsSpan(14), 300); break;
                    case 3: BinaryPrimitives.WriteInt32LittleEndian(_reply.AsSpan(4), p[3] == 1 ? Slots[_slot][_open!].Length : Slots[_slot].Values.Sum(f => f.Length)); break;
                    case 4: Table.CopyTo(_reply, 4); break;
                    case 11: BinaryPrimitives.WriteInt32LittleEndian(_reply.AsSpan(4), 1000 * 4096); break;
                    case 13: _reply[4] = _state; break;
                    default: throw new InvalidOperationException("Unknown question");
                }
                return Reply();
            case [0xFF, ..]:
                new byte[] { 0x0E, 0xFF, p[1], p[2] }.CopyTo(_reply, 0);
                _buffer.AsSpan((p[1] - 1) * 60, p[2]).CopyTo(_reply.AsSpan(4));
                return Reply();
            case [0x07, 0x15, ..]:
                _cleared = p.AsSpan(4, 20).ContainsAnyExcept((byte)0) ? -1 : p[2];
                p.AsSpan(4, 20).CopyTo(Table.AsSpan(p[2] * 20));
                _state = 0;
                break;
            case [0x07, 0x17, 5 or 7, ..]:
                if (_open != null) throw new InvalidOperationException("A file is already open");
                _open = Encoding.ASCII.GetString(p, 4, 12).TrimEnd('\0');
                _writing = p[2] == 5;
                _readAt = 0;
                if (_writing && Slots[_slot].ContainsKey(_open))
                {
                    // The real keyboard refused this with state 13.
                    _state = 13;
                    break;
                }
                if (_writing) Slots[_slot][_open] = [];
                _state = (byte)(Slots[_slot].ContainsKey(_open) ? 0 : 4);
                break;
            case [0x07, 0x17, 8, ..]: _open = null; break;
            case [0x07, 0x17, 9, ..]:
                if (!_writing || _burst.Count > 300) throw new InvalidOperationException("Bad commit");
                Slots[_slot][_open!] = [.. Slots[_slot][_open!], .. _burst];
                _burst.Clear();
                Commits++;
                break;
            case [0x07, 0x17, 10, ..]:
                var rest = Slots[_slot][_open!].AsSpan(_readAt);
                rest[..Math.Min(300, rest.Length)].CopyTo(_buffer);
                _readAt += 300;
                break;
            case [0x07, 0x17, 14, ..]:
                if (_cleared >= 0) Slots[_cleared].Clear();
                _cleared = -1;
                break;
            case [0x07, 0x17, 12, ..]: _slot = p[3]; break;
            case [0x7F, ..] when _open != null && _writing: _burst.AddRange(p.AsSpan(4, p[2])); break;
            // Colors for the live lights use the same buffer, so they must not come while a file is open.
            case [0x7F, ..] when _open != null: throw new InvalidOperationException("Colors sent while a file was open");
        }
        return null;
    }

    byte[] Reply() => (byte[])_reply.Clone();
}
