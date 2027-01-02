using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using SkiaSharp;

namespace DeviceMacro.App.Videos;

/// <summary>The few functions of Media Foundation, the video part of Windows, that are needed here. They are called by their place in the table of each object, which also works in the finished program.</summary>
static unsafe partial class Mf
{
    public const uint FirstVideo = 0xFFFFFFFC, FirstAudio = 0xFFFFFFFD, AllStreams = 0xFFFFFFFE, WholeSource = 0xFFFFFFFF;

    public static readonly Guid
        AdvancedProcessing = new("0F81DA2C-B537-4672-A8B2-A681B17307A3"), Processing = new("FB394F3D-CCF1-42EE-BBB3-F9B845D5681D"), HardwareTransforms = new("A634A91C-822B-41B9-A494-4DE4643612B0"),
        Major = new("48EBA18E-F8C9-4687-BF11-0A74C9F96A8F"), Sub = new("F7E34C9A-42E8-4714-B74B-CB29D72C35E5"), FrameSize = new("1652C33D-D6B2-4012-B834-72030849A37D"), FrameRate = new("C459A2E8-3D2C-4E44-B132-FEE5156C7BB0"),
        PixelAspect = new("C6376A1E-8D0A-4027-BE45-6D9A0AD39BB6"), Interlace = new("E2724BB8-E676-4806-B4B2-A8D6EFB44CCD"), BitRate = new("20332624-FB0D-4D9E-BD0D-CBF6786C102E"), Stride = new("644B4E48-1E02-4516-B0EB-C01CA9D49AC6"),
        Rotation = new("C380465D-2271-428C-9B83-ECEA3B4A85C1"), Profile = new("AD76A80B-2D5C-4E0B-B375-64E520137036"), Matrix = new("3E23D450-2C75-4D25-A00E-B91670D12327"), Transfer = new("5FB0FCE9-BE5C-4935-A811-EC838F8EED93"),
        Primaries = new("DBFBE4D7-0740-4EE0-8192-850AB0E21935"), Range = new("C21B8EE5-B956-4071-8DAF-325EDF5CAB11"), Channels = new("37E48BF5-645E-4C5B-89DE-ADA9E29B696A"), Rate = new("5FAEEAE7-0290-4C31-9E8A-C534F68D9DBA"),
        BytesPerSecond = new("1AAB75C8-CFEF-451C-AB95-AC034B8E1731"), Bits = new("F2DEB57F-40FA-4764-AA33-ED4F2D1FF669"), BlockAlign = new("322DE230-9EEB-43BD-AB7A-FF412251541D"), Duration = new("6C990D33-BB8E-477A-8598-0D5D96FCD88A"),
        Buffer2D = new("7DC9D5F9-9ED9-44EC-9BBF-0600BB589FBB"),
        Video = Of("vids"), Audio = Of("auds"), H264 = Of("H264"), Nv12 = Of("NV12"), Rgb32 = Of(22), Aac = Of(0x1610), Pcm = Of(1);

    static Guid Of(uint code) => new(code, 0, 0x10, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71);
    static Guid Of(string code) => Of(BitConverter.ToUInt32(System.Text.Encoding.ASCII.GetBytes(code)));

    [LibraryImport("mfplat.dll")] private static partial int MFStartup(uint version, uint flags);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateAttributes(out nint made, uint size);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMediaType(out nint made);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateSample(out nint made);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMemoryBuffer(uint size, out nint made);
    [LibraryImport("mfreadwrite.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int MFCreateSourceReaderFromURL(string file, nint attributes, out nint made);
    [LibraryImport("mfreadwrite.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int MFCreateSinkWriterFromURL(string file, nint stream, nint attributes, out nint made);

    static readonly Lazy<bool> Started = new(() =>
    {
        Check(MFStartup(0x00020070, 0));
        return true;
    });

    public static void Start() => _ = Started.Value;

    public static void Check(int result)
    {
        if (result < 0) throw new InvalidOperationException(Says(result));
    }

    /// <summary>The faults that can be expected, in words.</summary>
    static string Says(int result) => (uint)result switch
    {
        0xC00D36C4 or 0xC00D5212 or 0xC00D36B4 or 0xC00D3E8C => "Windows can't read this kind of video. For HEVC, AV1 or VP9 videos, the Microsoft Store has free or cheap video extensions.",
        0xC00D36E5 or 0xC00D36D5 => "There is no picture in the file.",
        0xC00D4A44 => "Windows could not finish the video.",
        0x80070070 => "The disk is full.",
        0x80070005 => "Windows did not give access to the file.",
        0x80070020 => "Another program is using the file.",
        0x80070002 or 0x80070003 => "The file was not found.",
        0x8007000E => "There is not enough memory.",
        _ => $"Windows could not do this with the video: {Marshal.GetPInvokeErrorMessage(result)} (0x{result:X8})"
    };

    static void** Table(nint o) => *(void***)o;

    public static void Free(ref nint o)
    {
        if (o == 0) return;
        ((delegate* unmanaged<nint, uint>)Table(o)[2])(o);
        o = 0;
    }

    public static nint As(nint o, in Guid kind)
    {
        nint made = 0;
        fixed (Guid* g = &kind) return ((delegate* unmanaged<nint, Guid*, nint*, int>)Table(o)[0])(o, g, &made) < 0 ? 0 : made;
    }

    // Attributes, which media types and samples are too.
    public static nint Attributes() { Check(MFCreateAttributes(out nint a, 4)); return a; }
    public static nint Type() { Check(MFCreateMediaType(out nint t)); return t; }
    public static void Set(nint a, in Guid key, uint value) { fixed (Guid* k = &key) Check(((delegate* unmanaged<nint, Guid*, uint, int>)Table(a)[21])(a, k, value)); }
    public static void Set(nint a, in Guid key, uint high, uint low) { fixed (Guid* k = &key) Check(((delegate* unmanaged<nint, Guid*, ulong, int>)Table(a)[22])(a, k, (ulong)high << 32 | low)); }
    public static void Set(nint a, in Guid key, in Guid value) { fixed (Guid* k = &key, v = &value) Check(((delegate* unmanaged<nint, Guid*, Guid*, int>)Table(a)[24])(a, k, v)); }
    public static uint? Get(nint a, in Guid key) { uint v; fixed (Guid* k = &key) return ((delegate* unmanaged<nint, Guid*, uint*, int>)Table(a)[7])(a, k, &v) < 0 ? null : v; }
    public static (uint High, uint Low)? GetTwo(nint a, in Guid key) { ulong v; fixed (Guid* k = &key) return ((delegate* unmanaged<nint, Guid*, ulong*, int>)Table(a)[8])(a, k, &v) < 0 ? null : ((uint)(v >> 32), (uint)v); }

    // The reader.
    public static nint Reader(string file, nint attributes) { Check(MFCreateSourceReaderFromURL(file, attributes, out nint r)); return r; }
    public static int Select(nint r, uint stream, bool on) => ((delegate* unmanaged<nint, uint, int, int>)Table(r)[4])(r, stream, on ? 1 : 0);
    public static nint NativeType(nint r, uint stream) { nint t = 0; return ((delegate* unmanaged<nint, uint, uint, nint*, int>)Table(r)[5])(r, stream, 0, &t) < 0 ? 0 : t; }
    public static nint CurrentType(nint r, uint stream) { nint t = 0; Check(((delegate* unmanaged<nint, uint, nint*, int>)Table(r)[6])(r, stream, &t)); return t; }
    public static int UseType(nint r, uint stream, nint type) => ((delegate* unmanaged<nint, uint, uint*, nint, int>)Table(r)[7])(r, stream, null, type);

    /// <summary>A value of Windows that can be of many kinds.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct Variant { [FieldOffset(0)] public ushort Kind; [FieldOffset(8)] public long Value; }

    public static void Seek(nint r, long time)
    {
        var v = new Variant { Kind = 20, Value = time };
        var none = Guid.Empty;
        Check(((delegate* unmanaged<nint, Guid*, Variant*, int>)Table(r)[8])(r, &none, &v));
    }

    public static (uint Flags, long Time, nint Sample) ReadSample(nint r, uint stream)
    {
        uint actual, flags;
        long time;
        nint sample = 0;
        Check(((delegate* unmanaged<nint, uint, uint, uint*, uint*, long*, nint*, int>)Table(r)[9])(r, stream, 0, &actual, &flags, &time, &sample));
        return (flags, time, sample);
    }

    public static long Length(nint r)
    {
        Variant v;
        fixed (Guid* k = &Duration) return ((delegate* unmanaged<nint, uint, Guid*, Variant*, int>)Table(r)[12])(r, WholeSource, k, &v) < 0 ? 0 : v.Value;
    }

    // Samples and their memory.
    public static nint WholeBuffer(nint sample) { nint b = 0; Check(((delegate* unmanaged<nint, nint*, int>)Table(sample)[41])(sample, &b)); return b; }
    public static int FirstBuffer(nint sample, out nint buffer) { nint b = 0; int r = ((delegate* unmanaged<nint, uint, nint*, int>)Table(sample)[40])(sample, 0, &b); buffer = b; return r; }
    public static (nint Data, uint Length) Lock(nint buffer) { byte* p; uint most, now; Check(((delegate* unmanaged<nint, byte**, uint*, uint*, int>)Table(buffer)[3])(buffer, &p, &most, &now)); return ((nint)p, now); }
    public static void Unlock(nint buffer) => ((delegate* unmanaged<nint, int>)Table(buffer)[4])(buffer);
    /// <summary>The first row from the top, and the step to the next one, which is negative when the picture is upside down in memory.</summary>
    public static int Lock2D(nint buffer, out nint top, out int step) { byte* p; int s; int r = ((delegate* unmanaged<nint, byte**, int*, int>)Table(buffer)[3])(buffer, &p, &s); (top, step) = ((nint)p, s); return r; }

    public static nint Buffer(int size) { Check(MFCreateMemoryBuffer((uint)size, out nint b)); return b; }
    public static nint Sample(nint buffer, int size, long time, long length)
    {
        Check(((delegate* unmanaged<nint, uint, int>)Table(buffer)[6])(buffer, (uint)size));
        Check(MFCreateSample(out nint s));
        try
        {
            Check(((delegate* unmanaged<nint, nint, int>)Table(s)[42])(s, buffer));
            Check(((delegate* unmanaged<nint, long, int>)Table(s)[36])(s, time));
            Check(((delegate* unmanaged<nint, long, int>)Table(s)[38])(s, length));
        }
        catch { Free(ref s); throw; }
        return s;
    }

    // The writer.
    public static nint Writer(string file, nint attributes) { Check(MFCreateSinkWriterFromURL(file, 0, attributes, out nint w)); return w; }
    public static uint AddStream(nint w, nint type) { uint at; Check(((delegate* unmanaged<nint, nint, uint*, int>)Table(w)[3])(w, type, &at)); return at; }
    public static void Input(nint w, uint stream, nint type) => Check(((delegate* unmanaged<nint, uint, nint, nint, int>)Table(w)[4])(w, stream, type, 0));
    public static void Begin(nint w) => Check(((delegate* unmanaged<nint, int>)Table(w)[5])(w));
    public static void Write(nint w, uint stream, nint sample) => Check(((delegate* unmanaged<nint, uint, nint, int>)Table(w)[6])(w, stream, sample));
    public static void Finish(nint w) => Check(((delegate* unmanaged<nint, int>)Table(w)[11])(w));
}

[SupportedOSPlatform("windows")]
sealed unsafe class WindowsVideoReader : IVideoReader
{
    nint _reader;
    /// <summary>The picture as it comes from Windows, before it is turned upright.</summary>
    int _wide, _high, _turn;
    readonly int _most;

    public VideoInfo Info { get; }

    public WindowsVideoReader(string file, int most)
    {
        _most = most;
        Mf.Start();
        nint how = Mf.Attributes(), native = 0;
        try
        {
            // Changes the colors, the size and the lines of old cameras in one go.
            Mf.Set(how, Mf.AdvancedProcessing, 1);
            _reader = Mf.Reader(file, how);
            Mf.Check(Mf.Select(_reader, Mf.AllStreams, false));
            native = Mf.NativeType(_reader, Mf.FirstVideo);
            if (native == 0 || Mf.Select(_reader, Mf.FirstVideo, true) < 0 || Mf.GetTwo(native, Mf.FrameSize) is not var (w, h) || w == 0 || h == 0) throw new InvalidOperationException("There is no picture in the file.");
            // Phones save the picture as the camera was held, and tell beside it how to turn it.
            _turn = (int)(Mf.Get(native, Mf.Rotation) ?? 0) % 360;
            double pixel = Mf.GetTwo(native, Mf.PixelAspect) is var (x, y) && x > 0 && y > 0 ? (double)x / y : 1;
            (int width, int height) = ((int)Math.Round(w * pixel), (int)h);
            double fps = Mf.GetTwo(native, Mf.FrameRate) is var (n, d) && d > 0 ? (double)n / d : 30;
            nint sound = Mf.NativeType(_reader, Mf.FirstAudio);
            bool heard = sound != 0;
            Mf.Free(ref sound);
            Info = _turn is 90 or 270 ? new(height, width, fps, Mf.Length(_reader), heard) : new(width, height, fps, Mf.Length(_reader), heard);
            // Windows turns the picture upright by itself when it is asked for in the upright size.
            if (Choose(VideoIo.Fit(Info.Width, Info.Height, _most))) _turn = 0;
        }
        catch
        {
            Mf.Free(ref _reader);
            throw;
        }
        finally
        {
            Mf.Free(ref native);
            Mf.Free(ref how);
        }
    }

    /// <summary>False when Windows gives the picture only as it is in the file.</summary>
    bool Choose((int Width, int Height)? size)
    {
        nint type = Mf.Type();
        try
        {
            Mf.Set(type, Mf.Major, Mf.Video);
            Mf.Set(type, Mf.Sub, Mf.Rgb32);
            if (size is var (w, h))
            {
                Mf.Set(type, Mf.FrameSize, (uint)w, (uint)h);
                Mf.Set(type, Mf.PixelAspect, 1, 1);
            }
            int result = Mf.UseType(_reader, Mf.FirstVideo, type);
            // Some decoders don't let the size be changed. Then it comes as it is.
            if (result < 0 && size != null)
            {
                Choose(null);
                return false;
            }
            Mf.Check(result);
        }
        finally { Mf.Free(ref type); }
        Look();
        return size != null;
    }

    /// <summary>The size that Windows really gives.</summary>
    void Look()
    {
        nint type = Mf.CurrentType(_reader, Mf.FirstVideo);
        if (Mf.GetTwo(type, Mf.FrameSize) is var (w, h)) (_wide, _high) = ((int)w, (int)h);
        Mf.Free(ref type);
    }

    public void Seek(long time) => Mf.Seek(_reader, Math.Max(0, time));

    public bool Read(ref SKBitmap? into, out long time)
    {
        const uint failed = 1, over = 2, changed = 0x20;
        while (true)
        {
            (uint flags, time, nint sample) = Mf.ReadSample(_reader, Mf.FirstVideo);
            if ((flags & failed) != 0) { Mf.Free(ref sample); throw new InvalidOperationException("Windows could not read the video to its end."); }
            if ((flags & changed) != 0) Look();
            if (sample != 0)
            {
                try { Copy(sample, ref into); }
                finally { Mf.Free(ref sample); }
                return true;
            }
            if ((flags & over) != 0) return false;
        }
    }

    void Copy(nint sample, ref SKBitmap? into)
    {
        bool side = _turn is 90 or 270;
        (int w, int h) = side ? (_high, _wide) : (_wide, _high);
        if (into == null || into.Width != w || into.Height != h)
        {
            into?.Dispose();
            into = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
        }
        nint buffer = 0, flat = 0;
        bool locked = false;
        try
        {
            Mf.Check(Mf.FirstBuffer(sample, out buffer));
            flat = Mf.As(buffer, Mf.Buffer2D);
            byte* top;
            int step;
            if (flat != 0 && Mf.Lock2D(flat, out nint first, out step) >= 0) top = (byte*)first;
            else
            {
                Mf.Free(ref flat);
                Mf.Free(ref buffer);
                buffer = Mf.WholeBuffer(sample);
                top = (byte*)Mf.Lock(buffer).Data;
                nint type = Mf.CurrentType(_reader, Mf.FirstVideo);
                step = (int)(Mf.Get(type, Mf.Stride) ?? (uint)(_wide * 4));
                Mf.Free(ref type);
                if (step < 0) top += (long)-step * (_high - 1);
            }
            locked = true;
            Upright(top, step, into);
        }
        finally
        {
            if (locked) Mf.Unlock(flat != 0 ? flat : buffer);
            Mf.Free(ref flat);
            Mf.Free(ref buffer);
        }
    }

    void Upright(byte* top, int step, SKBitmap to)
    {
        byte* p = (byte*)to.GetPixels();
        int row = to.RowBytes, wide = _wide, high = _high;
        if (_turn == 0)
        {
            for (int y = 0; y < high; y++) Buffer.MemoryCopy(top + (long)y * step, p + (long)y * row, row, wide * 4);
            return;
        }
        int turn = _turn;
        for (int y = 0; y < high; y++)
        {
            uint* from = (uint*)(top + (long)y * step);
            for (int x = 0; x < wide; x++)
            {
                // The turn tells how far the picture goes clockwise to be upright.
                (int tx, int ty) = turn switch { 90 => (high - 1 - y, x), 180 => (wide - 1 - x, high - 1 - y), _ => (y, wide - 1 - x) };
                ((uint*)(p + (long)ty * row))[tx] = from[x];
            }
        }
    }

    public void Dispose() => Mf.Free(ref _reader);

    internal string Tell()
    {
        nint a = Mf.NativeType(_reader, Mf.FirstVideo), b = Mf.CurrentType(_reader, Mf.FirstVideo);
        string Of(nint t) => $"size {Mf.GetTwo(t, Mf.FrameSize)} turn {Mf.Get(t, Mf.Rotation)} matrix {Mf.Get(t, Mf.Matrix)} primaries {Mf.Get(t, Mf.Primaries)} transfer {Mf.Get(t, Mf.Transfer)} range {Mf.Get(t, Mf.Range)}";
        return $"native {Of(a)} | now {Of(b)}";
    }
}

[SupportedOSPlatform("windows")]
sealed unsafe class WindowsVideoWriter : IVideoWriter
{
    nint _writer;
    readonly uint _video, _audio;
    readonly VideoFormat _format;

    public WindowsVideoWriter(string file, VideoFormat f)
    {
        _format = f;
        Mf.Start();
        nint how = Mf.Attributes(), to = Mf.Type(), from = Mf.Type();
        try
        {
            if (f.Hardware) Mf.Set(how, Mf.HardwareTransforms, 1);
            _writer = Mf.Writer(file, how);
            Common(to, Mf.H264);
            Mf.Set(to, Mf.BitRate, (uint)f.BitRate);
            Mf.Set(to, Mf.Profile, 100);
            _video = Mf.AddStream(_writer, to);
            Common(from, Mf.Nv12);
            Mf.Input(_writer, _video, from);
            if (f.HasSound)
            {
                Mf.Free(ref to);
                Mf.Free(ref from);
                to = Heard(Mf.Aac, 24000);
                _audio = Mf.AddStream(_writer, to);
                from = Heard(Mf.Pcm, VideoIo.SoundRate * 4);
                Mf.Set(from, Mf.BlockAlign, 4);
                Mf.Input(_writer, _audio, from);
            }
            Mf.Begin(_writer);
        }
        catch
        {
            Mf.Free(ref _writer);
            throw;
        }
        finally
        {
            Mf.Free(ref to);
            Mf.Free(ref from);
            Mf.Free(ref how);
        }

        void Common(nint type, in Guid sub)
        {
            Mf.Set(type, Mf.Major, Mf.Video);
            Mf.Set(type, Mf.Sub, sub);
            Mf.Set(type, Mf.FrameSize, (uint)f.Width, (uint)f.Height);
            Mf.Set(type, Mf.FrameRate, (uint)f.Fps, 1);
            Mf.Set(type, Mf.PixelAspect, 1, 1);
            Mf.Set(type, Mf.Interlace, 2);
            bool hd = Yuv.IsHd(f.Height);
            Mf.Set(type, Mf.Matrix, hd ? 1u : 2);
            Mf.Set(type, Mf.Primaries, 2);
            Mf.Set(type, Mf.Transfer, 5);
            Mf.Set(type, Mf.Range, 2);
        }
        static nint Heard(in Guid sub, int bytes)
        {
            nint type = Mf.Type();
            Mf.Set(type, Mf.Major, Mf.Audio);
            Mf.Set(type, Mf.Sub, sub);
            Mf.Set(type, Mf.Channels, 2);
            Mf.Set(type, Mf.Rate, VideoIo.SoundRate);
            Mf.Set(type, Mf.Bits, 16);
            Mf.Set(type, Mf.BytesPerSecond, (uint)bytes);
            return type;
        }
    }

    void Send(uint stream, int size, long time, long length, Action<nint> fill)
    {
        nint buffer = Mf.Buffer(size), sample = 0;
        try
        {
            fill(Mf.Lock(buffer).Data);
            Mf.Unlock(buffer);
            sample = Mf.Sample(buffer, size, time, length);
            Mf.Write(_writer, stream, sample);
        }
        finally
        {
            Mf.Free(ref sample);
            Mf.Free(ref buffer);
        }
    }

    public void Picture(SKBitmap frame, long time, long length) => Send(_video, _format.Width * _format.Height * 3 / 2, time, length, to => Yuv.ToNv12(frame, (byte*)to));

    public void Sound(ReadOnlySpan<short> samples, long time)
    {
        if (samples.Length == 0) return;
        var all = samples.ToArray();
        Send(_audio, all.Length * 2, time, all.Length / 2 * VideoDoc.Second / VideoIo.SoundRate, to => Marshal.Copy(all, 0, to, all.Length));
    }

    public void Finish() => Mf.Finish(_writer);
    public void Dispose() => Mf.Free(ref _writer);
}

/// <summary>The colors of videos: the light of each pixel, and a color for each four of them.</summary>
static unsafe class Yuv
{
    /// <summary>Players expect other numbers for the colors of small old videos.</summary>
    public static bool IsHd(int height) => height >= 720;

    public static void ToNv12(SKBitmap from, byte* to)
    {
        int w = from.Width, h = from.Height, row = from.RowBytes;
        byte* p = (byte*)from.GetPixels();
        bool hd = IsHd(h);
        // In parts of 65536.
        var (yr, yg, yb) = hd ? (11966, 40254, 4064) : (16829, 33039, 6416);
        var (ur, ug, ub) = hd ? (-6596, -22189, 28784) : (-9714, -19070, 28784);
        var (vr, vg, vb) = hd ? (28784, -26145, -2639) : (28784, -24103, -4681);
        Parallel.For(0, h / 2, half =>
        {
            byte* c = to + (long)w * h + (long)half * w;
            for (int k = 0; k < 2; k++)
            {
                byte* s = p + (long)(half * 2 + k) * row, y = to + (long)(half * 2 + k) * w;
                for (int x = 0; x < w; x++, s += 4) y[x] = (byte)((s[2] * yr + s[1] * yg + s[0] * yb + (16 << 16) + 32768) >> 16);
            }
            byte* a = p + (long)half * 2 * row, b = a + row;
            for (int x = 0; x < w; x += 2, a += 8, b += 8, c += 2)
            {
                int blue = a[0] + a[4] + b[0] + b[4], green = a[1] + a[5] + b[1] + b[5], red = a[2] + a[6] + b[2] + b[6];
                c[0] = (byte)((red * ur + green * ug + blue * ub + (512 << 16) + (2 << 16)) >> 18);
                c[1] = (byte)((red * vr + green * vg + blue * vb + (512 << 16) + (2 << 16)) >> 18);
            }
        });
    }
}
