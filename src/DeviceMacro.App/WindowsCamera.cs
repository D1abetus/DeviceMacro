using System.Runtime.InteropServices;
using DeviceMacro.Core;
using static DeviceMacro.App.Videos.Mf;

namespace DeviceMacro.App;

/// <summary>Takes one picture with a camera, with the video part of Windows. The camera is on only while that lasts.</summary>
static unsafe partial class WindowsCamera
{
    [LibraryImport("mf.dll")] private static partial int MFEnumDeviceSources(nint attributes, out nint* all, out uint count);
    [LibraryImport("mfreadwrite.dll")] private static partial int MFCreateSourceReaderFromMediaSource(nint source, nint attributes, out nint made);

    static readonly Guid SourceType = new("c60ac5fe-252a-478f-a0ef-bc8fa5f7cad3"), Cameras = new("8ac3587a-4ae7-42d8-99e0-0a6013eef90f"), Name = new("60d0e559-52f8-4fa2-bbce-acdb34a8ec01"),
        MediaSource = new("279a808d-aec7-40c8-9c6b-a6b492c78a66");

    /// <summary>A camera needs a moment to get used to the light.</summary>
    const int Settle = 1000, Longest = 10_000;

    static void** Table(nint o) => *(void***)o;

    static T With<T>(Func<List<(string Name, nint Camera)>, T> use)
    {
        Start();
        nint how = Attributes();
        List<(string, nint)> all = [];
        try
        {
            Set(how, SourceType, Cameras);
            Check(MFEnumDeviceSources(how, out nint* found, out uint count));
            for (uint i = 0; i < count; i++) all.Add((NameOf(found[i]), found[i]));
            Marshal.FreeCoTaskMem((nint)found);
            return use(all);
        }
        finally
        {
            foreach (var (_, c) in all) { nint camera = c; Free(ref camera); }
            Free(ref how);
        }
    }

    static string NameOf(nint camera)
    {
        char* text = null;
        uint length;
        fixed (Guid* key = &Name)
            if (((delegate* unmanaged<nint, Guid*, char**, uint*, int>)Table(camera)[13])(camera, key, &text, &length) < 0) return "Camera";
        string name = new(text);
        Marshal.FreeCoTaskMem((nint)text);
        return name;
    }

    public static List<string> Names() => With(all => all.Select(c => c.Name).ToList());

    public static Picture Take(string? wanted, CancellationToken stop) => With(all =>
    {
        string name = (wanted ?? "").Trim();
        if (all.Count == 0) throw new InvalidOperationException("There is no camera in this computer.");
        var (_, camera) = all.FirstOrDefault(c => c.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
        if (camera == 0) throw new InvalidOperationException($"The camera {name} is not connected.");
        nint source = 0, how = 0, reader = 0, type = 0;
        try
        {
            fixed (Guid* kind = &MediaSource) Allowed(((delegate* unmanaged<nint, Guid*, nint*, int>)Table(camera)[33])(camera, kind, &source));
            how = Attributes();
            Set(how, AdvancedProcessing, 1);
            Allowed(MFCreateSourceReaderFromMediaSource(source, how, out reader));
            Check(Select(reader, AllStreams, false));
            Check(Select(reader, FirstVideo, true));
            type = Type();
            Set(type, Major, Video);
            Set(type, Sub, Rgb32);
            Allowed(UseType(reader, FirstVideo, type));
            return Look(reader, stop);
        }
        finally
        {
            Free(ref type);
            Free(ref reader);
            Free(ref how);
            if (source != 0) ((delegate* unmanaged<nint, int>)Table(source)[12])(source);
            Free(ref source);
        }
    });

    static void Allowed(int result)
    {
        if ((uint)result == 0x80070005) throw new InvalidOperationException("Windows did not let DeviceMacro use the camera. Allow it for desktop apps in the settings of Windows, in Privacy & security > Camera.");
        if ((uint)result is 0xC00D3704 or 0xC00D3EA3 or 0xC00D3EA2 or 0x80070020) throw new InvalidOperationException("Another program is using the camera, or it was unplugged.");
        Check(result);
    }

    static Picture Look(nint reader, CancellationToken stop)
    {
        long begun = Environment.TickCount64, first = 0;
        while (Environment.TickCount64 - begun < Longest)
        {
            stop.ThrowIfCancellationRequested();
            const uint failed = 1, over = 2;
            var (flags, _, sample) = ReadSample(reader, FirstVideo);
            try
            {
                if ((flags & (failed | over)) != 0) throw new InvalidOperationException("The camera stopped before it gave a picture.");
                if (sample == 0) continue;
                if (first == 0) first = Environment.TickCount64;
                if (Environment.TickCount64 - first >= Settle) return Copy(reader, sample);
            }
            finally { Free(ref sample); }
        }
        throw new InvalidOperationException("The camera gave no picture in 10 seconds.");
    }

    static Picture Copy(nint reader, nint sample)
    {
        nint type = CurrentType(reader, FirstVideo), buffer = 0;
        try
        {
            if (GetTwo(type, FrameSize) is not var (w, h) || w == 0 || h == 0) throw new InvalidOperationException("The camera gave no picture.");
            int width = (int)w, height = (int)h, step = (int)(Get(type, Stride) ?? w * 4);
            buffer = WholeBuffer(sample);
            var (data, length) = Lock(buffer);
            try
            {
                if (length < (long)Math.Abs(step) * height) throw new InvalidOperationException("The camera gave only a part of a picture.");
                // The lowest line is first in memory when the step is negative.
                byte* top = (byte*)data + (step < 0 ? (long)-step * (height - 1) : 0);
                var pixels = new byte[width * height * 4];
                for (int y = 0; y < height; y++) new ReadOnlySpan<byte>(top + (long)y * step, width * 4).CopyTo(pixels.AsSpan(y * width * 4));
                for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
                return new(width, height, pixels);
            }
            finally { Unlock(buffer); }
        }
        finally
        {
            Free(ref buffer);
            Free(ref type);
        }
    }
}
