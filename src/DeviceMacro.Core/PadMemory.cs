using System.Text;

namespace DeviceMacro.Core;

public enum MidiKind { Note, Control, Program, Fader }
public enum MidiWay { Momentary, Toggle, Trigger }

/// <summary>What a pad sends to music programs by itself, from the Launchpad's own memory.</summary>
public sealed record PadMidi
{
    public MidiKind Kind { get; init; }
    /// <summary>The note, controller or program, 0 to 127.</summary>
    public int Number { get; init; }
    /// <summary>1 to 16, or 0 for the one that is chosen on the Launchpad.</summary>
    public int Channel { get; init; }
    public MidiWay Way { get; init; }
    /// <summary>What a controller gets when the pad goes on and off.</summary>
    public int On { get; init; } = 127;
    public int Off { get; init; }
    /// <summary>A fader takes the whole column of its pad, or the whole row.</summary>
    public bool Upright { get; init; } = true;
    /// <summary>A fader that lights from the middle, such as for left and right.</summary>
    public bool Centered { get; init; }

    static readonly string[] Names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];
    /// <summary>60 is C3, as in Novation's own program.</summary>
    public static string NoteName(int note) => $"{Names[note % 12]}{note / 12 - 2}";
}

/// <param name="Changed">True when the Launchpad may have got something already.</param>
/// <param name="NoCopy">True when only the copy of the old content is missing.</param>
public sealed class PadMemoryException(string message, bool changed = false, bool noCopy = false) : Exception(message)
{
    public bool Changed => changed;
    public bool NoCopy => noCopy;
}

/// <summary>What one page becomes in the Launchpad's memory.</summary>
/// <param name="Left">Pads that do something, but not something the memory can hold, and why.</param>
public sealed record PadSave(byte[] Message, IReadOnlyList<PadPlace> Saved, IReadOnlyList<(PadPlace Pad, string Why)> Left);

/// <summary>
/// A custom mode as the Launchpad Mini MK3 and X keep it. Novation has not published the format. These facts are from
/// github.com/benvantende/lpx64 (files of Novation Components and tests on a Launchpad X) and github.com/taylordotfish/ncc.
/// </summary>
public sealed class PadMode
{
    public const int Pads = 64, Faders = 8;
    const byte Data = 0x20, Name = 0x20, Layout = 0x21, Record = 0x40;

    byte[] _name = [], _layout = [];
    readonly byte[][] _records = [.. Enumerable.Repeat(Array.Empty<byte>(), Pads + Faders)];
    byte[] _settings = [];

    // --- making one from a page ---------------------------------------------------------

    /// <summary>Why this can't be in the memory, or null when it can.</summary>
    public static string? Problem(PadPlace pad, ButtonAction action)
    {
        if (pad.IsRound) return "round buttons can't be saved";
        return action.Kind switch
        {
            ActionKind.Midi when action.Midi != null => null,
            ActionKind.Key => Stroke([action.Key ?? ""], out _, out _),
            ActionKind.Shortcut => Stroke(action.Shortcut ?? [], out _, out _),
            _ => "only keys, shortcuts and MIDI can be saved"
        };
    }

    static string? Stroke(IReadOnlyList<string> keys, out byte modifiers, out byte code)
    {
        (modifiers, code) = (0, 0);
        foreach (string key in keys)
        {
            if (key is "ControlLeft" or "ControlRight") modifiers |= 1;
            else if (key is "ShiftLeft" or "ShiftRight") modifiers |= 2;
            else if (key == "AltLeft") modifiers |= 4;
            else if (InputKeys.IsModifier(key)) return "of the special keys only Ctrl, Shift and Alt can be saved";
            else if (code != 0) return "only one key besides Ctrl, Shift and Alt can be saved";
            else if ((code = UsbCode(key)) == 0) return "this key can't be saved";
        }
        return code == 0 ? "it needs a key besides Ctrl, Shift and Alt" : null;
    }

    /// <summary>The number of a key in the USB standard, or 0.</summary>
    public static byte UsbCode(string key)
    {
        int At(int first, params string[] ids) => Array.IndexOf(ids, key) is >= 0 and var i ? first + i : 0;
        if (key.Length == 4 && key.StartsWith("Key")) return (byte)(0x04 + key[3] - 'A');
        if (key.StartsWith("Digit")) return (byte)(0x1E + (key[5] - '0' + 9) % 10);
        if (key[..Math.Min(1, key.Length)] == "F" && int.TryParse(key[1..], out int f)) return (byte)(f <= 12 ? 0x39 + f : 0x68 + f - 13);
        if (key.Length == 7 && key.StartsWith("NumPad") && char.IsDigit(key[6])) return (byte)(0x59 + (key[6] - '0' + 9) % 10);
        return (byte)(At(0x28, "Enter", "Escape", "Backspace", "Tab", "Space", "Minus", "Equal", "BracketLeft", "BracketRight", "Backslash")
            + At(0x33, "Semicolon", "Quote", "Backquote", "Comma", "Period", "Slash", "CapsLock")
            + At(0x46, "PrintScreen", "ScrollLock", "Pause", "Insert", "Home", "PageUp", "Delete", "End", "PageDown", "ArrowRight", "ArrowLeft", "ArrowDown", "ArrowUp",
                "NumLock", "NumPadDivide", "NumPadMultiply", "NumPadSubtract", "NumPadAdd", "NumPadEnter")
            + At(0x63, "NumPadDecimal", "IntlBackslash", "ContextMenu"));
    }

    /// <summary>Only pads that do something the memory can hold are in it. The others stay dark.</summary>
    public static PadSave Build(LaunchpadModel model, PadPage page, IReadOnlyDictionary<string, ButtonAction> buttons, string pressed)
    {
        var mode = new PadMode { _name = NameOf(page.Name), _layout = [0] };
        var left = new List<(PadPlace, string)>();
        var saved = new List<PadPlace>();
        var able = new List<(PadPlace Pad, ButtonAction Action)>();
        foreach (var (x, y) in PadPlace.All)
        {
            var pad = new PadPlace(page.Id, x, y);
            if (!buttons.TryGetValue(pad.Id, out var action) || action.Kind == ActionKind.Disabled) continue;
            if (Problem(pad, action) is { } why) left.Add((pad, why));
            else able.Add((pad, action));
        }
        byte ColorOf(PadPlace pad) => page.Pads.GetValueOrDefault(pad.Key) is { } look && !PadLights.IsDark(look.Effect) && Rgb.TryParse(look.Color, out var c) ? Nearest(c) : (byte)0;

        // Faders first, because each covers a whole line.
        bool? upright = null;
        var lines = new HashSet<int>();
        foreach (var (pad, action) in able)
        {
            if (action is not { Kind: ActionKind.Midi, Midi: { Kind: MidiKind.Fader } m }) continue;
            int line = m.Upright ? pad.X : pad.Y - 1;
            if ((upright ??= m.Upright) != m.Upright) left.Add((pad, "all faders of a page must go the same way"));
            else if (!lines.Add(line)) left.Add((pad, "this line is a fader already"));
            else
            {
                var (channel, own) = Channel(m);
                mode._records[Pads + line] = [2, ColorOf(pad), 0, channel, (byte)(own | (m.Centered ? 9 : 8)), 0, Seven(m.Number), 127];
                saved.Add(pad);
            }
        }
        foreach (var (pad, action) in able)
        {
            if (action.Midi?.Kind == MidiKind.Fader && action.Kind == ActionKind.Midi) continue;
            if (lines.Contains(upright == true ? pad.X : pad.Y - 1))
            {
                left.Add((pad, "a fader covers it"));
                continue;
            }
            mode._records[(pad.Y - 1) * 8 + pad.X] = RecordOf(action, ColorOf(pad));
            saved.Add(pad);
        }
        byte on = Rgb.TryParse(pressed, out var color) ? Nearest(color) : (byte)3;
        // The arrows of the Launchpad would move the notes, so they are off (7 and 4). 5 is the direction of the faders.
        mode._settings = [0, on, 1, on, 2, 0, 6, 0, 7, 0, 8, 0, 5, (byte)(upright == true ? 1 : 0), 4, 0x40];
        return new(mode.Message(model), saved, left);
    }

    static byte Seven(int v) => (byte)Math.Clamp(v, 0, 127);
    static (byte Channel, byte Own) Channel(PadMidi m) => m.Channel is >= 1 and <= 16 ? ((byte)(m.Channel - 1), (byte)0) : ((byte)0, (byte)0x40);

    static byte[] RecordOf(ButtonAction action, byte color)
    {
        if (action.Kind != ActionKind.Midi)
        {
            Stroke(action.Kind == ActionKind.Key ? [action.Key ?? ""] : action.Shortcut ?? [], out byte modifiers, out byte code);
            return [0x0C, color, 0, modifiers, 0, (byte)(code >> 7), (byte)(code & 127)];
        }
        var m = action.Midi!;
        var (channel, own) = Channel(m);
        byte number = Seven(m.Number), toggle = (byte)(m.Way == MidiWay.Momentary ? 0 : 0x20);
        return m.Kind switch
        {
            // 0x10 lets the pressure through, as in every file of Novation.
            MidiKind.Note => [1, color, 0, (byte)(channel | 0x10 | toggle), own, 0, 0, number],
            // The same value for on and off makes it send at every press.
            MidiKind.Control => [2, color, 0, (byte)(channel | toggle), own, 0, number, Seven(m.On), Seven(m.Way == MidiWay.Trigger ? m.On : m.Off)],
            _ => [3, color, 0, (byte)(channel | 0x20), own, 0, 0, number, number]
        };
    }

    static byte[] NameOf(string name)
    {
        string plain = new([.. name.Normalize(NormalizationForm.FormD).Where(c => c is >= ' ' and <= '~').Take(16)]);
        return Encoding.ASCII.GetBytes(plain.Trim() is { Length: > 0 } n ? n : "DeviceMacro");
    }

    // --- the message --------------------------------------------------------------------

    /// <summary>The message that replaces the custom mode that is open on the Launchpad. Novation Components can open it from a file too.</summary>
    public byte[] Message(LaunchpadModel model)
    {
        var all = new List<byte> { 0xF0, 0x00, 0x20, 0x29, 0x02, model.SysexId, Data, 0, 0x45, 0x40, 0x7F, Name, (byte)_name.Length };
        all.AddRange([.. _name, Layout, (byte)_layout.Length, .. _layout]);
        for (int i = 0; i < _records.Length; i++) all.AddRange([(byte)(Record + _records[i].Length), (byte)i, .. _records[i]]);
        all.AddRange([.. _settings, 0xF7]);
        return [.. all];
    }

    public static byte[] AskFor(LaunchpadModel model, byte place) => [0xF0, 0x00, 0x20, 0x29, 0x02, model.SysexId, Data, 0, 0x40, 0x40, place, 0xF7];

    /// <summary>Whether the message carries a custom mode, or tells how writing one went.</summary>
    public static bool IsAbout(byte[] m, LaunchpadModel model) => m.Length > 8 && m.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xF0, 0x00, 0x20, 0x29, 0x02, model.SysexId, Data, 0]);

    /// <summary>Reads what the Launchpad or a file holds. Null when anything in it is not as expected.</summary>
    public static PadMode? Read(byte[] m, LaunchpadModel model, out byte place)
    {
        place = 0;
        if (!IsAbout(m, model) || m.Length < 15 || m[^1] != 0xF7 || m[9] != 0x40) return null;
        place = m[10];
        int at = 11, end = m.Length - 1;
        byte[]? Take(int n)
        {
            if (at + n > end) return null;
            at += n;
            return m[(at - n)..at];
        }
        byte[]? Part(byte mark) => Take(2) is [var kind, var n] && kind == mark ? Take(n) : null;
        if (Part(Name) is not { } name || Part(Layout) is not { } layout) return null;
        var mode = new PadMode { _name = name, _layout = layout };
        for (int i = 0; i < Pads + Faders; i++)
        {
            if (Take(2) is not [var size, var id] || id != i || size is < Record or > Record + 15 || Take(size - Record) is not { } record) return null;
            mode._records[i] = Whole(record);
        }
        mode._settings = m[at..end];
        return mode._settings.Length % 2 == 0 ? mode : null;
    }

    /// <summary>The Launchpad leaves zeros at the end of a record out when it tells its content.</summary>
    static byte[] Whole(byte[] record)
    {
        int size = record switch
        {
            [] => 0,
            [2, _, _, _, var how, ..] when (how & 8) != 0 => 8,
            [2 or 3, ..] => 9,
            [1, ..] => 8,
            [0x0C, ..] => 7,
            _ => record.Length
        };
        return record.Length >= size ? record : [.. record, .. new byte[size - record.Length]];
    }

    /// <summary>Whether the pads, faders and colors are the same. The name does not matter.</summary>
    public bool Same(PadMode other)
    {
        static ReadOnlySpan<byte> Bare(byte[] r) => r.AsSpan().TrimEnd((byte)0);
        byte Pressed(PadMode m) => m._settings is [0, var c, ..] ? c : (byte)0;
        return Pressed(this) == Pressed(other) && _records.Zip(other._records).All(r => Bare(r.First).SequenceEqual(Bare(r.Second)));
    }

    // --- colors -------------------------------------------------------------------------

    /// <summary>About how the 128 colors look that the memory can hold.</summary>
    static readonly Rgb[] Palette = [.. (
        "000000 1E1E1E 7F7F7F FFFFFF FF4C4C FF0000 590000 190000 FFBD6C FF5400 591D00 271B00 FFFF4C FFFF00 595900 191900 " +
        "88FF4C 54FF00 1D5900 142B00 4CFF4C 00FF00 005900 001900 4CFF5E 00FF19 00590D 001902 4CFF88 00FF55 00591D 001F12 " +
        "4CFFB7 00FF99 005935 001912 4CC3FF 00A9FF 004152 001019 4C88FF 0055FF 001D59 000819 4C4CFF 0000FF 000059 000019 " +
        "874CFF 5400FF 190064 0F0030 FF4CFF FF00FF 590059 190019 FF4C87 FF0054 59001D 220013 FF1500 993500 795100 436400 " +
        "033900 005735 00547F 0000FF 00454F 2500CC 7F7F7F 202020 FF0000 BDFF2D AFED06 64FF09 108B00 00FF87 00A9FF 002AFF " +
        "3F00FF 7A00FF B21A7D 402100 FF4A00 88E106 72FF15 00FF00 3BFF26 59FF71 38FFCC 5B8AFF 3151C6 877FE9 D31DFF FF005D " +
        "FF7F00 B9B000 90FF00 835D07 392B00 144C10 0D5038 15152A 16205A 693C1C A8000A DE513D D86A1C FFE126 9EE12F 67B50F " +
        "1E1E30 DCFF6B 80FFBD 9A99FF 8E66FF 404040 757575 E0FFFF A00000 350000 1AD000 074200 B9B000 3F3100 B35F00 4B1502")
        .Split(' ').Select(h => Rgb.TryParse(h, out var c) ? c : default)];

    /// <summary>The color of the memory that looks most like this one. Only black goes out.</summary>
    public static byte Nearest(Rgb c)
    {
        if (c == Rgb.Black) return 0;
        // The eye sees green best, and red better the more red there is.
        double Far(Rgb p)
        {
            double red = (c.R + p.R) / 2.0, r = c.R - p.R, g = c.G - p.G, b = c.B - p.B;
            return (2 + red / 256) * r * r + 4 * g * g + (2 + (255 - red) / 256) * b * b;
        }
        return (byte)Enumerable.Range(1, Palette.Length - 1).MinBy(i => Far(Palette[i]));
    }

    public static Rgb ColorAt(byte number) => Palette[number & 127];
}

/// <summary>Writes custom modes to a connected Launchpad, and keeps a copy of what was there.</summary>
public sealed class PadMemory(LaunchpadModel model, Action<byte[]> send, Func<int, byte[]?> receive, Action<string>? log = null)
{
    /// <summary>Set once something is sent that the Launchpad may have stored.</summary>
    public bool Changed { get; private set; }

    static byte LayoutOf(int slot) => (byte)(4 + slot);
    static string FileOf(string folder, int slot, string more) => Path.Combine(folder, $"custom-{slot + 1}{more}.syx");

    /// <summary>The newest copy of what a place had, or null.</summary>
    public static string? LastCopy(string folder, int slot) =>
        Directory.Exists(folder) ? Directory.GetFiles(folder, $"custom-{slot + 1} *.syx").Max(StringComparer.Ordinal) : null;

    byte[]? Ask(byte[] question, Func<byte[], bool> isAnswer, int wait = 1500)
    {
        while (receive(0) != null) { }
        send(question);
        return Await(isAnswer, wait);
    }

    byte[]? Await(Func<byte[], bool> isAnswer, int wait)
    {
        long until = Environment.TickCount64 + wait;
        while (until - Environment.TickCount64 is > 0 and var rest)
            if (receive((int)rest) is { } m && isAnswer(m)) return m;
        return null;
    }

    void Open(int slot)
    {
        byte layout = LayoutOf(slot);
        bool IsLayout(byte[] m) => m.Length == 9 && m.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xF0, 0x00, 0x20, 0x29, 0x02, model.SysexId, 0]);
        send([0xF0, 0x00, 0x20, 0x29, 0x02, model.SysexId, 0, layout, 0xF7]);
        byte[]? now = null;
        for (int i = 0; i < 4; i++)
            if ((now = Ask([0xF0, 0x00, 0x20, 0x29, 0x02, model.SysexId, 0, 0xF7], IsLayout, 500))?[7] == layout) return;
        log?.Invoke($"Launchpad memory: asked for layout {layout}, answer {(now == null ? "none" : Convert.ToHexString(now))}");
        // Writing goes to the mode that is open, so it must be the right one.
        throw new PadMemoryException("The Launchpad did not open the place that was chosen, so nothing was changed. Try again, or update the Launchpad in Novation Components.");
    }

    PadMode? ReadOpen(int slot)
    {
        // It answers to the number of the mode, or to 7F for the one that is open.
        foreach (byte place in new[] { LayoutOf(slot), (byte)0x7F })
        {
            PadMode? found = null;
            var answer = Ask(PadMode.AskFor(model, place), m => PadMode.Read(m, model, out byte p) is { } mode && (p == LayoutOf(slot) || p == place) && (found = mode) != null);
            if (answer == null) continue;
            log?.Invoke($"Launchpad memory: custom {slot + 1} is {Convert.ToHexString(answer)}");
            return found;
        }
        log?.Invoke($"Launchpad memory: no answer about custom {slot + 1}");
        return null;
    }

    /// <summary>Replaces one custom mode.</summary>
    /// <param name="withoutCopy">Goes on also when the Launchpad does not tell what it had.</param>
    /// <returns>True when the Launchpad was seen to have the new content.</returns>
    public bool Save(int slot, byte[] message, string folder, bool withoutCopy = false)
    {
        Open(slot);
        if (ReadOpen(slot) is { } old) Keep(slot, old, folder);
        else if (!withoutCopy)
            throw new PadMemoryException("The Launchpad did not tell what it has there now, so no copy could be made and nothing was changed.", noCopy: true);
        return Write(slot, message, folder);
    }

    /// <summary>Puts back the newest copy.</summary>
    public bool Restore(int slot, string folder)
    {
        if (LastCopy(folder, slot) is not { } file) throw new PadMemoryException("There is no copy of what that place had.");
        var message = File.ReadAllBytes(file);
        if (PadMode.Read(message, model, out _) is not { } mode) throw new PadMemoryException($"The copy can't be used: {file}");
        Open(slot);
        return Write(slot, mode.Message(model), folder);
    }

    /// <summary>What DeviceMacro itself wrote needs no copy, and neither does what is kept already.</summary>
    void Keep(int slot, PadMode old, string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (string? known in new[] { FileOf(folder, slot, ""), LastCopy(folder, slot) })
            if (known != null && File.Exists(known) && PadMode.Read(File.ReadAllBytes(known), model, out _)?.Same(old) == true) return;
        File.WriteAllBytes(FileOf(folder, slot, $" {DateTime.Now:yyyy-MM-dd HH.mm.ss}"), old.Message(model));
    }

    bool Write(int slot, byte[] message, string folder)
    {
        while (receive(0) != null) { }
        log?.Invoke($"Launchpad memory: writing custom {slot + 1}: {Convert.ToHexString(message)}");
        Changed = true;
        send(message);
        // It stores the mode before it answers.
        if (Await(m => PadMode.IsAbout(m, model), 2000) is { } answer) log?.Invoke($"Launchpad memory: answer {Convert.ToHexString(answer)}");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(FileOf(folder, slot, ""), message);
        if (ReadOpen(slot) is not { } now) return false;
        if (PadMode.Read(message, model, out _)!.Same(now)) return true;
        throw new PadMemoryException("The Launchpad now has something else there than what was sent.", changed: true);
    }
}
