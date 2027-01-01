using ZXingCpp;

namespace DeviceMacro.Core;

/// <summary>Where a step puts what it has read or heard. Typed is for dictation: the text goes to the program in front, as if it was typed.</summary>
public enum SaveTo { Clipboard, Variable, File, Typed }

/// <summary>A barcode or QR code that was read from the screen, and where it is.</summary>
/// <param name="Kind">Such as "QR Code" or "EAN-13".</param>
public sealed record ScreenCode(string Text, string Kind, Area Area);

/// <summary>Reads barcodes and QR codes from a picture. It works on this computer and sends nothing anywhere.</summary>
public static class CodeReader
{
    /// <summary>All codes of the picture. Their places are counted from its corner.</summary>
    public static IReadOnlyList<ScreenCode> Read(Picture picture)
    {
        // Codes are found also when they are turned. Those with squares, such as QR codes, can be light on dark too.
        using var reader = new BarcodeReader { Formats = BarcodeFormat.AllReadable, TryHarder = true, TryRotate = true, TryInvert = true, TryDownscale = true };
        var found = new List<ScreenCode>();
        foreach (var code in reader.Read(picture.Pixels, picture.Width, picture.Height, ImageFormat.BGRA))
            using (code)
                if (code.IsValid) found.Add(new(code.Text, code.Format.ToString(), Around(code.Position)));
        return found;
    }

    static Area Around(Position p)
    {
        int[] x = [p.TopLeft.X, p.TopRight.X, p.BottomRight.X, p.BottomLeft.X], y = [p.TopLeft.Y, p.TopRight.Y, p.BottomRight.Y, p.BottomLeft.Y];
        return new(x.Min(), y.Min(), Math.Max(1, x.Max() - x.Min()), Math.Max(1, y.Max() - y.Min()));
    }
}
