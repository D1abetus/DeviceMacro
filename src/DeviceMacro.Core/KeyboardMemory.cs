using System.Buffers.Binary;
using System.Text;

namespace DeviceMacro.Core;

/// <summary>Something about the keyboard's memory that the person needs to know. The message is shown as it is.</summary>
public sealed class KeyboardMemoryException(string message) : Exception(message);

/// <summary>
/// Reads and writes the lights of the three profiles that the K95 Platinum keeps in its own memory.
/// It replaces lighting files only: macros and key changes stored on the keyboard stay as they are.
/// Any unexpected answer stops the work, and no write is ever repeated.
/// </summary>
/// <param name="ask">Sends a packet and waits for its answer, without a report id. Null when none came.</param>
public sealed class KeyboardMemory(Action<byte[]> write, Func<byte[], byte[]?> ask, Action<int> sleep, Action<string>? log = null)
{
    public const int Slots = 3;
    /// <summary>The only firmware these commands are known to work on.</summary>
    public const string KnownFirmware = "3.29";

    const int ChunkSize = 60, ChunksPerBurst = 5, EntrySize = 20, MaxFile = 64 * 1024, Sector = 4096;
    const byte SetBySoftware = 1;
    const byte Set = 0x07, Get = 0x0E, Read = 0xFF, Bulk = 0x7F, FieldSlot = 0x15, FieldFile = 0x17;
    const byte OpenToWrite = 5, OpenToRead = 7, Close = 8, Commit = 9, Fill = 10, Free = 11, Select = 12, State = 13, Finish = 14;

    /// <summary>True once writing has begun, so a failure can no longer promise that nothing changed.</summary>
    public bool Changing { get; private set; }

    /// <summary>Checks that this keyboard is one we know, then stores the lights. Nothing is written before the old lights are safe in <paramref name="backups"/>.</summary>
    public void SaveLights(int slot, List<MemoryFile> layers, string backups)
    {
        var entry = Open(slot);
        int needed = layers.Append(StoredLights.Count(0)).Sum(f => (f.Data.Length + Sector - 1) / Sector) + 3;
        if (FreeBytes() / Sector < needed) throw new KeyboardMemoryException("The keyboard's memory is full. Nothing was changed.");
        if (entry.All(b => b == 0))
        {
            Changing = true;
            entry = NewEntry(slot);
            CreateFiles(slot, entry);
        }
        else if (entry[^1] != SetBySoftware) BackUpFactoryProfile(slot, entry, backups);
        else if (ReadFile("PROFILE.MAP") == null)
        {
            // An earlier save was cut off while it made this profile, so there is nothing to keep.
            Changing = true;
            CreateFiles(slot, entry);
        }
        else BackUp(slot, entry, backups);
        Replace(layers);
    }

    /// <summary>Puts back the lights that the profile had before this app first changed it.</summary>
    public void RestoreLights(int slot, string backups)
    {
        var entry = Open(slot);
        string folder = BackupFolder(backups, slot, entry);
        if (!Directory.Exists(folder)) throw new KeyboardMemoryException($"There is no copy of older lights for keyboard profile {slot + 1}. Nothing was changed.");
        var files = Directory.GetFiles(folder, "lght_*").Order().Select(f => new MemoryFile(Path.GetFileName(f), File.ReadAllBytes(f))).ToList();
        Replace(files);
    }

    byte[] Open(int slot)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)slot, (uint)Slots);
        var id = Ask(Get, 0x01);
        if (!Protocol.TryReadFirmware(id, out var fw) || fw.Version != KnownFirmware || BinaryPrimitives.ReadUInt16LittleEndian(id.AsSpan(14)) != Protocol.PlatinumPid)
            throw new KeyboardMemoryException($"Saving to the keyboard is only known to work on a K95 Platinum with firmware {KnownFirmware}. Nothing was changed.");
        if (BinaryPrimitives.ReadUInt16LittleEndian(Ask(Get, FieldFile, 1).AsSpan(14)) != ChunkSize * ChunksPerBurst) throw Unexpected("buffer size");
        var table = Ask(Get, FieldFile, 4).AsSpan(4, Slots * EntrySize).ToArray();
        for (int i = 0; i < Slots; i++) log?.Invoke($"Entry {i + 1}: {Convert.ToHexString(table, i * EntrySize, EntrySize)}");
        // Closes a file that an interrupted session may have left open. Harmless when none is.
        Send(Set, FieldFile, Close);
        Send(Set, FieldFile, Select, (byte)slot);
        return table.AsSpan(slot * EntrySize, EntrySize).ToArray();
    }

    /// <summary>
    /// A profile that no software has replaced yet has another mark in the table. The notes don't cover it,
    /// so its lights are only replaced if its files turn out to be of the known kind.
    /// </summary>
    void BackUpFactoryProfile(int slot, byte[] entry, string backups)
    {
        if (ReadFile("PROFILE.I") is not [0x49, ..] || ReadFile(StoredLights.CountFile) is not { Length: 4 })
            throw new KeyboardMemoryException($"Keyboard profile {slot + 1} still holds Corsair's factory lights in a form this app does not know. Nothing was changed. Try another keyboard profile.");
        BackUp(slot, entry, backups);
    }

    void BackUp(int slot, byte[] entry, string backups)
    {
        string folder = BackupFolder(backups, slot, entry);
        if (Directory.Exists(folder)) return;
        var count = ReadFile(StoredLights.CountFile);
        int layers = count == null ? 0 : count.Length == 4 ? BinaryPrimitives.ReadInt32LittleEndian(count) : -1;
        if (layers is < 0 or > StoredLights.MaxLayers) throw Unexpected("layer count");
        var names = new List<string> { "PROFILE.I", "PROFILE.DAT", "PROFILE.MAP" };
        for (int i = 0; i < layers; i++)
            foreach (char kind in "dkr") names.Add(StoredLights.LayerFile(i, kind));

        string partial = folder + ".partial";
        if (Directory.Exists(partial)) Directory.Delete(partial, true);
        Directory.CreateDirectory(partial);
        foreach (string name in names)
        {
            if (ReadFile(name) is { } data) File.WriteAllBytes(Path.Combine(partial, name), data);
            else if (name.EndsWith(".d")) throw Unexpected("missing layer");
        }
        Directory.Move(partial, folder);
    }

    static string BackupFolder(string backups, int slot, byte[] entry) =>
        Path.Combine(backups, $"profile-{slot + 1}-{Convert.ToHexString(entry.AsSpan(0, 16))}");

    /// <summary>With the layer count at 0 the old and new layers are never mixed, even if the cable comes loose half way.</summary>
    void Replace(List<MemoryFile> layers)
    {
        Changing = true;
        var count = StoredLights.Count(StoredLights.LayerCount(layers));
        WriteFile(StoredLights.Count(0));
        foreach (var f in layers) WriteFile(f);
        WriteFile(count);
        Send(Set, FieldFile, Finish);
        CheckState();
        foreach (var f in layers.Append(count))
            if (ReadFile(f.Name) is not { } back || !back.AsSpan().SequenceEqual(f.Data)) throw Unexpected($"check of {f.Name}");
    }

    byte[] NewEntry(int slot)
    {
        byte[] entry = [.. Guid.NewGuid().ToByteArray(), 1, 0, 0, SetBySoftware];
        Send([Set, FieldSlot, (byte)slot, 0, .. entry]);
        CheckState();
        Send(Set, FieldFile, Select, (byte)slot);
        return entry;
    }

    void CreateFiles(int slot, byte[] entry)
    {
        foreach (var f in StoredLights.EmptyProfile(slot, entry.AsSpan(0, 19))) WriteFile(f);
    }

    long FreeBytes() => BinaryPrimitives.ReadUInt32LittleEndian(Ask(Get, FieldFile, Free).AsSpan(4));

    void WriteFile(MemoryFile f)
    {
        Send([Set, FieldFile, OpenToWrite, 0, .. Encoding.ASCII.GetBytes(f.Name)]);
        CheckState();
        foreach (var burst in f.Data.Chunk(ChunkSize * ChunksPerBurst))
        {
            byte n = 1;
            foreach (var chunk in burst.Chunk(ChunkSize)) Send([Bulk, n++, (byte)chunk.Length, 0, .. chunk]);
            Send(Set, FieldFile, Commit);
            CheckState();
        }
        Send(Set, FieldFile, Close);
    }

    /// <summary>Null when the profile has no such file.</summary>
    byte[]? ReadFile(string name)
    {
        Send([Set, FieldFile, OpenToRead, 0, .. Encoding.ASCII.GetBytes(name)]);
        if (!CheckState(mayBeMissing: true))
        {
            Send(Set, FieldFile, Close);
            log?.Invoke($"{name}: none");
            return null;
        }
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(Ask(Get, FieldFile, 3, 1).AsSpan(4));
        if (size > MaxFile) throw Unexpected("file size");
        var data = new byte[size];
        for (int at = 0; at < data.Length;)
        {
            Send(Set, FieldFile, Fill);
            CheckState();
            for (byte n = 1; n <= ChunksPerBurst && at < data.Length; n++)
            {
                int length = Math.Min(ChunkSize, data.Length - at);
                Ask(Read, n, (byte)length).AsSpan(4, length).CopyTo(data.AsSpan(at));
                at += length;
            }
        }
        Send(Set, FieldFile, Close);
        log?.Invoke($"{name}: {size} bytes, {Convert.ToHexString(data, 0, Math.Min(64, data.Length))}");
        return data;
    }

    /// <summary>Waits until the last step is done. False if the file does not exist.</summary>
    bool CheckState(bool mayBeMissing = false)
    {
        const int done = 0, missing = 4, invalid = 13;
        int state = done;
        for (int i = 0; i < 50; i++)
        {
            state = Ask(Get, FieldFile, State)[4];
            if (state == done) return true;
            if (state == missing && mayBeMissing) return false;
            if (state is missing or invalid) break;
            sleep(20);
        }
        throw Unexpected($"state {state}");
    }

    void Send(params byte[] head)
    {
        write(Protocol.Packet(head));
        // Corsair's own software keeps this pace. Data chunks may follow each other closely.
        sleep(head[0] == Bulk ? 1 : 11);
    }

    byte[] Ask(params byte[] head)
    {
        var packet = Protocol.Packet(head);
        byte[] start = head[0] == Read ? [Get, .. packet.AsSpan(0, 3)] : packet.AsSpan(0, 4).ToArray();
        var reply = ask(packet) ?? throw Unexpected("no answer");
        // The keyboard repeats the question at the start of its answer.
        if (reply.Length < Protocol.PacketSize || !reply.AsSpan().StartsWith(start))
        {
            log?.Invoke($"Asked {Convert.ToHexString(packet, 0, 16)}, got {Convert.ToHexString(reply)}");
            throw Unexpected("wrong answer");
        }
        sleep(1);
        return reply;
    }

    static InvalidDataException Unexpected(string what) => new($"The keyboard answered in an unexpected way ({what}).");
}
