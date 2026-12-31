using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;

namespace DeviceMacro.Core;

/// <summary>A thing that was recognized in a picture, and where it is.</summary>
/// <param name="Sure">How sure the network is, 0 to 1.</param>
public sealed record ScreenObject(string Name, double Sure, Area Area);

/// <summary>What is saved of the things that a step recognized.</summary>
public enum ObjectList { NamesAndNumbers, Names, Number }

/// <summary>Recognizes things such as people, animals and cars in a picture.</summary>
public interface IObjectFinder
{
    /// <summary>The network is on this computer already.</summary>
    bool Ready { get; }
    /// <summary>Downloads the network if it is not here yet.</summary>
    /// <param name="progress">Gets the part that is done, 0 to 1.</param>
    Task Prepare(Action<double> progress, CancellationToken stop);
    /// <summary>All things in the picture that the network is at least <see cref="ScreenObjects.LeastSure"/> percent sure of, the surest first. Needs <see cref="Prepare"/> first.</summary>
    IReadOnlyList<ScreenObject> Look(Picture picture, CancellationToken stop);
}

/// <summary>The things that can be recognized, and texts made of them.</summary>
public static class ScreenObjects
{
    public const int LeastSure = 10, UsualSure = 50;

    /// <summary>The names in the order that the network has them.</summary>
    public static readonly IReadOnlyList<string> Names =
    [
        "person", "bicycle", "car", "motorcycle", "airplane", "bus", "train", "truck", "boat", "traffic light", "fire hydrant", "stop sign", "parking meter", "bench",
        "bird", "cat", "dog", "horse", "sheep", "cow", "elephant", "bear", "zebra", "giraffe", "backpack", "umbrella", "handbag", "tie", "suitcase",
        "frisbee", "skis", "snowboard", "ball", "kite", "baseball bat", "baseball glove", "skateboard", "surfboard", "tennis racket",
        "bottle", "wine glass", "cup", "fork", "knife", "spoon", "bowl", "banana", "apple", "sandwich", "orange", "broccoli", "carrot", "hot dog", "pizza", "donut", "cake",
        "chair", "couch", "potted plant", "bed", "dining table", "toilet", "TV or screen", "laptop", "computer mouse", "remote control", "keyboard", "phone",
        "microwave", "oven", "toaster", "sink", "refrigerator", "book", "clock", "vase", "scissors", "teddy bear", "hair dryer", "toothbrush"
    ];

    /// <summary>The names for a list to choose from.</summary>
    public static readonly IReadOnlyList<(string Group, IReadOnlyList<string> Names)> Groups =
    [
        ("People and animals", ["person", .. Names.Take(14..24)]), ("Traffic", [.. Names.Take(1..14)]), ("Bags and clothes", [.. Names.Take(24..29)]), ("Sports", [.. Names.Take(29..39)]),
        ("Food and dishes", [.. Names.Take(39..56)]), ("Home", [.. Names.Take(56..62), .. Names.Take(68..80)]), ("Electronics", [.. Names.Take(62..68)])
    ];

    /// <summary>What was recognized as a text: the most common first, such as "horse: 5, person: 1".</summary>
    public static string Of(IEnumerable<ScreenObject> found, ObjectList what)
    {
        var all = found.GroupBy(o => o.Name).Select(g => (Name: g.Key, Count: g.Count())).OrderByDescending(g => g.Count).ThenBy(g => g.Name, StringComparer.Ordinal).ToList();
        return what switch
        {
            ObjectList.Number => all.Sum(g => g.Count).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ObjectList.Names => string.Join(", ", all.Select(g => g.Name)),
            _ => string.Join(", ", all.Select(g => $"{g.Name}: {g.Count}"))
        };
    }

    /// <summary>The places of the things that a step looks for. Without names, anything will do.</summary>
    public static List<Area> Wanted(IEnumerable<ScreenObject> found, MacroStep s) =>
        [.. SureOf(found, s).Where(o => s.Texts is not { Count: > 0 } names || names.Contains(o.Name, StringComparer.OrdinalIgnoreCase)).Select(o => o.Area)];

    public static IEnumerable<ScreenObject> SureOf(IEnumerable<ScreenObject> found, MacroStep s) => found.Where(o => o.Sure * 100 >= (s.Sure ?? UsualSure));
}

/// <summary>
/// The network YOLOX-m, which knows the 80 things of the COCO pictures. It works on this computer, and the pictures are not sent anywhere.
/// </summary>
/// <param name="folder">Where the network is kept.</param>
public sealed class ObjectFinder(HttpClient web, string folder) : IObjectFinder, IDisposable
{
    public const int Megabytes = 101;
    const string Name = "yolox_m.onnx";
    /// <summary>The width and height of the network's picture.</summary>
    internal const int Side = 640;
    /// <summary>A bigger picture is also looked at in pieces, because small things in it would become too small for the network.</summary>
    internal const int PieceSide = 1080, MostPieces = 12;
    static readonly TimeSpan KeepOpen = TimeSpan.FromMinutes(2);

    internal string Address { get; init; } = $"https://github.com/Megvii-BaseDetection/YOLOX/releases/download/0.1.1rc0/{Name}";
    internal string Sha256 { get; init; } = "21ff6cfdeb53b013bac2249599e55f00bff3cfdfdab37ed7a4620818c1d15b3f";

    readonly SemaphoreSlim _download = new(1);
    readonly Lock _lock = new();
    InferenceSession? _net;
    Timer? _close;
    (byte[] Print, int Width, IReadOnlyList<ScreenObject> Found)? _last;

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
            await ModelFile.Get(web, Address, Sha256, half, "recognizing objects", progress, stop);
            File.Move(half, FilePath, true);
        }
        finally
        {
            File.Delete(half);
            _download.Release();
        }
    }

    public IReadOnlyList<ScreenObject> Look(Picture picture, CancellationToken stop)
    {
        // While a macro waits for something to appear, the screen often stays as it is.
        byte[] print = SHA256.HashData(picture.Pixels);
        lock (_lock)
        {
            if (_last is var (old, width, found) && width == picture.Width && old.AsSpan().SequenceEqual(print)) return found;
            var net = Open();
            using var run = new RunOptions();
            using var asked = stop.Register(() => run.Terminate = true);
            try
            {
                var now = Find(picture, image =>
                {
                    using var input = OrtValue.CreateTensorValueFromMemory(image, [1, 3, Side, Side]);
                    using var output = net.Run(run, net.InputNames, [input], net.OutputNames);
                    return output[0].GetTensorDataAsSpan<float>().ToArray();
                }, stop);
                _last = (print, picture.Width, now);
                return now;
            }
            catch (OnnxRuntimeException) when (stop.IsCancellationRequested) { throw new OperationCanceledException(stop); }
            finally { _close!.Change(KeepOpen, Timeout.InfiniteTimeSpan); }
        }
    }

    /// <summary>Opening takes time, so the network stays in memory until it has not been used for a while.</summary>
    InferenceSession Open()
    {
        _close ??= new(_ => Close());
        if (_net != null) return _net;
        if (!Ready) throw new InvalidOperationException("The network that recognizes objects has not been downloaded.");
        SpeechLibrary.NoStatistics();
        // Macros and games have to run meanwhile, so not every core.
        using var options = new SessionOptions { IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount / 2), EnableCpuMemArena = false };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        return _net = new(FilePath, options);
    }

    void Close()
    {
        lock (_lock)
        {
            _net?.Dispose();
            (_net, _last) = (null, null);
        }
    }

    public void Dispose()
    {
        _close?.Dispose();
        Close();
    }

    // --- pictures ----------------------------------------------------------------------

    /// <param name="net">Gives the answers of the network for its picture.</param>
    internal static List<ScreenObject> Find(Picture picture, Func<float[], float[]> net, CancellationToken stop)
    {
        var all = new List<ScreenObject>();
        foreach (var piece in Pieces(picture.Width, picture.Height))
        {
            stop.ThrowIfCancellationRequested();
            var (image, scale) = Shrink(picture, piece);
            foreach (var o in Read(net(image), scale, piece))
                if (!CutOff(o.Area, piece, picture)) all.Add(o);
        }
        return Best(all);
    }

    /// <summary>All of the picture, and then parts of a big one, which go a little over each other.</summary>
    internal static List<Area> Pieces(int width, int height)
    {
        List<Area> all = [new(0, 0, width, height)];
        if (Math.Max(width, height) <= 2 * Side) return all;
        for (int side = PieceSide; ; side += side / 4)
        {
            int[] x = Starts(width, side), y = Starts(height, side);
            if (x.Length * y.Length > MostPieces) continue;
            if (x.Length * y.Length > 1) all.AddRange(from top in y from left in x select new Area(left, top, Math.Min(side, width), Math.Min(side, height)));
            return all;
        }

        static int[] Starts(int length, int side)
        {
            if (length <= side) return [0];
            int count = (int)Math.Ceiling((length - side) / (side * 0.8)) + 1;
            return [.. Enumerable.Range(0, count).Select(i => (int)((long)(length - side) * i / (count - 1)))];
        }
    }

    /// <summary>What goes over the edge of a piece is only a part of the thing. It is whole in another piece or in the whole picture.</summary>
    static bool CutOff(Area a, Area piece, Picture whole)
    {
        const int near = 4;
        return piece.X > 0 && a.X < piece.X + near || piece.Y > 0 && a.Y < piece.Y + near
            || piece.X + piece.Width < whole.Width && a.X + a.Width > piece.X + piece.Width - near || piece.Y + piece.Height < whole.Height && a.Y + a.Height > piece.Y + piece.Height - near;
    }

    /// <summary>The network's picture: blue, green and red after each other, in the top left corner, and gray around it.</summary>
    internal static (float[] Image, double Scale) Shrink(Picture picture, Area piece)
    {
        double scale = Math.Min((double)Side / piece.Width, (double)Side / piece.Height);
        int width = Math.Clamp((int)(piece.Width * scale), 1, Side), height = Math.Clamp((int)(piece.Height * scale), 1, Side);
        var image = new float[3 * Side * Side];
        image.AsSpan().Fill(114);
        var across = Weights(piece.Width, width, scale);
        var down = Weights(piece.Height, height, scale);
        Parallel.For(0, height, y =>
        {
            var pixels = picture.Pixels;
            for (int x = 0; x < width; x++)
            {
                float b = 0, g = 0, r = 0;
                foreach (var (fromY, partY) in down[y])
                    foreach (var (fromX, partX) in across[x])
                    {
                        int at = ((piece.Y + fromY) * picture.Width + piece.X + fromX) * 4;
                        float part = partX * partY;
                        b += pixels[at] * part;
                        g += pixels[at + 1] * part;
                        r += pixels[at + 2] * part;
                    }
                int to = y * Side + x;
                (image[to], image[Side * Side + to], image[2 * Side * Side + to]) = (b, g, r);
            }
        });
        return (image, scale);
    }

    /// <summary>Which pixels each new pixel is made of, and how much of each. The nearest two when the picture grows, and all that are under it when it shrinks.</summary>
    static (int From, float Part)[][] Weights(int from, int to, double scale)
    {
        double reach = Math.Max(1, 1 / scale);
        return [.. Enumerable.Range(0, to).Select(i =>
        {
            double middle = (i + 0.5) / scale - 0.5;
            var parts = Enumerable.Range((int)Math.Ceiling(middle - reach), (int)(2 * reach) + 1).Select(p => (At: Math.Clamp(p, 0, from - 1), Part: 1 - Math.Abs(p - middle) / reach)).Where(p => p.Part > 0).ToArray();
            double sum = parts.Sum(p => p.Part);
            return parts.Select(p => (p.At, (float)(p.Part / sum))).ToArray();
        })];
    }

    /// <summary>The answers have a row for every cell of three grids: the middle and size of a thing, whether there is one, and how well each name fits.</summary>
    internal static IEnumerable<ScreenObject> Read(float[] answers, double scale, Area piece)
    {
        int names = ScreenObjects.Names.Count, row = 0;
        foreach (int cell in new[] { 8, 16, 32 })
            for (int y = 0; y < Side / cell; y++)
                for (int x = 0; x < Side / cell; x++, row += 5 + names)
                {
                    float there = answers[row + 4];
                    if (there * 100 < ScreenObjects.LeastSure) continue;
                    int best = 0;
                    for (int n = 1; n < names; n++) if (answers[row + 5 + n] > answers[row + 5 + best]) best = n;
                    double sure = there * answers[row + 5 + best];
                    if (sure * 100 < ScreenObjects.LeastSure) continue;
                    double midX = (answers[row] + x) * cell / scale, midY = (answers[row + 1] + y) * cell / scale, w = Math.Exp(answers[row + 2]) * cell / scale, h = Math.Exp(answers[row + 3]) * cell / scale;
                    int left = Inside(midX - w / 2, piece.Width - 1), top = Inside(midY - h / 2, piece.Height - 1);
                    int right = Math.Max(left + 1, Inside(midX + w / 2, piece.Width)), bottom = Math.Max(top + 1, Inside(midY + h / 2, piece.Height));
                    yield return new(ScreenObjects.Names[best], sure, new(piece.X + left, piece.Y + top, right - left, bottom - top));
                }

        static int Inside(double at, int most) => (int)Math.Clamp(Math.Round(at), 0, most);
    }

    /// <summary>The network finds each thing many times, a little beside. The surest of them stays, also when two names were given to the same thing.</summary>
    internal static List<ScreenObject> Best(IEnumerable<ScreenObject> all)
    {
        var kept = new List<ScreenObject>();
        foreach (var o in all.OrderByDescending(o => o.Sure))
            if (!kept.Any(k => Same(k.Area, o.Area) > (k.Name == o.Name ? 0.45 : 0.8))) kept.Add(o);
        return kept;

        // The part that both have of what either has.
        static double Same(Area a, Area b)
        {
            double both = (double)Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y));
            return both / ((double)a.Width * a.Height + (double)b.Width * b.Height - both);
        }
    }
}
