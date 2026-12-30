using Microsoft.ML.OnnxRuntime;

namespace DeviceMacro.Core;

/// <summary>Takes the singing or speaking out of a song. What is left of the song is the background.</summary>
public interface IVocalSplitter
{
    /// <summary>The network is on this computer already. Otherwise the first use downloads it.</summary>
    bool Ready { get; }
    /// <summary>Only the vocals, as long as the sound and with the same channels and rate as it.</summary>
    /// <param name="sound">Has to have the rate <see cref="VocalSplitter.Rate"/>.</param>
    SoundData Vocals(SoundData sound, Action<string, double> progress, CancellationToken stop);
}

/// <summary>
/// The network UVR-MDX-NET-Voc_FT of Ultimate Vocal Remover. It sees the sound as a picture of frequencies over time and
/// gives back the same picture with only the vocals.
/// </summary>
/// <param name="folder">Where the network is kept.</param>
public sealed class VocalSplitter(HttpClient web, string folder) : IVocalSplitter
{
    public const int Rate = 44100;
    const string Name = "UVR-MDX-NET-Voc_FT.onnx";
    /// <summary>The size of the network's picture, and how the sound is made into it.</summary>
    internal const int Window = 7680, Hop = 1024, Times = 256, Tones = 3072, Piece = Hop * (Times - 1);
    /// <summary>The ends of a piece are not good, so the next piece starts earlier, and they change over slowly.</summary>
    const int Edge = Window / 2, Useful = Piece - 2 * Edge, Over = Rate / 2, Step = Useful - Over;
    /// <summary>The network gives the vocals a little too quiet.</summary>
    const float Louder = 1.021f;

    internal string Address { get; init; } = $"https://github.com/k2-fsa/sherpa-onnx/releases/download/source-separation-models/{Name}";
    internal string Sha256 { get; init; } = "e411182ce2c53541fefdcc99a8f46f2fe03978eb22038b9497c1d9d95a00fad4";

    string FilePath => Path.Combine(folder, Name);
    public bool Ready => File.Exists(FilePath);

    public SoundData Vocals(SoundData sound, Action<string, double> progress, CancellationToken stop)
    {
        if (sound.Rate != Rate) throw new ArgumentException("The sound has another rate.");
        if (!Ready) Download(progress, stop).GetAwaiter().GetResult();
        SpeechLibrary.NoStatistics();
        // Macros have to run meanwhile, so not every core.
        using var options = new SessionOptions { IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount / 2) };
        // About 1 GB less memory, and as fast.
        options.EnableCpuMemArena = false;
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        using var net = new InferenceSession(FilePath, options);
        using var run = new RunOptions();
        // Stops also in the middle of a piece.
        using var asked = stop.Register(() => run.Terminate = true);
        try
        {
            return Split(sound, picture =>
            {
                using var input = OrtValue.CreateTensorValueFromMemory(picture, [1, 4, Tones, Times]);
                using var output = net.Run(run, net.InputNames, [input], net.OutputNames);
                return output[0].GetTensorDataAsSpan<float>().ToArray();
            }, part => progress("Separating the vocals", part), stop);
        }
        catch (OnnxRuntimeException) when (stop.IsCancellationRequested) { throw new OperationCanceledException(stop); }
    }

    internal async Task Download(Action<string, double> progress, CancellationToken stop)
    {
        string half = FilePath + ".part";
        try
        {
            await ModelFile.Get(web, Address, Sha256, half, "vocal separation", part => progress("Downloading the network for this, 67 MB, only this once", part), stop);
            File.Move(half, FilePath, true);
        }
        finally { File.Delete(half); }
    }

    /// <param name="net">Gives the picture of the vocals for the picture of a piece.</param>
    internal static SoundData Split(SoundData sound, Func<float[], float[]> net, Action<double> progress, CancellationToken stop)
    {
        int n = sound.Length;
        float[] left = sound.Channels[0], right = sound.Channels[^1];
        var made = new float[2][];
        (made[0], made[1]) = (new float[n], new float[n]);
        var fft = new MixedFft(Window);
        var hann = new float[Window];
        for (int i = 0; i < Window; i++) hann[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Window));
        // What the windows of all moments add up to at each sample.
        var sum = new float[Piece + Window];
        for (int t = 0; t < Times; t++)
            for (int i = 0; i < Window; i++) sum[t * Hop + i] += hann[i] * hann[i];
        for (int at = 0; ; at += Step)
        {
            stop.ThrowIfCancellationRequested();
            progress((double)at / n);
            var picture = net(See(left, right, at - 2 * Edge, fft, hann));
            var (a, b) = Hear(picture, fft, hann, sum);
            bool last = at + Useful >= n;
            for (int i = 0; i < Useful && at + i < n; i++)
            {
                float part = Louder;
                if (at > 0 && i < Over) part *= (i + 0.5f) / Over;
                if (!last && i >= Step) part *= 1 - (i - Step + 0.5f) / Over;
                made[0][at + i] += a[2 * Edge + i] * part;
                made[1][at + i] += b[2 * Edge + i] * part;
            }
            if (last) break;
        }
        progress(1);
        if (sound.Channels.Length == 1)
        {
            for (int i = 0; i < n; i++) made[0][i] = (made[0][i] + made[1][i]) / 2;
            made = [made[0]];
        }
        return sound with { Channels = made };
    }

    /// <summary>Real and imaginary parts of the left channel, then of the right one: [4, tones, times]. Around the sound there is silence.</summary>
    static float[] See(float[] left, float[] right, int start, MixedFft fft, float[] hann)
    {
        var picture = new float[4 * Tones * Times];
        Parallel.For(0, Times, t =>
        {
            // Both channels at once, because a transform of real numbers leaves half of its room unused.
            double[] re = new double[Window], im = new double[Window];
            for (int i = 0; i < Window; i++)
                if (start + t * Hop + i is var at && at >= 0 && at < left.Length) (re[i], im[i]) = (left[at] * hann[i], right[at] * hann[i]);
            fft.Turn(ref re, ref im);
            for (int k = 0; k < Tones; k++)
            {
                int m = (Window - k) % Window, to = k * Times + t;
                picture[to] = (float)((re[k] + re[m]) / 2);
                picture[Tones * Times + to] = (float)((im[k] - im[m]) / 2);
                picture[2 * Tones * Times + to] = (float)((im[k] + im[m]) / 2);
                picture[3 * Tones * Times + to] = (float)((re[m] - re[k]) / 2);
            }
        });
        return picture;
    }

    /// <summary>The way back from <see cref="See"/>.</summary>
    static (float[] Left, float[] Right) Hear(float[] picture, MixedFft fft, float[] hann, float[] sum)
    {
        var frames = new (double[] Left, double[] Right)[Times];
        Parallel.For(0, Times, t =>
        {
            double[] re = new double[Window], im = new double[Window];
            for (int k = 0; k < Tones; k++)
            {
                int from = k * Times + t;
                double lr = picture[from], li = picture[Tones * Times + from], rr = picture[2 * Tones * Times + from], ri = picture[3 * Tones * Times + from];
                if (k == 0) (re[0], im[0]) = (lr, rr);
                else (re[k], im[k], re[Window - k], im[Window - k]) = (lr - ri, li + rr, lr + ri, rr - li);
            }
            // With the parts swapped, the same transform goes backwards.
            fft.Turn(ref im, ref re);
            frames[t] = (re, im);
        });
        float[] left = new float[sum.Length], right = new float[sum.Length];
        for (int t = 0; t < Times; t++)
            for (int i = 0; i < Window; i++)
            {
                left[t * Hop + i] += (float)(frames[t].Left[i] / Window) * hann[i];
                right[t * Hop + i] += (float)(frames[t].Right[i] / Window) * hann[i];
            }
        for (int i = 0; i < sum.Length; i++)
            if (sum[i] > 1e-6f) (left[i], right[i]) = (left[i] / sum[i], right[i] / sum[i]);
        return (left, right);
    }
}

/// <summary>A Fourier transform for sizes that are made of small factors, such as 7680.</summary>
sealed class MixedFft
{
    readonly int _n;
    readonly List<int> _factors = [];
    readonly double[] _cos, _sin;

    public MixedFft(int n)
    {
        _n = n;
        for (int p = 2; n > 1;)
            if (n % p == 0)
            {
                _factors.Add(p);
                n /= p;
            }
            else p++;
        _cos = [.. Enumerable.Range(0, _n).Select(i => Math.Cos(2 * Math.PI * i / _n))];
        _sin = [.. Enumerable.Range(0, _n).Select(i => -Math.Sin(2 * Math.PI * i / _n))];
    }

    /// <summary>The results come in the same variables, and what was in the arrays is lost. Can be used by many threads at once.</summary>
    public void Turn(ref double[] re, ref double[] im)
    {
        double[] toRe = new double[_n], toIm = new double[_n];
        int l = 1;
        foreach (int p in _factors)
        {
            int m = _n / (l * p), far = m * l;
            for (int j = 0; j < m; j++)
                for (int k = 0; k < l; k++)
                {
                    int from = k + j * l, to = k + j * l * p, turn = k * m;
                    if (p == 2)
                    {
                        double c = _cos[turn], s = _sin[turn], xr = re[from + far], xi = im[from + far], br = xr * c - xi * s, bi = xr * s + xi * c;
                        (toRe[to], toIm[to], toRe[to + l], toIm[to + l]) = (re[from] + br, im[from] + bi, re[from] - br, im[from] - bi);
                        continue;
                    }
                    for (int r = 0; r < p; r++)
                    {
                        double sumRe = 0, sumIm = 0;
                        for (int q = 0; q < p; q++)
                        {
                            int at = (int)((long)q * (turn + r * (_n / p)) % _n);
                            double xr = re[from + q * far], xi = im[from + q * far];
                            sumRe += xr * _cos[at] - xi * _sin[at];
                            sumIm += xr * _sin[at] + xi * _cos[at];
                        }
                        (toRe[to + r * l], toIm[to + r * l]) = (sumRe, sumIm);
                    }
                }
            (re, im, toRe, toIm) = (toRe, toIm, re, im);
            l *= p;
        }
    }
}
