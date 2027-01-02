using System.Collections.Immutable;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>Opens and saves images. The messages of the exceptions are for the person.</summary>
public static class ImageFiles
{
    /// <summary>The file that keeps the layers.</summary>
    public const string Own = ".imagemacro";
    public static readonly string[] Reads = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif", "*.ico", "*" + Own];
    public static readonly (string Name, string Ending)[] Writes = [("PNG (exact, can be see-through)", ".png"), ("JPG (small, for photos)", ".jpg"), ("WebP (small, can be see-through)", ".webp"), ("BMP (exact, large)", ".bmp"), ("ImageMacro (keeps the layers)", Own)];
    public const int UsualQuality = 92;

    public static bool CanRead(string file) => Reads.Contains("*" + Path.GetExtension(file).ToLowerInvariant());
    public static bool CanWrite(string file) => Path.GetExtension(file).ToLowerInvariant() is var e && (e == ".jpeg" || Writes.Any(w => w.Ending == e));
    public static bool KeepsLayers(string file) => Path.GetExtension(file).Equals(Own, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the format can have see-through parts.</summary>
    public static bool CanSeeThrough(string file) => Path.GetExtension(file).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".bmp");

    public static ImageDoc Open(string file) => KeepsLayers(file) ? ReadOwn(file) : ImageDoc.Of(Read(file));

    public static SKBitmap Read(string file)
    {
        using var s = File.OpenRead(file);
        return Read(s, Path.GetFileName(file));
    }

    public static SKBitmap Read(Stream from, string name)
    {
        using var codec = SKCodec.Create(from) ?? throw new InvalidOperationException($"{name} can't be read as an image.");
        // Told before the pixels are read, because a small file can hold a huge image.
        ImageDoc.Check(codec.Info.Width, codec.Info.Height);
        var b = Pixel.New(codec.Info.Width, codec.Info.Height);
        if (codec.GetPixels(b.Info, b.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) throw new InvalidOperationException($"{name} can't be read as an image.");
        return Upright(b, codec.EncodedOrigin);
    }

    /// <summary>Phones save a photo as the camera was held, and tell beside it how to turn it.</summary>
    static SKBitmap Upright(SKBitmap b, SKEncodedOrigin how)
    {
        var doc = ImageDoc.Of(b);
        return (how switch
        {
            SKEncodedOrigin.TopRight => ImageEdit.Flip(doc, true),
            SKEncodedOrigin.BottomRight => ImageEdit.Flip(ImageEdit.Flip(doc, true), false),
            SKEncodedOrigin.BottomLeft => ImageEdit.Flip(doc, false),
            SKEncodedOrigin.LeftTop => ImageEdit.Flip(ImageEdit.Turn(doc, true), true),
            SKEncodedOrigin.RightTop => ImageEdit.Turn(doc, true),
            SKEncodedOrigin.RightBottom => ImageEdit.Flip(ImageEdit.Turn(doc, false), true),
            SKEncodedOrigin.LeftBottom => ImageEdit.Turn(doc, false),
            _ => doc
        }).Layer.Pixels!;
    }

    /// <param name="back">What comes behind the see-through parts when the format can't have them. Null chooses it from the image.</param>
    public static byte[] Encode(SKBitmap image, string ending, int quality = UsualQuality, SKColor? back = null)
    {
        ending = ending.ToLowerInvariant();
        if (ending is ".png" or ".webp")
        {
            using var data = image.Encode(ending == ".png" ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Webp, quality);
            return data?.ToArray() ?? throw new InvalidOperationException($"The image is too big for {ending[1..].ToUpperInvariant()}. Choose PNG.");
        }
        using var flat = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(flat))
        {
            canvas.Clear(back ?? BackColor.For(image));
            canvas.DrawBitmap(image, 0, 0);
        }
        if (ending == ".bmp") return DeckPainter.Bitmap(flat);
        using var jpg = flat.Encode(SKEncodedImageFormat.Jpeg, quality);
        return jpg?.ToArray() ?? throw new InvalidOperationException("The image is too big for JPG. Choose PNG.");
    }

    public static void Save(ImageDoc doc, string file, int quality = UsualQuality, SKColor? back = null)
    {
        byte[] all;
        if (KeepsLayers(file)) all = WriteOwn(doc);
        else
        {
            using var flat = doc.Render();
            all = Encode(flat, Path.GetExtension(file), quality, back);
        }
        // First beside it, so that the old file is not lost if something goes wrong.
        string half = file + ".part";
        try
        {
            File.WriteAllBytes(half, all);
            File.Move(half, file, true);
        }
        finally { File.Delete(half); }
    }

    // --- with the layers ---------------------------------------------------------------

    static byte[] WriteOwn(ImageDoc doc)
    {
        var to = new MemoryStream();
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
        {
            void Add(string name, byte[] data)
            {
                using var s = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
                s.Write(data);
            }
            var layers = new JsonArray();
            foreach (var (i, l) in doc.Layers.Index())
            {
                var o = new JsonObject { ["name"] = l.Name, ["visible"] = l.Visible, ["opacity"] = l.Opacity, ["blend"] = l.Blend.ToString() };
                if (l.Pixels != null) Add($"{i}.png", Encode(l.Pixels, ".png"));
                if (l.Mask != null) Add($"{i}-mask.png", Encode(FromMask(l.Mask), ".png"));
                if (l.Mark is { } m)
                    o["mark"] = new JsonObject
                    {
                        ["kind"] = m.Kind.ToString(), ["x1"] = m.A.X, ["y1"] = m.A.Y, ["x2"] = m.B.X, ["y2"] = m.B.Y, ["color"] = m.Color.ToString(), ["size"] = m.Size, ["filled"] = m.Filled,
                        ["text"] = m.Text, ["fontSize"] = m.FontSize, ["font"] = m.Font, ["bold"] = m.Letters.HasFlag(Letters.Bold), ["italic"] = m.Letters.HasFlag(Letters.Italic), ["underline"] = m.Letters.HasFlag(Letters.Underline), ["strikethrough"] = m.Letters.HasFlag(Letters.Strikethrough), ["angle"] = m.Angle, ["wide"] = m.Wide, ["shape"] = m.Shape.ToString(), ["figure"] = m.Figure.ToString(), ["quarters"] = m.Quarters, ["mirrored"] = m.Mirrored,
                        ["parts"] = new JsonArray([.. m.Parts.All.Select(p => new JsonObject { ["start"] = p.Start, ["length"] = p.Length, ["letters"] = (int)p.Letters, ["color"] = p.Color?.ToString() })])
                    };
                if (l.Effects.Any)
                {
                    var e = new JsonObject();
                    if (l.Effects.Shadow is { } s) e["shadow"] = new JsonObject { ["color"] = s.Color.ToString(), ["x"] = s.X, ["y"] = s.Y, ["blur"] = s.Blur, ["strength"] = s.Strength };
                    if (l.Effects.Glow is { } g) e["glow"] = new JsonObject { ["color"] = g.Color.ToString(), ["size"] = g.Size, ["strength"] = g.Strength };
                    if (l.Effects.Border is { } b) e["border"] = new JsonObject { ["color"] = b.Color.ToString(), ["width"] = b.Width };
                    o["effects"] = e;
                }
                layers.Add((JsonNode)o);
            }
            Add("image.json", System.Text.Encoding.UTF8.GetBytes(new JsonObject { ["version"] = 1, ["width"] = doc.Width, ["height"] = doc.Height, ["active"] = doc.Active, ["guides"] = new JsonArray([.. doc.Guides.Select(g => new JsonObject { ["upright"] = g.Upright, ["at"] = g.At })]), ["layers"] = layers }.ToJsonString()));
        }
        return to.ToArray();
    }

    static unsafe SKBitmap FromMask(SKBitmap mask)
    {
        var b = Pixel.New(mask.Width, mask.Height);
        for (int y = 0; y < b.Height; y++)
        {
            byte* m = Pixel.Row(mask, y), p = Pixel.Row(b, y);
            for (int x = 0; x < b.Width; x++) (p[x * 4], p[x * 4 + 1], p[x * 4 + 2], p[x * 4 + 3]) = (m[x], m[x], m[x], 255);
        }
        return b;
    }

    /// <summary>The brightness of an image as a mask: white shows and black hides.</summary>
    public static unsafe SKBitmap ToMask(SKBitmap from)
    {
        var mask = Pixel.NewMask(from.Width, from.Height);
        for (int y = 0; y < mask.Height; y++)
        {
            byte* m = Pixel.Row(mask, y), p = Pixel.Row(from, y);
            for (int x = 0; x < mask.Width; x++) m[x] = p[x * 4 + 1];
        }
        return mask;
    }

    static LayerEffects EffectsOf(JsonNode? o)
    {
        if (o == null) return LayerEffects.None;
        SKColor Color(JsonNode of) => SKColor.Parse((string)of["color"]!);
        int Of(JsonNode of, string name, int least, int most) => Math.Clamp((int)of[name]!, least, most);
        return new(o["shadow"] is { } s ? new(Color(s), Of(s, "x", -500, 500), Of(s, "y", -500, 500), Of(s, "blur", 0, 500), Of(s, "strength", 0, 100)) : null,
            o["glow"] is { } g ? new(Color(g), Of(g, "size", 1, 500), Of(g, "strength", 0, 100)) : null, o["border"] is { } b ? new(Color(b), Of(b, "width", 1, 500)) : null);
    }

    const Letters AllLetters = Letters.Bold | Letters.Italic | Letters.Underline | Letters.Strikethrough;

    static ImageDoc ReadOwn(string file)
    {
        string title = Path.GetFileName(file);
        try
        {
            using var zip = ZipFile.OpenRead(file);
            byte[] Entry(string name)
            {
                using var s = (zip.GetEntry(name) ?? throw new InvalidDataException(name)).Open();
                var all = new MemoryStream();
                s.CopyTo(all);
                return all.ToArray();
            }
            var o = JsonNode.Parse(Entry("image.json"))!;
            int width = (int)o["width"]!, height = (int)o["height"]!;
            ImageDoc.Check(width, height);
            SKBitmap Picture(string name)
            {
                var b = Read(new MemoryStream(Entry(name)), title);
                return (b.Width, b.Height) == (width, height) ? b : throw new InvalidDataException(name);
            }
            var layers = o["layers"]!.AsArray().Select((l, i) => new ImageLayer
            {
                Name = (string)l!["name"]!, Visible = (bool)l["visible"]!, Opacity = Math.Clamp((int)l["opacity"]!, 0, 100), Blend = Enum.Parse<SKBlendMode>((string)l["blend"]!),
                Mark = l["mark"] is not { } m ? null : new Mark
                {
                    Kind = Enum.Parse<MarkKind>((string)m["kind"]!), A = new((float)m["x1"]!, (float)m["y1"]!), B = new((float)m["x2"]!, (float)m["y2"]!), Color = SKColor.Parse((string)m["color"]!), Size = (float)m["size"]!,
                    Filled = (bool)m["filled"]!, Text = (string)m["text"]!, FontSize = (float)m["fontSize"]!, Font = (string)m["font"]!,
                    // Files from before 0.48.0 have only the first one.
                    Letters = ((bool)m["bold"]! ? Letters.Bold : 0) | ((bool?)m["italic"] == true ? Letters.Italic : 0) | ((bool?)m["underline"] == true ? Letters.Underline : 0) | ((bool?)m["strikethrough"] == true ? Letters.Strikethrough : 0),
                    Angle = (float?)m["angle"] ?? 0, Wide = (float?)m["wide"] ?? 0, Shape = m["shape"] is { } shape ? Enum.Parse<StepShape>((string)shape!) : StepShape.Circle,
                    Figure = m["figure"] is { } figure ? Enum.Parse<Figure>((string)figure!) : Figure.Square, Quarters = (((int?)m["quarters"] ?? 0) % 4 + 4) % 4, Mirrored = (bool?)m["mirrored"] == true,
                    Parts = m["parts"] is JsonArray { Count: > 0 } parts ? new([.. parts.Select(p => new TextPart((int)p!["start"]!, (int)p["length"]!, (Letters)(int)p["letters"]! & AllLetters, p["color"] is { } color ? SKColor.Parse((string)color!) : null))]) : TextParts.None
                },
                Effects = EffectsOf(l["effects"]),
                Pixels = l["mark"] == null ? Picture($"{i}.png") : null,
                Mask = zip.GetEntry($"{i}-mask.png") != null ? ToMask(Picture($"{i}-mask.png")) : null
            }).ToImmutableList();
            if (layers.Count == 0) throw new InvalidDataException("no layers");
            return new(width, height, layers, Math.Clamp((int)o["active"]!, 0, layers.Count - 1)) { Guides = o["guides"] is JsonArray guides ? [.. guides.Select(g => new Guide((bool)g!["upright"]!, (int)g["at"]!))] : [] };
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or NullReferenceException or FormatException or ArgumentException or InvalidCastException)
        {
            throw new InvalidOperationException($"{title} is damaged, or it is from a newer version.", e);
        }
    }
}
