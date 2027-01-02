using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App.Images;

public enum CoverWith { Box, Squares, Blur }

/// <summary>Finds e-mail addresses, phone numbers and other private things in the image, and suggests to hide them.</summary>
public sealed partial class ImagePart
{
    void AskPrivate()
    {
        if (Image is not { } d || _busy || _inPanel || _view.Busy) return;
        bool open = true;
        var with = CoverWith.Box;
        string own = "";
        IReadOnlyList<IReadOnlyList<ScreenWord>> lines = [];
        IReadOnlyList<PrivateFind> codes = [];
        List<PrivateFind> finds = [];
        // Those that the person wants to leave as they are.
        var left = new HashSet<Area>();
        var list = Ui.Column(Ui.Hint("Reading the image…"));

        SKRectI Place(Area a)
        {
            // A little more than the letters, or their edges would tell something.
            int room = Math.Max(3, a.Height / 6);
            return SKRectI.Intersect(new(a.X - room, a.Y - room, a.X + a.Width + room, a.Y + a.Height + room), new(0, 0, d.Width, d.Height));
        }
        List<SKRectI> Chosen() => [.. finds.Where(f => !left.Contains(f.Area)).Select(f => Place(f.Area)).Where(r => r is { Width: > 0, Height: > 0 })];
        void Mark()
        {
            _view.Frames = [.. Chosen().Select(r => (SKRect)r)];
            _view.InvalidateVisual();
        }
        void Show()
        {
            finds = [.. PrivateText.Find(lines, own.Split(',')), .. codes];
            finds.Sort((a, b) => (a.Area.Y, a.Area.X).CompareTo((b.Area.Y, b.Area.X)));
            list.Children.Clear();
            list.Children.Add(Ui.Hint(finds.Count switch { 0 => "Nothing private was found.", 1 => "1 place was found", var n => $"{n} places were found" }));
            foreach (var f in finds)
            {
                var box = Check(f.Text, !left.Contains(f.Area), v =>
                {
                    if (v) left.Remove(f.Area); else left.Add(f.Area);
                    Mark();
                });
                box.Content = Ui.Column(new TextBlock { Text = f.Text, TextWrapping = TextWrapping.Wrap }, Ui.Hint(f.Kind));
                AutomationProperties.SetName(box, $"{f.Kind} {f.Text}");
                list.Children.Add(box);
            }
            Mark();
        }

        var words = new TextBox { Watermark = "Names, street, user name", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        AutomationProperties.SetName(words, "Your own words to hide");
        words.TextChanged += (_, _) =>
        {
            own = words.Text ?? "";
            if (list.IsEnabled) Show();
        };
        Panel("Find private information", "Hide", () =>
        {
            if (!list.IsEnabled) return false;
            var places = Chosen();
            if (places.Count == 0) throw new InvalidOperationException("Nothing is chosen to hide.");
            ClosePanel();
            _ = Hide();
            return true;

            async Task Hide()
            {
                await WorkOn("Hide private information", x => Cover(x, places, with));
                Tell($"{(places.Count == 1 ? "1 place is" : $"{places.Count} places are")} hidden. Look through the image yourself too, because some may not have been found.");
            }
        }, Ui.Hint("Looks for e-mail addresses, phone numbers, card and account numbers, personal identity codes, IP addresses, passwords and codes. It is done on this computer, and nothing is sent anywhere."),
            Ui.Hint("Always check the result yourself. Reading a picture is never sure, and it does not see faces or names."), list,
            Ui.Field("Your own words to hide, with a comma between them", words),
            Ui.Field("Hide with", Ui.Choice([("Black box (safest)", CoverWith.Box), ("Squares", CoverWith.Squares), ("Blur", CoverWith.Blur)], with, v => with = v)));
        if (!_inPanel) return;
        list.IsEnabled = false;
        _closed = () => open = false;
        _ = Read();

        async Task Read()
        {
            try
            {
                if (_model.Desktop is not { } desk) throw new InvalidOperationException("Text can only be read in Windows.");
                var (read, seen) = await Task.Run(() =>
                {
                    using var all = d.Render();
                    // Dark text on nothing would be dark on black.
                    using var flat = Pixel.New(all.Width, all.Height);
                    using (var canvas = new SKCanvas(flat))
                    {
                        canvas.Clear(BackColor.For(all));
                        canvas.DrawBitmap(all, 0, 0);
                    }
                    var picture = ToPicture(flat);
                    IReadOnlyList<PrivateFind> found = [];
                    try { found = [.. CodeReader.Read(picture).Select(c => new PrivateFind(c.Kind, c.Text, c.Area))]; }
                    // The text is found without them.
                    catch (DllNotFoundException e) { Log.Write($"ImageMacro could not look for codes: {e.Message}"); }
                    return (PrivateText.ReadInParts(picture, p => desk.ReadText(p)), found);
                });
                if (!open) return;
                (lines, codes, list.IsEnabled) = (read, seen, true);
                Show();
            }
            catch (Exception e)
            {
                Log.Write($"ImageMacro could not look for private information: {e}");
                if (!open) return;
                list.Children.Clear();
                list.Children.Add(Ui.Hint("The image could not be read."));
                Tell(e.Message, true);
            }
        }
    }

    /// <summary>Hides places on every layer, also on those that do not show now, so nothing of them stays in a file with layers.</summary>
    internal static ImageDoc Cover(ImageDoc d, IReadOnlyList<SKRectI> places, CoverWith with)
    {
        bool Over(SKRect bounds) => places.Any(p => bounds.IntersectsWith(p));
        ImageLayer Change(ImageLayer l)
        {
            if (l.Mark is { } m && !Over(m.Bounds)) return l;
            var b = Pixel.Copy(l.ToPixels(d.Width, d.Height));
            using (var canvas = new SKCanvas(b))
                foreach (var p in places)
                {
                    if (with == CoverWith.Box)
                    {
                        canvas.DrawRect(p, new SKPaint { BlendMode = SKBlendMode.Clear });
                        continue;
                    }
                    // Few and big squares, so that the letters can't be worked out from them.
                    int size = Math.Max(8, p.Height / 2);
                    using var part = Pixel.New(p.Width, p.Height);
                    using (var to = new SKCanvas(part)) to.DrawBitmap(b, -p.Left, -p.Top);
                    using var hidden = ImageView.Hidden(part, with == CoverWith.Blur, size);
                    canvas.DrawBitmap(hidden, p.Left, p.Top, new SKPaint { BlendMode = SKBlendMode.Src });
                }
            return l with { Mark = null, Pixels = b };
        }
        var done = d with { Layers = [.. d.Layers.Select(Change)] };
        if (with != CoverWith.Box) return done;
        var boxes = Pixel.New(d.Width, d.Height);
        using (var canvas = new SKCanvas(boxes))
            foreach (var p in places) canvas.DrawRect(p, new SKPaint { Color = SKColors.Black });
        return done with { Layers = done.Layers.Add(new() { Name = "Hidden places", Pixels = boxes }), Active = done.Layers.Count };
    }
}
