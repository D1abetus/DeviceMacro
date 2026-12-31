using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class ScreenTextTests
{
    /// <summary>A line of words, each letter 10 wide and 12 high.</summary>
    static ScreenWord[] Line(int x, int y, string text)
    {
        var words = new List<ScreenWord>();
        foreach (string w in text.Split(' '))
        {
            words.Add(new(w, new(x, y, w.Length * 10, 12)));
            x += w.Length * 10 + 10;
        }
        return [.. words];
    }

    static FoundText? Find(string line, string text, bool whole = true) => ScreenText.Find([Line(0, 0, line)], [text], whole);

    [Fact]
    public void Texts_are_found_among_the_read_words()
    {
        Assert.Equal(new Area(40, 0, 70, 12), Assert.Single(Find("The Save As button", "save as")!.Places));
        // Joined and split by the reader.
        Assert.NotNull(Find("SaveAs", "Save as"));
        Assert.NotNull(Find("Set tings", "settings"));
        // Dots and other marks around a word don't make it longer.
        Assert.NotNull(Find("File: (OK)", "ok"));
        Assert.Null(Find("Book tokens", "ok"));
        Assert.Equal([new(20, 0, 20, 12), new(60, 0, 20, 12)], Find("Book tokens", "ok", false)!.Places);
        // A reader without the letter gives it without the dots.
        Assert.NotNull(Find("Hyvaksy", "hyväksy"));
        Assert.NotNull(Find("0K Cancel", "ok"));
        Assert.NotNull(Find("Leve1 lO", "level 10"));
        Assert.Null(Find("I am", "1"));
        Assert.Null(Find("Save", "  "));
        Assert.Equal(2, Find("no no nono", "no")!.Places.Count);
        // The order of the list decides, not the place.
        Assert.Equal("Second", ScreenText.Find([Line(0, 0, "First"), Line(0, 50, "Second")], ["Missing", " Second ", "First"], true)!.Text);
    }

    [Fact]
    public void One_of_many_places_is_chosen()
    {
        Area a = new(200, 11, 20, 12), b = new(50, 10, 20, 12), c = new(120, 100, 20, 12), d = new(300, 200, 20, 12), e = new(20, 202, 20, 12);
        // The mouse is near a and the middle is near c.
        Area? Choose(WhichPlace w) => ScreenText.Choose([a, b, c, d, e], w, new(0, 0, 260, 220), (210, 30));
        // a and b are on the same row, though a is a pixel lower.
        Assert.Equal([b, e, e, d, c, a, null], new[] { WhichPlace.Top, WhichPlace.Bottom, WhichPlace.Left, WhichPlace.Right, WhichPlace.Center, WhichPlace.Mouse, WhichPlace.None }.Select(Choose));
        Assert.NotNull(Choose(WhichPlace.Any));
        Assert.Equal(a, ScreenText.Choose([a], WhichPlace.None, default, null));
    }

    static async Task<(List<string> Log, List<string> Failed)> Play(params MacroStep[] steps)
    {
        var (input, desk, failed) = (new FakeInput(), new FakeDesktop(), new List<string>());
        desk.Lines.AddRange([Line(10, 10, "Play Quit"), Line(110, 60, "Quit Play")]);
        using var player = new MacroPlayer(input) { Desktop = desk };
        player.Failed += (_, why) => failed.Add(why);
        var ended = new TaskCompletionSource();
        player.Ended += _ => ended.TrySetResult();
        player.Press("x", new Macro { Steps = [.. steps] });
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return ([.. input.Log], failed);
    }

    static MacroStep Look(params string[] texts) => new() { Kind = StepKind.FindText, Texts = [.. texts], WholeWords = true, MoveThere = true, TimeoutMs = 10 };
    static MacroStep With(MacroStep s, Action<MacroStep> change) { change(s); return s; }
    static MacroStep Say(string text) => new() { Kind = StepKind.Text, Text = text };

    [Fact]
    public async Task Macros_find_texts_and_move_the_mouse()
    {
        var (log, failed) = await Play(
            Look("nothing", "quit", "play"),
            With(Look("play"), s => s.Which = WhichPlace.Bottom),
            With(Look("play"), s => s.Which = WhichPlace.None),
            With(Look("play"), s => s.Area = SearchArea.Window),
            With(Look("play"), s => (s.Area, s.Region) = (SearchArea.Region, [100, 50, 200, 100])),
            With(Look("play"), s => s.MoveThere = null),
            With(Look("nothing"), s => s.GoOn = true),
            new() { Kind = StepKind.IfText, Texts = ["Quit"] }, Say("there"), new() { Kind = StepKind.Else }, Say("wrong"), new() { Kind = StepKind.EndIf },
            new() { Kind = StepKind.IfText, Texts = ["Gone"], Not = true }, Say("gone"), new() { Kind = StepKind.EndIf },
            Look("Gone", "Away"), Say("never"));
        Assert.Equal(["move:80,16", "move:180,66", "move:180,66", "move:180,66", "text:there", "text:gone"], log);
        Assert.Equal("The text \"Gone\" or \"Away\" was not found on the screen.", Assert.Single(failed));
        Assert.Equal("No text to look for is given.", Assert.Single((await Play(new MacroStep { Kind = StepKind.FindText })).Failed));
    }

    [Fact]
    public void Steps_tell_what_they_look_for()
    {
        var s = With(Look("Accept", "Join"), s => s.Which = WhichPlace.Bottom);
        Assert.Equal("Find the text \"Accept\" or \"Join\" on the screen and move the mouse there", MacroText.Describe(s));
        Assert.Contains("the first from the bottom", MacroText.Details(s));
        var copy = s.Copy();
        copy.Texts!.Add("x");
        Assert.Equal(2, s.Texts!.Count);
    }

    /// <summary>Does nothing off Windows. The GitHub build runs it on Windows.</summary>
    [AvaloniaFact]
    public void Windows_reads_small_text_and_tells_its_place()
    {
        if (!OperatingSystem.IsWindows()) return;
        (string Text, int X, int Y, int Size, IBrush Color)[] all =
        [
            ("Save as", 40, 30, 12, Brushes.White), ("Settings", 300, 31, 13, Brushes.LightGray), ("Cancel", 420, 200, 14, Brushes.White),
            ("Accept", 60, 330, 20, Brushes.Gold), ("Ready check", 250, 330, 28, Brushes.White)
        ];
        var canvas = new Canvas { Width = 640, Height = 400, Background = new SolidColorBrush(Color.Parse("#22262C")) };
        foreach (var (text, x, y, size, color) in all)
        {
            var t = new TextBlock { Text = text, FontSize = size, Foreground = color };
            Canvas.SetLeft(t, x);
            Canvas.SetTop(t, y);
            canvas.Children.Add(t);
        }
        var window = new Window { Width = 640, Height = 400, Content = canvas };
        window.Show();
        using var drawn = new RenderTargetBitmap(new PixelSize(640, 400));
        drawn.Render(canvas);
        var pixels = new byte[640 * 400 * 4];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { drawn.CopyPixels(new PixelRect(0, 0, 640, 400), pin.AddrOfPinnedObject(), pixels.Length, 640 * 4); }
        finally { pin.Free(); }
        var lines = WindowsText.Read(new(640, 400, pixels), default);
        string read = string.Join(" / ", lines.Select(l => string.Join(" ", l)));
        foreach (var (i, (text, x, y, size, _)) in all.Index())
        {
            var block = canvas.Children[i].Bounds;
            Assert.True(ScreenText.Find(lines, [text], true) is { Places: [var p] } && Math.Abs(p.Middle.X - block.Center.X) < 6 && Math.Abs(p.Middle.Y - block.Center.Y) < 6, $"{text} at {block} in: {read}");
        }
        window.Close();
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => WindowsText.Read(new(640, 400, pixels), stopped.Token));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int MessageBoxW(nint owner, string text, string title, uint how);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint FindWindowW(string? kind, string title);
    [DllImport("user32.dll")]
    static extern bool PostMessageW(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll")]
    static extern bool ShowWindow(nint window, int how);
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint how);

    /// <summary>Does nothing off Windows. The GitHub build runs it on Windows.</summary>
    [Fact]
    public async Task Own_windows_are_not_read()
    {
        if (!OperatingSystem.IsWindows()) return;
        const uint onTop = 0x40000, close = 0x10, sameSpot = 0x3;
        const int normal = 1, topmost = -1;
        string title = "DeviceMacro reading test";
        var box = Task.Run(() => MessageBoxW(0, "Pineapple marmalade", title, onTop));
        nint window = 0;
        await Wait.Until(() => (window = FindWindowW(null, title)) != 0, "the message");
        try
        {
            var desk = new WindowsDesktop();
            var all = desk.Screens();
            // A busy computer takes a while to draw the window, and other tests press keys that bring other windows to the front.
            IReadOnlyList<IReadOnlyList<ScreenWord>> lines = [];
            for (int i = 0; i < 20 && ScreenText.Find(lines, ["Pineapple marmalade"], true) == null; i++)
            {
                ShowWindow(window, normal);
                SetWindowPos(window, topmost, 0, 0, 0, 0, sameSpot);
                await Task.Delay(500);
                lines = WindowsText.Read(desk.Look(all), default);
            }
            if (Environment.GetEnvironmentVariable("TRIAL") is { } trial)
            {
                var pic = desk.Look(all);
                string Say(Picture q) => string.Join(" ", WindowsText.Read(q, default).SelectMany(l => l).Select(w => w.Text));
                var made = new List<string>();
                for (int n = 0; n < 3; n++) made.Add("whole: " + Say(pic).Contains("marmalade"));
                foreach (int cut in new[] { 8, 40, 100, 300 }) made.Add($"cut {cut}: " + Say(pic.Cut(new(cut, cut, pic.Width - 2 * cut, pic.Height - 2 * cut))).Contains("marmalade"));
                made.Add("top: " + Say(pic.Cut(new(0, 0, pic.Width, 500))).Contains("marmalade"));
                made.Add("quarter: " + Say(pic.Cut(new(400, 300, 400, 300))));
                File.WriteAllText(Path.Combine(trial, "screen.txt"), pic.ToText() + "\nbox done: " + box.IsCompleted + " shown at " + DeviceMacro.App.Windows.FrontArea() + " " + string.Join(" | ", made) + " windows: " + string.Join(" | ", DeviceMacro.App.Windows.List()));
            }
            Assert.True(ScreenText.Find(lines, ["Pineapple marmalade"], true) != null, "Read: " + string.Join(" / ", lines.Select(l => string.Join(" ", l.Select(w => w.Text)))));
            Assert.Null(ScreenText.Find(desk.ReadText(all), ["Pineapple"], false));
        }
        finally
        {
            PostMessageW(window, close, 0, 0);
            await box.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
