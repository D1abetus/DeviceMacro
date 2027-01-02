using SkiaSharp;

namespace DeviceMacro.App.Videos;

/// <param name="Length">In units of 100 ns.</param>
public sealed record VideoInfo(int Width, int Height, double Fps, long Length, bool HasSound);

/// <summary>Reads the pictures of a video one after another.</summary>
public interface IVideoReader : IDisposable
{
    /// <summary>The size is that of the file, upright and with square pixels.</summary>
    VideoInfo Info { get; }
    /// <summary>The next picture is the one at this time or a little before it.</summary>
    void Seek(long time);
    /// <summary>False at the end.</summary>
    /// <param name="into">Is used again when it has the right size.</param>
    bool Read(ref SKBitmap? into, out long time);
}

/// <summary>Makes a video file.</summary>
public interface IVideoWriter : IDisposable
{
    void Picture(SKBitmap frame, long time, long length);
    /// <summary>Two channels, 48000 samples in a second.</summary>
    void Sound(ReadOnlySpan<short> samples, long time);
    /// <summary>Without this the file is not whole.</summary>
    void Finish();
}

/// <param name="Hardware">The graphics card packs the video.</param>
public sealed record VideoFormat(int Width, int Height, int Fps, int BitRate, bool HasSound, bool Hardware = false)
{
    /// <summary>Bits in a second. Windows takes 96000, 128000, 160000 and 192000.</summary>
    public int SoundBitRate { get; init; } = 192_000;
}

/// <summary>Opens and makes videos with the parts of Windows. Nothing is downloaded and nothing is sent anywhere.</summary>
public static class VideoIo
{
    public const int SoundRate = 48000;

    /// <summary>Takes the place of Windows on other systems, where only the tests run.</summary>
    internal static Func<string, int, IVideoReader>? OtherReader { get; set; }
    internal static Func<string, VideoFormat, IVideoWriter>? OtherWriter { get; set; }

    /// <param name="most">The longer side is at most this. The picture is never made bigger.</param>
    public static IVideoReader Open(string file, int most = int.MaxValue)
    {
        if (!File.Exists(file)) throw new FileNotFoundException($"{Path.GetFileName(file)} was not found.", file);
        if (OperatingSystem.IsWindows()) return new WindowsVideoReader(file, most);
        return OtherReader?.Invoke(file, most) ?? throw new PlatformNotSupportedException("Videos can be opened only in Windows.");
    }

    public static IVideoWriter Create(string file, VideoFormat format)
    {
        if (OperatingSystem.IsWindows()) return new WindowsVideoWriter(file, format);
        return OtherWriter?.Invoke(file, format) ?? throw new PlatformNotSupportedException("Videos can be made only in Windows.");
    }

    /// <summary>The size of the picture that fits in the limit.</summary>
    public static (int Width, int Height) Fit(int width, int height, int most)
    {
        double scale = Math.Min(1, (double)most / Math.Max(width, height));
        return (Math.Max(2, (int)Math.Round(width * scale / 2) * 2), Math.Max(2, (int)Math.Round(height * scale / 2) * 2));
    }
}
