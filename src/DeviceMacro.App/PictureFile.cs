using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App;

/// <summary>Turns a piece of the screen into the contents of a picture file.</summary>
static class PictureFile
{
    public static unsafe byte[] Encode(Picture p, ShotFormat format, int quality)
    {
        fixed (byte* pixels = p.Pixels)
        {
            // Opaque, because the screen has nothing useful in the fourth byte.
            using var b = new SKBitmap();
            b.InstallPixels(new SKImageInfo(p.Width, p.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), (nint)pixels);
            if (format == ShotFormat.Bmp) return DeckPainter.Bitmap(b);
            using var data = b.Encode(format switch { ShotFormat.Jpg => SKEncodedImageFormat.Jpeg, ShotFormat.WebP => SKEncodedImageFormat.Webp, _ => SKEncodedImageFormat.Png }, quality);
            return data?.ToArray() ?? throw new InvalidOperationException($"The screenshot is too big for {format.ToString().ToUpperInvariant()}. Choose PNG.");
        }
    }
}
