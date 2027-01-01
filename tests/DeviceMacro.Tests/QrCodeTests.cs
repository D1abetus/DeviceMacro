using DeviceMacro.App.Images;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.Tests;

public class QrCodeTests
{
    static string? Read(SKBitmap b) => CodeReader.Read(new Picture(b.Width, b.Height, b.Bytes)).SingleOrDefault()?.Text;

    [Theory]
    [InlineData("example.com", "https://example.com")]
    [InlineData("example.com:8080/a", "https://example.com:8080/a")]
    [InlineData(" http://a.b ", "http://a.b")]
    [InlineData("mailto:a@b.c", "mailto:a@b.c")]
    [InlineData("steam://run/1", "steam://run/1")]
    public void A_link_gets_its_start(string typed, string made) => Assert.Equal(made, QrText.Link(typed));

    [Fact]
    public void Things_are_written_like_phones_want()
    {
        Assert.Equal("""WIFI:T:WPA;S:Koti\;verkko;P:a\:b\\c\"d;;""", QrText.Wifi("Koti;verkko", "a:b\\c\"d", "WPA", false));
        Assert.Equal("WIFI:T:nopass;S:Open;H:true;;", QrText.Wifi("Open", "ignored", "", true));
        Assert.Equal("mailto:a@b.c?subject=Hei%20vain&body=%C3%A4%26b", QrText.Email("a@b.c", "Hei vain", "ä&b"));
        Assert.Equal("tel:+358401234567", QrText.Phone("+358 40 123-4567"));
        Assert.Equal("SMSTO:+35840:Hei: sinä", QrText.Sms("+358 40", "Hei: sinä"));
        Assert.Equal("https://maps.google.com/?q=60.1699,+24.9384", QrText.Place("60.1699, 24.9384"));
        Assert.Equal("bitcoin:abc?amount=0.015", QrText.Payment("bitcoin", "abc", "0,015"));
        Assert.Equal("ethereum:0x1?value=1500000000000000000", QrText.Payment("ethereum", "0x1", "1.5"));
        Assert.Throws<InvalidOperationException>(() => QrText.Payment("bitcoin", "abc", "much"));
        Assert.Throws<InvalidOperationException>(() => QrText.Event("a", "", new(2027, 1, 2), new(2027, 1, 1)));
        string contact = QrText.Contact("Ada", "Example", "Firm, Ltd", "", "040 1", "", "a@b.c", "b.c", "Road 1", "00100", "Town", "");
        Assert.Contains("N:Example;Ada;;;\nFN:Ada Example\nORG:Firm\\, Ltd\nTEL;TYPE=CELL:0401\nEMAIL:a@b.c\nURL:https://b.c\nADR:;;Road 1;Town;;00100;\n", contact);
        Assert.Contains("DTSTART:20270102T130500\n", QrText.Event("Juhla", "Koti", new(2027, 1, 2, 13, 5, 0), new(2027, 1, 2, 14, 0, 0)));
        Assert.All([QrText.Email("", "a", "b"), QrText.Phone("-"), QrText.Wifi("", "a", "WPA", false), QrText.Contact("", "", "", "x", "", "", "", "", "", "", "", "")], t => Assert.Equal("", t));
    }

    [Fact]
    public void Too_much_text_is_told()
    {
        Assert.Contains("too much", Assert.Throws<InvalidOperationException>(() => QrCode.Make(new string('a', 5000))).Message);
        Assert.Throws<InvalidOperationException>(() => QrCode.Make(" "));
    }

    [Fact]
    public void Every_shape_can_be_read()
    {
        const string text = "https://example.com/ääkköset?a=1";
        var code = QrCode.Make(text, QrLevel.Q);
        foreach (string other in new[] { "Hyvää päivää, Åke €5", "Привет 👍", "漢字", "12345", "ABC 12" }) Assert.Equal(other, Read(QrPainter.Draw(QrCode.Make(other), new(), 500)));
        foreach (var body in Enum.GetValues<QrBody>()) Assert.True(Read(QrPainter.Draw(code, new() { Body = body }, 700)) == text, $"{body}");
        foreach (var corner in Enum.GetValues<QrCorner>())
        {
            Assert.True(Read(QrPainter.Draw(code, new() { Frame = corner }, 700)) == text, $"frame {corner}");
            Assert.True(Read(QrPainter.Draw(code, new() { Ball = corner }, 700)) == text, $"ball {corner}");
        }
        foreach (var blend in Enum.GetValues<QrBlend>()) Assert.True(Read(QrPainter.Draw(code, new() { Blend = blend, CornerColor = SKColors.DarkRed }, 700)) == text, $"{blend}");
    }

    [Fact]
    public void A_code_with_a_logo_can_be_read()
    {
        const string text = "https://example.com";
        foreach (string name in QrPainter.Logos)
            foreach (int size in new[] { 22, 30 })
            {
                var look = new QrLook { Logo = QrPainter.Logo(name, SKColors.Black), LogoSize = size };
                Assert.Equal(QrLevel.H, look.RealLevel);
                Assert.True(Read(QrPainter.Draw(QrCode.Make(text, look.RealLevel), look, 700)) == text, $"{name} {size}");
            }
    }

    [Fact]
    public void The_size_and_the_background_are_what_was_asked()
    {
        var code = QrCode.Make("a");
        var b = QrPainter.Draw(code, new() { SeeThrough = true }, 333);
        Assert.Equal((333, 333, 0), (b.Width, b.Height, (int)b.GetPixel(2, 2).Alpha));
        // 21 squares and the edges, 11 pixels each, in the middle.
        Assert.Equal(SKColors.Black, b.GetPixel(51, 51));
        Assert.Equal(0, b.GetPixel(50, 50).Alpha);
    }

    [Fact]
    public void Files_with_shapes_are_made()
    {
        var look = new QrLook { Body = QrBody.Rounded, Blend = QrBlend.Round, Logo = QrPainter.Logo("Mail", SKColors.Black) };
        var code = QrCode.Make("https://example.com", look.RealLevel);
        string svg = System.Text.Encoding.UTF8.GetString(QrPainter.Svg(code, look, 500));
        Assert.Contains("radialGradient", svg);
        Assert.Equal(["defs", "g", "path", "path", "image"], System.Xml.Linq.XDocument.Parse(svg).Root!.DescendantsAndSelf().Select(e => e.Name.LocalName).Where(n => n is "defs" or "g" or "path" or "image"));
        Assert.Contains("<image", svg);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(QrPainter.Pdf(code, look, 500)));
        string blend = System.Text.Encoding.UTF8.GetString(QrPainter.Svg(code, look with { Blend = QrBlend.Slanted }, 500));
        Assert.Contains("linearGradient", blend);
        if (Environment.GetEnvironmentVariable("SHOTS") is { } to)
        {
            File.WriteAllText(Path.Combine(to, "qr.svg"), svg);
            File.WriteAllBytes(Path.Combine(to, "qr.pdf"), QrPainter.Pdf(code, look, 500));
        }
    }
}
