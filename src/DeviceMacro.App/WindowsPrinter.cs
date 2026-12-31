using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App;

/// <summary>
/// Prints files. PDF files, pictures and text are drawn here, because Windows has no program that prints them to a chosen printer without asking.
/// Every other file goes to its own program.
/// </summary>
static unsafe partial class WindowsPrinter
{
    [LibraryImport("winspool.drv", EntryPoint = "EnumPrintersW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumPrinters(uint which, char* server, uint level, byte* into, uint size, out uint needed, out uint count);
    [LibraryImport("winspool.drv", EntryPoint = "GetDefaultPrinterW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDefaultPrinter(char* name, ref uint size);
    [LibraryImport("gdi32.dll", EntryPoint = "CreateDCW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateDC(string driver, string device, nint port, nint mode);
    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint dc);
    [LibraryImport("gdi32.dll")]
    private static partial int GetDeviceCaps(nint dc, int what);
    [LibraryImport("gdi32.dll", EntryPoint = "StartDocW", SetLastError = true)]
    private static partial int StartDoc(nint dc, in Document document);
    [LibraryImport("gdi32.dll", SetLastError = true)]
    private static partial int EndDoc(nint dc);
    [LibraryImport("gdi32.dll")]
    private static partial int AbortDoc(nint dc);
    [LibraryImport("gdi32.dll", SetLastError = true)]
    private static partial int StartPage(nint dc);
    [LibraryImport("gdi32.dll", SetLastError = true)]
    private static partial int EndPage(nint dc);
    [LibraryImport("gdi32.dll")]
    private static partial int SetStretchBltMode(nint dc, int mode);
    [LibraryImport("gdi32.dll", SetLastError = true)]
    private static partial int StretchDIBits(nint dc, int x, int y, int width, int height, int fromX, int fromY, int fromWidth, int fromHeight, byte* bits, in BitmapHeader info, uint usage, uint how);
    [LibraryImport("gdi32.dll", EntryPoint = "CreateFontW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateFont(int height, int width, int turn, int lean, int weight, uint italic, uint underline, uint strike, uint letters, uint precision, uint clip, uint quality, uint pitch, string face);
    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint dc, nint what);
    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint what);
    [LibraryImport("gdi32.dll", EntryPoint = "GetTextExtentExPointW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTextExtentExPoint(nint dc, char* text, int length, int most, out int fits, int* each, out long size);
    [LibraryImport("gdi32.dll", EntryPoint = "TextOutW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TextOut(nint dc, int x, int y, char* text, int length);

    [StructLayout(LayoutKind.Sequential)]
    struct Document { public int Size; public char* Name, Output, Kind; public uint How; }
    [StructLayout(LayoutKind.Sequential)]
    struct BitmapHeader { public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, ImageSize; public int PerMeterX, PerMeterY; public uint Used, Important; }
    [StructLayout(LayoutKind.Sequential)]
    struct PrinterInfo { public char* Name, Server; public uint Attributes; }

    /// <summary>More than this does not show on paper, and a page would take hundreds of megabytes.</summary>
    const int MostDots = 300;

    public static IReadOnlyList<string> Names()
    {
        if (!OperatingSystem.IsWindows()) return [];
        const uint localAndNetwork = 6;
        EnumPrinters(localAndNetwork, null, 4, null, 0, out uint size, out _);
        if (size == 0) return [];
        var all = new byte[size];
        fixed (byte* p = all)
        {
            if (!EnumPrinters(localAndNetwork, null, 4, p, size, out _, out uint count)) throw new Win32Exception(Marshal.GetLastPInvokeError(), "The printers could not be listed.");
            var names = new List<string>();
            for (int i = 0; i < count; i++) names.Add(new(((PrinterInfo*)p)[i].Name));
            return [.. names.Order(StringComparer.CurrentCultureIgnoreCase)];
        }
    }

    static string Default()
    {
        uint size = 0;
        GetDefaultPrinter(null, ref size);
        if (size > 0)
        {
            var name = new char[size];
            fixed (char* p = name) if (GetDefaultPrinter(p, ref size)) return new(p);
        }
        throw new InvalidOperationException("Windows has no default printer. Choose the printer in the step's settings.");
    }

    internal enum Way { Pdf, Picture, Text, OwnProgram }

    internal static Way WayOf(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".pdf" => Way.Pdf,
        ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp" => Way.Picture,
        ".txt" or ".log" or ".md" or ".ini" or ".csv" or ".json" or ".xml" => Way.Text,
        _ => Way.OwnProgram
    };

    static string Chosen(string? printer)
    {
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Printing needs Windows.");
        if (string.IsNullOrEmpty(printer)) return Default();
        return Names().Contains(printer, StringComparer.OrdinalIgnoreCase) ? printer : throw new InvalidOperationException($"The printer {printer} was not found.");
    }

    public static void Print(Picture picture, string name, string? printer, CancellationToken stop, string? output = null)
    {
        printer = Chosen(printer);
        Log.Write("A macro step: print a window");
        using var bitmap = new SKBitmap();
        fixed (byte* p = picture.Pixels)
        {
            // Copies of the screen have no meaning in the fourth byte.
            bitmap.InstallPixels(new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), (nint)p, picture.Width * 4);
            OnePage(bitmap, name, printer, output, stop);
        }
    }

    static void OnePage(SKBitmap picture, string name, string printer, string? output, CancellationToken stop) => OnPaper(name, printer, output, stop, (paper, page) =>
    {
        if (page > 0) return false;
        paper.Draw(picture, null);
        return true;
    });

    /// <param name="output">For the tests: the file that a printer of files writes, instead of asking for it.</param>
    public static void Print(string file, string? printer, CancellationToken stop, string? output = null)
    {
        printer = Chosen(printer);
        Log.Write($"A macro step: print a {Path.GetExtension(file)} file");
        switch (WayOf(file))
        {
            case Way.Pdf:
                using (var pdf = new WindowsPdf(file, stop))
                    OnPaper(file, printer, output, stop, (paper, page) =>
                    {
                        if (page >= pdf.Pages) return false;
                        var (picture, inches) = pdf.Page(page, size => Math.Min(MostDots, paper.DotsX), stop);
                        using (picture) paper.Draw(picture, inches);
                        return true;
                    });
                break;
            case Way.Picture:
                using (var picture = SKBitmap.Decode(file) ?? throw new InvalidOperationException($"{Path.GetFileName(file)} can't be read as a picture."))
                    OnePage(picture, file, printer, output, stop);
                break;
            case Way.Text:
                string[] lines = ReadText(File.ReadAllBytes(file)).ReplaceLineEndings("\n").Split('\n');
                OnPaper(file, printer, output, stop, (paper, page) => paper.Write(lines));
                break;
            default: WithOwnProgram(file, printer); break;
        }
    }

    static void WithOwnProgram(string file, string printer)
    {
        const int noProgram = 1155;
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(file)
            {
                UseShellExecute = true, Verb = "printto", Arguments = $"\"{printer}\"", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetDirectoryName(file) ?? ""
            });
        }
        catch (Win32Exception e) when (e.NativeErrorCode == noProgram)
        {
            throw new InvalidOperationException($"No program on this computer can print {Path.GetExtension(file)} files to a chosen printer. Save the file as a PDF and print that.", e);
        }
    }

    /// <summary>Files without a mark of their encoding are UTF-8 today, and were in the Windows letters of Western Europe before.</summary>
    internal static string ReadText(byte[] all)
    {
        try
        {
            using var reader = new StreamReader(new MemoryStream(all), new UTF8Encoding(false, true), true);
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException) { return CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(all); }
    }

    /// <summary>Where a page or picture goes on the paper, in dots, in the middle and as big as fits. A page with a size of its own is not made bigger than that.</summary>
    internal static (int X, int Y, int Width, int Height) Fit(double width, double height, double paperWidth, double paperHeight, double most = double.PositiveInfinity)
    {
        double scale = Math.Min(most, Math.Min(paperWidth / width, paperHeight / height));
        int w = Math.Max(1, (int)Math.Round(width * scale)), h = Math.Max(1, (int)Math.Round(height * scale));
        return ((int)(paperWidth - w) / 2, (int)(paperHeight - h) / 2, w, h);
    }

    /// <summary>Starts a document and draws pages until there are no more.</summary>
    static void OnPaper(string file, string printer, string? output, CancellationToken stop, Func<Paper, int, bool> draw)
    {
        const int cancelled = 1223;
        nint dc = CreateDC("WINSPOOL", printer, 0, 0);
        if (dc == 0) throw new InvalidOperationException($"The printer {printer} can't be used now.");
        try
        {
            fixed (char* name = Path.GetFileName(file), to = output)
                if (StartDoc(dc, new Document { Size = sizeof(Document), Name = name, Output = to }) <= 0)
                {
                    int error = Marshal.GetLastPInvokeError();
                    throw new InvalidOperationException(error == cancelled ? "The printing was cancelled." : $"The printer {printer} did not start printing: {new Win32Exception(error).Message}");
                }
            try
            {
                using var paper = new Paper(dc);
                for (int page = 0; ; page++)
                {
                    stop.ThrowIfCancellationRequested();
                    if (!draw(paper, page)) break;
                    paper.End();
                }
                Check(EndDoc(dc));
            }
            catch
            {
                AbortDoc(dc);
                throw;
            }
        }
        finally { DeleteDC(dc); }
    }

    static void Check(int result)
    {
        if (result <= 0) throw new InvalidOperationException($"The printer stopped: {new Win32Exception(Marshal.GetLastPInvokeError()).Message}");
    }

    /// <summary>The page that is being printed. It starts when something is drawn on it.</summary>
    sealed class Paper(nint dc) : IDisposable
    {
        readonly int _width = GetDeviceCaps(dc, 8), _height = GetDeviceCaps(dc, 10), _dotsY = GetDeviceCaps(dc, 90);
        public int DotsX { get; } = GetDeviceCaps(dc, 88);
        nint _font;
        int _line, _at;

        public void End() => Check(EndPage(dc));

        /// <param name="inches">The size that it should have. Null fills the paper.</param>
        public void Draw(SKBitmap picture, SKSize? inches)
        {
            // Everything is counted in inches, because some printers have more dots in one direction.
            double width = _width / (double)DotsX, height = _height / (double)_dotsY;
            var size = inches ?? new SKSize(picture.Width, picture.Height);
            // A wide page goes sideways on a tall paper, and the other way round.
            bool turned = size.Width > size.Height != width > height && size.Width != size.Height;
            if (turned) size = new(size.Height, size.Width);
            const int fine = 10_000;
            var (x, y, w, h) = Fit(size.Width, size.Height, width * fine, height * fine, inches == null ? double.PositiveInfinity : fine);
            var place = SKRectI.Create((int)((long)x * DotsX / fine), (int)((long)y * _dotsY / fine), Math.Max(1, (int)((long)w * DotsX / fine)), Math.Max(1, (int)((long)h * _dotsY / fine)));

            int most = Math.Max(1, Math.Max(w, h) * MostDots / fine), longest = Math.Max(picture.Width, picture.Height);
            float scale = Math.Min(1, most / (float)longest);
            int across = Math.Max(1, (int)((turned ? picture.Height : picture.Width) * scale)), down = Math.Max(1, (int)((turned ? picture.Width : picture.Height) * scale));
            using var ready = new SKBitmap(new SKImageInfo(across, down, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using (var canvas = new SKCanvas(ready))
            using (var image = SKImage.FromBitmap(picture))
            using (var smooth = new SKPaint { FilterQuality = SKFilterQuality.High })
            {
                canvas.Clear(SKColors.White);
                // Upside down, because every printer driver takes the bottom row first.
                canvas.Scale(1, -1, 0, down / 2f);
                if (turned)
                {
                    canvas.Translate(across, 0);
                    canvas.RotateDegrees(90);
                }
                canvas.DrawImage(image, new SKRect(0, 0, turned ? down : across, turned ? across : down), smooth);
            }
            var info = new BitmapHeader { Size = (uint)sizeof(BitmapHeader), Width = across, Height = down, Planes = 1, Bits = 32 };
            Check(StartPage(dc));
            const int halftone = 4;
            const uint copy = 0x00CC0020;
            SetStretchBltMode(dc, halftone);
            Check(StretchDIBits(dc, place.Left, place.Top, place.Width, place.Height, 0, 0, across, down, (byte*)ready.GetPixels(), in info, 0, copy));
        }

        /// <summary>Fills a page with the lines that come next. False when all are written.</summary>
        public bool Write(string[] lines)
        {
            if (_line >= lines.Length) return false;
            int left = DotsX / 2, top = _dotsY / 2, wide = Math.Max(1, _width - 2 * left), high = _dotsY * 10 / 72, step = high * 5 / 4;
            Check(StartPage(dc));
            const uint anyLetters = 1;
            if (_font == 0) _font = CreateFont(-high, 0, 0, 0, 400, 0, 0, 0, anyLetters, 0, 0, 0, 0, "Consolas");
            nint old = SelectObject(dc, _font);
            for (int y = top; _line < lines.Length && (y == top || y + step <= _height - top); y += step)
            {
                string line = lines[_line].Replace("\t", "    ").Replace("\f", "");
                int length = Math.Min(line.Length - _at, 4000), fits = length;
                fixed (char* p = line)
                {
                    if (length > 0 && !GetTextExtentExPoint(dc, p + _at, length, wide, out fits, null, out _)) throw new InvalidOperationException("The text could not be measured for the printer.");
                    fits = Break(line.AsSpan(_at, length), fits);
                    if (fits > 0 && !TextOut(dc, left, y, p + _at, fits)) Check(0);
                }
                _at += fits;
                if (_at < line.Length) continue;
                (_line, _at) = (_line + 1, 0);
            }
            SelectObject(dc, old);
            return true;
        }

        public void Dispose() { if (_font != 0) DeleteObject(_font); }
    }

    /// <summary>How many letters of the text go on a line that has room for some of them. Words stay whole when they can.</summary>
    internal static int Break(ReadOnlySpan<char> text, int fits)
    {
        if (fits >= text.Length) return text.Length;
        int space = text[..Math.Min(text.Length, fits + 1)].LastIndexOf(' ');
        if (space > 0 && !text[..space].IsWhiteSpace()) return space + 1;
        // The two halves of one letter, such as an emoji, stay together.
        if (fits > 1 && char.IsHighSurrogate(text[fits - 1])) fits--;
        return Math.Max(1, fits);
    }
}
