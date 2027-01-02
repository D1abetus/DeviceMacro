using System.Runtime.InteropServices;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App.Videos;

/// <summary>Copies parts of the screen again and again.</summary>
interface IScreenGrab : IDisposable
{
    /// <summary>The picture is used again for the next one. Null when the screen can't be read now, such as when it is locked.</summary>
    SKBitmap? Take(Area area, bool cursor);
}

/// <summary>The screens and windows that can be recorded.</summary>
interface IScreenEyes
{
    /// <summary>From left to right, in pixels.</summary>
    IReadOnlyList<Area> Screens();
    (int X, int Y)? Mouse();
    nint Front();
    IReadOnlyList<OpenWindow> Windows();
    /// <summary>Null when the window does not show, such as when it is minimized.</summary>
    Area? AreaOf(nint window);
    bool IsOpen(nint window);
    IScreenGrab Open();
}

sealed partial class WindowsScreenEyes : IScreenEyes
{
    [StructLayout(LayoutKind.Sequential)]
    struct Edges { public int Left, Top, Right, Bottom; }
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumDisplayMonitors(nint dc, nint clip, delegate* unmanaged<nint, nint, Edges*, nint, int> each, nint state);

    [UnmanagedCallersOnly]
    static unsafe int Collect(nint monitor, nint dc, Edges* e, nint state)
    {
        ((List<Area>)GCHandle.FromIntPtr(state).Target!).Add(new(e->Left, e->Top, e->Right - e->Left, e->Bottom - e->Top));
        return 1;
    }

    public unsafe IReadOnlyList<Area> Screens()
    {
        var all = new List<Area>();
        if (!OperatingSystem.IsWindows()) return all;
        var state = GCHandle.Alloc(all);
        try { EnumDisplayMonitors(0, 0, &Collect, GCHandle.ToIntPtr(state)); }
        finally { state.Free(); }
        return [.. all.OrderBy(a => a.X).ThenBy(a => a.Y)];
    }

    public (int X, int Y)? Mouse() => WindowsInput.MousePosition();
    public nint Front() => DeviceMacro.App.Windows.Front();
    public IReadOnlyList<OpenWindow> Windows() => DeviceMacro.App.Windows.List();
    public Area? AreaOf(nint window) => DeviceMacro.App.Windows.SeenOf(window);
    public bool IsOpen(nint window) => DeviceMacro.App.Windows.IsOpen(window);
    public IScreenGrab Open() => new ScreenCopy();
}

/// <summary>Copies the screen as Windows shows it, with what is on top of the windows too.</summary>
sealed unsafe partial class ScreenCopy : IScreenGrab
{
    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")]
    private static partial nint CreateDIBSection(nint dc, in BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint dc, nint what);
    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint how);
    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GdiFlush();
    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint what);
    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint dc);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorInfo(ref CursorInfo info);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetIconInfo(nint icon, out IconInfo info);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DrawIconEx(nint dc, int x, int y, nint icon, int width, int height, uint step, nint brush, uint how);

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfo { public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, ImageSize; public int PerMeterX, PerMeterY; public uint Used, Important, Colors; }
    [StructLayout(LayoutKind.Sequential)]
    struct CursorInfo { public uint Size, Flags; public nint Cursor; public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    struct IconInfo { public int IsIcon, X, Y; public nint Mask, Color; }

    nint _dc, _bitmap, _old;
    SKBitmap? _picture;
    internal ScreenFast Fast { get; } = new();
    (nint Cursor, int X, int Y) _tip;

    void Make(int width, int height)
    {
        Drop();
        _dc = CreateCompatibleDC(0);
        // A negative height puts the top row first.
        var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 };
        _bitmap = CreateDIBSection(_dc, in info, 0, out nint bits, 0, 0);
        if (_bitmap == 0) throw new InvalidOperationException("The screen could not be recorded: not enough memory.");
        _old = SelectObject(_dc, _bitmap);
        _picture = new();
        // Windows leaves the fourth byte empty, so it does not count.
        _picture.InstallPixels(new(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque), bits, width * 4);
    }

    public SKBitmap? Take(Area a, bool cursor)
    {
        const uint copy = 0x00CC0020;
        if (_picture == null || _picture.Width != a.Width || _picture.Height != a.Height) Make(a.Width, a.Height);
        // What was drawn last must be there before the picture is written over.
        GdiFlush();
        if (!Fast.Read(a, (byte*)_picture!.GetPixels(), _picture.RowBytes))
        {
            nint screen = GetDC(0);
            if (screen == 0) return null;
            try { if (!BitBlt(_dc, 0, 0, a.Width, a.Height, screen, a.X, a.Y, copy)) return null; }
            finally { ReleaseDC(0, screen); }
        }
        if (cursor) DrawCursor(a);
        GdiFlush();
        return _picture;
    }

    void DrawCursor(Area a)
    {
        const uint shows = 1, normal = 3;
        var now = new CursorInfo { Size = (uint)sizeof(CursorInfo) };
        if (!GetCursorInfo(ref now) || (now.Flags & shows) == 0 || now.Cursor == 0) return;
        if (_tip.Cursor != now.Cursor)
        {
            if (!GetIconInfo(now.Cursor, out var i)) return;
            if (i.Mask != 0) DeleteObject(i.Mask);
            if (i.Color != 0) DeleteObject(i.Color);
            _tip = (now.Cursor, i.X, i.Y);
        }
        DrawIconEx(_dc, now.X - _tip.X - a.X, now.Y - _tip.Y - a.Y, now.Cursor, 0, 0, 0, 0, normal);
    }

    void Drop()
    {
        _picture?.Dispose();
        _picture = null;
        if (_old != 0) SelectObject(_dc, _old);
        if (_bitmap != 0) DeleteObject(_bitmap);
        if (_dc != 0) DeleteDC(_dc);
        (_dc, _bitmap, _old) = (0, 0, 0);
    }

    public void Dispose()
    {
        Drop();
        Fast.Dispose();
    }
}
