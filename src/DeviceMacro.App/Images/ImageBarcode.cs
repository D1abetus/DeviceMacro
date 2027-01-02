using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>How a barcode looks.</summary>
/// <param name="High">The height of the bars in percents of the width.</param>
sealed record BarLook(SKColor Color, SKColor Back, bool SeeThrough, bool Text, int High);

/// <summary>Draws barcodes.</summary>
static class BarPainter
{
    /// <summary>The empty edge at the sides, in bars. Readers want this much.</summary>
    static int Edge(MadeBarcode c) => c.Kind.Flat ? 10 : 4;

    /// <summary>How big the image becomes. Every bar is whole pixels wide, so it can be a little smaller than what was asked.</summary>
    public static (int Width, int Height) Size(MadeBarcode c, BarLook look, int wide)
    {
        int cell = Cell(c, wide), columns = c.Parts.GetLength(1) + 2 * Edge(c);
        if (!c.Kind.Flat) return (columns * cell, (c.Parts.GetLength(0) * Tall(c) + 2 * Edge(c)) * cell);
        int bars = Math.Max(1, columns * cell * look.High / 100);
        return (columns * cell, bars + 8 * cell + (look.Text ? (int)Letters(c, cell) : 0));
    }

    static int Cell(MadeBarcode c, int wide) => Math.Max(1, wide / (c.Parts.GetLength(1) + 2 * Edge(c)));
    /// <summary>ZXing gives each row of a PDF417 once, and it must be three times as high as wide.</summary>
    static int Tall(MadeBarcode c) => c.Kind.Name == "PDF417" && c.Parts.GetLength(0) < c.Parts.GetLength(1) / 8 ? 3 : 1;
    static float Letters(MadeBarcode c, int cell) => Math.Min(13 * cell, c.Parts.GetLength(1) * cell * 1.5f / Math.Max(6, c.Text.Length));

    public static void Draw(SKCanvas canvas, MadeBarcode c, BarLook look, int wide)
    {
        var (w, h) = Size(c, look, wide);
        int cell = Cell(c, wide), edge = Edge(c), tall = Tall(c);
        if (!look.SeeThrough)
        {
            using var back = new SKPaint { Color = look.Back };
            canvas.DrawRect(0, 0, w, h, back);
        }
        float letters = c.Kind.Flat && look.Text ? Letters(c, cell) : 0, bars = h - letters - 8 * cell;
        using var bar = new SKPaint { Color = look.Color };
        using var all = new SKPath();
        for (int y = 0; y < c.Parts.GetLength(0); y++)
            for (int x = 0; x < c.Parts.GetLength(1); x++)
            {
                int from = x;
                while (x < c.Parts.GetLength(1) && c.Parts[y, x]) x++;
                if (x == from) continue;
                all.AddRect(c.Kind.Flat ? SKRect.Create((edge + from) * cell, 4 * cell, (x - from) * cell, bars) : SKRect.Create((edge + from) * cell, (edge + y * tall) * cell, (x - from) * cell, tall * cell));
            }
        canvas.DrawPath(all, bar);
        if (letters == 0) return;
        // As shapes, so that a file does not need the font.
        using var pen = new SKPaint { Typeface = Mark.UsualFace, TextSize = letters * 0.9f, IsAntialias = true, Color = look.Color };
        using var text = pen.GetTextPath(c.Text, 0, 0);
        text.Transform(SKMatrix.CreateTranslation((w - pen.MeasureText(c.Text)) / 2, h - 2 * cell - letters * 0.1f));
        canvas.DrawPath(text, pen);
    }

    public static SKBitmap Draw(MadeBarcode c, BarLook look, int wide)
    {
        var (w, h) = Size(c, look, wide);
        ImageDoc.Check(w, h);
        var b = Pixel.New(w, h);
        using var canvas = new SKCanvas(b);
        Draw(canvas, c, look, wide);
        return b;
    }

    public static byte[] File(MadeBarcode c, BarLook look, int wide, string ending)
    {
        if (ending == ".png") return ImageFiles.Encode(Draw(c, look, wide), ending);
        var (w, h) = Size(c, look, wide);
        using var to = new MemoryStream();
        if (ending == ".svg")
        {
            using (var canvas = SKSvgCanvas.Create(SKRect.Create(w, h), to)) Draw(canvas, c, look, wide);
            return to.ToArray();
        }
        using (var doc = SKDocument.CreatePdf(to))
        {
            Draw(doc.BeginPage(w, h), c, look, wide);
            doc.EndPage();
            doc.Close();
        }
        return to.ToArray();
    }
}

public sealed partial class ImagePart
{
    /// <summary>The name of the barcode, or null for a QR code. It stays for the next time.</summary>
    string? _barKind;
    string _barText = "";
    BarLook _barLook = new(SKColors.Black, SKColors.White, false, true, 35);
    int _barWide = 1000;

    /// <summary>A QR code or one of the barcodes. Each has settings of its own.</summary>
    Control CodeKind()
    {
        var kind = Ui.Choice<string?>([("QR code", null), .. Barcodes.Kinds.Select(k => (k.Name, (string?)k.Name))], _barKind, v =>
        {
            _barKind = v;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                ClosePanel();
                AskQr();
            });
        });
        kind.MinWidth = 200;
        AutomationProperties.SetName(kind, "Kind of code");
        return Ui.Field("Kind of code", kind);
    }

    /// <summary>Asks for a place and saves a code there.</summary>
    /// <returns>Whether it was saved.</returns>
    async Task<bool> SaveCode(string name, string ending, Func<byte[]> make)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return false;
        var code = _codeNow;
        var options = new FilePickerSaveOptions { Title = $"Save the {name}", SuggestedFileName = name, DefaultExtension = ending[1..], FileTypeChoices = [new(ending[1..].ToUpperInvariant()) { Patterns = ["*" + ending] }] };
        string? path = AskPlace != null ? await AskPlace(options) : (await top.StorageProvider.SaveFilePickerAsync(options))?.TryGetLocalPath();
        if (path == null) return false;
        if (!Path.GetExtension(path).Equals(ending, StringComparison.OrdinalIgnoreCase)) path += ending;
        try
        {
            await Task.Run(() => File.WriteAllBytes(path, make()));
            _codeKept = code;
            Tell($"Saved: {path}");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Tell(e.Message, true);
            return false;
        }
    }

    void AskBarcode(BarcodeKind kind)
    {
        var picture = new Avalonia.Controls.Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxWidth = 560, MaxHeight = 420 };
        AutomationProperties.SetName(picture, "Barcode");
        var told = Ui.Hint("");
        (told.TextAlignment, told.MaxWidth) = (TextAlignment.Center, 460);
        MadeBarcode? made = null;
        string why = "";

        void Show()
        {
            try
            {
                (made, _codeNow) = (null, null);
                if (_barText.Trim().Length == 0)
                {
                    (picture.Source, told.Text, told.Foreground, why) = (null, "Write what the code has in it. It shows here at once.", Ui.Muted, "Write first what the code has in it.");
                    return;
                }
                var code = Barcodes.Make(kind, _barText);
                var b = BarPainter.Draw(code, _barLook, _barWide);
                bool reads = CodeReader.Read(ToPicture(b)).Any(r => r.Text.Trim('A', 'B', 'C', 'D') == code.Text.Trim('A', 'B', 'C', 'D') || r.Text.TrimStart('0') == code.Text.TrimStart('0'));
                (made, picture.Source, _codeNow) = (code, ToBitmap(b), (kind.Name, _barText, _barLook, _barWide));
                (told.Text, told.Foreground) = reads ? ("The code can be read.", Ui.Good) : ("This can't be read. Use a dark color on a light background, or make it wider.", Ui.Warning);
                Tell("");
            }
            catch (Exception e) when (e is InvalidOperationException or DllNotFoundException or ExternalException)
            {
                why = e is InvalidOperationException ? e.Message : "Barcodes can't be made on this computer.";
                (picture.Source, told.Text, told.Foreground) = (null, why, Ui.Warning);
            }
        }
        void Look(Func<BarLook, BarLook> change)
        {
            _barLook = change(_barLook);
            Show();
        }
        MadeBarcode Ready() => made ?? throw new InvalidOperationException(why);
        void Try(Action act)
        {
            try { act(); }
            catch (InvalidOperationException e) { Tell(e.Message, true); }
        }
        Task<bool> Save(string ending)
        {
            if (made is not { } code)
            {
                Tell(why, true);
                return Task.FromResult(false);
            }
            var (look, wide) = (_barLook, _barWide);
            return SaveCode("Barcode", ending, () => BarPainter.File(code, look, wide, ending));
        }
        Control Color(string name, SKColor now, Action<SKColor> changed)
        {
            var row = (StackPanel)ColorChoice(now, changed);
            AutomationProperties.SetName(row.Children[0], name);
            return Ui.Field(name, row);
        }

        var text = Ui.Input(_barText, kind.Example, v => { _barText = v; Show(); });
        AutomationProperties.SetName(text, "Text of the code");
        var side = Ui.Number(_barWide, 100, 4000, 100, v => { _barWide = v; Show(); });
        side.HorizontalAlignment = HorizontalAlignment.Left;
        var back = Color("Background", _barLook.Back, c => Look(l => l with { Back = c }));
        back.IsEnabled = !_barLook.SeeThrough;
        List<Control> all = [CodeKind(), Ui.Hint(kind.About), Ui.Field("Text of the code", text)];
        if (kind.Flat) all.AddRange([Check("Show the text under the bars", _barLook.Text, v => Look(l => l with { Text = v })), Under("Height of the bars", "%", _barLook.High, 5, 100, v => Look(l => l with { High = v }))]);
        all.AddRange([Ui.Field("Width in pixels, at most", side), Color("Color of the code", _barLook.Color, c => Look(l => l with { Color = c })), Check("See-through background", _barLook.SeeThrough, v => { back.IsEnabled = !v; Look(l => l with { SeeThrough = v }); }), back]);
        var layer = Ui.Button("Add as a layer", () => Try(() =>
        {
            var b = BarPainter.Draw(Ready(), _barLook, _barWide);
            KeepCode();
            AddLayer(ImageDoc.Of(b), "Barcode");
            Use(ImageTool.Move);
        }), "Puts the code on top of the open image, where you can move it and change its size");
        layer.IsVisible = Image != null;
        all.Add(Ui.Row(Ui.Button("Copy", () => _copyPanel?.Invoke(), "Copies the code as an image, to paste in another program (Ctrl+C)"), layer));
        all.Add(Ui.Field("Save straight to a file", Ui.Row(Ui.Button("PNG…", () => _ = Save(".png")), Ui.Button("SVG…", () => _ = Save(".svg"), "Stays sharp in every size"), Ui.Button("PDF…", () => _ = Save(".pdf"), "Stays sharp in every size"))));
        Panel("Barcode", "Open in the editor", () =>
        {
            var b = BarPainter.Draw(Ready(), _barLook, _barWide);
            KeepCode();
            AddTab(ImageDoc.Of(b), "Barcode");
            return true;
        }, [.. all]);
        async Task Copy(SKBitmap code)
        {
            var kept = _codeNow;
            if (await Put(code)) _codeKept = kept;
        }
        _copyPanel = () => Try(() => _ = Copy(BarPainter.Draw(Ready(), _barLook, _barWide)));
        OpenCodes(AskQr, () => Save(".png"));
        _side.Width = 368;
        _cover.Child = new StackPanel { Spacing = 14, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(20), Children = { picture, told } };
        _cover.IsVisible = true;
        Show();
    }
}
