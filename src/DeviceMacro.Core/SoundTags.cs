using System.Buffers.Binary;
using System.Text;

namespace DeviceMacro.Core;

/// <summary>What a sound file tells about itself. An empty text is one that it does not have.</summary>
public sealed record SoundTags(string Title = "", string Artist = "", string Album = "", string Track = "", string Year = "", string Genre = "", string Comment = "")
{
    /// <summary>The picture on the cover. It can't be changed here, but it is not lost either.</summary>
    public CoverPicture? Cover { get; init; }

    public static readonly SoundTags None = new();
    public bool IsEmpty => this == None;

    /// <summary>What the file has. A kind that is not known here has nothing.</summary>
    public static SoundTags Read(string file)
    {
        using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".mp3" => Id3.Read(f) ?? Id3.ReadOld(f),
            ".wav" => WavTags.Read(f),
            ".flac" => FlacTags.Read(f),
            ".m4a" or ".mp4" or ".m4v" => Mp4Tags.Read(f),
            _ => null
        } ?? None;
    }

    /// <summary>Puts these in place of what the file has. If it fails, the file may be broken, so give it a copy.</summary>
    public void Write(string file)
    {
        switch (Path.GetExtension(file).ToLowerInvariant())
        {
            case ".mp3": Id3.Write(file, this); break;
            case ".wav": WavTags.Write(file, this); break;
            case ".flac": FlacTags.Write(file, this); break;
            case ".m4a": Mp4Tags.Write(file, this); break;
            default: throw new NotSupportedException("The metadata of this kind of file can't be changed.");
        }
    }

    /// <summary>Texts by a name of the format, in the order of <see cref="Names"/>.</summary>
    internal string[] Texts => [Title, Artist, Album, Track, Year, Genre, Comment];
    internal static SoundTags Of(Func<int, string?> text, CoverPicture? cover = null)
    {
        string T(int i) => (text(i) ?? "").Trim('\0', ' ');
        return new(T(0), T(1), T(2), T(3), T(4), T(5), T(6)) { Cover = cover };
    }
}

public sealed record CoverPicture(string Kind, byte[] Data);

/// <summary>Reads pieces of a file. A length that goes over the end is an error and not a huge piece of memory.</summary>
static class Pieces
{
    public static byte[] Take(this Stream f, long n)
    {
        if (n < 0 || n > f.Length - f.Position) throw new InvalidDataException("The metadata of the file is damaged.");
        var bytes = new byte[n];
        f.ReadExactly(bytes);
        return bytes;
    }
}

/// <summary>ID3 version 2, at the start of MP3 files and inside WAV files.</summary>
static class Id3
{
    static readonly string[] Names = ["TIT2", "TPE1", "TALB", "TRCK", "TYER", "TCON", "COMM"];

    static int Seven(ReadOnlySpan<byte> b) => (b[0] & 127) << 21 | (b[1] & 127) << 14 | (b[2] & 127) << 7 | b[3] & 127;
    static byte[] Seven(int n) => [(byte)(n >> 21 & 127), (byte)(n >> 14 & 127), (byte)(n >> 7 & 127), (byte)(n & 127)];

    /// <summary>How long the tag at this place is, or 0 when there is none.</summary>
    static int Length(ReadOnlySpan<byte> head) => head.Length >= 10 && head[..3].SequenceEqual("ID3"u8) ? 10 + Seven(head[6..10]) + ((head[5] & 0x10) != 0 ? 10 : 0) : 0;

    public static SoundTags? Read(Stream f)
    {
        if (f.Length - f.Position < 10) return null;
        var head = f.Take(10);
        if (Length(head) == 0 || head[3] is not (3 or 4)) return null;
        byte[] all = f.Take(Seven(head.AsSpan(6)));
        bool four = head[3] == 4;
        if ((head[5] & 0x80) != 0 && !four) all = Whole(all);
        int at = 0;
        // An extended header has nothing of interest.
        if ((head[5] & 0x40) != 0 && all.Length > 4) at = four ? Seven(all) : 4 + BinaryPrimitives.ReadInt32BigEndian(all);
        var texts = new string?[Names.Length];
        CoverPicture? cover = null;
        while (at >= 0 && at + 10 <= all.Length && all[at] != 0)
        {
            string name = Encoding.ASCII.GetString(all, at, 4);
            int size = four ? Seven(all.AsSpan(at + 4)) : BinaryPrimitives.ReadInt32BigEndian(all.AsSpan(at + 4));
            var (flags, start) = (all[at + 9], at + 10);
            if (size < 0 || size > all.Length - start) break;
            at = start + size;
            // Packed or locked parts are left out.
            if ((flags & (four ? 0x0C : 0xC0)) != 0) continue;
            byte[] x = all[start..at];
            if (four && (flags & 1) != 0 && x.Length >= 4) x = x[4..];
            if (four && (flags & 2) != 0) x = Whole(x);
            if (x.Length < 2) continue;
            if (name == "TDRC") name = "TYER";
            // Some programs write the comment as a text of their own.
            if (name == "TXXX" && End(x, 1, x[0]) is var body && Text(x, 1, body, x[0]).Equals("comment", StringComparison.OrdinalIgnoreCase)) texts[6] ??= Text([x[0], .. x[body..]], 1, 1 + x.Length - body, x[0]);
            if (name == "APIC")
            {
                int kind = Array.IndexOf(x, (byte)0, 1);
                if (kind < 0 || kind + 2 >= x.Length) continue;
                int data = End(x, kind + 2, x[0]);
                // Type 3 is the front cover.
                if (cover == null || x[kind + 1] == 3) cover = new(Encoding.Latin1.GetString(x, 1, kind - 1), x[data..]);
            }
            else if (Array.IndexOf(Names, name) is >= 0 and var i && texts[i] == null)
            {
                int from = 1;
                if (name == "COMM")
                {
                    // Programs keep notes of their own in comments that have a name.
                    if (x.Length < 5) continue;
                    from = End(x, 4, x[0]);
                    if (Text(x, 4, from, x[0]).Length > 0) continue;
                }
                string text = Text(x, from, x.Length, x[0]);
                if (name == "TCON" && text.StartsWith('(') && text.IndexOf(')') is > 0 and var end && end < text.Length - 1) text = text[(end + 1)..];
                texts[i] = text.Replace("\0", "; ");
            }
        }
        return SoundTags.Of(i => texts[i], cover);
    }

    /// <summary>Takes out the zeros that were put after 255, so that old players did not take the tag for sound.</summary>
    static byte[] Whole(byte[] x)
    {
        var y = new List<byte>(x.Length);
        for (int i = 0; i < x.Length; i++)
            if (i == 0 || x[i] != 0 || x[i - 1] != 255) y.Add(x[i]);
        return [.. y];
    }

    /// <summary>The place after the text that starts here and ends with a zero.</summary>
    static int End(byte[] x, int from, byte kind)
    {
        int wide = kind is 1 or 2 ? 2 : 1;
        for (int i = from; i + wide <= x.Length; i += wide)
            if (x[i] == 0 && x[i + wide - 1] == 0) return i + wide;
        return x.Length;
    }

    static string Text(byte[] x, int from, int to, byte kind)
    {
        var part = x.AsSpan(from, to - from);
        string text = kind switch
        {
            0 => Encoding.Latin1.GetString(part),
            1 when part.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) => Encoding.BigEndianUnicode.GetString(part[2..]),
            1 when part.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) => Encoding.Unicode.GetString(part[2..]),
            1 => Encoding.Unicode.GetString(part),
            2 => Encoding.BigEndianUnicode.GetString(part),
            _ => Encoding.UTF8.GetString(part)
        };
        return text.Trim('\0', '\uFEFF');
    }

    /// <summary>The older kind: 128 bytes at the end of the file.</summary>
    public static SoundTags? ReadOld(Stream f)
    {
        if (f.Length < 128) return null;
        f.Position = f.Length - 128;
        byte[] x = f.Take(128);
        if (!x.AsSpan(0, 3).SequenceEqual("TAG"u8)) return null;
        string At(int from, int n) => Encoding.Latin1.GetString(x, from, n).Split('\0')[0];
        return SoundTags.Of(i => i switch { 0 => At(3, 30), 1 => At(33, 30), 2 => At(63, 30), 3 => x[125] == 0 && x[126] > 0 ? $"{x[126]}" : "", 4 => At(93, 4), 6 => At(97, 30), _ => "" });
    }

    public static byte[] Make(SoundTags tags)
    {
        var all = new MemoryStream();
        void Frame(string name, params byte[][] parts)
        {
            all.Write(Encoding.ASCII.GetBytes(name));
            var size = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(size, parts.Sum(p => p.Length));
            all.Write(size);
            all.Write([0, 0]);
            foreach (var p in parts) all.Write(p);
        }
        static byte[] Wide(string s) => [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(s)];
        foreach (var (i, text) in tags.Texts.Index())
            if (text.Length == 0) continue;
            else if (Names[i] == "COMM") Frame("COMM", [1], "eng"u8.ToArray(), Wide("\0"), Wide(text));
            else Frame(Names[i], [1], Wide(text));
        if (tags.Cover is { } c) Frame("APIC", [0], Encoding.Latin1.GetBytes(c.Kind), [0, 3, 0], c.Data);
        return [.. "ID3"u8, 3, 0, 0, .. Seven((int)all.Length), .. all.ToArray()];
    }

    public static void Write(string file, SoundTags tags)
    {
        byte[] x = File.ReadAllBytes(file);
        int from = 0;
        while (Length(x.AsSpan(from)) is > 0 and var n) from = Math.Min(x.Length, from + n);
        // The old kind would tell something else than the new one.
        int to = x.Length - from >= 128 && x.AsSpan(x.Length - 128, 3).SequenceEqual("TAG"u8) ? x.Length - 128 : x.Length;
        using var f = File.Create(file);
        if (!tags.IsEmpty) f.Write(Make(tags));
        f.Write(x, from, to - from);
    }
}

/// <summary>WAV files have an old list of short texts, which Windows shows, and often an ID3 tag with everything.</summary>
static class WavTags
{
    static readonly string[] Names = ["INAM", "IART", "IPRD", "ITRK", "ICRD", "IGNR", "ICMT"];

    static IEnumerable<(string Name, long Start, uint Size)> Chunks(Stream f)
    {
        f.Position = 0;
        var head = new byte[12];
        if (f.ReadAtLeast(head, 12, false) < 12 || !head.AsSpan(0, 4).SequenceEqual("RIFF"u8)) yield break;
        for (long at = 12; at + 8 <= f.Length;)
        {
            f.Position = at;
            f.ReadExactly(head, 0, 8);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4));
            yield return (Encoding.ASCII.GetString(head, 0, 4), at + 8, size);
            at += 8 + size + (size & 1);
        }
    }

    public static SoundTags? Read(Stream f)
    {
        SoundTags? found = null;
        foreach (var (name, start, size) in Chunks(f).ToList())
        {
            if (start + size > f.Length || size < 4) continue;
            f.Position = start;
            if (name is "id3 " or "ID3 " && Id3.Read(f) is { } whole) return whole;
            if (name != "LIST") continue;
            byte[] x = f.Take(size);
            if (!x.AsSpan(0, 4).SequenceEqual("INFO"u8)) continue;
            var texts = new string?[Names.Length];
            for (int at = 4; at + 8 <= x.Length;)
            {
                int n = BinaryPrimitives.ReadInt32LittleEndian(x.AsSpan(at + 4));
                if (n < 0 || n > x.Length - at - 8) break;
                if (Array.IndexOf(Names, Encoding.ASCII.GetString(x, at, 4)) is >= 0 and var i) texts[i] = Guess(x.AsSpan(at + 8, n));
                at += 8 + n + (n & 1);
            }
            found = SoundTags.Of(i => texts[i]);
        }
        return found;
    }

    /// <summary>The list does not tell how its letters are written.</summary>
    static string Guess(ReadOnlySpan<byte> x)
    {
        try { return new UTF8Encoding(false, true).GetString(x); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(x); }
    }

    public static void Write(string file, SoundTags tags)
    {
        using var f = new FileStream(file, FileMode.Open, FileAccess.ReadWrite);
        var old = Chunks(f).ToList();
        if (old.Count == 0) throw new InvalidDataException("This is not a WAV file.");
        bool IsTag((string Name, long Start, uint Size) c)
        {
            if (c.Name is "id3 " or "ID3 ") return true;
            if (c.Name != "LIST" || c.Size < 4 || c.Start + 4 > f.Length) return false;
            f.Position = c.Start;
            return f.Take(4).AsSpan().SequenceEqual("INFO"u8);
        }
        // Everything that is not a tag moves to the front, and the tags come last.
        long to = 12;
        var buffer = new byte[1 << 16];
        foreach (var c in old)
        {
            if (IsTag(c)) continue;
            long from = c.Start - 8, left = Math.Min(8 + c.Size + (c.Size & 1), f.Length - from);
            if (from == to) to += left;
            else
                while (left > 0)
                {
                    f.Position = from;
                    int n = f.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                    if (n == 0) break;
                    f.Position = to;
                    f.Write(buffer, 0, n);
                    (from, to, left) = (from + n, to + n, left - n);
                }
        }
        f.SetLength(to);
        f.Position = to;
        if ((to & 1) != 0) f.WriteByte(0);
        void Chunk(string name, byte[] x)
        {
            f.Write(Encoding.ASCII.GetBytes(name));
            f.Write(BitConverter.GetBytes(x.Length));
            f.Write(x);
            if ((x.Length & 1) != 0) f.WriteByte(0);
        }
        if (!tags.IsEmpty)
        {
            var list = new MemoryStream();
            list.Write("INFO"u8);
            foreach (var (i, text) in tags.Texts.Index())
            {
                if (text.Length == 0) continue;
                byte[] x = [.. Encoding.Latin1.GetBytes(text), 0];
                list.Write(Encoding.ASCII.GetBytes(Names[i]));
                list.Write(BitConverter.GetBytes(x.Length));
                list.Write(x);
                if ((x.Length & 1) != 0) list.WriteByte(0);
            }
            Chunk("LIST", list.ToArray());
            Chunk("id3 ", Id3.Make(tags));
        }
        long all = f.Length - 8;
        f.Position = 4;
        f.Write(BitConverter.GetBytes((uint)Math.Min(uint.MaxValue, all)));
    }
}

/// <summary>FLAC files start with blocks, and one of them has lines such as "TITLE=Song".</summary>
static class FlacTags
{
    static readonly string[] Names = ["TITLE", "ARTIST", "ALBUM", "TRACKNUMBER", "DATE", "GENRE", "COMMENT"];
    const int Lines = 4, Picture = 6, Padding = 1;

    /// <summary>The blocks, and the place where the sound starts.</summary>
    static List<(int Kind, byte[] Data)>? Blocks(Stream f)
    {
        f.Position = 0;
        if (f.Length < 8) return null;
        if (!f.Take(4).AsSpan().SequenceEqual("fLaC"u8)) return null;
        var all = new List<(int, byte[])>();
        for (bool last = false; !last;)
        {
            var head = f.Take(4);
            last = (head[0] & 128) != 0;
            all.Add((head[0] & 127, f.Take(head[1] << 16 | head[2] << 8 | head[3])));
        }
        return all;
    }

    public static SoundTags? Read(Stream f)
    {
        if (Blocks(f) is not { } blocks) return null;
        var texts = new string?[Names.Length];
        CoverPicture? cover = null;
        foreach (var (kind, data) in blocks)
        {
            var x = new MemoryStream(data);
            int Number() => BinaryPrimitives.ReadInt32LittleEndian(x.Take(4));
            int Big() => BinaryPrimitives.ReadInt32BigEndian(x.Take(4));
            if (kind == Lines)
            {
                x.Take(Number());
                for (int n = Number(); n > 0; n--)
                {
                    string line = Encoding.UTF8.GetString(x.Take(Number()));
                    if (line.IndexOf('=') is not (> 0 and var eq)) continue;
                    string name = line[..eq].ToUpperInvariant();
                    int i = Array.IndexOf(Names, name is "DESCRIPTION" ? "COMMENT" : name is "YEAR" ? "DATE" : name);
                    if (i >= 0) texts[i] = string.IsNullOrEmpty(texts[i]) ? line[(eq + 1)..] : $"{texts[i]}; {line[(eq + 1)..]}";
                }
            }
            else if (kind == Picture)
            {
                int type = Big();
                string mime = Encoding.ASCII.GetString(x.Take(Big()));
                x.Take(Big());
                x.Take(16);
                if (cover == null || type == 3) cover = new(mime, x.Take(Big()));
            }
        }
        return SoundTags.Of(i => texts[i], cover);
    }

    public static void Write(string file, SoundTags tags)
    {
        byte[] sound;
        List<(int Kind, byte[] Data)> blocks;
        using (var f = File.OpenRead(file))
        {
            blocks = Blocks(f) ?? throw new InvalidDataException("This is not a FLAC file.");
            sound = f.Take(f.Length - f.Position);
        }
        blocks.RemoveAll(b => b.Kind is Lines or Picture or Padding);
        var x = new MemoryStream();
        void Text(string s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s);
            x.Write(BitConverter.GetBytes(b.Length));
            x.Write(b);
        }
        Text("DeviceMacro");
        var lines = tags.Texts.Index().Where(t => t.Item.Length > 0).Select(t => $"{Names[t.Index]}={t.Item}").ToList();
        x.Write(BitConverter.GetBytes(lines.Count));
        lines.ForEach(Text);
        // The first block has to stay first.
        blocks.Insert(1, (Lines, x.ToArray()));
        if (tags.Cover is { Data.Length: < 16_000_000 } c)
        {
            static byte[] Big(int n) => [(byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n];
            // The size of the picture may be left out as zeros.
            blocks.Insert(2, (Picture, [.. Big(3), .. Big(c.Kind.Length), .. Encoding.ASCII.GetBytes(c.Kind), .. new byte[20], .. Big(c.Data.Length), .. c.Data]));
        }
        using var to = File.Create(file);
        to.Write("fLaC"u8);
        foreach (var (i, (kind, data)) in blocks.Index())
        {
            to.Write([(byte)(kind | (i == blocks.Count - 1 ? 128 : 0)), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length]);
            to.Write(data);
        }
        to.Write(sound);
    }
}

/// <summary>M4A and MP4 files are boxes inside boxes. The texts are in moov/udta/meta/ilst.</summary>
static class Mp4Tags
{
    static readonly string[] Names = ["\u00A9nam", "\u00A9ART", "\u00A9alb", "trkn", "\u00A9day", "\u00A9gen", "\u00A9cmt"];

    static byte[] Box(string name, params byte[][] parts)
    {
        int size = 8 + parts.Sum(p => p.Length);
        return [(byte)(size >> 24), (byte)(size >> 16), (byte)(size >> 8), (byte)size, .. Encoding.Latin1.GetBytes(name), .. parts.SelectMany(p => p)];
    }

    static List<(string Name, int Start, int End)> Boxes(byte[] x, int from, int to)
    {
        var all = new List<(string, int, int)>();
        while (from + 8 <= to)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(x.AsSpan(from));
            if (size < 8 || size > to - from) break;
            all.Add((Encoding.Latin1.GetString(x, from + 4, 4), from + 8, from + (int)size));
            from += (int)size;
        }
        return all;
    }

    /// <summary>The boxes of the file itself. The one with the sound can be very large.</summary>
    static List<(string Name, long Start, long Size)> Outer(Stream f)
    {
        var all = new List<(string, long, long)>();
        for (long at = 0; at + 8 <= f.Length;)
        {
            f.Position = at;
            var head = f.Take(8);
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            if (size == 1) size = BinaryPrimitives.ReadInt64BigEndian(f.Take(8));
            else if (size == 0) size = f.Length - at;
            if (size < 8 || size > f.Length - at) break;
            all.Add((Encoding.Latin1.GetString(head, 4, 4), at, size));
            at += size;
        }
        return all;
    }

    static (string Name, int Start, int End)? Find(byte[] x, int from, int to, string name) => Boxes(x, from, to).Where(b => b.Name == name).Select(b => ((string, int, int)?)b).FirstOrDefault();

    public static SoundTags? Read(Stream f)
    {
        if (Outer(f).FirstOrDefault(b => b.Name == "moov") is not { Name: not null } outer || outer.Size > 200_000_000) return null;
        f.Position = outer.Start;
        byte[] x = f.Take(outer.Size);
        if (Find(x, 8, x.Length, "udta") is not { } udta || Find(x, udta.Start, udta.End, "meta") is not { } meta || Find(x, meta.Start + 4, meta.End, "ilst") is not { } list) return null;
        var texts = new string?[Names.Length];
        CoverPicture? cover = null;
        foreach (var item in Boxes(x, list.Start, list.End))
        {
            if (Find(x, item.Start, item.End, "data") is not { } data || data.End - data.Start < 8) continue;
            byte[] value = x[(data.Start + 8)..data.End];
            if (item.Name == "covr") cover ??= new(x[data.Start + 3] == 14 ? "image/png" : "image/jpeg", value);
            else if (Array.IndexOf(Names, item.Name) is >= 0 and var i)
                texts[i] = item.Name != "trkn" ? Encoding.UTF8.GetString(value) : value.Length < 6 || value[3] == 0 && value[2] == 0 ? "" : $"{value[2] << 8 | value[3]}" + ((value[4] << 8 | value[5]) is > 0 and var of ? $"/{of}" : "");
        }
        return SoundTags.Of(i => texts[i], cover);
    }

    public static void Write(string file, SoundTags tags)
    {
        byte[] x;
        (string Name, long Start, long Size) outer;
        bool before;
        using (var f = File.OpenRead(file))
        {
            var all = Outer(f);
            outer = all.FirstOrDefault(b => b.Name == "moov");
            if (outer.Name == null || f.Length > int.MaxValue) throw new InvalidDataException("The metadata can't be put in this M4A file.");
            before = all.Any(b => b.Name == "mdat" && b.Start > outer.Start);
        }
        x = File.ReadAllBytes(file);
        int start = (int)outer.Start, end = (int)(outer.Start + outer.Size);
        static byte[] Data(int kind, byte[] value) => Box("data", [0, 0, 0, (byte)kind, 0, 0, 0, 0], value);
        var items = new List<byte[]>();
        foreach (var (i, text) in tags.Texts.Index())
        {
            if (text.Length == 0) continue;
            if (Names[i] != "trkn") items.Add(Box(Names[i], Data(1, Encoding.UTF8.GetBytes(text))));
            else
            {
                // Only numbers fit here, such as 3 or 3/12.
                int[] n = [.. text.Split('/').Take(2).Select(t => ushort.TryParse(t.Trim(), out ushort v) ? v : 0), 0];
                if (n[0] > 0) items.Add(Box("trkn", Data(0, [0, 0, (byte)(n[0] >> 8), (byte)n[0], (byte)(n[1] >> 8), (byte)n[1], 0, 0])));
            }
        }
        if (tags.Cover is { } c) items.Add(Box("covr", Data(c.Kind.Contains("png") ? 14 : 13, c.Data)));
        byte[] handler = Box("hdlr", new byte[8], "mdirappl"u8.ToArray(), new byte[9]);
        byte[] meta = items.Count == 0 ? [] : Box("meta", new byte[4], handler, Box("ilst", [.. items]));
        // Whatever else is in the boxes stays.
        var parts = new List<byte[]>();
        var kept = new List<byte[]>();
        foreach (var b in Boxes(x, start + 8, end))
            if (b.Name != "udta") parts.Add(x[(b.Start - 8)..b.End]);
            else kept.AddRange(Boxes(x, b.Start, b.End).Where(u => u.Name != "meta").Select(u => x[(u.Start - 8)..u.End]));
        if (kept.Count > 0 || meta.Length > 0) parts.Add(Box("udta", [.. kept, meta]));
        byte[] moov = Box("moov", [.. parts]);
        // The sound moves when something before it gets longer, and the box tells the places of its pieces.
        if (before) Move(moov, 8, moov.Length, moov.Length - (end - start));
        using var to = File.Create(file);
        to.Write(x, 0, start);
        to.Write(moov);
        to.Write(x, end, x.Length - end);
    }

    static void Move(byte[] x, int from, int to, int by)
    {
        foreach (var b in Boxes(x, from, to))
            if (b.Name is "trak" or "mdia" or "minf" or "stbl") Move(x, b.Start, b.End, by);
            else if (b.Name is "stco" or "co64")
            {
                int n = BinaryPrimitives.ReadInt32BigEndian(x.AsSpan(b.Start + 4)), wide = b.Name == "stco" ? 4 : 8;
                for (int i = 0, at = b.Start + 8; i < n && at + wide <= b.End; i++, at += wide)
                    if (wide == 4) BinaryPrimitives.WriteUInt32BigEndian(x.AsSpan(at), (uint)(BinaryPrimitives.ReadUInt32BigEndian(x.AsSpan(at)) + by));
                    else BinaryPrimitives.WriteInt64BigEndian(x.AsSpan(at), BinaryPrimitives.ReadInt64BigEndian(x.AsSpan(at)) + by);
            }
    }
}
