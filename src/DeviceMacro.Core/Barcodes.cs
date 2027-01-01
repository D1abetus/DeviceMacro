using ZXingCpp;

namespace DeviceMacro.Core;

/// <summary>A kind of barcode that can be made.</summary>
/// <param name="About">What it is for and what it can have in it.</param>
/// <param name="Flat">It is made of bars, and not of squares in two directions.</param>
public sealed record BarcodeKind(string Name, string About, string Example, bool Flat)
{
    internal BarcodeFormat Format { get; init; }
    /// <summary>How many numbers it has, with the last one that is counted from the others. 0 is any.</summary>
    internal int Digits { get; init; }
}

/// <summary>A barcode as dark and light parts.</summary>
/// <param name="Parts">By row and column. One with bars has only one row.</param>
/// <param name="Text">What a reader gets from it, which can have one number more than was written.</param>
public sealed record MadeBarcode(BarcodeKind Kind, bool[,] Parts, string Text);

/// <summary>Makes barcodes on this computer.</summary>
public static class Barcodes
{
    public static readonly BarcodeKind[] Kinds =
    [
        new("Code 128", "For letters and numbers, such as the code of a shelf or a parcel.", "ABC-1234", true) { Format = BarcodeFormat.Code128 },
        new("EAN-13", "On products in shops in Europe. 12 numbers, and the 13th is counted from them.", "641234567890", true) { Format = BarcodeFormat.EAN13, Digits = 13 },
        new("EAN-8", "On small products. 7 numbers, and the 8th is counted from them.", "6412345", true) { Format = BarcodeFormat.EAN8, Digits = 8 },
        new("UPC-A", "On products in shops in North America. 11 numbers, and the 12th is counted from them.", "01234567890", true) { Format = BarcodeFormat.UPCA, Digits = 12 },
        new("Code 39", "For capital letters, numbers and - . $ / + % in industry.", "ABC-1234", true) { Format = BarcodeFormat.Code39 },
        new("Code 93", "Like Code 39, but shorter.", "ABC-1234", true) { Format = BarcodeFormat.Code93 },
        new("ITF", "For numbers on boxes. The number of them must be even.", "12345678", true) { Format = BarcodeFormat.ITF },
        new("Codabar", "For numbers in libraries and laboratories.", "12345678", true) { Format = BarcodeFormat.Codabar },
        new("Data Matrix", "Small squares for small parts and medicine packs.", "ABC-1234", false) { Format = BarcodeFormat.DataMatrix },
        new("PDF417", "Much text in a wide code, as on tickets and ID cards.", "ABC-1234", false) { Format = BarcodeFormat.PDF417 },
        new("Aztec", "Squares for train and plane tickets.", "ABC-1234", false) { Format = BarcodeFormat.Aztec }
    ];

    public static MadeBarcode Make(BarcodeKind kind, string text)
    {
        text = text.Trim();
        if (text.Length == 0) throw new InvalidOperationException("Write first what the code has in it.");
        if (!text.All(char.IsAscii)) throw new InvalidOperationException("Barcodes can only have the letters A to Z, numbers and common marks. Make a QR code for other letters.");
        if (kind.Digits > 0)
        {
            text = text.Replace(" ", "");
            if (!text.All(char.IsAsciiDigit) || text.Length != kind.Digits && text.Length != kind.Digits - 1) throw new InvalidOperationException($"{kind.Name} needs {kind.Digits - 1} numbers. Now there are {text.Count(char.IsAsciiDigit)}.");
            char last = Check(text[..(kind.Digits - 1)]);
            if (text.Length == kind.Digits && text[^1] != last) throw new InvalidOperationException($"The last number should be {last}. Leave it out, and it is counted for you.");
            text = text[..(kind.Digits - 1)] + last;
        }
        if (kind.Name == "ITF" && (text.Length % 2 != 0 || !text.All(char.IsAsciiDigit))) throw new InvalidOperationException("ITF needs an even number of numbers, such as 12 or 1234.");
        if (kind.Name is "Code 39") text = text.ToUpperInvariant();
        try
        {
            using var how = new CreatorOptions(kind.Format);
            // Codabar begins and ends with a letter that is not a part of what it says.
            bool bare = kind.Name == "Codabar" && !char.IsAsciiLetter(text[0]);
            using var code = new Barcode(bare ? $"A{text}A" : text, how);
            if (!code.IsValid) throw new ArgumentException(text);
            using var look = new WriterOptions { Scale = 1, AddQuietZones = false, AddHRT = false };
            using var image = code.ToImage(look);
            byte[] all = image.ToArray();
            int rows = kind.Flat ? 1 : image.Height, from = kind.Flat ? image.Height / 2 : 0;
            var parts = new bool[rows, image.Width];
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < image.Width; x++) parts[y, x] = all[(from + y) * image.Width + x] < 128;
            return new(kind, parts, text);
        }
        catch (Exception e) when (e is not InvalidOperationException and not DllNotFoundException)
        {
            throw new InvalidOperationException($"{kind.Name} can't have this in it. {kind.About}", e);
        }
    }

    /// <summary>The last number of codes in shops, which tells a reader that it read the others right.</summary>
    static char Check(string digits) => (char)('0' + (10 - digits.Reverse().Select((d, i) => (d - '0') * (i % 2 == 0 ? 3 : 1)).Sum() % 10) % 10);
}
