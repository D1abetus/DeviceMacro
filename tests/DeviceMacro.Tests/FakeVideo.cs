using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using DeviceMacro.App;
using DeviceMacro.App.Images;
using DeviceMacro.App.Videos;
using NAudio.Wave;
using SkiaSharp;

namespace DeviceMacro.Tests;

/// <summary>Reads and makes videos with an ffmpeg that the computer has, so that the tests of VideoMacro run also where Windows is not. In Windows its own parts are used, as in the app.</summary>
static class FakeVideo
{
    static readonly bool Has = OperatingSystem.IsWindows() || (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Any(p => File.Exists(Path.Combine(p, "ffmpeg")));

    /// <summary>False when this computer has nothing that reads videos.</summary>
    public static bool Ready()
    {
        if (!Has) return false;
        if (OperatingSystem.IsWindows()) return true;
        VideoIo.OtherReader = (file, most) => new Reader(file, most);
        VideoIo.OtherWriter = (file, format) => new Writer(file, format);
        SoundFiles.OtherReader = file => Path.GetExtension(file).ToLowerInvariant() is ".wav" ? null : Sound(file);
        return true;
    }

    static Process Start(string tool, string arguments, bool output = true) => Process.Start(new ProcessStartInfo(tool, arguments) { RedirectStandardOutput = output, RedirectStandardError = true, UseShellExecute = false })!;
    static byte[] Run(string tool, string arguments)
    {
        using var p = Start(tool, arguments);
        var wrong = p.StandardError.ReadToEndAsync();
        var all = new MemoryStream();
        p.StandardOutput.BaseStream.CopyTo(all);
        p.WaitForExit();
        return p.ExitCode == 0 ? all.ToArray() : throw new InvalidOperationException(wrong.Result);
    }
    static string Text(string tool, string arguments) => System.Text.Encoding.UTF8.GetString(Run(tool, arguments));

    static WaveStream Sound(string file)
    {
        byte[] all = Run("ffmpeg", $"-v error -i \"{file}\" -vn -ac 2 -ar 48000 -f s16le -");
        if (all.Length == 0) throw new InvalidDataException("No sound");
        return new RawSourceWaveStream(new MemoryStream(all), new WaveFormat(48000, 16, 2));
    }

    sealed class Reader : IVideoReader
    {
        readonly string _file;
        readonly int _wide, _high;
        Process? _run;
        long _at;
        public VideoInfo Info { get; }

        public Reader(string file, int most)
        {
            _file = file;
            string[] of = Text("ffprobe", $"-v error -select_streams v:0 -show_entries stream=width,height,r_frame_rate:stream_side_data=rotation:format=duration -of default=nw=1 \"{file}\"").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            string Get(string name) => of.First(l => l.StartsWith(name + "="))[(name.Length + 1)..];
            if (!of.Any(l => l.StartsWith("width"))) throw new InvalidOperationException("There is no video in the file.");
            var (w, h) = (int.Parse(Get("width")), int.Parse(Get("height")));
            if (of.Any(l => l is "rotation=90" or "rotation=-90")) (w, h) = (h, w);
            string[] rate = Get("r_frame_rate").Split('/');
            Info = new(w, h, double.Parse(rate[0], CultureInfo.InvariantCulture) / double.Parse(rate[1], CultureInfo.InvariantCulture), (long)(double.Parse(Get("duration"), CultureInfo.InvariantCulture) * VideoDoc.Second), Text("ffprobe", $"-v error -select_streams a -show_entries stream=index -of csv=p=0 \"{file}\"").Trim().Length > 0);
            (_wide, _high) = VideoIo.Fit(w, h, most);
        }

        public void Seek(long time)
        {
            End();
            _at = Math.Max(0, (long)Math.Floor(time * Info.Fps / VideoDoc.Second + 1e-6));
            _run = Start("ffmpeg", string.Create(CultureInfo.InvariantCulture, $"-v error -threads 1 -i \"{_file}\" -vf \"select=gte(n\\,{_at}),scale={_wide}:{_high}\" -vsync 0 -f rawvideo -pix_fmt bgra -"));
            _run.ErrorDataReceived += (_, _) => { };
            _run.BeginErrorReadLine();
        }

        public bool Read(ref SKBitmap? into, out long time)
        {
            if (_run == null) Seek(0);
            time = (long)(_at++ * VideoDoc.Second / Info.Fps);
            var row = new byte[_wide * _high * 4];
            if (_run!.StandardOutput.BaseStream.ReadAtLeast(row, row.Length, false) < row.Length) return false;
            if (into == null || into.Width != _wide || into.Height != _high) into = Pixel.New(_wide, _high);
            Marshal.Copy(row, 0, into.GetPixels(), row.Length);
            into.NotifyPixelsChanged();
            return true;
        }

        void End()
        {
            if (_run is not { } p) return;
            try { p.Kill(); } catch (InvalidOperationException) { }
            p.Dispose();
            _run = null;
        }
        public void Dispose() => End();
    }

    sealed class Writer(string file, VideoFormat format) : IVideoWriter
    {
        readonly string _folder = Directory.CreateTempSubdirectory("video").FullName;
        FileStream? _pictures, _sound;

        public void Picture(SKBitmap frame, long time, long length) => (_pictures ??= File.Create(Path.Combine(_folder, "v"))).Write(frame.GetPixelSpan());
        public void Sound(ReadOnlySpan<short> samples, long time) => (_sound ??= File.Create(Path.Combine(_folder, "a"))).Write(MemoryMarshal.AsBytes(samples));

        public void Finish()
        {
            _pictures!.Dispose();
            _sound?.Dispose();
            string sound = _sound == null ? "" : $"-f s16le -ar 48000 -ac 2 -i \"{_sound.Name}\" -c:a aac -b:a {format.SoundBitRate} ";
            Run("ffmpeg", $"-v error -y -f rawvideo -pix_fmt bgra -s {format.Width}x{format.Height} -r {format.Fps} -i \"{_pictures.Name}\" {sound}-c:v libx264 -preset ultrafast -pix_fmt yuv420p -vf scale=out_color_matrix=bt709 -colorspace bt709 -color_primaries bt709 -color_trc bt709 -b:v {format.BitRate} \"{file}\"");
        }

        public void Dispose()
        {
            _pictures?.Dispose();
            _sound?.Dispose();
            Directory.Delete(_folder, true);
        }
    }

    /// <summary>A video whose color changes each second, with a tone. Made with the same parts that make finished videos.</summary>
    /// <param name="draw">Draws something else on each picture.</param>
    public static string Make(string file, int width, int height, SKColor[] seconds, int fps = 30, bool sound = true, Action<SKCanvas, double>? draw = null)
    {
        using var w = VideoIo.Create(file, new(width, height, fps, 2_000_000, sound));
        using var b = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var c = new SKCanvas(b);
        for (int i = 0; i < seconds.Length * fps; i++)
        {
            if (sound && i % fps == 0)
            {
                var tone = new short[VideoIo.SoundRate * 2];
                for (int k = 0; k < tone.Length; k++) tone[k] = (short)(8000 * Math.Sin((k / 2) * 440 * Math.Tau / VideoIo.SoundRate));
                w.Sound(tone, i / fps * VideoDoc.Second);
            }
            c.Clear(seconds[i / fps]);
            draw?.Invoke(c, (double)i / fps);
            c.Flush();
            long at = i * VideoDoc.Second / fps;
            w.Picture(b, at, (i + 1) * VideoDoc.Second / fps - at);
        }
        w.Finish();
        return file;
    }
}
