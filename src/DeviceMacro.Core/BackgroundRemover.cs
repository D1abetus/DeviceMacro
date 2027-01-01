using Microsoft.ML.OnnxRuntime;

namespace DeviceMacro.Core;

/// <summary>Tells the main thing in a picture from its background.</summary>
public interface IBackgroundRemover
{
    /// <summary>The network is on this computer already.</summary>
    bool Ready { get; }
    /// <summary>Downloads the network if it is not here yet.</summary>
    /// <param name="progress">Gets the part that is done, 0 to 1.</param>
    Task Prepare(Action<double> progress, CancellationToken stop);
    /// <summary>How much each pixel belongs to the main thing, 0 to 255. Needs <see cref="Prepare"/> first.</summary>
    byte[] Look(Picture picture, CancellationToken stop);
}

/// <summary>The network U²-Net (Apache License 2.0). It works on this computer, and the pictures are not sent anywhere.</summary>
/// <param name="folder">Where the network is kept.</param>
public sealed class BackgroundRemover(HttpClient web, string folder) : IBackgroundRemover
{
    public const int Megabytes = 168;
    const string Name = "u2net.onnx";
    /// <summary>The width and height of the network's picture.</summary>
    const int Side = 320;
    static readonly float[] Mean = [0.485f, 0.456f, 0.406f], Spread = [0.229f, 0.224f, 0.225f];

    internal string Address { get; init; } = $"https://github.com/danielgatis/rembg/releases/download/v0.0.0/{Name}";
    internal string Sha256 { get; init; } = "8d10d2f3bb75ae3b6d527c77944fc5e7dcd94b29809d47a739a7a728a912b491";

    readonly SemaphoreSlim _download = new(1);
    string FilePath => Path.Combine(folder, Name);
    public bool Ready => File.Exists(FilePath);

    public async Task Prepare(Action<double> progress, CancellationToken stop)
    {
        if (Ready) return;
        await _download.WaitAsync(stop);
        string half = FilePath + ".part";
        try
        {
            if (Ready) return;
            await ModelFile.Get(web, Address, Sha256, half, "removing backgrounds", progress, stop);
            File.Move(half, FilePath, true);
        }
        finally
        {
            File.Delete(half);
            _download.Release();
        }
    }

    public byte[] Look(Picture picture, CancellationToken stop)
    {
        if (!Ready) throw new InvalidOperationException("The network that removes backgrounds has not been downloaded.");
        SpeechLibrary.NoStatistics();
        using var options = new SessionOptions { IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount / 2), EnableCpuMemArena = false };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        // Opened for each picture, because it is used seldom and takes much memory.
        using var net = new InferenceSession(FilePath, options);
        using var run = new RunOptions();
        using var asked = stop.Register(() => run.Terminate = true);
        try
        {
            using var input = OrtValue.CreateTensorValueFromMemory(Shrink(picture), [1, 3, Side, Side]);
            using var output = net.Run(run, net.InputNames, [input], [net.OutputNames[0]]);
            return Grow(output[0].GetTensorDataAsSpan<float>()[..(Side * Side)].ToArray(), picture.Width, picture.Height);
        }
        catch (OnnxRuntimeException) when (stop.IsCancellationRequested) { throw new OperationCanceledException(stop); }
    }

    /// <summary>Red, green and blue after each other. Each pixel is the average of what it covers.</summary>
    internal static float[] Shrink(Picture p)
    {
        var image = new float[3 * Side * Side];
        float most = 1e-6f;
        for (int y = 0; y < Side; y++)
        {
            int top = y * p.Height / Side, bottom = Math.Max(top + 1, (y + 1) * p.Height / Side);
            for (int x = 0; x < Side; x++)
            {
                int left = x * p.Width / Side, right = Math.Max(left + 1, (x + 1) * p.Width / Side);
                long r = 0, g = 0, b = 0;
                for (int j = top; j < bottom; j++)
                    for (int i = (j * p.Width + left) * 4, end = (j * p.Width + right) * 4; i < end; i += 4) (b, g, r) = (b + p.Pixels[i], g + p.Pixels[i + 1], r + p.Pixels[i + 2]);
                float count = (bottom - top) * (right - left);
                foreach (var (c, v) in new[] { (0, r), (1, g), (2, b) }) most = Math.Max(most, image[(c * Side + y) * Side + x] = v / count);
            }
        }
        for (int c = 0; c < 3; c++)
            for (int i = c * Side * Side; i < (c + 1) * Side * Side; i++) image[i] = (image[i] / most - Mean[c]) / Spread[c];
        return image;
    }

    /// <summary>Spreads the answer to its whole scale and to the size of the picture.</summary>
    internal static byte[] Grow(float[] answer, int width, int height)
    {
        float least = answer.Min(), range = Math.Max(1e-6f, answer.Max() - least);
        int side = (int)Math.Sqrt(answer.Length);
        var all = new byte[width * height];
        Parallel.For(0, height, y =>
        {
            float v = Math.Clamp((y + 0.5f) * side / height - 0.5f, 0, side - 1);
            int top = (int)v, bottom = Math.Min(top + 1, side - 1);
            for (int x = 0; x < width; x++)
            {
                float u = Math.Clamp((x + 0.5f) * side / width - 0.5f, 0, side - 1);
                int left = (int)u, right = Math.Min(left + 1, side - 1);
                float a = answer[top * side + left] + (answer[top * side + right] - answer[top * side + left]) * (u - left), b = answer[bottom * side + left] + (answer[bottom * side + right] - answer[bottom * side + left]) * (u - left);
                all[y * width + x] = (byte)Math.Clamp((a + (b - a) * (v - top) - least) / range * 255 + 0.5f, 0, 255);
            }
        });
        return all;
    }
}
