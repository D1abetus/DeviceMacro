using System.Runtime.InteropServices;
using SkiaSharp;
using static DeviceMacro.App.WindowsText;

namespace DeviceMacro.App;

/// <summary>Draws the pages of a PDF file with the reader that is a part of Windows. Its functions are called by their place in the interfaces of Windows.Data.Pdf, like in <see cref="WindowsText"/>.</summary>
sealed unsafe partial class WindowsPdf : IDisposable
{
    [LibraryImport("shcore.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CreateRandomAccessStreamOnFile(string path, uint mode, in Guid what, out nint stream);
    [LibraryImport("shcore.dll")]
    private static partial int CreateStreamOverRandomAccessStream(nint from, in Guid what, out nint stream);

    static readonly Guid Statics = new("433a0b5f-c007-4788-90f2-08143d922599"), RenderOptions = new("3c98056f-b7cf-4c29-9a04-52d90267f425"),
        OldStream = new("0000000c-0000-0000-c000-000000000046");

    internal static readonly Guid RandomAccess = new("905a0fe1-bc53-11df-8c49-001e4fc686da");

    readonly Things _things = new();
    readonly nint _document;
    public int Pages { get; }

    public WindowsPdf(string path, CancellationToken stop)
    {
        Ready();
        try
        {
            Try(CreateRandomAccessStreamOnFile(path, 0, in RandomAccess, out nint file));
            _things.Keep(file);
            nint readers = _things.Keep(Factory("Windows.Data.Pdf.PdfDocument", Statics)), work;
            Try(((delegate* unmanaged<nint, nint, nint*, int>)Function(readers, 8))(readers, file, &work));
            Finish(_things.Keep(work), _things, stop);
            _document = _things.Keep(Get(work, 8));
            Pages = (int)Number(_document, 7);
        }
        catch (Exception e)
        {
            _things.Dispose();
            if (e is OperationCanceledException) throw;
            throw new InvalidOperationException($"{Path.GetFileName(path)} could not be opened as a PDF file. It may be damaged, have a password or be open in another program.", e);
        }
    }

    /// <summary>A picture of a page, and the page's size in inches.</summary>
    /// <param name="scale">Gets the size of the page in inches and gives the pixels for each inch.</param>
    public (SKBitmap Picture, SKSize Inches) Page(int index, Func<SKSize, double> scale, CancellationToken stop)
    {
        using var things = new Things();
        nint page;
        Try(((delegate* unmanaged<nint, uint, nint*, int>)Function(_document, 6))(_document, (uint)index, &page));
        things.Keep(page);
        SKSize size;
        Try(((delegate* unmanaged<nint, SKSize*, int>)Function(page, 10))(page, &size));
        var inches = new SKSize(size.Width / 96, size.Height / 96);

        nint options = Make("Windows.Data.Pdf.PdfPageRenderOptions", in RenderOptions, things);
        double dots = scale(inches);
        Try(((delegate* unmanaged<nint, uint, int>)Function(options, 9))(options, (uint)Math.Max(1, Math.Round(inches.Width * dots))));
        Try(((delegate* unmanaged<nint, uint, int>)Function(options, 11))(options, (uint)Math.Max(1, Math.Round(inches.Height * dots))));
        nint into = Make("Windows.Storage.Streams.InMemoryRandomAccessStream", in RandomAccess, things), work;
        Try(((delegate* unmanaged<nint, nint, nint, nint*, int>)Function(page, 7))(page, into, options, &work));
        Finish(things.Keep(work), things, stop);
        return (SKBitmap.Decode(Bytes(into, things)) ?? throw new InvalidOperationException($"Page {index + 1} of the PDF file could not be drawn."), inches);
    }

    /// <summary>All that is in a stream of Windows.</summary>
    internal static byte[] Bytes(nint from, Things things)
    {
        ulong size;
        Try(((delegate* unmanaged<nint, ulong*, int>)Function(from, 6))(from, &size));
        Try(CreateStreamOverRandomAccessStream(from, in OldStream, out nint stream));
        things.Keep(stream);
        Try(((delegate* unmanaged<nint, long, uint, ulong*, int>)Function(stream, 5))(stream, 0, 0, null));
        var all = new byte[size];
        int done = 0;
        while (done < all.Length)
        {
            uint got;
            fixed (byte* p = &all[done]) Try(((delegate* unmanaged<nint, byte*, uint, uint*, int>)Function(stream, 3))(stream, p, (uint)(all.Length - done), &got));
            if (got == 0) break;
            done += (int)got;
        }
        return all;
    }

    public void Dispose() => _things.Dispose();
}
