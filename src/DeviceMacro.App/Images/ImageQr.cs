using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>Makes QR codes: what is in them, colors, shapes and a logo.</summary>
public sealed partial class ImagePart
{
    static readonly string[] QrKinds = ["Link", "Text", "Email", "Phone number", "Text message", "Contact", "Wi-Fi", "Place on a map", "Event", "Cryptocurrency"];

    /// <summary>Stays as it was when the tool opens again.</summary>
    string _qrKind = "Link", _qrTab = "Content", _qrLogo = "None";
    readonly Dictionary<string, string> _qrFields = [];
    (DateTime Start, DateTime End) _qrTime;
    QrLook _qrLook = new();
    int _qrSize = 1000;

    string QrField(string name, string usual = "") => _qrFields.GetValueOrDefault(_qrKind + name, usual);

    internal string QrContent() => _qrKind switch
    {
        "Link" => QrText.Link(QrField("Address")),
        "Text" => QrField("Text"),
        "Email" => QrText.Email(QrField("To"), QrField("Subject"), QrField("Message")),
        "Phone number" => QrText.Phone(QrField("Number")),
        "Text message" => QrText.Sms(QrField("Number"), QrField("Message")),
        "Wi-Fi" => QrText.Wifi(QrField("Name of the network"), QrField("Password"), QrField("Protection", "WPA"), QrField("Hidden") == "yes"),
        "Place on a map" => QrText.Place(QrField("Address or coordinates")),
        "Event" => QrText.Event(QrField("Name"), QrField("Place"), _qrTime.Start, _qrTime.End),
        "Cryptocurrency" => QrText.Payment(QrField("Coin", "bitcoin"), QrField("Address"), QrField("Amount")),
        _ => QrText.Contact(QrField("First name"), QrField("Last name"), QrField("Company"), QrField("Title"), QrField("Mobile"), QrField("Phone"), QrField("Email"), QrField("Website"), QrField("Street"), QrField("Postal code"), QrField("City"), QrField("Country"))
    };

    static readonly (string Name, QrLook Look)[] QrLooks =
    [
        ("Plain", new()),
        ("Round", new() { Body = QrBody.Rounded, Frame = QrCorner.Rounded, Ball = QrCorner.Rounded }),
        ("Dots", new() { Body = QrBody.Dots, Frame = QrCorner.Circle, Ball = QrCorner.Circle, Color = new(0x12, 0x2B, 0x4A) }),
        ("Ocean", new() { Body = QrBody.Rounded, Frame = QrCorner.Leaf, Ball = QrCorner.Leaf, Color = new(0x0B, 0x6E, 0x7C), Second = new(0x1F, 0x3C, 0x9E), Blend = QrBlend.Slanted }),
        ("Sunset", new() { Body = QrBody.Vertical, Frame = QrCorner.Rounded, Ball = QrCorner.Circle, Color = new(0xC2, 0x2F, 0x2F), Second = new(0x6B, 0x21, 0x8F), Blend = QrBlend.Down }),
        ("Forest", new() { Body = QrBody.Diamond, Frame = QrCorner.Diamond, Ball = QrCorner.Diamond, Color = new(0x14, 0x5A, 0x32), Back = new(0xF1, 0xF7, 0xEC) })
    ];

    static Bitmap ToBitmap(SKBitmap b) => new(new MemoryStream(ImageFiles.Encode(b, ".png")));

    internal void AskQr()
    {
        if (_busy || _inPanel || _view.Busy) return;
        if (_qrTime.Start == default) _qrTime = (DateTime.Today.AddDays(1).AddHours(12), DateTime.Today.AddDays(1).AddHours(13));

        var picture = new Avalonia.Controls.Image { Stretch = Stretch.Uniform, MaxWidth = 460, MaxHeight = 460 };
        AutomationProperties.SetName(picture, "QR code");
        var told = Ui.Hint("");
        (told.TextAlignment, told.MaxWidth) = (TextAlignment.Center, 460);
        var body = new ContentControl();
        var tabs = Ui.Row();
        var copy = Ui.Button("Copy", () => _copyPanel?.Invoke(), "Copies the code as an image, to paste in another program (Ctrl+C)");
        bool again = false, runs = false, open = true;
        (bool[,] Code, QrLook Look)? made = null;

        async void Show()
        {
            again = true;
            if (runs) return;
            runs = true;
            while (again && open)
            {
                again = false;
                string text;
                var look = _qrLook;
                try { text = QrContent(); }
                catch (InvalidOperationException e)
                {
                    Empty(e.Message, true);
                    continue;
                }
                if (text.Trim().Length == 0)
                {
                    Empty("Write what the code has in it. It shows here at once.", false);
                    continue;
                }
                try
                {
                    var (code, image, reads) = await Task.Run(() =>
                    {
                        var c = QrCode.Make(text, look.RealLevel);
                        var i = QrPainter.Draw(c, look, 920);
                        return (c, ToBitmap(i), CodeReader.Read(ToPicture(i)).Any(r => r.Text == text));
                    });
                    if (!open) break;
                    made = (code, look);
                    Tell("");
                    picture.Source = image;
                    bool light = Light(look.Color) > Light(look.Back) || look.Blend != QrBlend.None && Light(look.Second) > Light(look.Back);
                    (told.Text, told.Foreground) = !reads ? ("This can't be read. Use darker colors, a smaller logo or plainer shapes.", Ui.Warning)
                        : light && !look.SeeThrough ? ("It was read here, but many phones can't read a light code on a dark background. Make the code darker than the background.", Ui.Warning)
                        : look.Margin < 2 ? ("It was read here, but phones may need a wider empty edge around it.", Ui.Warning)
                        : (look.SeeThrough ? "The code can be read on a light background." : "The code can be read.", Ui.Good);
                }
                catch (Exception e) when (e is InvalidOperationException or DllNotFoundException or ExternalException) { Empty(e is InvalidOperationException ? e.Message : "QR codes can't be made on this computer.", true); }
            }
            runs = false;
        }
        void Empty(string why, bool wrong) => (made, picture.Source, told.Text, told.Foreground) = (null, null, why, wrong ? Ui.Warning : Ui.Muted);
        static double Light(SKColor c) => 0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue;
        void Look(Func<QrLook, QrLook> change)
        {
            _qrLook = change(_qrLook);
            Show();
        }

        (bool[,] Code, QrLook Look) Ready() => made is { } m && !again && !runs ? m : throw new InvalidOperationException(told.Text is { Length: > 0 } t && made == null ? t : "Wait a moment until the code is ready.");
        string Name() => "QR code" + (_qrKind is "Link" or "Text" ? "" : $" {_qrKind.ToLowerInvariant()}");

        void Tab(string tab)
        {
            _qrTab = tab;
            foreach (var b in tabs.Children.OfType<Button>())
                if ((string?)b.Content == tab) b.Background = Ui.Chosen;
                else b.ClearValue(BackgroundProperty);
            body.Content = tab switch { "Colors" => Colors(), "Shapes" => Shapes(), "Logo" => Logos(), "Size" => Sizes(), _ => Content() };
        }

        Control Text(string name, string tip = "", bool tall = false)
        {
            string key = _qrKind + name;
            var box = Ui.Input(QrField(name), tip, v => { _qrFields[key] = v; Show(); });
            AutomationProperties.SetName(box, name);
            if (tall) (box.AcceptsReturn, box.MinHeight, box.MaxHeight, box.TextWrapping) = (true, 84, 200, TextWrapping.Wrap);
            return Ui.Field(name, box);
        }

        Control When(string name, DateTime now, Action<DateTime> changed)
        {
            var day = new CalendarDatePicker { SelectedDate = now.Date, Width = 150 };
            var clock = new TimePicker { SelectedTime = now.TimeOfDay, ClockIdentifier = "24HourClock", MinWidth = 0, Width = 130 };
            AutomationProperties.SetName(day, name);
            AutomationProperties.SetName(clock, name + " time");
            void Set() => changed((day.SelectedDate ?? now.Date) + (clock.SelectedTime ?? now.TimeOfDay));
            day.SelectedDateChanged += (_, _) => Set();
            clock.SelectedTimeChanged += (_, _) => Set();
            return Ui.Field(name, Ui.Row(day, clock));
        }

        Control Content()
        {
            List<Control> all = [Ui.Field("What the code does", Ui.Choice(QrKinds.Select(k => (k, k)), _qrKind, v => { _qrKind = v; Tab("Content"); Show(); }))];
            string wifi = _qrKind;
            all.AddRange(_qrKind switch
            {
                "Link" => [Text("Address", "example.com"), Ui.Hint("Opens a web page, a video, a file that is online, or a profile in a social media.")],
                "Text" => [Text("Text", tall: true)],
                "Email" => [Text("To"), Text("Subject"), Text("Message", tall: true)],
                "Phone number" => [Text("Number", "+358…")],
                "Text message" => [Text("Number", "+358…"), Text("Message", tall: true)],
                "Wi-Fi" => [Text("Name of the network"), Ui.Field("Protection", Ui.Choice([("WPA, WPA2 or WPA3", "WPA"), ("WEP (old)", "WEP"), ("No password", "")], QrField("Protection", "WPA"), v => { _qrFields[wifi + "Protection"] = v; Show(); })), Text("Password"),
                    Check("The network is hidden", QrField("Hidden") == "yes", v => { _qrFields[wifi + "Hidden"] = v ? "yes" : ""; Show(); }), Ui.Hint("Everyone who reads the code gets the password.")],
                "Place on a map" => [Text("Address or coordinates", "60.1699, 24.9384"), Ui.Hint("Opens the place in Google Maps.")],
                "Event" => [Text("Name"), Text("Place"), When("Starts", _qrTime.Start, v => { _qrTime.Start = v; Show(); }), When("Ends", _qrTime.End, v => { _qrTime.End = v; Show(); })],
                "Cryptocurrency" => [Ui.Field("Coin", Ui.Choice([("Bitcoin", "bitcoin"), ("Bitcoin Cash", "bitcoincash"), ("Ethereum", "ethereum"), ("Litecoin", "litecoin"), ("Dash", "dash")], QrField("Coin", "bitcoin"), v => { _qrFields[wifi + "Coin"] = v; Show(); })), Text("Address"), Text("Amount", "Not needed")],
                _ => (Control[])[Text("First name"), Text("Last name"), Text("Mobile"), Text("Phone"), Text("Email"), Text("Website"), Text("Company"), Text("Title"), Text("Street"), Text("Postal code"), Text("City"), Text("Country")]
            });
            return Ui.Column([.. all]);
        }

        Control Color(string name, SKColor now, Action<SKColor> changed)
        {
            var row = (StackPanel)ColorChoice(now, changed);
            AutomationProperties.SetName(row.Children[0], name);
            return Ui.Field(name, row);
        }

        Control Colors()
        {
            var ready = Ui.Wrap([.. QrLooks.Select(r =>
            {
                var b = new Button { Padding = new Thickness(4), Margin = new Thickness(0, 0, 6, 6), Content = new Avalonia.Controls.Image { Source = ToBitmap(QrPainter.Draw(QrCode.Make("DeviceMacro"), r.Look with { Margin = 2 }, 116)), Width = 58, Height = 58 } };
                AutomationProperties.SetName(b, "Look " + r.Name);
                ToolTip.SetTip(b, r.Name);
                b.Click += (_, _) =>
                {
                    // The logo and the size stay.
                    Look(l => r.Look with { Logo = l.Logo, LogoSize = l.LogoSize, ClearBehind = l.ClearBehind, Margin = l.Margin, Level = l.Level });
                    Tab("Colors");
                };
                return (Control)b;
            })]);
            var l = _qrLook;
            List<Control> all = [Ui.Field("Ready looks", ready), Color("Color of the code", l.Color, c => Look(x => x with { Color = c })),
                Ui.Field("Blend of two colors", Ui.Choice([("None", QrBlend.None), ("Left to right", QrBlend.Across), ("Top to bottom", QrBlend.Down), ("Slanted", QrBlend.Slanted), ("From the middle", QrBlend.Round)], l.Blend, v => { Look(x => x with { Blend = v }); Tab("Colors"); }))];
            if (l.Blend != QrBlend.None) all.Add(Color("Second color", l.Second, c => Look(x => x with { Second = c })));
            all.Add(Check("Corners in another color", l.CornerColor != null, v => { Look(x => x with { CornerColor = v ? x.Color : null }); Tab("Colors"); }));
            if (l.CornerColor is { } corner) all.Add(Color("Color of the corners", corner, c => Look(x => x with { CornerColor = c })));
            all.Add(Check("See-through background", l.SeeThrough, v => { Look(x => x with { SeeThrough = v }); Tab("Colors"); }, "For putting the code on top of another image"));
            if (!l.SeeThrough) all.Add(Color("Background", l.Back, c => Look(x => x with { Back = c })));
            return Ui.Column([.. all]);
        }

        Control Pick<T>(string name, T now, Func<T, SKBitmap> sample, Action<T> set) where T : struct, Enum => Ui.Field(name, Ui.Wrap([.. Enum.GetValues<T>().Select(v =>
        {
            var b = new Button { Padding = new Thickness(6), Margin = new Thickness(0, 0, 6, 6), Content = new Avalonia.Controls.Image { Source = ToBitmap(sample(v)), Width = 28, Height = 28 } };
            if (v.Equals(now)) b.Background = Ui.Chosen;
            AutomationProperties.SetName(b, $"{name}: {v}");
            ToolTip.SetTip(b, v.ToString());
            b.Click += (_, _) => { set(v); Tab("Shapes"); };
            return (Control)b;
        })]));

        Control Shapes() => Ui.Column(Pick("Squares of the code", _qrLook.Body, QrPainter.Sample, v => Look(l => l with { Body = v })), Pick("Rings in the corners", _qrLook.Frame, QrPainter.SampleFrame, v => Look(l => l with { Frame = v })), Pick("Middle of the corners", _qrLook.Ball, QrPainter.SampleBall, v => Look(l => l with { Ball = v })));

        Control Logos()
        {
            void Set(string name, SKBitmap? logo)
            {
                _qrLogo = name;
                Look(l => l with { Logo = logo });
                Tab("Logo");
            }
            async void Own()
            {
                if (TopLevel.GetTopLevel(this) is not { } top) return;
                var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose a logo", FileTypeFilter = [new("Images") { Patterns = ImageFiles.Reads }] });
                if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path || !open) return;
                try { Set(Path.GetFileName(path), Small(await Task.Run(() => ImageFiles.Open(path).Render()))); }
                catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { Tell(e.Message, true); }
            }
            // A big logo would make a big file of a small code.
            static SKBitmap Small(SKBitmap b) => Fitted(b.Width, b.Height, 1000) is var (w, h) && (w, h) == (b.Width, b.Height) ? b : ImageEdit.Scaled(b, w, h);
            var ready = Ui.Wrap([.. QrPainter.Logos.Select(name =>
            {
                var b = new Button { Padding = new Thickness(5), Margin = new Thickness(0, 0, 6, 6), Content = new Avalonia.Controls.Image { Source = ToBitmap(QrPainter.Logo(name, _qrLook.Color)), Width = 32, Height = 32 } };
                if (_qrLogo == name) b.Background = Ui.Chosen;
                AutomationProperties.SetName(b, "Logo " + name);
                ToolTip.SetTip(b, name);
                b.Click += (_, _) => Set(name, QrPainter.Logo(name, _qrLook.Color));
                return (Control)b;
            })]);
            List<Control> ways = [Ui.Button("Choose an image…", Own)];
            if (Image is { } d) ways.Add(Ui.Button("Use the open image", () => Set(_title, Small(PartOf(d.Render(), null) ?? d.Render()))));
            List<Control> all = [Ui.Hint(_qrLook.Logo == null ? "No logo" : _qrLogo), ready, Ui.Row([.. ways])];
            if (_qrLook.Logo != null)
                all.AddRange([Ui.Button("Take the logo away", () => Set("None", null)), Under("Size", "%", _qrLook.LogoSize, 8, 30, v => Look(l => l with { LogoSize = v })),
                    Check("No squares behind the logo", _qrLook.ClearBehind, v => Look(l => l with { ClearBehind = v }))]);
            return Ui.Column([.. all]);
        }

        NumericUpDown Side()
        {
            var n = Ui.Number(_qrSize, 100, 4000, 100, v => _qrSize = v);
            n.HorizontalAlignment = HorizontalAlignment.Left;
            return n;
        }
        Control Sizes() => Ui.Column(Ui.Field("Side in pixels", Side()), Ui.Hint("Use 1000 or more for print."), Under("Empty edge", "squares", _qrLook.Margin, 0, 10, v => Look(l => l with { Margin = v })),
            Ui.Field("Works when a part is hidden", Ui.Choice([("Automatic", QrLevel.Auto), ("7 %", QrLevel.L), ("15 %", QrLevel.M), ("25 %", QrLevel.Q), ("30 %", QrLevel.H)], _qrLook.Level, v => Look(l => l with { Level = v }))), Ui.Hint("More of it makes the code denser. Automatic uses the most when there is a logo."));

        async Task File(string ending)
        {
            (bool[,] Code, QrLook Look) now;
            try { now = Ready(); }
            catch (InvalidOperationException e)
            {
                Tell(e.Message, true);
                return;
            }
            if (TopLevel.GetTopLevel(this) is not { } top) return;
            var options = new FilePickerSaveOptions { Title = "Save the QR code", SuggestedFileName = Name(), DefaultExtension = ending[1..], FileTypeChoices = [new(ending[1..].ToUpperInvariant()) { Patterns = ["*" + ending] }] };
            string? path = AskPlace != null ? await AskPlace(options) : (await top.StorageProvider.SaveFilePickerAsync(options))?.TryGetLocalPath();
            if (path == null) return;
            if (!Path.GetExtension(path).Equals(ending, StringComparison.OrdinalIgnoreCase)) path += ending;
            try
            {
                int side = _qrSize;
                await Task.Run(() => System.IO.File.WriteAllBytes(path, ending == ".svg" ? QrPainter.Svg(now.Code, now.Look, side) : ending == ".pdf" ? QrPainter.Pdf(now.Code, now.Look, side) : ImageFiles.Encode(QrPainter.Draw(now.Code, now.Look, side), ending)));
                Tell($"Saved: {path}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Tell(e.Message, true); }
        }

        tabs.Children.AddRange(new[] { "Content", "Colors", "Shapes", "Logo", "Size" }.Select(t => (Control)Ui.Button(t, () => Tab(t))));
        tabs.Spacing = 4;
        async Task Copy()
        {
            try
            {
                var (code, look) = Ready();
                await Put(QrPainter.Draw(code, look, _qrSize));
            }
            catch (InvalidOperationException e) { Tell(e.Message, true); }
        }
        var files = Ui.Field("Save straight to a file", Ui.Row(Ui.Button("PNG…", () => _ = File(".png")), Ui.Button("SVG…", () => _ = File(".svg"), "Stays sharp in every size"), Ui.Button("PDF…", () => _ = File(".pdf"), "Stays sharp in every size")));
        var layer = Ui.Button("Add as a layer", () =>
        {
            try
            {
                var (code, look) = Ready();
                // It should fit the image that is open.
                int side = Math.Min(_qrSize, Math.Min(Image!.Width, Image.Height));
                if (side < code.GetLength(0) + 2 * look.Margin) throw new InvalidOperationException("The open image is too small for this code.");
                var b = QrPainter.Draw(code, look, side);
                ClosePanel();
                AddLayer(ImageDoc.Of(b), Name());
                Use(ImageTool.Move);
            }
            catch (InvalidOperationException e) { Tell(e.Message, true); }
        }, "Puts the code on top of the open image, where you can move it and change its size");
        layer.IsVisible = Image != null;

        Panel("QR code", "Open in the editor", () =>
        {
            var (code, look) = Ready();
            var b = QrPainter.Draw(code, look, _qrSize);
            ClosePanel();
            Take(ImageDoc.Of(b), Name(), null);
            return true;
        }, tabs, body, Ui.Row(copy, layer), files);
        _copyPanel = () => _ = Copy();
        _closed = () => open = false;
        _side.Width = 368;
        _cover.Child = new StackPanel { Spacing = 14, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(20), Children = { picture, told } };
        _cover.IsVisible = true;
        Tab(_qrTab);
        Show();
    }

    /// <summary>Over the image while something else is made.</summary>
    readonly Border _cover = new() { Background = Ui.Well, IsVisible = false };
    Action? _closed, _copyPanel;

    /// <summary>Ctrl+C copies the code also while a text is being written, unless a part of that text is selected.</summary>
    void CopyInPanel(object? sender, KeyEventArgs e)
    {
        if (_copyPanel == null || e.Key != Key.C || e.KeyModifiers != KeyModifiers.Control) return;
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox { SelectedText.Length: > 0 }) return;
        e.Handled = true;
        _copyPanel();
    }
}
