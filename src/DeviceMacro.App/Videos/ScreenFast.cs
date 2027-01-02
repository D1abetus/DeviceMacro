using System.Diagnostics;
using System.Runtime.InteropServices;
using DeviceMacro.Core;

namespace DeviceMacro.App.Videos;

/// <summary>
/// Reads one screen from the graphics card, which is faster than copying it and sees games that fill the screen.
/// It can't always be used, such as when the screen is turned or belongs to another graphics card. Then <see cref="ScreenCopy"/> copies.
/// </summary>
sealed unsafe partial class ScreenFast : IDisposable
{
    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(in Guid what, out nint factory);
    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(nint adapter, int kind, nint software, uint flags, nint levels, uint count, uint version, out nint device, out int level, out nint context);

    [StructLayout(LayoutKind.Sequential)]
    struct OutputInfo { public fixed char Name[32]; public int Left, Top, Right, Bottom, Attached, Turned; public nint Monitor; }
    [StructLayout(LayoutKind.Sequential)]
    struct FrameInfo { public long Presented, Mouse; public uint Frames; public int Joined, Masked, X, Y, Visible; public uint Dirty, Shape; }
    [StructLayout(LayoutKind.Sequential)]
    struct TextureInfo { public uint Width, Height, Mips, Slices, Format, Samples, Quality, Usage, Bind, Access, Misc; }
    [StructLayout(LayoutKind.Sequential)]
    struct Mapped { public byte* Data; public uint Row, Depth; }

    static readonly Guid Factory = new("770aae78-f26f-4dba-a829-253c83d1b387"), Output1 = new("00cddea8-939b-4b83-a340-a685226666cc"), Texture = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    const int Nothing = unchecked((int)0x887A0027);
    /// <summary>After a fault, such as a changed screen mode or a locked computer, it is tried again after this many milliseconds.</summary>
    const int Rest = 2000;

    nint _device, _context, _copies, _still;
    Area _screen;
    bool _has;
    long _wait;

    /// <summary>The screen was read from the graphics card the last time.</summary>
    public bool Works { get; private set; }

    static void** Table(nint o) => *(void***)o;
    static void Free(ref nint o)
    {
        if (o != 0) Marshal.Release(o);
        o = 0;
    }
    static void Check(int result) { if (result < 0) throw new COMException("The graphics card did not give the screen.", result); }

    /// <summary>False when the screen must be copied in another way.</summary>
    public bool Read(Area a, byte* to, int row)
    {
        if (Environment.TickCount64 < _wait) return Works = false;
        try
        {
            if (_copies == 0 || a.Within(_screen) != a)
            {
                Drop();
                Open(a);
            }
            return Works = Look(a, to, row);
        }
        catch (Exception e) when (e is COMException or DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            Drop();
            _wait = Environment.TickCount64 + Rest;
            return Works = false;
        }
    }

    void Open(Area a)
    {
        nint factory = 0, adapter = 0, output = 0, newer = 0;
        Check(CreateDXGIFactory1(in Factory, out factory));
        try
        {
            for (uint i = 0; ((delegate* unmanaged<nint, uint, out nint, int>)Table(factory)[12])(factory, i, out adapter) >= 0; i++, Free(ref adapter))
                for (uint k = 0; ((delegate* unmanaged<nint, uint, out nint, int>)Table(adapter)[7])(adapter, k, out output) >= 0; k++, Free(ref output))
                {
                    Check(((delegate* unmanaged<nint, out OutputInfo, int>)Table(output)[7])(output, out var info));
                    var screen = new Area(info.Left, info.Top, info.Right - info.Left, info.Bottom - info.Top);
                    if (info.Attached == 0 || a.Within(screen) != a) continue;
                    // A turned screen comes as it was before it was turned.
                    if (info.Turned > 1) throw new InvalidOperationException("The screen is turned.");
                    const uint colors = 0x20, version = 7;
                    Check(D3D11CreateDevice(adapter, 0, 0, colors, 0, 0, version, out _device, out _, out _context));
                    Check(Marshal.QueryInterface(output, in Output1, out newer));
                    Check(((delegate* unmanaged<nint, nint, out nint, int>)Table(newer)[22])(newer, _device, out _copies));
                    (_screen, _has) = (screen, false);
                    return;
                }
            throw new InvalidOperationException("The area is on many screens.");
        }
        finally
        {
            Free(ref newer);
            Free(ref output);
            Free(ref adapter);
            Free(ref factory);
        }
    }

    bool Look(Area a, byte* to, int row)
    {
        // It gives a picture only when something has changed. Until the first change the screen is copied in the other way.
        int result = ((delegate* unmanaged<nint, uint, out FrameInfo, out nint, int>)Table(_copies)[8])(_copies, 0, out var info, out nint shown);
        if (result != Nothing)
        {
            Check(result);
            nint texture = 0;
            try
            {
                // Without a time only the mouse moved, and the first picture can then be all black.
                if (info.Presented != 0)
                {
                    Check(Marshal.QueryInterface(shown, in Texture, out texture));
                    if (_still == 0) Make(texture);
                    ((delegate* unmanaged<nint, nint, nint, void>)Table(_context)[47])(_context, _still, texture);
                    _has = true;
                }
            }
            finally
            {
                Free(ref texture);
                Free(ref shown);
                ((delegate* unmanaged<nint, int>)Table(_copies)[14])(_copies);
            }
        }
        if (!_has) return false;
        const int read = 1;
        Check(((delegate* unmanaged<nint, nint, uint, int, uint, out Mapped, int>)Table(_context)[14])(_context, _still, 0, read, 0, out var m));
        for (int y = 0; y < a.Height; y++) Buffer.MemoryCopy(m.Data + (long)(a.Y - _screen.Y + y) * m.Row + (a.X - _screen.X) * 4L, to + (long)y * row, row, a.Width * 4L);
        ((delegate* unmanaged<nint, nint, uint, void>)Table(_context)[15])(_context, _still, 0);
        return true;
    }

    /// <summary>A copy that the processor can read.</summary>
    void Make(nint like)
    {
        const uint bgra = 87, staging = 3, reads = 0x20000;
        ((delegate* unmanaged<nint, out TextureInfo, void>)Table(like)[10])(like, out var t);
        if (t.Format != bgra || t.Width != _screen.Width || t.Height != _screen.Height) throw new InvalidOperationException("The screen has another form.");
        (t.Usage, t.Bind, t.Access, t.Misc, t.Mips, t.Slices) = (staging, 0, reads, 0, 1, 1);
        Check(((delegate* unmanaged<nint, in TextureInfo, nint, out nint, int>)Table(_device)[5])(_device, in t, 0, out _still));
    }

    void Drop()
    {
        Free(ref _still);
        Free(ref _copies);
        Free(ref _context);
        Free(ref _device);
        _has = false;
    }

    public void Dispose() => Drop();
}
