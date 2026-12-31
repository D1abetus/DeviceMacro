using System.Text;
using DeviceMacro.App;
using DeviceMacro.Core;
using ZXingCpp;

namespace DeviceMacro.Tests;

public class ScreenCodeTests
{
    /// <summary>Draws a code on the made screen and tells where it is, with its white edge.</summary>
    static Area Draw(FakeDesktop desk, int x, int y, BarcodeFormat format, string text, int turn = 0, bool inverted = false)
    {
        using var how = new CreatorOptions(format);
        using var code = new Barcode(text, how);
        using var options = new WriterOptions { Scale = 2, Rotate = turn, AddQuietZones = true };
        using var image = code.ToImage(options);
        byte[] light = image.ToArray();
        for (int i = 0; i < light.Length; i++)
        {
            byte v = inverted ? (byte)(255 - light[i]) : light[i];
            desk.Fill(new(x + i % image.Width, y + i / image.Width, 1, 1), new(v, v, v));
        }
        return new(x, y, image.Width, image.Height);
    }

    static async Task<(FakeInput Input, List<string> Failed)> Play(FakeDesktop desk, params MacroStep[] steps)
    {
        var (input, failed) = (new FakeInput(), new List<string>());
        using var player = new MacroPlayer(input) { Desktop = desk };
        player.Failed += (_, why) => failed.Add(why);
        var ended = new TaskCompletionSource();
        player.Ended += _ => ended.TrySetResult();
        player.Press("x", new Macro { Steps = [.. steps] });
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return (input, failed);
    }

    static MacroStep Scan(Action<MacroStep>? change = null)
    {
        var s = new MacroStep { Kind = StepKind.ScanCode, TimeoutMs = 10 };
        change?.Invoke(s);
        return s;
    }

    [Fact]
    public void Codes_of_many_kinds_are_read_with_their_places()
    {
        foreach (var (format, text, kind) in new[]
        {
            (BarcodeFormat.QRCode, "https://example.com/a?b=1", "QR Code"), (BarcodeFormat.EAN13, "6414893400016", "EAN-13"), (BarcodeFormat.Code128, "ABC-123", "Code 128"),
            (BarcodeFormat.DataMatrix, "small", "Data Matrix"), (BarcodeFormat.PDF417, "ticket", "PDF417"), (BarcodeFormat.Aztec, "train", "Aztec")
        })
            foreach (var (turn, inverted) in new[] { (0, false), (90, false), (0, true) })
            {
                // Barcodes with stripes are read only when they are dark on light, like scanners do.
                if (inverted && format != BarcodeFormat.QRCode && format != BarcodeFormat.DataMatrix) continue;
                var desk = new FakeDesktop();
                var at = Draw(desk, 40, 20, format, text, turn, inverted);
                var all = CodeReader.Read(desk.Screen);
                Assert.True(all.Count == 1, $"{kind} {turn} {inverted} {at}: {string.Join(", ", all)}");
                var code = all[0];
                Assert.Equal(text, code.Text);
                Assert.StartsWith(kind, code.Kind);
                Assert.True(Math.Abs(code.Area.Middle.X - at.Middle.X) < 12 && Math.Abs(code.Area.Middle.Y - at.Middle.Y) < 12, $"{kind} {turn}: {code.Area} in {at}");
            }
        Assert.Empty(CodeReader.Read(new FakeDesktop().Screen));
    }

    [Fact]
    public async Task Macros_scan_codes_from_the_chosen_part_of_the_screen()
    {
        var desk = new FakeDesktop();
        var top = Draw(desk, 10, 10, BarcodeFormat.QRCode, "top");
        var bottom = Draw(desk, 220, 180, BarcodeFormat.QRCode, "bottom");
        async Task<string> Read(Action<MacroStep>? change = null)
        {
            desk.Clipboard = "";
            Assert.Empty((await Play(desk, Scan(change))).Failed);
            return desk.Clipboard;
        }
        Assert.Equal("top", await Read());
        Assert.Equal("bottom", await Read(s => s.Which = WhichPlace.Bottom));
        Assert.Equal("bottom", await Read(s => s.Area = SearchArea.Window));
        Assert.Equal("bottom", await Read(s => (s.Area, s.Region) = (SearchArea.Region, [200, 150, 200, 150])));

        var (input, _) = await Play(desk, Scan(s => (s.Which, s.MoveThere) = (WhichPlace.Bottom, true)));
        int[] to = [.. Assert.Single(input.Log)["move:".Length..].Split(',').Select(int.Parse)];
        Assert.True(Math.Abs(to[0] - bottom.Middle.X) < 5 && Math.Abs(to[1] - bottom.Middle.Y) < 5);

        // Nothing there: the clipboard stays as it is.
        desk.Clipboard = "old";
        Action<MacroStep> empty = s => (s.Area, s.Region) = (SearchArea.Region, [0, 200, 100, 100]);
        Assert.Equal("No barcode or QR code was found on the screen.", Assert.Single((await Play(desk, Scan(empty))).Failed));
        (input, var failed) = await Play(desk, Scan(empty + (s => s.GoOn = true)), new() { Kind = StepKind.Text, Text = "next" });
        Assert.Empty(failed);
        Assert.Equal(["text:next"], input.Log);
        Assert.Equal("old", desk.Clipboard);
    }
}
