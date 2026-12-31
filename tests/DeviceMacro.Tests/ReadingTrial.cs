using System.Diagnostics;
using System.Runtime.InteropServices;
using DeviceMacro.App;
using DeviceMacro.Core;
namespace DeviceMacro.Tests;
public class ReadingTrial(Xunit.Abstractions.ITestOutputHelper log)
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBoxW(nint owner, string text, string title, uint how);
    static Picture Flat(Picture p, int r)
    {
        int w = p.Width, h = p.Height;
        var g = new int[w * h];
        for (int i = 0; i < g.Length; i++) g[i] = (p.Pixels[i * 4] * 29 + p.Pixels[i * 4 + 1] * 150 + p.Pixels[i * 4 + 2] * 77) >> 8;
        var sum = new long[(w + 1) * (h + 1)];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) sum[(y + 1) * (w + 1) + x + 1] = g[y * w + x] + sum[y * (w + 1) + x + 1] + sum[(y + 1) * (w + 1) + x] - sum[y * (w + 1) + x];
        var o = new byte[w * h * 4];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            int x0 = Math.Max(0, x - r), x1 = Math.Min(w, x + r + 1), y0 = Math.Max(0, y - r), y1 = Math.Min(h, y + r + 1);
            long mean = (sum[y1 * (w + 1) + x1] - sum[y0 * (w + 1) + x1] - sum[y1 * (w + 1) + x0] + sum[y0 * (w + 1) + x0]) / ((x1 - x0) * (y1 - y0));
            byte v = (byte)(255 - Math.Abs(g[y * w + x] - mean));
            o.AsSpan((y * w + x) * 4, 3).Fill(v);
        }
        return new(w, h, o);
    }
    static List<ScreenWord> Tiles(Picture p, int size, int over, double scale)
    {
        var all = new List<ScreenWord>();
        for (int y = 0; y < p.Height; y += size - over) for (int x = 0; x < p.Width; x += size - over)
        {
            var a = new Area(x, y, size, size).Within(new(0, 0, p.Width, p.Height));
            all.AddRange(WindowsText.Read(p.Cut(a), default, scale).SelectMany(l => l));
        }
        return all;
    }
    [Fact]
    public async Task Try()
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (var t in new[] { "Pineapple marmalade", "Do you want to save the changes to the file?" }) _ = Task.Run(() => MessageBoxW(0, t, "Reading trial", 0x40001));
        await Task.Delay(3000);
        var desk = new WindowsDesktop();
        var p = desk.Look(desk.Screens());
        File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("TRIAL")!, "screen.txt"), p.ToText());
        void Report(string name, Func<IEnumerable<ScreenWord>> read)
        {
            var t = Stopwatch.StartNew();
            var words = read().ToList();
            string all = string.Join(" ", words.Select(w => w.Text));
            int hits = "Pineapple marmalade changes file? Cancel OK Reading trial Recycle Listen".Split(' ').Count(all.Contains);
            log.WriteLine($"## {name}: {t.ElapsedMilliseconds} ms, {words.Count} words, {hits}/10 | {all}");
        }
        log.WriteLine($"screen {p.Width}x{p.Height}");
        foreach (double s in new[] { 1, 1.5, 2, 3 })
        {
            Report($"plain {s}", () => WindowsText.Read(p, default, s).SelectMany(l => l));
            foreach (int r in new[] { 10, 25 }) Report($"flat{r} {s}", () => WindowsText.Read(Flat(p, r), default, s).SelectMany(l => l));
        }
        Report("tiles 400 x2", () => Tiles(p, 400, 80, 2));
        Report("tiles 400 flat x2", () => Tiles(Flat(p, 15), 400, 80, 2));
    }
}
