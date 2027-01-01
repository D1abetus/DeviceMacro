using System.Numerics;
using System.Runtime.InteropServices;

namespace DeviceMacro.Core;

/// <summary>A place on the screen that looks like the image.</summary>
/// <param name="Alike">How much it looks like the image, 0 to 1.</param>
/// <param name="Size">How big it is compared to the image, 1 being the same.</param>
public readonly record struct Likeness(Area Area, double Alike, double Size);

/// <summary>
/// Finds an image that shows smaller or bigger than it was captured. Its pixels are not the same then, because programs draw their texts and lines
/// anew for each size, so this compares how alike the shapes and colors are.
/// First the whole screen is gone through roughly, with the image and the screen shrunk to a few hundred cells, one size at a time.
/// Then the most promising places are measured exactly.
/// </summary>
public static class SizeSearch
{
    public const int UsualAlike = 80, LeastAlike = 50;
    public const double Smallest = 0.5, Largest = 2;

    /// <summary>How many cells the image has at most in the rough and in the exact comparison.</summary>
    const int RoughCells = 220, FineCells = 1600;
    /// <summary>How many places of one size, and of all sizes together, are looked at closer. The last number of them is measured exactly.</summary>
    const int MostOfSize = 24, MostPlaces = 128, MostExact = 20;
    /// <summary>An image that is smaller than this on the screen looks like too many other things.</summary>
    const double LeastSide = 6;
    /// <summary>How far the mean of each of red, green and blue may be from that of the image, in addition to the threshold of the step. Shapes alone would take a grey button for a blue one.</summary>
    const int ColorSlack = 24;
    const double LeastSpread = 4;
    /// <summary>How much a part of the image can differ only because it is drawn in another size, see <see cref="CellLook.Missing"/>.</summary>
    const double UsualMissing = 0.2;

    /// <summary>An image that is all one color has no shape that could be told from others of its color.</summary>
    public static bool HasShape(Picture image) => new Sheet(image, All(image), 1).Look(1, FineCells).Spread > LeastSpread;

    static Area All(Picture p) => new(0, 0, p.Width, p.Height);

    /// <summary>The place that is alike enough. Of those that are about as alike, the topmost.</summary>
    public static Likeness? Choose(IReadOnlyList<Likeness> found, int alike)
    {
        if (found.Count == 0 || found[0].Alike * 100 < alike) return null;
        return found.Where(f => f.Alike * 100 >= alike && f.Alike >= found[0].Alike - 0.01).OrderBy(f => f.Area.Y).ThenBy(f => f.Area.X).First();
    }

    /// <summary>The places that look most like the image, the best first. The last ones can look quite different from it.</summary>
    /// <param name="tolerance">How much the colors may differ more than usually.</param>
    public static List<Likeness> Find(Picture screen, Picture image, int tolerance = 0, CancellationToken stop = default)
    {
        var own = new Sheet(image, All(image), Math.Sqrt(image.Width * image.Height / (double)FineCells));
        if (own.Look(1, FineCells).Spread <= LeastSpread) return [];
        // Half of the processor is left for the game or program that the macro plays in.
        var many = new ParallelOptions { CancellationToken = stop, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
        var mix = Telling(image);
        var grey = Mix(screen, mix, many);
        var rough = new List<(Spot Spot, double Score)>();
        double side = Math.Max(image.Width, image.Height), longer = side / Math.Min(image.Width, image.Height);
        // At least four cells across the narrow side, or a line of text blurs into a grey bar.
        int few = (int)Math.Clamp(16 * longer, RoughCells, 4 * RoughCells);
        for (double size = Smallest, step; size < Largest * 1.0001; size *= step)
        {
            double w = image.Width * size, h = image.Height * size, cell = Math.Max(1, Math.Sqrt(w * h / few));
            // The ends of the image are off by a third of a cell at most.
            step = 1 + Math.Min(0.1, 1.3 * cell / (side * size));
            if (Math.Min(w, h) < LeastSide || w > screen.Width + 0.5 || h > screen.Height + 0.5) continue;
            rough.AddRange(Rough(grey, screen, own, mix, size, few, many));
        }
        rough.Sort((a, b) => b.Score.CompareTo(a.Score));
        var places = new List<Spot>();
        foreach (var (spot, _) in rough)
        {
            if (places.Count == MostPlaces) break;
            if (!places.Any(p => p.IsLike(spot, image, 0.12, 0.08))) places.Add(spot);
        }
        // Now that there are few places left, a long image can have even more cells.
        int cells = (int)(RoughCells * Math.Clamp(Math.Sqrt(longer / 2), 1, 4));
        var closer = new Measured[places.Count];
        Parallel.For(0, closer.Length, many, i => closer[i] = new Measured(screen, own, places[i]).Improve(cells, tolerance));
        var exact = new List<Measured>();
        foreach (var c in closer.Where(c => c.Alike > 0).OrderByDescending(c => c.Alike))
            if (exact.Count < MostExact && !exact.Any(e => e.Spot.IsLike(c.Spot, image, 0.05, 0.03))) exact.Add(c);
        Parallel.For(0, exact.Count, many, i => exact[i].Improve(FineCells, tolerance));
        var found = new List<Likeness>();
        foreach (var e in exact.Where(e => e.Alike > 0).Select(e => e.Result(tolerance)).OrderByDescending(e => e.Alike))
            if (!found.Any(f => Math.Abs(f.Area.Middle.X - e.Area.Middle.X) < f.Area.Width / 2 && Math.Abs(f.Area.Middle.Y - e.Area.Middle.Y) < f.Area.Height / 2)) found.Add(e);
        return found;
    }

    /// <summary>The middle of the image on the screen, and its size.</summary>
    readonly record struct Spot(double X, double Y, double Size)
    {
        public bool IsLike(Spot o, Picture image, double apart, double sizes) =>
            Math.Abs(X - o.X) < image.Width * Size * apart && Math.Abs(Y - o.Y) < image.Height * Size * apart && Math.Abs(Size / o.Size - 1) < sizes;
    }

    // --- the rough search, in one color ------------------------------------------------

    /// <summary>The mix of blue, green and red in which the image has the most contrast. Plain brightness would not see red on green.</summary>
    static float[] Telling(Picture image)
    {
        Span<double> sum = stackalloc double[3], both = stackalloc double[9];
        int n = 0;
        for (int i = 0; i < image.Pixels.Length; i += 4)
        {
            if (image.IsHole(i)) continue;
            n++;
            for (int a = 0; a < 3; a++)
            {
                sum[a] += image.Pixels[i + a];
                for (int b = 0; b < 3; b++) both[a * 3 + b] += image.Pixels[i + a] * image.Pixels[i + b];
            }
        }
        // The main direction of the colors, by multiplying with their covariance again and again.
        double[] way = [0.9, 1, 1.1];
        for (int round = 0; round < 30; round++)
        {
            var next = new double[3];
            for (int a = 0; a < 3; a++)
                for (int b = 0; b < 3; b++) next[a] += (both[a * 3 + b] / n - sum[a] / n * (sum[b] / n)) * way[b];
            double length = Math.Sqrt(next.Sum(v => v * v));
            if (length < 1e-9) break;
            way = [.. next.Select(v => v / length)];
        }
        return [(float)way[0], (float)way[1], (float)way[2]];
    }

    static float[] Mix(Picture p, float[] mix, ParallelOptions many)
    {
        var all = new float[p.Width * p.Height];
        Parallel.For(0, p.Height, many, y =>
        {
            for (int i = y * p.Width, end = i + p.Width; i < end; i++)
                // Numbers around zero keep more of their exactness.
                all[i] = (p.Pixels[i * 4] - 128) * mix[0] + (p.Pixels[i * 4 + 1] - 128) * mix[1] + (p.Pixels[i * 4 + 2] - 128) * mix[2];
        });
        return all;
    }

    /// <summary>The means of cells that are this many pixels wide and high.</summary>
    static float[] Shrink(float[] from, int width, int height, double cellX, double cellY, int columns, int rows, ParallelOptions many)
    {
        var (acrossAt, acrossPart) = Parts(cellX, columns, width);
        var (downAt, downPart) = Parts(cellY, rows, height);
        var to = new float[columns * rows];
        Parallel.For(0, rows, many, () => new float[width], (r, _, line) =>
        {
            Array.Clear(line);
            for (int k = 0; k < downPart[r].Length; k++) Add(line, from.AsSpan((downAt[r] + k) * width, width), downPart[r][k]);
            for (int c = 0; c < columns; c++)
            {
                float sum = 0;
                var parts = acrossPart[c];
                for (int k = 0; k < parts.Length; k++) sum += line[acrossAt[c] + k] * parts[k];
                to[r * columns + c] = sum;
            }
            return line;
        }, _ => { });
        return to;

        static (int[] At, float[][] Part) Parts(double cell, int count, int length)
        {
            var (at, part) = (new int[count], new float[count][]);
            for (int i = 0; i < count; i++)
            {
                double from = i * cell, to = Math.Min(length, from + cell);
                int first = Math.Min(length - 1, (int)from), last = Math.Clamp((int)Math.Ceiling(to - 1e-6), first + 1, length);
                at[i] = first;
                part[i] = [.. Enumerable.Range(first, last - first).Select(p => (float)((Math.Min(to, p + 1) - Math.Max(from, p)) / (to - from)))];
            }
            return (at, part);
        }
    }

    static void Add(Span<float> to, ReadOnlySpan<float> from, float times)
    {
        var vt = MemoryMarshal.Cast<float, Vector<float>>(to);
        var vf = MemoryMarshal.Cast<float, Vector<float>>(from);
        var t = new Vector<float>(times);
        for (int i = 0; i < vt.Length; i++) vt[i] += vf[i] * t;
        for (int i = vt.Length * Vector<float>.Count; i < to.Length; i++) to[i] += from[i] * times;
    }

    /// <summary>How many cells the image gets across and down when it is this big on the screen. A cell is at least one pixel of the image and of the screen.</summary>
    static (int Across, int Down) Grid(int width, int height, double size, int cells)
    {
        double least = Math.Min(1, size), cell = Math.Max(1, Math.Sqrt(width * least * height * least / cells));
        return (Math.Max(1, (int)Math.Round(width * least / cell)), Math.Max(1, (int)Math.Round(height * least / cell)));
    }

    /// <summary>Compares the shrunk image with every place of the shrunk screen, and returns the best places.</summary>
    static List<(Spot, double)> Rough(float[] grey, Picture screen, Sheet own, float[] mix, double size, int cells, ParallelOptions many)
    {
        var (across, down) = Grid(own.Width, own.Height, size, cells);
        double cellX = own.Width * size / across, cellY = own.Height * size / down;
        int columns = (int)(screen.Width / cellX + 1e-6), rows = (int)(screen.Height / cellY + 1e-6);
        int wide = columns - across + 1, high = rows - down + 1;
        if (wide < 1 || high < 1) return [];
        var small = Shrink(grey, screen.Width, screen.Height, cellX, cellY, columns, rows, many);

        var image = own.Look(size, cells);
        int n = across * down;
        var (wanted, weight) = (new float[n], new float[n]);
        double mean = 0, all = 0, spread = 0;
        for (int i = 0; i < n; i++)
        {
            weight[i] = image.Cells[i * 4 + 3];
            for (int c = 0; c < 3; c++) wanted[i] += (image.Cells[i * 4 + c] - 128) * mix[c];
            (mean, all) = (mean + wanted[i] * weight[i], all + weight[i]);
        }
        mean /= all;
        for (int i = 0; i < n; i++)
        {
            wanted[i] = (float)(wanted[i] - mean) * weight[i];
            if (weight[i] > 0) spread += wanted[i] * wanted[i] / weight[i];
        }
        if (spread / all < 1) return [];

        // Every place of a row is counted at the same time, one cell of the image after another.
        var scores = new float[wide * high];
        Parallel.For(0, high, many, () => new float[3][] { new float[wide], new float[wide], new float[wide] }, (y, _, t) =>
        {
            var (same, sum, squares) = (t[0], t[1], t[2]);
            foreach (var x in t) Array.Clear(x);
            for (int i = 0; i < n; i++)
                if (weight[i] > 0) Compare(small.AsSpan((y + i / across) * columns + i % across, wide), wanted[i], weight[i], same, sum, squares);
            for (int x = 0; x < wide; x++)
            {
                double there = squares[x] - (double)sum[x] * sum[x] / all;
                // Where the screen is nearly even, the smallest differences would look like a shape.
                scores[y * wide + x] = there < spread * 0.05 ? 0 : (float)(same[x] / Math.Sqrt(there * spread));
            }
            return t;
        }, _ => { });

        // The best places that are not beside a better one.
        var best = new List<(int X, int Y, float Score)>();
        for (int y = 0; y < high; y++)
            for (int x = 0; x < wide; x++)
            {
                float score = scores[y * wide + x];
                if (score < 0.3 || best.Count == MostOfSize && score <= best[^1].Score) continue;
                bool top = true;
                for (int b = Math.Max(0, y - 1); top && b <= Math.Min(high - 1, y + 1); b++)
                    for (int a = Math.Max(0, x - 1); top && a <= Math.Min(wide - 1, x + 1); a++) top = scores[b * wide + a] <= score;
                if (!top) continue;
                if (best.Count == MostOfSize) best.RemoveAt(MostOfSize - 1);
                int at = best.FindIndex(o => o.Score < score);
                best.Insert(at < 0 ? best.Count : at, (x, y, score));
            }
        return [.. best.Select(b => (new Spot((b.X + across / 2.0) * cellX, (b.Y + down / 2.0) * cellY, size), (double)b.Score))];
    }

    static void Compare(ReadOnlySpan<float> there, float wanted, float weight, Span<float> same, Span<float> sum, Span<float> squares)
    {
        var v = MemoryMarshal.Cast<float, Vector<float>>(there);
        var vSame = MemoryMarshal.Cast<float, Vector<float>>(same);
        var vSum = MemoryMarshal.Cast<float, Vector<float>>(sum);
        var vSquares = MemoryMarshal.Cast<float, Vector<float>>(squares);
        var (w, g) = (new Vector<float>(wanted), new Vector<float>(weight));
        for (int i = 0; i < v.Length; i++)
        {
            var weighted = v[i] * g;
            vSame[i] += v[i] * w;
            vSum[i] += weighted;
            vSquares[i] += weighted * v[i];
        }
        for (int i = v.Length * Vector<float>.Count; i < there.Length; i++)
        {
            same[i] += there[i] * wanted;
            sum[i] += there[i] * weight;
            squares[i] += there[i] * there[i] * weight;
        }
    }

    // --- the exact comparison, in all colors ---------------------------------------------

    /// <summary>A place on the screen that is compared in more and more detail.</summary>
    sealed class Measured
    {
        readonly Picture _screen;
        readonly Sheet _own, _there;
        public Spot Spot { get; private set; }
        public double Alike { get; private set; }

        public Measured(Picture screen, Sheet own, Spot spot)
        {
            (_screen, _own, Spot) = (screen, own, spot);
            double w = own.Width * spot.Size, h = own.Height * spot.Size, cell = Math.Sqrt(w * h / RoughCells), edgeX = 4 + cell + 0.08 * w, edgeY = 4 + cell + 0.08 * h;
            var around = new Area((int)(spot.X - w / 2 - edgeX), (int)(spot.Y - h / 2 - edgeY), (int)(w + 2 * edgeX) + 2, (int)(h + 2 * edgeY) + 2).Within(All(screen));
            _there = new(screen, around, Math.Sqrt(w * h / FineCells));
        }

        /// <summary>Moves and resizes the place little by little for as long as it gets more alike.</summary>
        public Measured Improve(int cells, int tolerance)
        {
            var (across, down) = Grid(_own.Width, _own.Height, Spot.Size, cells);
            var image = _own.Look(Spot.Size, cells);
            double Like(Spot s) => image.Alike(_there.Cells(s.X - _own.Width * s.Size / 2, s.Y - _own.Height * s.Size / 2, _own.Width * s.Size, _own.Height * s.Size, across, down), tolerance);
            double w = _own.Width * Spot.Size, h = _own.Height * Spot.Size, move = Math.Max(w / across, h / down) / 2, resize = move / Math.Max(w, h);
            Alike = Like(Spot);
            // The last steps are for the places that are measured exactly.
            for (double least = cells == FineCells ? 0.08 : move / 5; move > least;)
            {
                var (best, better) = (Spot, Alike);
                foreach (var s in new[]
                {
                    Spot with { X = Spot.X - move }, Spot with { X = Spot.X + move }, Spot with { Y = Spot.Y - move }, Spot with { Y = Spot.Y + move },
                    Spot with { Size = Spot.Size * (1 - resize) }, Spot with { Size = Spot.Size * (1 + resize) }
                })
                    if (s.Size is > Smallest * 0.97 and < Largest * 1.03 && Like(s) is var a && a > better) (best, better) = (s, a);
                if (better > Alike) (Spot, Alike) = (best, better);
                else (move, resize) = (move / 2, resize / 2);
            }
            return this;
        }

        /// <summary>The place in whole pixels, because what is drawn on the screen begins and ends between two of them.</summary>
        public Likeness Result(int tolerance)
        {
            int x = (int)Math.Round(Spot.X - _own.Width * Spot.Size / 2), y = (int)Math.Round(Spot.Y - _own.Height * Spot.Size / 2);
            var area = new Area(x, y, Math.Max(1, (int)Math.Round(_own.Width * Spot.Size)), Math.Max(1, (int)Math.Round(_own.Height * Spot.Size)));
            var (across, down) = Grid(_own.Width, _own.Height, Spot.Size, FineCells);
            var image = _own.Look(Spot.Size, FineCells);
            double best = 0;
            foreach (var (left, top, w, h) in new[] { (Spot.X - _own.Width * Spot.Size / 2, Spot.Y - _own.Height * Spot.Size / 2, _own.Width * Spot.Size, _own.Height * Spot.Size), (area.X, area.Y, area.Width, area.Height) })
            {
                var cells = _there.Cells(left, top, w, h, across, down);
                double alike = image.Alike(cells, tolerance);
                if (alike > 0) best = Math.Max(best, alike * (1 - Math.Clamp(image.Missing(cells!, across) - UsualMissing, 0, 1)));
            }
            return new(area.Within(All(_screen)), best, Spot.Size);
        }
    }

    /// <summary>The image in cells: blue, green, red and how much of the cell is not see-through, one cell after another.</summary>
    sealed class CellLook
    {
        public float[] Cells { get; }
        /// <summary>How much the colors differ from their means.</summary>
        public double Spread { get; }
        readonly double[] _mean = new double[3];
        readonly double _all, _squares;

        public CellLook(float[] cells)
        {
            Cells = cells;
            for (int i = 0; i < cells.Length; i += 4)
            {
                _all += cells[i + 3];
                for (int c = 0; c < 3; c++) _mean[c] += cells[i + c] * cells[i + 3];
            }
            for (int c = 0; c < 3; c++) _mean[c] /= Math.Max(1e-9, _all);
            for (int i = 0; i < cells.Length; i += 4)
                for (int c = 0; c < 3; c++) _squares += cells[i + 3] * Math.Pow(cells[i + c] - _mean[c], 2);
            Spread = Math.Sqrt(_squares / Math.Max(1e-9, _all));
        }

        /// <summary>
        /// How much the place differs where it differs most, 1 being as much as the lightest and darkest parts of the image do. This tells a plus
        /// from a minus, which is a small part of a whole button. Three cells across and down are taken together, because edges fall differently on the pixels in each size.
        /// </summary>
        public double Missing(float[] there, int across)
        {
            int down = Cells.Length / 4 / across;
            double range = 0, most = 0;
            for (int c = 0; c < 3; c++)
            {
                double low = 255, high = 0;
                for (int i = 0; i < Cells.Length; i += 4)
                    if (Cells[i + 3] > 0.5) (low, high) = (Math.Min(low, Cells[i + c]), Math.Max(high, Cells[i + c]));
                range += Math.Pow(Math.Max(0, high - low), 2);
            }
            for (int y = 0; y <= down - 3; y++)
                for (int x = 0; x <= across - 3; x++)
                {
                    double all = 0;
                    for (int c = 0; c < 3; c++)
                    {
                        double sum = 0;
                        for (int b = 0; b < 3; b++)
                            for (int a = 0; a < 3; a++)
                            {
                                int i = ((y + b) * across + x + a) * 4;
                                sum += (there[i + c] - Cells[i + c]) * Cells[i + 3];
                            }
                        all += sum * sum / 81;
                    }
                    most = Math.Max(most, all);
                }
            return range < 1 ? 1 : Math.Sqrt(most / range);
        }

        /// <summary>1 when the shapes are the same. Zero or less when they have nothing in common, the colors are others or there is nothing to compare with.</summary>
        public double Alike(float[]? there, int tolerance)
        {
            if (there == null) return -1;
            double squares = 0, same = 0;
            for (int c = 0; c < 3; c++)
            {
                double sum = 0, square = 0, both = 0;
                for (int i = 0; i < Cells.Length; i += 4)
                {
                    double v = there[i + c], weighted = v * Cells[i + 3];
                    sum += weighted;
                    square += weighted * v;
                    both += weighted * (Cells[i + c] - _mean[c]);
                }
                if (Math.Abs(sum / _all - _mean[c]) > ColorSlack + tolerance) return 0;
                squares += square - sum * sum / _all;
                same += both;
            }
            if (squares < 1e-3) return 0;
            // A button that can't be pressed now has the same shapes, but paler.
            double contrast = Math.Sqrt(squares / _squares);
            return same / Math.Sqrt(squares * _squares) * Math.Min(1, 1.5 * Math.Min(contrast, 1 / contrast));
        }
    }

    /// <summary>A part of a picture, summed up so that the mean of any rectangle in it, also between pixels, is counted at once.</summary>
    sealed class Sheet
    {
        readonly Area _area;
        /// <summary>How many pixels there are between two sums. Big pictures don't need one for every pixel.</summary>
        readonly int _step;
        readonly int _across, _down;
        readonly double[] _sums;
        public int Width => _area.Width;
        public int Height => _area.Height;

        /// <param name="cell">How many pixels wide the cells will be.</param>
        public Sheet(Picture p, Area area, double cell)
        {
            _area = area;
            _step = Math.Max(1, (int)(cell / 3));
            (_across, _down) = ((area.Width + _step - 1) / _step + 1, (area.Height + _step - 1) / _step + 1);
            _sums = new double[_across * _down * 4];
            for (int y = 0; y < area.Height; y++)
            {
                int row = (y / _step + 1) * _across * 4, at = ((area.Y + y) * p.Width + area.X) * 4;
                for (int x = 0; x < area.Width; x++, at += 4)
                {
                    if (p.IsHole(at)) continue;
                    int to = row + (x / _step + 1) * 4;
                    _sums[to] += p.Pixels[at];
                    _sums[to + 1] += p.Pixels[at + 1];
                    _sums[to + 2] += p.Pixels[at + 2];
                    _sums[to + 3]++;
                }
            }
            for (int y = 1; y < _down; y++)
                for (int i = (y * _across + 1) * 4; i < (y + 1) * _across * 4; i++) _sums[i] += _sums[i - 4] + _sums[i - _across * 4] - _sums[i - _across * 4 - 4];
        }

        /// <summary>All of it as it is compared at this size.</summary>
        public CellLook Look(double size, int cells)
        {
            var (across, down) = Grid(Width, Height, size, cells);
            return new(Cells(_area.X, _area.Y, Width, Height, across, down)!);
        }

        /// <summary>The means of the cells of a rectangle, and how much of each cell is not see-through. Null when it is not all inside this part.</summary>
        public float[]? Cells(double x, double y, double width, double height, int across, int down)
        {
            (x, y) = (x - _area.X, y - _area.Y);
            // An image at the edge of the screen can go over it by a part of a pixel while it is measured.
            if (x < -0.5 || y < -0.5 || x + width > Width + 0.5 || y + height > Height + 0.5) return null;
            var cells = new float[across * down * 4];
            Span<double> above = new double[(across + 1) * 4], below = new double[(across + 1) * 4];
            Line(above, x, y, width, across);
            for (int r = 0; r < down; r++)
            {
                Line(below, x, y + height * (r + 1) / down, width, across);
                for (int c = 0; c < across; c++)
                {
                    int i = c * 4, to = (r * across + c) * 4;
                    double n = below[i + 7] - below[i + 3] - above[i + 7] + above[i + 3];
                    if (n < 1e-6) continue;
                    for (int k = 0; k < 3; k++) cells[to + k] = (float)((below[i + 4 + k] - below[i + k] - above[i + 4 + k] + above[i + k]) / n);
                    cells[to + 3] = (float)(n / (width / across * height / down));
                }
                var t = above;
                above = below;
                below = t;
            }
            return cells;
        }

        /// <summary>The sums of everything above and to the left of each point of a line.</summary>
        void Line(Span<double> to, double x, double y, double width, int across)
        {
            var (top, downPart) = At(y, Height, _down);
            for (int c = 0; c <= across; c++)
            {
                var (left, part) = At(x + width * c / across, Width, _across);
                int i = (top * _across + left) * 4, under = i + _across * 4;
                for (int k = 0; k < 4; k++)
                {
                    double a = _sums[i + k] + (_sums[i + 4 + k] - _sums[i + k]) * part, b = _sums[under + k] + (_sums[under + 4 + k] - _sums[under + k]) * part;
                    to[c * 4 + k] = a + (b - a) * downPart;
                }
            }
        }

        (int, double) At(double v, int length, int count)
        {
            v = Math.Clamp(v, 0, length);
            int i = Math.Min(count - 2, (int)(v / _step));
            // The last sum is nearer when the size does not divide evenly.
            return (i, (v - i * _step) / (Math.Min(length, (i + 1) * _step) - i * _step));
        }
    }
}
