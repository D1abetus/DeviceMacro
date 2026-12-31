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
            all.AddRange(WindowsText.Read(p.Cut(a), default, scale).SelectMany(l => l).Select(q => q with { Area = q.Area with { X = q.Area.X + a.X, Y = q.Area.Y + a.Y } }));
        }
        return all;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowW(string? kind, string title);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint w, nint after, int x, int y, int cx, int cy, uint how);
    [Fact]
    public async Task Try()
    {
        if (!OperatingSystem.IsWindows()) return;
        string[] texts = ["Pineapple marmalade", "Join", "Match found", "Delete this file?"];
        var desk = new WindowsDesktop();
        var score = new SortedDictionary<string, (int Hits, long Ms, string Missed)>();
        foreach (var (n, t) in texts.Index())
        {
            _ = Task.Run(() => MessageBoxW(0, t, "Trial" + n, 0x40000));
            nint w = 0;
            for (int i = 0; i < 50 && (w = FindWindowW(null, "Trial" + n)) == 0; i++) await Task.Delay(100);
            foreach (var (x, y) in new[] { (440, 330), (130, 200), (700, 480) })
            {
                SetWindowPos(w, 0, x, y, 0, 0, 0x5);
                await Task.Delay(700);
                var p = desk.Look(desk.Screens());
                if (n == 0 && x == 440) File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("TRIAL")!, "screen.txt"), p.ToText());
                void Report(string name, Func<IEnumerable<ScreenWord>> read)
                {
                    var c = Stopwatch.StartNew();
                    var near = read().Where(a => a.Area.X >= x && a.Area.X < x + 200 && a.Area.Y >= y - 5 && a.Area.Y < y + 160).ToList();
                    long ms = c.ElapsedMilliseconds;
                    string all = string.Join(" ", near.Select(a => a.Text));
                    var old = score.GetValueOrDefault(name);
                    bool a1 = ScreenText.Find([near], [t], true) != null, a2 = ScreenText.Find([near], ["OK"], true) != null;
                    score[name] = (old.Hits + (a1 ? 1 : 0) + (a2 ? 1 : 0), old.Ms + ms, old.Missed + (a1 && a2 ? "" : $" [{t} @{x}: {all}]"));
                }
                IEnumerable<ScreenWord> Whole(Picture q, double s) => WindowsText.Read(q, default, s).SelectMany(l => l);
                Report("plain 1", () => Whole(p, 1));
                Report("plain 2", () => Whole(p, 2));
                Report("flat10 2", () => Whole(Flat(p, 10), 2));
                Report("flat25 1", () => Whole(Flat(p, 25), 1));
                Report("flat25 2", () => Whole(Flat(p, 25), 2));
                Report("tiles 300 x2", () => Tiles(p, 300, 80, 2));
                Report("tiles 300 flat x2", () => Tiles(Flat(p, 20), 300, 80, 2));
                Report("window alone x2", () => WindowsText.Read(p.Cut(new Area(x, y, 200, 160).Within(new(0, 0, p.Width, p.Height))), default, 2).SelectMany(l => l).Select(a => a with { Area = a.Area with { X = a.Area.X + x, Y = a.Area.Y + y } }));
            }
            SetWindowPos(w, 0, 3000, 3000, 0, 0, 0x1);
        }
        foreach (var (name, v) in score) log.WriteLine($"## {name}: {v.Hits}/24, {v.Ms / 12} ms |{v.Missed}");
    }
}
