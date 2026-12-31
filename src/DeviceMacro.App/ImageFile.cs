using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App;

/// <summary>Reads an image to look for on the screen from a file.</summary>
static class ImageFile
{
    /// <summary>The first picture of the file in its own size. The message of the exception is for the person.</summary>
    public static unsafe Picture Read(string path)
    {
        string name = Path.GetFileName(path);
        using var file = File.OpenRead(path);
        using var codec = SKCodec.Create(file) ?? throw new InvalidOperationException($"{name} can't be read as an image.");
        var (w, h) = (codec.Info.Width, codec.Info.Height);
        // Told before the pixels are read, because a small file can hold a huge image.
        if (Math.Max(w, h) > Picture.MostSide)
            throw new InvalidOperationException($"{name} is too big, {w} x {h} pixels. The image can be at most {Picture.MostSide} pixels wide and high. Cut out only the part to look for.");
        var pixels = new byte[w * h * 4];
        fixed (byte* p = pixels)
            if (codec.GetPixels(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul), (nint)p) != SKCodecResult.Success)
                throw new InvalidOperationException($"{name} can't be read as an image.");

        int holes = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] == 255) continue;
            // What shows through a partly see-through pixel changes its color too, so it can't be compared either.
            pixels.AsSpan(i, 4).Clear();
            holes++;
        }
        if (holes == w * h) throw new InvalidOperationException($"{name} is see-through all over, so there is nothing to look for.");
        return new(w, h, pixels, holes > 0);
    }
}
