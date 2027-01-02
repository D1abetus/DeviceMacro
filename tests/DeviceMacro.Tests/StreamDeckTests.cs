using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.Tests;

public class StreamDeckTests
{
    static DeckModel Of(int product) => DeckModel.Find(product)!;

    [Fact]
    public void Every_model_has_its_own_product_numbers()
    {
        var all = DeckModel.All.SelectMany(m => m.Products).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.All(DeckModel.All, m => Assert.All(m.Places, k => Assert.True(DeckPlace.IsKey(k))));
        Assert.Equal((15, 6, 32, 10, 24, 54), (Of(0x80).Places.Count(), Of(0x63).Places.Count(), Of(0x6C).Places.Count(), Of(0x9A).Places.Count(), Of(0x84).Places.Count(), Of(0xC6).Places.Count() - 6));
    }

    [Theory]
    [InlineData("1/0,0", true), InlineData("1/15,1", true), InlineData("2/d1-", true), InlineData("2/d6", true), InlineData("1/n2", true), InlineData("1/t4", true)]
    [InlineData("1/16,0", false), InlineData("1/d7", false), InlineData("1/t1+", false), InlineData("0,0", false), InlineData("/0,0", false), InlineData("1/", false), InlineData("1/x", false)]
    public void Places_are_read_from_settings(string id, bool good)
    {
        Assert.Equal(good, DeckPlace.Parse(id) != null);
        if (good) Assert.NotEmpty(DeckPlace.Parse(id)!.Value.Name);
    }

    [Fact]
    public void Key_reports_are_read()
    {
        var mk2 = Of(0x80).Decode([1, 0, 15, 0, 0, 1, .. new byte[13]])!;
        Assert.Equal([1], Enumerable.Range(0, 15).Where(i => mk2.Keys![i]));
        // The first model has no head and counts from the right.
        var first = Of(0x60).Decode([1, 1, .. new byte[14]])!;
        Assert.Equal([4], Enumerable.Range(0, 15).Where(i => first.Keys![i]));
        var mini = Of(0x63).Decode([1, 0, 0, 0, 0, 0, 1])!;
        Assert.Equal([5], Enumerable.Range(0, 6).Where(i => mini.Keys![i]));
        Assert.Null(Of(0x80).Decode([2, 0]));
        Assert.Null(Of(0x84).Decode([1, 3]));
    }

    [AvaloniaFact]
    public async Task Galleon_plays_macros_and_hears_that_the_app_is_there()
    {
        Assert.Same(DeckModel.Galleon, DeckModel.Find(0x1B1C, 0x2B18));
        Assert.Null(DeckModel.Find(0x1B1C, 0x0080));
        Assert.Null(DeckModel.Find(0x0FD9, 0x2B18));
        var (c, _) = With(("1/2,3", Run()), ("1/d2+", Run()), ("1/d1", Run()), ("1/t1", new() { Kind = ActionKind.Clock }));
        var deck = new FakeDeck(0x2B18);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new DeckSession(deck, new DeckPainter(), player, c.DeckSetup(id => id));
        s.Start();
        await Wait.Until(() => deck.Images.Count == 12 && deck.Window != null, "images");
        using (var screen = SKBitmap.Decode(deck.Window)) Assert.Equal((720, 384), (screen.Width, screen.Height));
        using (var key = SKBitmap.Decode(deck.Images[0])) Assert.Equal((160, 160), (key.Width, key.Height));
        deck.Key(11, true);
        deck.Key(11, false);
        await Wait.Until(() => Presses(input) == 1, "key");
        deck.Turn(1, 1);
        await Wait.Until(() => Presses(input) == 2, "dial");
        deck.Dial(0, true);
        deck.Dial(0, false);
        await Wait.Until(() => Presses(input) == 3, "dial press");
        await Wait.Until(() => deck.Features.Count(f => f[0] == 3 && f[1] == 0x27) >= 3, "pings");
    }

    /// <summary>The numbers of the keys of a Stream Dock, from left to right and from the top down.</summary>
    static readonly byte[] DockKeys = [13, 10, 7, 4, 1, 14, 11, 8, 5, 2, 15, 12, 9, 6, 3];

    [Theory, InlineData(0x0300, 0x1001), InlineData(0x0300, 0x1002), InlineData(0x0300, 0x1010), InlineData(0x0300, 0x1020), InlineData(0x5548, 0x6674)]
    public void A_Stream_Dock_is_known_by_its_numbers(int vendor, int product)
    {
        Assert.Same(DeckModel.Dock, DeckModel.Find(vendor, product));
        Assert.True(DeviceScan.IsSupported(vendor, product));
        Assert.False(DeviceScan.IsTested(vendor, product));
        Assert.Null(DeckModel.Find(vendor == 0x0300 ? 0x5548 : 0x0300, product));
        Assert.Null(DeckModel.Find(0x0FD9, product));
    }

    [Fact]
    public async Task Every_key_of_a_Stream_Dock_shows_its_image_and_plays_its_macro()
    {
        var c = Config.Fresh();
        for (int i = 0; i < 15; i++)
        {
            string key = $"{i % 5},{i / 5}";
            c.Macros.Add(new() { Id = key, Name = key, Steps = [new() { Kind = StepKind.Text, Text = key }] });
            c.Current.ButtonsOf(DeviceIds.StreamDeck)[$"1/{key}"] = new() { Kind = ActionKind.Macro, MacroId = key };
        }
        var deck = new FakeDeck(0x1001);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var s = new DeckSession(deck, new DeckPainter(), player, c.DeckSetup(id => id));
        s.Start();
        await Wait.Until(() => deck.Images.Count == 15, "images");
        Assert.Equal("Ajazz AKP153 / Mirabox HSV293S", s.Status.Text);
        Assert.Equal(["DIS 0 0", "CLE 0 255", "STP 0 0"], deck.Commands.Take(3));
        Assert.Contains("LIG 70 0", deck.Commands);
        using (var key = SKBitmap.Decode(deck.Images[13])) Assert.Equal((85, 85), (key.Width, key.Height));
        // Each picture is on its own key.
        for (int i = 0; i < 15; i++) Assert.Equal(new DeckPainter().Key(DeckModel.Dock, new($"1/{i % 5},{i / 5}", DeckLook.FirstColor)), deck.Images[DockKeys[i]]);
        // It never tells that a key came up, so the same key must work twice.
        for (int i = 0; i < 30; i++)
        {
            deck.DockKey(DockKeys[i / 2]);
            await Wait.Until(() => input.Log.Count == i + 1, $"key {i}");
            Assert.Equal($"text:{i / 2 % 5},{i / 2 / 5}", input.Log.Last());
            await Wait.Until(() => !player.IsRunning(MacroPlayer.Slot(s.Device, $"1/{i / 2 % 5},{i / 2 / 5}")), "end");
        }
        deck.DockKey(0);
        deck.DockKey(16);
        await Wait.Until(() => s.Status.Connected, "still there");
        s.Dispose();
        Assert.Equal(30, input.Log.Count);
        Assert.Equal(["CLE 0 255", "STP 0 0"], deck.Commands.TakeLast(2));
        // Nothing was written the way of a Stream Deck, and nothing that stays in its memory.
        Assert.Empty(deck.Features);
        Assert.DoesNotContain(deck.Commands, x => !x.StartsWith("DIS") && !x.StartsWith("CLE") && !x.StartsWith("STP") && !x.StartsWith("LIG") && !x.StartsWith("CON"));
    }

    [Fact]
    public void Images_are_cut_into_reports()
    {
        byte[] image = [.. Enumerable.Range(0, 2500).Select(i => (byte)i)];
        var current = Of(0x80).KeyImage(3, image).ToList();
        Assert.Equal(3, current.Count);
        Assert.All(current, m => Assert.Equal(1024, m.Length));
        Assert.Equal([2, 7, 3, 0, 0xF8, 3, 0, 0], current[0][..8]);
        Assert.Equal([2, 7, 3, 1, 468 & 255, 468 >> 8, 2, 0], current[2][..8]);
        Assert.Equal(image[2032..], current[2][8..476]);

        var mini = Of(0x63).KeyImage(3, image).ToList();
        Assert.Equal(3, mini.Count);
        Assert.Equal([2, 1, 2, 0, 1, 4], mini[2][..6]);
        Assert.Equal(image[2016..], mini[2][16..500]);

        var first = Of(0x60).KeyImage(0, new byte[15606]).ToList();
        Assert.Equal(2, first.Count);
        Assert.All(first, m => Assert.Equal(8191, m.Length));
        Assert.Equal([2, 1, 1, 0, 0, 5], first[0][..6]);
        Assert.Equal([2, 1, 2, 0, 1, 5], first[1][..6]);
    }

    [AvaloniaFact]
    public void Images_are_turned_the_way_each_model_wants()
    {
        // Red top left corner, green top right, blue bottom left.
        using var b = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Bgra8888, SKAlphaType.Opaque));
        b.Erase(SKColors.Black);
        b.SetPixel(0, 0, SKColors.Red);
        b.SetPixel(7, 0, SKColors.Lime);
        b.SetPixel(0, 7, SKColors.Blue);
        (SKColor, SKColor, SKColor) Corners(DeckTurn t)
        {
            using var x = DeckPainter.Turn(b, t);
            return (x.GetPixel(0, 0), x.GetPixel(7, 0), x.GetPixel(0, 7));
        }
        Assert.Equal((SKColors.Red, SKColors.Lime, SKColors.Blue), Corners(DeckTurn.None));
        Assert.Equal((SKColors.Black, SKColors.Blue, SKColors.Lime), Corners(DeckTurn.Half));
        Assert.Equal((SKColors.Lime, SKColors.Black, SKColors.Red), Corners(DeckTurn.Left));
        Assert.Equal((SKColors.Red, SKColors.Blue, SKColors.Lime), Corners(DeckTurn.Mirrored));

        var painter = new DeckPainter();
        foreach (var m in DeckModel.All.Where(m => m.HasImages))
        {
            byte[] key = painter.Key(m, new("Teksti äö 🎵", "#FF0000"));
            using var back = SKBitmap.Decode(key);
            bool side = m.Turn is DeckTurn.Left or DeckTurn.Mirrored;
            Assert.Equal(side ? (m.KeyHeight, m.KeyWidth) : (m.KeyWidth, m.KeyHeight), (back.Width, back.Height));
            Assert.Equal(m.IsBitmap, key[0] == 'B');
            if (m.Kind == DeckModel.Family.Original) Assert.Equal(15606, key.Length);
            Assert.InRange(back.GetPixel(2, 2).Red, 245, 255);
        }
    }

    static (Config, Macro) With(params (string Id, ButtonAction Action)[] buttons)
    {
        var c = Config.Fresh();
        var m = new Macro { Id = "m", Name = "Paste", Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyV" }] };
        c.Macros.Add(m);
        foreach (var (id, a) in buttons) c.Current.ButtonsOf(DeviceIds.StreamDeck)[id] = a;
        return (c, m);
    }

    static ButtonAction Run(string macro = "m") => new() { Kind = ActionKind.Macro, MacroId = macro };

    static int Presses(FakeInput input) => input.Log.Count(l => l.Contains("KeyV") && l.Contains("down", StringComparison.OrdinalIgnoreCase) || l == "+KeyV");

    [AvaloniaFact]
    public async Task Keys_play_macros_and_pages_change()
    {
        var (c, _) = With(("1/1,0", Run()), ("1/2,0", new() { Kind = ActionKind.Page, Page = "2" }), ("2/1,0", new() { Kind = ActionKind.Page, Page = DeckPage.Next }));
        c.Current.AddDeckPage("Second");
        var deck = new FakeDeck();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new DeckSession(deck, new DeckPainter(), player, c.DeckSetup(id => id));
        player.Decks = [s];
        s.Start();
        await Wait.Until(() => deck.Images.Count == 15, "images");
        Assert.Equal((true, "Stream Deck"), (s.Status.Connected, s.Status.Text));
        Assert.Contains(deck.Features, f => f[0] == 3 && f[1] == 8 && f[2] == 70);
        Assert.NotEqual(deck.Images[0], deck.Images[1]);
        Assert.Equal(deck.Images[0], deck.Images[14]);

        deck.Key(1, true);
        deck.Key(1, false);
        await Wait.Until(() => Presses(input) == 1, "the macro");
        var before = deck.Images[1];
        deck.Key(2, true);
        await Wait.Until(() => s.Page == "2", "page 2");
        deck.Key(2, false);
        await Wait.Until(() => !deck.Images[1].SequenceEqual(before), "images of page 2");
        deck.Key(1, true);
        deck.Key(1, false);
        await Wait.Until(() => s.Page == "1", "round to page 1");

        // Only what changed is sent again.
        await Task.Delay(300);
        int count = deck.ImageCount;
        c.Current.SetDeckLook(new("1", "4,2"), new() { Label = "Hei" });
        s.SetUp(c.DeckSetup(id => id));
        await Wait.Until(() => deck.ImageCount == count + 1, "one image");

        deck.Present = false;
        await Wait.Until(() => !s.Status.Present, "unplugged");
        deck.Images.Clear();
        deck.Present = true;
        await Wait.Until(() => s.Status.Connected && deck.Images.Count == 15, "back again");
    }

    [AvaloniaFact]
    public async Task Dials_and_touch_strip_play_macros()
    {
        var (c, _) = With(("1/d1+", Run()), ("1/d2", Run()), ("1/t4", Run()));
        c.Current.AddDeckPage("Second");
        var deck = new FakeDeck(0x0084);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new DeckSession(deck, new DeckPainter(), player, c.DeckSetup(id => id));
        s.Start();
        await Wait.Until(() => deck.Images.Count == 8 && deck.Window != null, "images");
        using (var strip = SKBitmap.Decode(deck.Window)) Assert.Equal((800, 100), (strip.Width, strip.Height));
        // Quick notches are all played, although each macro takes a moment.
        deck.Turn(0, 3);
        await Wait.Until(() => Presses(input) == 3, "three notches");
        deck.Turn(0, -2);
        deck.Dial(1, true);
        deck.Dial(1, false);
        await Wait.Until(() => Presses(input) == 4, "a press");
        deck.Touch(790);
        await Wait.Until(() => Presses(input) == 5, "a touch");
        deck.Touch(10);
        deck.Swipe(700, 100);
        await Wait.Until(() => s.Page == "2", "a swipe");
        deck.Swipe(100, 700);
        await Wait.Until(() => s.Page == "1", "a swipe back");
        Assert.Equal(5, Presses(input));
    }

    [AvaloniaFact]
    public async Task Each_key_plays_the_macro_its_own_way()
    {
        ButtonAction As(RepeatMode mode) => new() { Kind = ActionKind.Macro, MacroId = "m", Repeat = mode, RepeatDelayMs = 10 };
        var (c, _) = With(("1/0,0", As(RepeatMode.Once)), ("1/1,0", As(RepeatMode.WhileHeld)), ("1/d1+", As(RepeatMode.WhileHeld)));
        var deck = new FakeDeck(0x0084);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new DeckSession(deck, new DeckPainter(), player, c.DeckSetup(id => id));
        s.Start();
        await Wait.Until(() => deck.Window != null, "images");
        deck.Key(0, true);
        await Wait.Until(() => Presses(input) == 1, "once");
        await Task.Delay(500);
        Assert.Equal(1, Presses(input));
        deck.Key(0, false);
        deck.Key(1, true);
        await Wait.Until(() => Presses(input) >= 4, "repeating");
        deck.Key(1, false);
        await Wait.Until(() => !player.AnyRunning(DeviceIds.StreamDeck), "the end");
        int before = Presses(input);
        deck.Turn(0, 1);
        await Wait.Until(() => Presses(input) == before + 1, "one notch");
        await Task.Delay(500);
        Assert.Equal(before + 1, Presses(input));
    }

    [AvaloniaFact]
    public async Task Touch_keys_of_the_Neo_change_pages()
    {
        var (c, _) = With();
        c.Current.AddDeckPage("Second");
        c.Current.AddDeckPage("Third");
        var deck = new FakeDeck(0x009A);
        using var player = new MacroPlayer(new FakeInput());
        using var s = new DeckSession(deck, new DeckPainter(), player, c.DeckSetup(id => id));
        player.Decks = [s];
        s.Start();
        await Wait.Until(() => deck.Window != null, "window");
        Assert.Contains(deck.Features, f => f[1] == 6 && f[2] == 9 && f[3] > 0);
        deck.Key(9, true);
        deck.Key(9, false);
        await Wait.Until(() => s.Page == "2", "next");
        deck.Key(8, true);
        deck.Key(8, false);
        await Wait.Until(() => s.Page == "1", "previous");
    }

    /// <summary>8 x 8 pixels: all red for 100 ms, then the left half blue for 200 ms and red again, then the right half green without a time.</summary>
    internal const string Gif = "R0lGODlhCAAIAJEAAP8AAAAA/wD/AAAAACH5BAUKAAMALAAAAAAIAAgAAAIlBAgQIECAAAECBAgQIECAAAECBAgQIECAAAECBAgQIECAAAECBQAh+QQNFAADACwAAAAABAAIAAACE0yYMGHChAkTJkyYMGHChAkTJgUAIfkEBQAAAwAsBAAAAAQACAAAAhOUKFGiRIkSJUqUKFGiRIkSJUoFADs=";

    internal static string GifFile()
    {
        string file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.gif");
        File.WriteAllBytes(file, Convert.FromBase64String(Gif));
        return file;
    }

    [AvaloniaFact]
    public async Task Animations_move_at_their_own_speed()
    {
        string file = GifFile();
        Assert.True(DeckAnimation.CanPlay(file));
        var a = new DeckAnimation(file);
        await a.Loading;
        Assert.Equal([0, 0, 1, 1, 2, 2, 0], new long[] { 0, 99, 100, 299, 300, 399, 400 }.Select(t => a.FrameAt(t)!.Value));
        (SKColor, SKColor) Colors(int frame)
        {
            using var b = a.Frame(frame)!;
            return (b.GetPixel(1, 3), b.GetPixel(6, 3));
        }
        Assert.Equal((SKColors.Red, SKColors.Red), Colors(0));
        Assert.Equal((SKColors.Blue, SKColors.Red), Colors(1));
        Assert.Equal((SKColors.Red, SKColors.Lime), Colors(2));
        Assert.Null(a.Frame(3));

        string name = DeckPainter.Keep(file)!;
        File.Delete(file);
        Assert.EndsWith(".gif", name);
        var (c, _) = With();
        c.Current.AddDeckPage("Second");
        c.Current.SetDeckLook(new("1", "1,0"), new() { Image = name });
        var deck = new FakeDeck(0x006C);
        using var player = new MacroPlayer(new FakeInput());
        using var s = new DeckSession(deck, new DeckPainter(), player, c.DeckSetup(id => id));
        s.Start();
        var seen = new HashSet<string>();
        await Wait.Until(() => { if (deck.Images.TryGetValue(1, out var i)) seen.Add(Convert.ToBase64String(i)); return seen.Count == 3; }, "three images");

        // Nothing moves on another page.
        s.GoToPage("2");
        await Task.Delay(300);
        int count = deck.ImageCount;
        await Task.Delay(400);
        Assert.Equal(count, deck.ImageCount);
    }

    [Fact]
    public void Clock_follows_the_formats_of_the_computer()
    {
        var t = new DateTime(2026, 12, 29, 21, 5, 7);
        try
        {
            DeckClock.UseFormats(null, null, null);
            Assert.Equal("21:05", DeckClock.Text(ClockStyle.Time, "", t));
            DeckClock.UseFormats("H.mm", "H.mm.ss", "d.M.yyyy"); // Finland
            Assert.Equal("21.05\nTue 29.12.", DeckClock.Text(ClockStyle.Date, "", t));
            Assert.Equal("21.05.07\nKoti", DeckClock.Text(ClockStyle.Seconds, "Koti", t));
            DeckClock.UseFormats("h:mm tt", "h:mm:ss tt", "M/d/yyyy"); // United States
            Assert.Equal("9:05\nPM", DeckClock.Text(ClockStyle.Time, "", t));
            Assert.Equal("9:05 PM\nTue 12/29", DeckClock.Text(ClockStyle.Date, "", t));
            DeckClock.UseFormats("HH:mm", "HH:mm:ss", "yyyy-MM-dd");
            Assert.Equal("21:05\nTue 12-29", DeckClock.Text(ClockStyle.Date, "", t));
            DeckClock.UseFormats("%", "", "yyyy");
            Assert.Equal("21:05\nTue 29.12.", DeckClock.Text(ClockStyle.Date, "", t));
        }
        finally { DeckClock.UseFormats(null, null, null); }
    }

    [AvaloniaFact]
    public async Task Clock_moves_on_the_key()
    {
        var (c, _) = With(("1/0,0", new() { Kind = ActionKind.Clock, Clock = ClockStyle.Time }));
        c = Config.Parse(c.ToJson());
        var time = new DateTime(2026, 12, 29, 21, 5, 58);
        var deck = new FakeDeck(0x006C);
        using var player = new MacroPlayer(new FakeInput());
        using var s = new DeckSession(deck, new DeckPainter(), player, c.DeckSetup(id => id)) { Now = () => time };
        s.Start();
        await Wait.Until(() => deck.Images.Count == 32, "images");
        await Task.Delay(200);
        int count = deck.ImageCount;
        var before = deck.Images[0];
        time = time.AddSeconds(1); // the same minute
        await Task.Delay(200);
        Assert.Equal(count, deck.ImageCount);
        time = time.AddSeconds(1);
        await Wait.Until(() => deck.ImageCount == count + 1, "the next minute");
        Assert.NotEqual(before, deck.Images[0]);
        deck.Key(0, true); // only shows
        deck.Key(0, false);
    }

    sealed class FakeLoad : ILoadMeter
    {
        public int? Cpu = 37;
        public int? Value(Load what) => what switch { Load.Cpu => Cpu, Load.Gpu => null, Load.GpuTemperature => 58, _ => 64 };
    }

    [AvaloniaFact]
    public async Task Load_of_the_computer_is_shown()
    {
        ButtonAction Watch(Load l) => new() { Kind = ActionKind.Load, Load = l };
        var (c, _) = With(("1/0,0", Watch(Load.Cpu)), ("1/1,0", Watch(Load.Gpu)), ("1/2,0", Watch(Load.Ram)), ("1/3,0", Watch(Load.GpuTemperature)));
        c = Config.Parse(c.ToJson());
        c.Current.SetDeckLook(new("1", "2,0"), new() { Label = "Muisti" });
        var deck = new FakeDeck(0x006C);
        var load = new FakeLoad();
        using var player = new MacroPlayer(new FakeInput());
        using var s = new DeckSession(deck, new DeckPainter(), player, c.DeckSetup(id => id)) { Meter = load };
        string Text(string key) => s.FaceOf(new("1", key)).Text;
        Assert.Equal(("37%\nCPU", "–\nGPU", "64%\nMuisti", "58°\nGPU"), (Text("0,0"), Text("1,0"), Text("2,0"), Text("3,0")));
        s.Start();
        await Wait.Until(() => deck.Images.Count == 32, "images");
        await Task.Delay(150);
        int count = deck.ImageCount;
        load.Cpu = 100;
        await Wait.Until(() => deck.ImageCount == count + 1, "the new number");
        await Task.Delay(150);
        Assert.Equal(count + 1, deck.ImageCount);
    }

    [Fact]
    public void Graphics_card_is_as_busy_as_its_busiest_part()
    {
        Assert.Null(WindowsLoad.BusiestEngine([]));
        Assert.Equal(45, WindowsLoad.BusiestEngine([("pid_1_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 30), ("pid_2_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 15), ("pid_1_luid_0x0_0x1_phys_0_eng_1_engtype_Copy", 40)]));
    }

    /// <summary>Only runs on Windows. The graphics card may stay unknown, because GitHub's computer may not have one.</summary>
    [Fact]
    public async Task Windows_tells_how_busy_it_is()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var load = new WindowsLoad();
        await Wait.Until(() => load.Value(Load.Cpu) != null && load.Value(Load.Ram) != null, "the counters of Windows");
        Assert.InRange(load.Value(Load.Cpu)!.Value, 0, 100);
        Assert.InRange(load.Value(Load.Ram)!.Value, 1, 100);
        // A macro waits for the first numbers, and does not wait for what this computer has not.
        using var other = new WindowsLoad();
        Assert.InRange((await other.Ask(Load.Cpu, default))!.Value, 0, 100);
        long start = Environment.TickCount64;
        Assert.True(await other.Ask(Load.GpuTemperature, default) is null or (>= 1 and <= 150));
        Assert.InRange(Environment.TickCount64 - start, 0, 2000);
        if (load.Value(Load.GpuTemperature) is { } degrees) Assert.InRange(degrees, 1, 150);
    }

    [AvaloniaTheory]
    [InlineData(0x006C), InlineData(0x009A), InlineData(0x0084), InlineData(0x2B18)]
    public async Task Stealth_darkens_everything_and_keys_still_work(int product)
    {
        var (c, _) = With(("1/0,0", new() { Kind = ActionKind.Stealth }), ("1/1,0", Run()), ("1/t1", new() { Kind = ActionKind.Clock }));
        c.Current.AddDeckPage("Second");
        var deck = new FakeDeck(product);
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        using var s = new DeckSession(deck, new DeckPainter(), player, c.DeckSetup(id => id));
        player.Decks = [s];
        s.Start();
        int keys = deck.Model.KeyCount;
        await Wait.Until(() => deck.Images.Count == keys && (deck.Model.WindowWidth == 0 || deck.Window != null), "images");
        var (first, window) = (deck.Images[0], deck.Window);
        int Brightness() => deck.Features.Last(f => f[0] == 3 && f[1] == 8)[2];
        void Tap(int key)
        {
            deck.Key(key, true);
            deck.Key(key, false);
        }
        Tap(0);
        await Wait.Until(() => s.Stealth && Brightness() == 0 && deck.Images.Values.All(i => i.SequenceEqual(deck.Images[keys - 1])), "darkness");
        if (window != null) await Wait.Until(() => !deck.Window!.SequenceEqual(window), "a dark window");
        if (deck.Model.TouchKeys > 0) await Wait.Until(() => deck.Features.Last(f => f[1] == 6)[3..6].All(b => b == 0), "dark touch keys");
        Tap(1);
        await Wait.Until(() => Presses(input) == 1, "a macro in the dark");
        Tap(0);
        await Wait.Until(() => !s.Stealth && Brightness() == 70 && deck.Images[0].SequenceEqual(first), "light again");
    }

    [AvaloniaFact]
    public async Task Counter_stopwatch_and_timer_run_on_their_keys()
    {
        var (c, _) = With(("1/0,0", new() { Kind = ActionKind.Counter, Tool = "c" }), ("1/1,0", new() { Kind = ActionKind.Stopwatch, Tool = "s" }),
            ("1/2,0", new() { Kind = ActionKind.Timer, Tool = "t", Seconds = 90 }), ("1/t4", new() { Kind = ActionKind.Counter, Tool = "strip" }));
        c.Current.SetDeckLook(new("1", "0,0"), new() { Label = "Voitot" });
        var time = new DateTimeOffset(2026, 12, 29, 21, 0, 0, TimeSpan.Zero);
        var deck = new FakeDeck(0x0084);
        using var player = new MacroPlayer(new FakeInput());
        using var s = new DeckSession(deck, new DeckPainter(), player, c.DeckSetup(id => id)) { Now = () => time };
        int rang = 0;
        s.Tallied += (id, t) => { lock (c) c.DeckTallies[id] = t; };
        s.TimeIsUp += () => rang++;
        string Text(string key) => s.FaceOf(new("1", key)).Text.Trim();
        bool Active(string key) => s.FaceOf(new("1", key)).Active;
        async Task Tap(int key)
        {
            deck.Key(key, true);
            await Task.Delay(60);
            deck.Key(key, false);
            await Task.Delay(100);
        }
        s.Start();
        await Wait.Until(() => deck.Images.Count == 8, "images");
        Assert.Equal(("0\nVoitot", "0:00", "1:30"), (Text("0,0"), Text("1,0"), Text("2,0")));

        await Tap(0);
        await Tap(0);
        Assert.Equal("2\nVoitot", Text("0,0"));
        s.SetUp(c.DeckSetup(id => id)); // other changes don't touch it
        Assert.Equal("2\nVoitot", Text("0,0"));
        deck.Key(0, true);
        await Wait.Until(() => Text("0,0") == "0\nVoitot", "holding starts over");
        deck.Key(0, false);
        await Task.Delay(100);
        Assert.Equal("0\nVoitot", Text("0,0")); // letting go does not count

        await Tap(1);
        Assert.True(Active("1,0"));
        time = time.AddMilliseconds(61_900);
        Assert.Equal("1:01", Text("1,0"));
        await Tap(1);
        time = time.AddMinutes(5);
        Assert.Equal(("1:01", false), (Text("1,0"), Active("1,0")));
        await Tap(1);
        time = time.AddHours(1);
        Assert.Equal("1:01:01", Text("1,0"));
        deck.Key(1, true);
        await Wait.Until(() => Text("1,0") == "0:00" && !Active("1,0"), "the stopwatch at its start");
        deck.Key(1, false);
        await Task.Delay(100);
        Assert.False(Active("1,0"));

        await Tap(2);
        time = time.AddMilliseconds(500);
        Assert.Equal("1:30", Text("2,0"));
        time = time.AddSeconds(60);
        Assert.Equal("0:30", Text("2,0"));
        Assert.Equal(0, rang);
        time = time.AddSeconds(31).AddMilliseconds(100);
        await Wait.Until(() => rang == 1, "the alarm");
        Assert.Equal("0:00", Text("2,0"));
        bool lit = Active("2,0");
        time = time.AddMilliseconds(500);
        Assert.NotEqual(lit, Active("2,0"));
        await Task.Delay(150);
        Assert.Equal(1, rang);
        await Tap(2); // a press ends the blinking
        Assert.Equal(("1:30", false), (Text("2,0"), Active("2,0")));

        deck.Touch(750);
        await Wait.Until(() => Text("t4") == "1", "the strip");
        deck.Touch(750, hold: true);
        await Wait.Until(() => Text("t4") == "0", "the strip at 0");
    }

    [Fact]
    public void Counters_are_saved_until_their_key_is_gone()
    {
        var (c, _) = With(("1/0,0", new() { Kind = ActionKind.Counter, Tool = "c" }), ("1/1,0", new() { Kind = ActionKind.Timer, Tool = "t", Seconds = 60 }));
        var start = new DateTimeOffset(2026, 12, 29, 21, 0, 0, TimeSpan.Zero);
        c.DeckTallies["c"] = new(7);
        c.DeckTallies["t"] = new(0, start, 60);
        c.DeckTallies["gone"] = new(3);
        c = Config.Parse(c.ToJson());
        Assert.Equal(["c", "t"], c.DeckTallies.Keys.Order());
        Assert.Equal(new DeckTally(7), c.DeckTallies["c"]);
        Assert.True(c.DeckTallies["t"].IsOver(start.AddSeconds(60)));
        Assert.False(c.DeckTallies["t"].IsOver(start.AddSeconds(59)));
        Assert.Empty(Config.Parse("""{"DeckTallies":null}""").DeckTallies);
    }

    [AvaloniaFact]
    public async Task Page_indicator_shows_the_open_page()
    {
        var indicator = new ButtonAction { Kind = ActionKind.Page, Page = DeckPage.Indicator };
        var (c, _) = With(("1/0,0", indicator), ("2/0,0", indicator), ("2/1,0", new() { Kind = ActionKind.Page, Page = DeckPage.Previous }));
        c.Current.AddDeckPage("Games");
        c.Current.SetDeckLook(new("2", "0,0"), new() { Label = "Pelit" });
        var deck = new FakeDeck();
        using var player = new MacroPlayer(new FakeInput());
        using var s = new DeckSession(deck, new DeckPainter(), player, c.DeckSetup(id => id));
        player.Decks = [s];
        Assert.Equal("1/2\nMain", s.FaceOf(new("1", "0,0")).Text);
        Assert.Equal("2/2\nPelit", s.FaceOf(new("2", "0,0")).Text);
        c.Current.AddDeckPage("Third");
        s.SetUp(c.DeckSetup(id => id));
        Assert.Equal("1/3\nMain", s.FaceOf(new("1", "0,0")).Text);
        s.Start();
        await Wait.Until(() => deck.Images.Count == 15, "images");
        s.GoToPage("2");
        deck.Key(0, true); // only shows
        deck.Key(0, false);
        await Task.Delay(150);
        Assert.Equal("2", s.Page);
        deck.Key(1, true);
        await Wait.Until(() => s.Page == "1", "previous");
    }

    [Fact]
    public void Pages_and_looks_are_saved_and_repaired()
    {
        var (c, _) = With(("1/0,0", Run()));
        var p = c.Current;
        var two = p.AddDeckPage("Games");
        p.SetDeckLook(new("1", "0,0"), new() { Label = "A", Image = "x.png" });
        p.SwapDeckKeys(new("1", "0,0"), new("2", "4,2"));
        c = Config.Parse(c.ToJson());
        p = c.Current;
        Assert.Equal("A", p.DeckLookOf(new("2", "4,2"))!.Label);
        Assert.Null(p.DeckLookOf(new("1", "0,0")));
        Assert.Equal("m", p.ButtonsOf(DeviceIds.StreamDeck)["2/4,2"].MacroId);
        string saved = p.SaveDeck();
        p.DeleteDeckPage(p.DeckPages[1]);
        Assert.Empty(p.ButtonsOf(DeviceIds.StreamDeck));
        p.RestoreDeck(saved);
        Assert.Equal("Games", p.DeckPages[1].Name);

        c = Config.Parse("""{"Profiles":[{"Name":"x","DeckPages":[{"Id":"3","Keys":{"0,0":{"Label":null,"Color":"zz"},"99,1":{},"1,1":null}},{"Id":""}]}],"DeckBrightness":400}""");
        Assert.Equal((100, "3"), (c.DeckBrightness, Assert.Single(c.Current.DeckPages).Id));
        Assert.Equal(new DeckLook(), Assert.Single(c.Current.DeckPages[0].Keys).Value);
        Assert.Single(Config.Parse("""{"Profiles":[{"Name":"x","DeckPages":null}]}""").Current.DeckPages);
    }

    [Theory]
    [InlineData("0,0", "2,1 d1", "2,1<0 d1<0")] // one for each
    [InlineData("1,1 2,1 1,2", "3,0", "3,0<0 4,0<1 3,1<2")]
    [InlineData("1,1 2,2", "4,3 0,3", "0,3<0 1,4<1")]
    [InlineData("0,0 d1", "1,0", "1,0<0 d1<1")] // a dial has only its own place
    [InlineData("d1 d2", "0,0", "d1<0 d2<1")]
    public void Copied_keys_keep_their_places_beside_each_other(string copied, string chosen, string places) =>
        Assert.Equal(places, string.Join(" ", KeyCopy.Places(copied.Split(' '), chosen.Split(' ')).Select(p => $"{p.To}<{p.Copied}")));

    [Fact]
    public void Keys_are_black_until_a_color_is_chosen()
    {
        // From 0.25.0 or older, where a text was saved together with the old first color.
        var c = Config.Parse("""{"Profiles":[{"Name":"x","DeckPages":[{"Id":"1","Keys":{"0,0":{"Label":"A","Color":"#1E3A5F"},"1,0":{"Label":"B","Color":"#B91C1C"}}}]}]}""");
        c.Current.ButtonsOf(DeviceIds.StreamDeck)["1/2,0"] = new() { Kind = ActionKind.Clock };
        var faces = c.DeckSetup(_ => "").Pages[0].Faces;
        Assert.Equal(("#000000", "#B91C1C", "#000000"), (faces["0,0"].Color, faces["1,0"].Color, faces["2,0"].Color));

        // Chosen afterwards, the old color stays.
        c.Current.SetDeckLook(new("1", "0,0"), new() { Label = "A", Color = "#1E3A5F" });
        Assert.Equal("#1E3A5F", Config.Parse(c.ToJson()).Current.DeckLookOf(new("1", "0,0"))!.Color);
    }
}

public partial class UiTests
{
    [AvaloniaTheory]
    [InlineData(0x0080, "mk2"), InlineData(0x0084, "plus"), InlineData(0x009A, "neo"), InlineData(0x006C, "xl")]
    public async Task Stream_Deck_has_its_own_tab(int product, string shot)
    {
        File.Delete(Paths.Config);
        var deck = new FakeDeck(product);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput(), deck: deck);
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        Button? Tab()
        {
            Dispatcher.UIThread.RunJobs();
            return w.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && ToolTip.GetTip(b) as string == "Stream Deck");
        }
        await Wait.Until(() => model.StreamDeck!.Status.Connected && Tab() != null, "the tab");
        // The folder is made a moment after the connection, from the deck's own thread.
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Config.Folders.Any(f => f.Id == DeviceIds.StreamDeck); }, "the folder");
        Press(Tab()!);
        var page = w.StreamDeck!;
        Assert.True(page.IsEffectivelyVisible);
        Assert.Same(deck.Model, page.View.Model);
        Assert.Equal("Stream Deck", model.Config.Folders.Single(f => f.Id == DeviceIds.StreamDeck).Name);

        Avalonia.Point At(string key) => page.View.TranslatePoint(page.View.PointOf(key), w)!.Value;
        void ClickKey(string key)
        {
            // A choice closes the menu. Choose leaves it open, and it can be over the small keys of the XL.
            page.Buttons.CloseMenu();
            w.MouseDown(At(key), Avalonia.Input.MouseButton.Left);
            w.MouseUp(At(key), Avalonia.Input.MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        void Look(string key, DeckLook look) { model.Profile.SetDeckLook(new(model.StreamDeck!.Page, key), look); model.Touch(); }

        Press(page.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First(b => b.Content as string == "Stealth"));
        Assert.True(model.StreamDeck!.Stealth);
        model.StreamDeck.ToggleStealth();
        ClickKey("1,0");
        Assert.Equal("1/1,0", page.Buttons.Button);
        Shot(w, $"70-streamdeck-{shot}-menu");
        Choose(page.Buttons, "Media buttons", "Play or pause");
        ClickKey("2,0");
        Choose(page.Buttons, "Shortcuts", "Copy (Ctrl + C)");
        ClickKey("3,0");
        Choose(page.Buttons, "Pages", "Next page");
        Assert.Equal("Next page", MacroText.Describe(model.Config, DeviceIds.StreamDeck, "1/3,0", ""));
        page.Buttons.CloseMenu();
        Click(w, "+ Page");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("2", model.StreamDeck!.Page);
        model.StreamDeck.GoToPage("1");
        Dispatcher.UIThread.RunJobs();

        // A picture is copied, so that the original can go.
        string file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
        using (var b = new SKBitmap(500, 400))
        {
            b.Erase(SKColors.Orange);
            using (var canvas = new SKCanvas(b)) canvas.DrawCircle(250, 200, 120, new SKPaint { Color = SKColors.White, IsAntialias = true });
            using var data = b.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(file, data.ToArray());
        }
        page.SetPicture(new("1", "0,0"), file);
        File.Delete(file);
        string image = model.Profile.DeckLookOf(new("1", "0,0"))!.Image!;
        Assert.True(File.Exists(Path.Combine(Paths.DeckImages, image)));
        Look("0,0", model.Profile.DeckLookOf(new("1", "0,0"))! with { Label = "OBS" });
        Look("0,1", new() { Label = "Avaa sähköposti", Color = "#15803D" });
        Look("1,1", new() { Label = "Mikrofoni", Color = "#EAB308" });
        ClickKey("2,1");
        Choose(page.Buttons, "Pages", "Page indicator");
        Assert.Equal("1/2\nMain", page.View.FaceOf("2,1").Text);
        if (deck.Model.HasStrip)
        {
            ClickKey("d1+");
            Choose(page.Buttons, "Media buttons", "Volume up");
            ClickKey("t1");
            Choose(page.Buttons, "Media buttons", "Mute");
            Look("t2", new() { Label = "Kirkkaus", Color = "#7C3AED" });
            Assert.Equal("Dial 1 right", new DeckPlace("1", "d1+").Name);
        }
        // The way of pressing is chosen with the macro, and a dial can't be held.
        model.Config.Macros.Add(new() { Id = "x", Name = "X", Folder = DeviceIds.StreamDeck, Steps = [new() { Kind = StepKind.KeyPress, Key = "KeyX" }] });
        foreach (string key in deck.Model.Dials > 0 ? ["3,1", "d2+"] : new[] { "3,1" })
        {
            model.Profile.ButtonsOf(DeviceIds.StreamDeck)[$"1/{key}"] = new() { Kind = ActionKind.Macro, MacroId = "x" };
            model.Touch();
            ClickKey(key);
            page.Buttons.CloseMenu();
            page.Buttons.OpenMacros();
            Dispatcher.UIThread.RunJobs();
            var ways = page.GetVisualDescendants().OfType<ComboBox>().Where(b => b.IsEffectivelyVisible).Select(b => b.ItemCount);
            Assert.Contains(key == "3,1" ? 4 : 2, ways);
            Shot(w, $"72-streamdeck-{shot}-way-{(key == "3,1" ? "key" : "dial")}");
            Click(w, "← Back");
            model.Profile.ButtonsOf(DeviceIds.StreamDeck).Remove($"1/{key}");
            model.Touch();
        }
        ClickKey("1,0");
        Choose(page.Buttons, "Clock, timer and counter", "Clock", "Time and date");
        page.Buttons.CloseMenu();
        ClickKey("2,0");
        Choose(page.Buttons, "Clock, timer and counter", "Clock", "Time with seconds");
        Assert.Equal("Clock: time with seconds", MacroText.Describe(model.Config, DeviceIds.StreamDeck, "1/2,0", ""));
        Assert.Matches(@"^\d+:\d\d:\d\d$", page.View.FaceOf("2,0").Text);
        ClickKey("3,0");
        Choose(page.Buttons, "Clock, timer and counter", "Clock", "Time");
        page.Buttons.CloseMenu(); // it covers the key below
        Shot(w, $"74-streamdeck-{shot}-clock");
        foreach (var (key, choice) in new[] { ("1,0", "Stopwatch"), ("2,0", "Timer"), ("3,0", "Counter") })
        {
            ClickKey(key);
            Choose(page.Buttons, choice == "Timer" ? ["Clock, timer and counter", choice, "25 minutes"] : ["Clock, timer and counter", choice]);
            page.Buttons.CloseMenu();
        }
        deck.Key(3, true);
        deck.Key(3, false);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Config.DeckTallies.Values.Any(t => t.Value == 1); }, "the count in the settings");
        Assert.Equal("25:00", page.View.FaceOf("2,0").Text.Trim());
        ClickKey("2,0");
        page.Buttons.CloseMenu();
        page.View.Update();
        Shot(w, $"75-streamdeck-{shot}-timer");
        // A copy counts by itself.
        ClickKey("3,0");
        page.Buttons.CloseMenu();
        Click(w, "Copy", last: true);
        ClickKey("1,0");
        page.Buttons.CloseMenu();
        Click(w, "Paste");
        Assert.Equal(("0", "1"), (page.View.FaceOf("1,0").Text.Trim(), page.View.FaceOf("3,0").Text.Trim()));
        ClickKey("3,0");
        page.Buttons.CloseMenu();
        Click(w, "Reset");
        Assert.Equal("0", page.View.FaceOf("3,0").Text.Trim());
        ClickKey("1,0");
        Choose(page.Buttons, "CPU, GPU and RAM", "GPU %");
        Assert.Equal("GPU load", MacroText.Describe(model.Config, DeviceIds.StreamDeck, "1/1,0", ""));
        page.Buttons.CloseMenu();
        ClickKey("3,1");
        var pages = w.GetVisualDescendants().OfType<MenuItem>().First(i => i.Header as string == "Pages");
        pages.Open();
        Dispatcher.UIThread.RunJobs();
        Shot(w, $"73-streamdeck-{shot}-pages");
        Choose(page.Buttons, "Pages", "Go to page", "Page 2");
        Assert.Equal("Page 2", MacroText.Describe(model.Config, DeviceIds.StreamDeck, "1/3,1", ""));
        page.SetPicture(new("1", "3,1"), StreamDeckTests.GifFile());
        await Wait.Until(() => page.View.FaceOf("3,1").Frame == 1, "the animation in the window");
        page.SetPicture(new("1", "2,1"), Paths.Config + "none.png");
        Assert.Contains("can't be read", model.Notice);
        Click(w, "Dismiss");
        ClickKey("0,1");
        page.Buttons.CloseMenu();
        await Wait.Until(() => deck.Images.Count == deck.Model.KeyCount && deck.Images[0].Length > 0, "images");
        page.View.Update();
        Shot(w, $"71-streamdeck-{shot}");

        // Dragging swaps, and undo brings it back.
        w.MouseDown(At("0,0"), Avalonia.Input.MouseButton.Left);
        w.MouseMove(At("2,1"));
        w.MouseMove(At("2,1") + new Avalonia.Point(2, 2));
        w.MouseUp(At("2,1"), Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(image, model.Profile.DeckLookOf(new("1", "2,1"))!.Image);
        Click(w, "Undo");
        Assert.Equal(image, model.Profile.DeckLookOf(new("1", "0,0"))!.Image);
        Assert.Null(model.Profile.DeckLookOf(new("1", "2,1")));

        // Many keys with Ctrl, or with a box that begins beside them.
        void Press2(string key, Avalonia.Input.MouseButton button, Avalonia.Input.RawInputModifiers with = Avalonia.Input.RawInputModifiers.None)
        {
            w.MouseDown(At(key), button, with);
            w.MouseUp(At(key), button, with);
            Dispatcher.UIThread.RunJobs();
        }
        DeckLook? LookAt(string key) => model.Profile.DeckLookOf(new("1", key));
        page.View.Select("0,0");
        Press2("1,1", Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.Control);
        Assert.Equal(["0,0", "1,1"], page.View.Group.Order());
        Press2("1,1", Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.Control);
        Assert.Equal(["0,0"], page.View.Group);
        var (a, b2) = (At("0,0"), At("1,1"));
        var start = a - (At("1,0") - a) * 0.5 - (At("0,1") - a) * 0.5;
        w.MouseDown(start, Avalonia.Input.MouseButton.Left);
        w.MouseMove(a);
        w.MouseMove(b2);
        w.MouseUp(b2, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["0,0", "0,1", "1,0", "1,1"], page.View.Group.Order());
        string looks = model.Config.ToJson();
        Press(page.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == "Green" && b.IsEffectivelyVisible));
        Assert.All(page.View.Group, k => Assert.Equal("#15803D", LookAt(k)!.Color));
        Assert.Equal(image, LookAt("0,0")!.Image);
        Shot(w, $"76-streamdeck-{shot}-many");
        Click(w, "Undo");
        Assert.NotEqual("#15803D", LookAt("1,1")!.Color);

        // The right mouse button has the same choices as on the Launchpad, and keeps the chosen keys.
        void Right(string key, string choice)
        {
            Press2(key, Avalonia.Input.MouseButton.Right);
            var items = w.GetVisualDescendants().OfType<MenuItem>().Where(i => i.IsEffectivelyVisible).ToList();
            Assert.Equal(["Undo", "Copy", "Cut", "Paste", "Clear", "Select all"], items.Select(i => i.Header as string));
            if (choice == "Cut") Shot(w, $"77-streamdeck-{shot}-right-click");
            items.Single(i => i.Header as string == choice).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            w.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
        }
        var tally = model.Profile.ButtonsOf(DeviceIds.StreamDeck)["1/3,0"].Tool;
        page.View.SelectMany(["2,0", "3,0"]);
        Right("3,0", "Cut");
        Assert.False(model.Profile.ButtonsOf(DeviceIds.StreamDeck).ContainsKey("1/3,0"));
        Right("0,1", "Paste");
        // Moved, not copied, so the counter goes on.
        Assert.Equal(tally, model.Profile.ButtonsOf(DeviceIds.StreamDeck)["1/1,1"].Tool);
        page.View.SelectMany(["0,1", "1,1"]);
        Right("1,1", "Clear");
        Assert.Equal((null, null), (LookAt("0,1"), LookAt("1,1")));
        for (int i = 0; i < 3; i++) Click(w, "Undo");
        Assert.Equal("Mikrofoni", LookAt("1,1")!.Label);
        Assert.Equal(tally, model.Profile.ButtonsOf(DeviceIds.StreamDeck)["1/3,0"].Tool);
        // The shortcuts work also when a click on a key has just opened its menu.
        void Ctrl(Avalonia.Input.Key key, Avalonia.Input.PhysicalKey physical) { w.KeyPress(key, Avalonia.Input.RawInputModifiers.Control, physical, null); Dispatcher.UIThread.RunJobs(); }
        int Menus() => w.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.OverlayPopupHost>().Count();
        Press2("1,1", Avalonia.Input.MouseButton.Left);
        Assert.Equal(1, Menus());
        Ctrl(Avalonia.Input.Key.X, Avalonia.Input.PhysicalKey.X);
        Assert.Equal((0, null), (Menus(), LookAt("1,1")));
        Ctrl(Avalonia.Input.Key.Z, Avalonia.Input.PhysicalKey.Z);
        Assert.Equal("Mikrofoni", LookAt("1,1")!.Label);
        Ctrl(Avalonia.Input.Key.A, Avalonia.Input.PhysicalKey.A);
        Assert.Equal(page.View.Keys.Count(), page.View.Group.Count);
        Shot(w, $"78-streamdeck-{shot}-select-all");
        Ctrl(Avalonia.Input.Key.X, Avalonia.Input.PhysicalKey.X);
        Assert.DoesNotContain(model.Profile.ButtonsOf(DeviceIds.StreamDeck).Keys, k => k.StartsWith("1/"));
        Ctrl(Avalonia.Input.Key.V, Avalonia.Input.PhysicalKey.V);
        Assert.Equal("Mikrofoni", LookAt("1,1")!.Label);
        Assert.Equal(tally, model.Profile.ButtonsOf(DeviceIds.StreamDeck)["1/3,0"].Tool);
        // Another page has nothing to do with the keys chosen on this one.
        page.View.SelectMany(["0,1", "1,1"]);
        model.StreamDeck.GoToPage("2");
        Dispatcher.UIThread.RunJobs();
        Assert.Single(page.View.Group);
        w.Close();
    }
}
