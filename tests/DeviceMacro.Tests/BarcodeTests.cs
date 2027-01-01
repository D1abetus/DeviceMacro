using DeviceMacro.App.Images;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.Tests;

public class BarcodeTests
{
    static readonly BarLook Look = new(SKColors.Black, SKColors.White, false, true, 35);
    static BarcodeKind Kind(string name) => Barcodes.Kinds.Single(k => k.Name == name);
    static IReadOnlyList<ScreenCode> Read(SKBitmap b) => CodeReader.Read(new Picture(b.Width, b.Height, b.Bytes));

    public static TheoryData<string> Names => [.. Barcodes.Kinds.Select(k => k.Name)];

    [Theory]
    [MemberData(nameof(Names))]
    public void Every_kind_can_be_read(string name)
    {
        var kind = Kind(name);
        var made = Barcodes.Make(kind, kind.Example);
        foreach (int wide in new[] { 500, 1000 })
        {
            var image = BarPainter.Draw(made, Look, wide);
            if (Environment.GetEnvironmentVariable("SHOTS") is { } to) File.WriteAllBytes(Path.Combine(to, $"bar-{name}.png"), ImageFiles.Encode(image, ".png"));
            Assert.InRange(image.Width, wide / 2, wide);
            Assert.Contains(made.Text, Assert.Single(Read(image)).Text);
        }
        Assert.StartsWith("<?xml", System.Text.Encoding.UTF8.GetString(BarPainter.File(made, Look, 500, ".svg")));
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(BarPainter.File(made, Look, 500, ".pdf")));
    }

    [Theory]
    [InlineData("EAN-13", "640 1234 56789", "6401234567897")]
    [InlineData("EAN-13", "4006381333931", "4006381333931")]
    [InlineData("UPC-A", "03600029145", "036000291452")]
    [InlineData("Code 39", "abc-1", "ABC-1")]
    public void The_last_number_is_counted(string kind, string text, string made) => Assert.Equal(made, Barcodes.Make(Kind(kind), text).Text);

    [Theory]
    [InlineData("EAN-13", "123", "12 numbers")]
    [InlineData("EAN-13", "4006381333932", "should be 1")]
    [InlineData("ITF", "123", "even")]
    [InlineData("Codabar", "hello", "libraries")]
    [InlineData("Code 128", "äiti", "QR code")]
    [InlineData("Code 128", "  ", "Write first")]
    public void What_can_not_be_made_is_told(string kind, string text, string tells) => Assert.Contains(tells, Assert.Throws<InvalidOperationException>(() => Barcodes.Make(Kind(kind), text)).Message);
}
