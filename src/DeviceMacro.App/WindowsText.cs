using System.Runtime.InteropServices;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>
/// Reads text from a picture with the text recognition that is a part of Windows. It works on this computer and sends nothing anywhere.
/// The functions are called by their place in the interfaces of Windows.Media.Ocr, because the library for them would make the program much bigger.
/// </summary>
static unsafe partial class WindowsText
{
    [LibraryImport("combase.dll")]
    private static partial int RoInitialize(int kind);
    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(nint name, in Guid what, out nint factory);
    [LibraryImport("combase.dll")]
    private static partial int RoActivateInstance(nint name, out nint made);
    [LibraryImport("combase.dll")]
    private static partial int WindowsCreateString(char* text, int length, out nint made);
    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(nint text);
    [LibraryImport("combase.dll")]
    private static partial char* WindowsGetStringRawBuffer(nint text, out int length);

    static readonly Guid OcrStatics = new("5bffa85a-3384-3540-9940-699120d428a8"), BitmapStatics = new("df0385db-672f-4a9d-806e-c2442f343e86"),
        BufferFactory = new("71af914d-c10f-484b-bc50-14bc623b3a27"), BufferBytes = new("905a0fef-bc53-11df-8c49-001e4fc686da"), AsyncInfo = new("00000036-0000-0000-c000-000000000046");

    /// <summary>Around the picture, because text at the very edge is not read.</summary>
    const int Edge = 16;
    /// <summary>The text of programs is small for a reader that is made for photos and scanned pages.</summary>
    const double Bigger = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct Box { public float X, Y, Width, Height; }

    /// <summary>Things of Windows that are given back when the reading ends, the latest first.</summary>
    internal sealed class Things : IDisposable
    {
        readonly Stack<nint> _all = [];
        public nint Keep(nint thing)
        {
            if (thing != 0) _all.Push(thing);
            return thing;
        }
        public void Dispose() { while (_all.TryPop(out nint t)) Marshal.Release(t); }
    }

    internal static void Try(int result) => Marshal.ThrowExceptionForHR(result);
    internal static void* Function(nint thing, int place) => (*(void***)thing)[place];
    internal static nint Get(nint thing, int place)
    {
        nint value;
        Try(((delegate* unmanaged<nint, nint*, int>)Function(thing, place))(thing, &value));
        return value;
    }
    internal static uint Number(nint thing, int place)
    {
        uint value;
        Try(((delegate* unmanaged<nint, uint*, int>)Function(thing, place))(thing, &value));
        return value;
    }

    internal static nint Factory(string name, in Guid what)
    {
        nint text = Text(name);
        try
        {
            Try(RoGetActivationFactory(text, in what, out nint factory));
            return factory;
        }
        finally { WindowsDeleteString(text); }
    }

    /// <summary>A new object of a kind that needs nothing to begin with, seen as one of its interfaces.</summary>
    internal static nint Make(string name, in Guid what, Things things)
    {
        nint text = Text(name);
        try { Try(RoActivateInstance(text, out nint made)); return As(things.Keep(made), in what, things); }
        finally { WindowsDeleteString(text); }
    }

    internal static nint As(nint thing, in Guid what, Things things)
    {
        Try(Marshal.QueryInterface(thing, in what, out nint seen));
        return things.Keep(seen);
    }

    /// <summary>The answer does not matter: a thread that has been set up before is fine too.</summary>
    internal static void Ready() => RoInitialize(1);

    /// <summary>The members of a list. Each must be given back.</summary>
    internal static IEnumerable<nint> Members(nint list, Things things)
    {
        uint count = Number(list, 7);
        for (uint i = 0; i < count; i++) yield return things.Keep(Member(list, i));
    }

    static nint Member(nint list, uint i)
    {
        nint value;
        Try(((delegate* unmanaged<nint, uint, nint*, int>)Function(list, 6))(list, i, &value));
        return value;
    }

    /// <summary>The words of each line. Their places are counted from the corner of the picture.</summary>
    public static IReadOnlyList<IReadOnlyList<ScreenWord>> Read(Picture picture, CancellationToken stop)
    {
        Ready();
        using var things = new Things();
        nint readers = things.Keep(Factory("Windows.Media.Ocr.OcrEngine", OcrStatics));
        nint reader = things.Keep(Get(readers, 10));
        if (reader == 0) throw new InvalidOperationException("Windows can't read text in any of your languages. Add a language with text recognition in the settings of Windows, in Time & language > Language & region.");

        int longest = Math.Max(picture.Width, picture.Height) + 2 * Edge;
        double scale = Math.Min(Bigger, Number(readers, 6) / (double)longest);
        int width = (int)((picture.Width + 2 * Edge) * scale), height = (int)((picture.Height + 2 * Edge) * scale);
        nint bitmap = things.Keep(Bitmap(picture, scale, width, height, things));

        nint work;
        Try(((delegate* unmanaged<nint, nint, nint*, int>)Function(reader, 6))(reader, bitmap, &work));
        things.Keep(work);
        Finish(work, things, stop);
        nint result = things.Keep(Get(work, 8));

        double angle = Angle(things.Keep(Get(result, 7)));
        var lines = new List<IReadOnlyList<ScreenWord>>();
        foreach (nint line in Members(things.Keep(Get(result, 6)), things))
            lines.Add([.. Members(things.Keep(Get(line, 6)), things).Select(w => new ScreenWord(Words(w, 7), Place(w, angle, scale, width, height)))]);
        return lines;
    }

    /// <summary>How much the text leans, in degrees. Windows gives nothing when it can't tell.</summary>
    static double Angle(nint turned)
    {
        double angle = 0;
        if (turned != 0) Try(((delegate* unmanaged<nint, double*, int>)Function(turned, 6))(turned, &angle));
        return angle;
    }

    internal static void Finish(nint work, Things things, CancellationToken stop)
    {
        const uint started = 0, completed = 1;
        Try(Marshal.QueryInterface(work, in AsyncInfo, out nint info));
        things.Keep(info);
        uint state;
        while ((state = Number(info, 7)) == started)
        {
            if (stop.IsCancellationRequested)
            {
                ((delegate* unmanaged<nint, int>)Function(info, 9))(info);
                stop.ThrowIfCancellationRequested();
            }
            Thread.Sleep(5);
        }
        if (state == completed) return;
        Try((int)Number(info, 8));
        throw new InvalidOperationException("Windows stopped before it was done.");
    }

    /// <summary>A text for Windows. It is given back with <see cref="Drop"/>.</summary>
    internal static nint Text(string text)
    {
        nint made;
        fixed (char* p = text) Try(WindowsCreateString(p, text.Length, out made));
        return made;
    }

    internal static void Drop(nint text) => WindowsDeleteString(text);

    internal static string Words(nint thing, int place)
    {
        nint text = Get(thing, place);
        try { return new string(WindowsGetStringRawBuffer(text, out int length), 0, length); }
        finally { WindowsDeleteString(text); }
    }

    static Area Place(nint word, double angle, double scale, int width, int height)
    {
        Box b;
        Try(((delegate* unmanaged<nint, Box*, int>)Function(word, 6))(word, &b));
        // The boxes are those of a picture that was turned straight around its middle first.
        double turn = angle * Math.PI / 180, dx = b.X + b.Width / 2 - width / 2.0, dy = b.Y + b.Height / 2 - height / 2.0;
        double x = width / 2.0 + dx * Math.Cos(turn) - dy * Math.Sin(turn), y = height / 2.0 + dx * Math.Sin(turn) + dy * Math.Cos(turn);
        return new((int)Math.Round((x - b.Width / 2) / scale) - Edge, (int)Math.Round((y - b.Height / 2) / scale) - Edge,
            Math.Max(1, (int)Math.Round(b.Width / scale)), Math.Max(1, (int)Math.Round(b.Height / scale)));
    }

    /// <summary>A gray and bigger copy of the picture, for the reader.</summary>
    static nint Bitmap(Picture p, double scale, int width, int height, Things things)
    {
        const int gray = 62;
        nint buffers = things.Keep(Factory("Windows.Storage.Streams.Buffer", BufferFactory)), buffer, bitmap;
        uint size = (uint)width * (uint)height;
        Try(((delegate* unmanaged<nint, uint, nint*, int>)Function(buffers, 6))(buffers, size, &buffer));
        things.Keep(buffer);
        Try(((delegate* unmanaged<nint, uint, int>)Function(buffer, 8))(buffer, size));
        Try(Marshal.QueryInterface(buffer, in BufferBytes, out nint bytes));
        things.Keep(bytes);
        Enlarge(p, scale, width, height, Get(bytes, 3));
        nint bitmaps = things.Keep(Factory("Windows.Graphics.Imaging.SoftwareBitmap", BitmapStatics));
        Try(((delegate* unmanaged<nint, nint, int, int, int, nint*, int>)Function(bitmaps, 9))(bitmaps, buffer, gray, width, height, &bitmap));
        return bitmap;
    }

    /// <summary>Mixes the nearest four pixels. Outside the picture its edge goes on.</summary>
    static void Enlarge(Picture p, double scale, int width, int height, nint to)
    {
        var gray = new byte[p.Width * p.Height];
        for (int i = 0; i < gray.Length; i++) gray[i] = (byte)((p.Pixels[i * 4] * 29 + p.Pixels[i * 4 + 1] * 150 + p.Pixels[i * 4 + 2] * 77) >> 8);
        var across = Spots(width, p.Width);
        var down = Spots(height, p.Height);
        Parallel.For(0, height, y =>
        {
            byte* row = (byte*)to + (long)y * width;
            var (y0, y1, fy) = down[y];
            for (int x = 0; x < width; x++)
            {
                var (x0, x1, fx) = across[x];
                int top = gray[y0 * p.Width + x0] * (256 - fx) + gray[y0 * p.Width + x1] * fx, bottom = gray[y1 * p.Width + x0] * (256 - fx) + gray[y1 * p.Width + x1] * fx;
                row[x] = (byte)((top * (256 - fy) + bottom * fy) >> 16);
            }
        });

        (int, int, int)[] Spots(int count, int from) => [.. Enumerable.Range(0, count).Select(i =>
        {
            double at = (i + 0.5) / scale - 0.5 - Edge;
            int before = (int)Math.Floor(at);
            return (Math.Clamp(before, 0, from - 1), Math.Clamp(before + 1, 0, from - 1), (int)((at - before) * 256));
        })];
    }
}
