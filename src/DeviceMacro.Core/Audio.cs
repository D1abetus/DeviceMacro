namespace DeviceMacro.Core;

/// <summary>What to listen to: a device, or one program's own sound when Program is set.</summary>
/// <param name="Device">Name of the device. Empty is the one Windows uses.</param>
/// <param name="Playing">What an output plays, instead of what a microphone hears.</param>
public sealed record AudioSource(string Device, bool Playing = false, string? Program = null, string? Title = null);

/// <summary>Sound as it comes in. The samples of two channels take turns.</summary>
public interface IAudioStream : IDisposable
{
    /// <summary>What is really listened to, in words.</summary>
    string Name { get; }
    /// <summary>Waits until the whole block is there. Throws when the device or program goes away.</summary>
    void Read(Span<float> block, CancellationToken stop);
}

public interface IAudioFinder
{
    IAudioStream Open(AudioSource source, int rate, int channels = 1);
}

/// <summary>A Fourier transform for one size, which must be a power of two.</summary>
sealed class Fft
{
    readonly int _n;
    readonly int[] _swap;
    readonly double[] _cos, _sin, _re, _im;

    public Fft(int n)
    {
        _n = n;
        _swap = new int[n];
        for (int i = 1; i < n; i++) _swap[i] = _swap[i >> 1] >> 1 | ((i & 1) != 0 ? n >> 1 : 0);
        _cos = [.. Enumerable.Range(0, n / 2).Select(i => Math.Cos(2 * Math.PI * i / n))];
        _sin = [.. Enumerable.Range(0, n / 2).Select(i => -Math.Sin(2 * Math.PI * i / n))];
        (_re, _im) = (new double[n], new double[n]);
    }

    /// <summary>The power of each frequency from 0 to n/2, of samples times a window.</summary>
    public void Power(ReadOnlySpan<float> samples, double[] window, Span<double> power)
    {
        for (int i = 0; i < _n; i++) (_re[_swap[i]], _im[i]) = (samples[i] * window[i], 0);
        Turn();
        for (int i = 0; i <= _n / 2; i++) power[i] = _re[i] * _re[i] + _im[i] * _im[i];
    }

    /// <summary>The samples back from the last <see cref="Power"/>, with each frequency from 0 to n/2 made louder or quieter.</summary>
    public void Filtered(double[] gain, Span<double> samples)
    {
        for (int i = 0; i < _n; i++)
        {
            double g = gain[Math.Min(i, _n - i)] / _n;
            (_re[i], _im[i]) = (_re[i] * g, -_im[i] * g);
        }
        for (int i = 0; i < _n; i++)
            if (_swap[i] is var j && j > i) (_re[i], _re[j], _im[i], _im[j]) = (_re[j], _re[i], _im[j], _im[i]);
        Turn();
        for (int i = 0; i < _n; i++) samples[i] = _re[i];
    }

    /// <summary>The samples back from the last <see cref="Power"/>, with every frequency starting at the same moment. What had a melody then has only one tone.</summary>
    public void Flat(Span<double> samples)
    {
        for (int i = 0; i < _n; i++) (_re[i], _im[i]) = (Math.Sqrt(_re[i] * _re[i] + _im[i] * _im[i]) / _n, 0);
        for (int i = 0; i < _n; i++)
            if (_swap[i] is var j && j > i) (_re[i], _re[j]) = (_re[j], _re[i]);
        Turn();
        // The moment is in the middle.
        for (int i = 0; i < _n; i++) samples[i] = _re[(i + _n / 2) % _n];
    }

    void Turn()
    {
        for (int half = 1; half < _n; half *= 2)
            for (int start = 0; start < _n; start += 2 * half)
                for (int k = 0, a = start, turn = 0; k < half; k++, a++, turn += _n / 2 / half)
                {
                    int b = a + half;
                    double re = _re[b] * _cos[turn] - _im[b] * _sin[turn], im = _re[b] * _sin[turn] + _im[b] * _cos[turn];
                    (_re[b], _im[b]) = (_re[a] - re, _im[a] - im);
                    _re[a] += re;
                    _im[a] += im;
                }
    }

    public static double[] Hann(int n) => [.. Enumerable.Range(0, n).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1)))];
}

/// <summary>Writes a WAV file while the sound comes in. The sizes in it are made right every two seconds, so that the file can be used also after a crash.</summary>
sealed class WavWriter : IDisposable
{
    readonly BinaryWriter _file;
    readonly int _rate, _channels;
    /// <summary>Of all channels together.</summary>
    public int Samples { get; private set; }
    public double Seconds => (double)Samples / _channels / _rate;

    public WavWriter(string path, int rate, int channels = 1)
    {
        (_file, _rate, _channels) = (new(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)), rate, channels);
        Wav.Header(_file, 0, rate, channels);
    }

    public void Add(ReadOnlySpan<float> samples)
    {
        Wav.Samples(_file, samples);
        Samples += samples.Length;
        if (Samples - _told < 2L * _rate * _channels) return;
        _told = Samples;
        Tell();
        _file.Seek(0, SeekOrigin.End);
        _file.Flush();
    }

    int _told;

    void Tell()
    {
        _file.Seek(0, SeekOrigin.Begin);
        Wav.Header(_file, Samples, _rate, _channels);
    }

    public void Dispose()
    {
        using (_file) Tell();
    }
}

/// <summary>WAV files with 16-bit samples, the only kind the app writes. They have one channel, except in ClipMacro.</summary>
public static class Wav
{
    public static void Write(string path, ReadOnlySpan<float> samples, int rate)
    {
        using var w = new BinaryWriter(File.Create(path));
        Header(w, samples.Length, rate);
        Samples(w, samples);
    }

    public static void Write(string path, SoundData sound)
    {
        using var w = new BinaryWriter(File.Create(path));
        int channels = sound.Channels.Length;
        Header(w, sound.Length * channels, sound.Rate, channels);
        var part = new float[4096 * channels];
        for (int at = 0; at < sound.Length; at += 4096)
        {
            int n = Math.Min(4096, sound.Length - at);
            for (int c = 0; c < channels; c++)
                for (int i = 0; i < n; i++) part[i * channels + c] = sound.Channels[c][at + i];
            Samples(w, part.AsSpan(0, n * channels));
        }
    }

    internal static void Header(BinaryWriter w, int samples, int rate, int channels = 1)
    {
        w.Write("RIFF"u8); w.Write(36 + samples * 2); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)channels); w.Write(rate); w.Write(rate * 2 * channels); w.Write((short)(2 * channels)); w.Write((short)16);
        w.Write("data"u8); w.Write(samples * 2);
    }

    internal static void Samples(BinaryWriter w, ReadOnlySpan<float> samples)
    {
        foreach (float s in samples) w.Write((short)(Math.Clamp(s, -1f, 1f) * 32767));
    }

    public static float[] Read(string path, int rate)
    {
        // Windows would otherwise refuse to delete a recording while its curve is being drawn.
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Read(f, rate);
    }

    public static float[] Read(Stream stream, int rate)
    {
        using var r = new BinaryReader(stream);
        try
        {
            if (!r.ReadBytes(4).AsSpan().SequenceEqual("RIFF"u8)) throw new InvalidDataException("This is not a WAV file.");
            r.ReadBytes(8);
            bool known = false;
            while (true)
            {
                var id = r.ReadBytes(4);
                int size = r.ReadInt32();
                if (id.AsSpan().SequenceEqual("fmt "u8))
                {
                    var (kind, channels, hz) = (r.ReadInt16(), r.ReadInt16(), r.ReadInt32());
                    r.ReadBytes(6);
                    known = kind == 1 && channels == 1 && hz == rate && r.ReadInt16() == 16;
                    r.ReadBytes(size - 16);
                }
                else if (id.AsSpan().SequenceEqual("data"u8))
                {
                    if (!known) throw new InvalidDataException("This WAV file is not in the format of the app.");
                    var bytes = r.ReadBytes(size);
                    var x = new float[bytes.Length / 2];
                    for (int i = 0; i < x.Length; i++) x[i] = BitConverter.ToInt16(bytes, i * 2) / 32768f;
                    return x;
                }
                else r.ReadBytes(size + (size & 1));
            }
        }
        catch (Exception e) when (e is EndOfStreamException or ArgumentOutOfRangeException) { throw new InvalidDataException("The WAV file is damaged.", e); }
    }
}
