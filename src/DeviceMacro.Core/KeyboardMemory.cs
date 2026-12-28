using System.Buffers.Binary;
using System.Text;

namespace DeviceMacro.Core;

/// <summary>Something about the keyboard's memory that the person needs to know. The message is shown as it is.</summary>
public sealed class KeyboardMemoryException(string message) : Exception(message);

/// <summary>
/// Reads and writes the lights of the three profiles that the K95 Platinum keeps in its own memory.
/// The keyboard refuses to change a single file, so a save clears the profile and writes all of it again,
/// in the same steps as iCUE. That only starts once every file is known and copied to the PC.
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

    byte[] _last = [];

    /// <summary>True once the profile may have been cleared, so a failure can no longer promise that nothing changed.</summary>
    public bool Changing { get; private set; }

    /// <summary>Stores the lights and keeps everything else that the profile holds.</summary>
    public void SaveLights(int slot, List<MemoryFile> layers, string backups)
    {
        var entry = Open(slot);
        string folder = BackupFolder(backups, slot);
        var files = ReadProfile(slot, entry);
        if (files != null) BackUp(files, folder);
        // Without readable files, an earlier save was cut off or the place was never used.
        else files = Load(folder) ?? StoredLights.EmptyProfile(slot, [.. Guid.NewGuid().ToByteArray(), 0, 0, 0]);
        Rewrite(slot, entry, files, layers);
    }

    /// <summary>Puts back the lights that the profile had before this app first changed it.</summary>
    public void RestoreLights(int slot, string backups)
    {
        var entry = Open(slot);
        var old = Load(BackupFolder(backups, slot))
            ?? throw new KeyboardMemoryException($"There is no copy of older lights for keyboard profile {slot + 1}. Nothing was changed.");
        Rewrite(slot, entry, ReadProfile(slot, entry) ?? old, old.Where(StoredLights.IsLayer).ToList());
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
    /// Every file of the profile, or null if it has none or lost some in a save that was cut off.
    /// The sizes must add up to what the keyboard says it holds, because a file missed here would be lost.
    /// </summary>
    List<MemoryFile>? ReadProfile(int slot, byte[] entry)
    {
        if (entry.All(b => b == 0)) return null;
        var files = new List<MemoryFile>();
        MemoryFile? Take(string name)
        {
            if (ReadFile(name) is not { } data) return null;
            files.Add(new(name, data));
            return files[^1];
        }
        var info = Take(StoredLights.InfoFile);
        var actions = Take("PROFILE.DAT");
        var map = Take("PROFILE.MAP");
        var count = Take(StoredLights.CountFile);
        if (info == null || actions == null || map == null || count == null) return null;
        Take("PROFILE.ZIP");
        for (int at = 4; at + 16 <= actions.Data.Length; at += 16)
        {
            string name = Encoding.ASCII.GetString(actions.Data, at + 1, 4);
            if (!name.All(char.IsAsciiLetterOrDigit)) throw Unexpected("macro name");
            if (files.All(f => f.Name != name)) Take(name);
        }
        int layers = count.Data.Length == 4 ? BinaryPrimitives.ReadInt32LittleEndian(count.Data) : -1;
        if (layers is < 0 or > StoredLights.MaxLayers) throw Unexpected("layer count");
        for (int i = 0; i < layers; i++)
            foreach (char kind in "dkr") Take(StoredLights.LayerFile(i, kind));

        long total = SlotBytes(), known = files.Sum(f => (long)f.Data.Length);
        log?.Invoke($"Profile {slot + 1}: {total} bytes, {known} of them known");
        if (total != known || info.Data is not [0x49, ..] || info.Data.Length < 256)
            throw new KeyboardMemoryException($"Keyboard profile {slot + 1} holds something this app does not know and could not put back. Nothing was changed.");
        return files;
    }

    static string BackupFolder(string backups, int slot) => Path.Combine(backups, $"keyboard-profile-{slot + 1}");

    /// <summary>Keeps the first copy, which has the lights from before this app. Another profile's copy is moved aside, not deleted.</summary>
    static void BackUp(List<MemoryFile> files, string folder)
    {
        if (Load(folder) is { } old)
        {
            if (Id(old).SequenceEqual(Id(files))) return;
            Directory.Move(folder, $"{folder}-{DateTime.Now:yyyyMMdd-HHmmss}");
        }
        string partial = folder + ".partial";
        if (Directory.Exists(partial)) Directory.Delete(partial, true);
        Directory.CreateDirectory(partial);
        foreach (var f in files) File.WriteAllBytes(Path.Combine(partial, f.Name), f.Data);
        Directory.Move(partial, folder);
    }

    static List<MemoryFile>? Load(string folder) => !Directory.Exists(folder) ? null
        : Directory.GetFiles(folder).Order(StringComparer.Ordinal).Select(f => new MemoryFile(Path.GetFileName(f), File.ReadAllBytes(f))).ToList();

    static byte[] Id(List<MemoryFile> files) => files.Single(f => f.Name == StoredLights.InfoFile).Data[2..18];

    /// <summary>The steps and their order are those of iCUE.</summary>
    void Rewrite(int slot, byte[] entry, List<MemoryFile> old, List<MemoryFile> layers)
    {
        var info = (byte[])old.Single(f => f.Name == StoredLights.InfoFile).Data.Clone();
        // The revision has 24 bits, and must be the same in the table and in the file.
        int revision = Math.Max(Revision(entry.AsSpan(16)), Revision(info.AsSpan(18))) + 1;
        if (revision > 0xFFFFFE) revision = 0;
        BinaryPrimitives.WriteInt32LittleEndian(info.AsSpan(18), revision);
        byte[] newEntry = [.. info.AsSpan(2, 19), SetBySoftware];

        MemoryFile[] files =
        [
            .. old.Where(f => !f.Name.StartsWith("PROFILE.") && !StoredLights.IsLayer(f) && f.Name != StoredLights.CountFile),
            .. old.Where(f => f.Name.StartsWith("PROFILE.")).OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => f.Name == StoredLights.InfoFile ? f with { Data = info } : f),
            .. layers,
            StoredLights.Count(StoredLights.LayerCount(layers))
        ];
        Send(Set, FieldFile, Select, (byte)slot);
        SlotBytes();
        if (FreeBytes() / Sector < files.Sum(f => Math.Max(1, (f.Data.Length + Sector - 1) / Sector)))
            throw new KeyboardMemoryException("The keyboard's memory is full. Nothing was changed.");

        Changing = true;
        Send([Set, FieldSlot, (byte)slot, 0, .. new byte[EntrySize]]);
        CheckState();
        Send(Set, FieldFile, Finish);
        Send([Set, FieldSlot, (byte)slot, 0, .. newEntry]);
        CheckState();
        Send(Set, FieldFile, Select, (byte)slot);
        foreach (var f in files) WriteFile(f);
        Send(Set, FieldFile, Finish);
        CheckState();

        if (!Ask(Get, FieldFile, 4).AsSpan(4 + slot * EntrySize, EntrySize).SequenceEqual(newEntry)) throw Unexpected("check of the profile table");
        foreach (var f in files)
            if (ReadFile(f.Name) is not { } back || !back.AsSpan().SequenceEqual(f.Data)) throw Unexpected($"check of {f.Name}");
    }

    static int Revision(ReadOnlySpan<byte> b) => b[0] | b[1] << 8 | b[2] << 16;

    /// <summary>The size of all files of the chosen profile.</summary>
    long SlotBytes() => BinaryPrimitives.ReadUInt32LittleEndian(Ask(Get, FieldFile, 3).AsSpan(4));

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
        log?.Invoke($"State {state} after {Convert.ToHexString(_last, 0, 16)}");
        throw Unexpected($"state {state}");
    }

    void Send(params byte[] head)
    {
        _last = Protocol.Packet(head);
        write(_last);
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
