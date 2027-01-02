using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.App.Images;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App.Videos;

/// <summary>The settings of what is chosen, beside the picture, and making the finished video.</summary>
public sealed partial class VideoPart
{
    static readonly (string, Passage)[] Passages = [("A plain cut", Passage.None), ("Fade to the next", Passage.Fade), ("Through black", Passage.Black), ("Through white", Passage.White), ("Slide", Passage.Slide), ("Wipe", Passage.Wipe), ("Zoom", Passage.Zoom)];
    static readonly (string, ColorLook)[] Looks = [("As it was", ColorLook.None), ("Vivid", ColorLook.Vivid), ("Warm", ColorLook.Warm), ("Cool", ColorLook.Cool), ("Faded", ColorLook.Faded), ("Black and white", ColorLook.BlackWhite), ("Sepia", ColorLook.Sepia)];
    static Lazy<(string, string)[]> Fonts { get; } = new(() => [("Inter", ""), .. SKFontManager.Default.FontFamilies.Where(f => f.Length > 0 && f != "Inter" && f[0] != '@').Distinct().Order(StringComparer.CurrentCultureIgnoreCase).Select(f => (f, f))]);
    static readonly (string Name, Func<TimeClip, TimeClip> Make)[] TextLooks =
    [
        ("Plain", c => c with { Color = "#FFFFFF", Edge = "", Box = "", Shadow = true }),
        ("Edge", c => c with { Color = "#FFFFFF", Edge = "#000000", Box = "", Shadow = false }),
        ("Box", c => c with { Color = "#FFFFFF", Edge = "", Box = "#111827", Shadow = false }),
        ("Yellow", c => c with { Color = "#FFD60A", Edge = "#000000", Box = "", Shadow = false }),
        ("Note", c => c with { Color = "#111827", Edge = "", Box = "#FFFFFF", Shadow = false })
    ];
    /// <summary>Where the text of the chosen piece is written.</summary>
    TextBox? _textBox;
    /// <summary>The groups of settings that the person has closed.</summary>
    static readonly HashSet<string> _closed = ["Place and shape", "Colors", "Cut the edges", "Green background"];

    void Set(string what, Func<TimeClip, bool> which, Func<TimeClip, TimeClip> change)
    {
        if (Doc is not { } d || _busy) return;
        var ids = Picked.Where(which).Select(c => c.Id).ToList();
        if (ids.Count == 0) return;
        _keepSide = true;
        try { Push(d.Change(ids, change), what, true); }
        finally { _keepSide = false; }
    }

    static StackPanel Number(string name, string unit, int now, int least, int most, Action<int> changed, bool fine = false)
    {
        var row = (StackPanel)ImagePart.Number(name, unit, now, least, most, changed, 82, fine);
        (row.Spacing, row.Children[0].Width, row.Children[2].Width) = (6, 76, 14);
        ((TextBlock)row.Children[0]).TextWrapping = ((TextBlock)row.Children[2]).TextWrapping = TextWrapping.NoWrap;
        return row;
    }

    static Control Seconds(string name, long now, long least, long most, Action<long> changed)
    {
        static decimal Of(long time) => Math.Round((decimal)time / VideoDoc.Second, 2);
        var box = new NumericUpDown { Value = Of(now), Minimum = Of(least), Maximum = Of(most), Increment = 0.1m, FormatString = "0.##", Width = 120 };
        AutomationProperties.SetName(box, name);
        box.ValueChanged += (_, e) => { if (e.NewValue is { } v && v != Of(now)) changed(now = (long)(v * VideoDoc.Second)); };
        var label = Ui.Hint(name);
        label.Width = 96;
        return Ui.Row(label, box, Ui.Hint("seconds"));
    }

    static CheckBox Tick(string text, bool now, Action<bool> changed, string? tip = null)
    {
        var box = new CheckBox { Content = text, IsChecked = now };
        box.IsCheckedChanged += (_, _) => changed(box.IsChecked == true);
        if (tip != null) ToolTip.SetTip(box, tip);
        return box;
    }

    static Control Pick<T>(string name, IEnumerable<(string, T)> all, T now, Action<T> changed)
    {
        var box = Ui.Choice(all, now, changed);
        box.Width = 168;
        AutomationProperties.SetName(box, name);
        var label = Ui.Hint(name);
        label.Width = 96;
        return Ui.Row(label, box);
    }

    static Control ColorOf(string name, string now, Action<string> changed)
    {
        var label = Ui.Hint(name);
        label.Width = 96;
        var pick = Ui.PickColor(now, changed);
        AutomationProperties.SetName(pick, name);
        return Ui.Row(label, pick);
    }

    /// <summary>A color that can also be left out.</summary>
    static Control MaybeColor(string name, string now, string usual, Action<string> changed)
    {
        string color = now.Length > 0 ? now : usual;
        var pick = Ui.PickColor(color, c => changed(color = c));
        AutomationProperties.SetName(pick, name + " color");
        pick.IsEnabled = now.Length > 0;
        var tick = Tick(name, now.Length > 0, on =>
        {
            pick.IsEnabled = on;
            changed(on ? color : "");
        });
        tick.Width = 96;
        return Ui.Row(tick, pick);
    }

    /// <summary>A heading that hides what is below it.</summary>
    static Control Group(string name, params Control[] items)
    {
        var body = Ui.Column(items);
        body.Margin = new Thickness(0, 6, 0, 6);
        var arrow = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M2,4 L7,9 L12,4"), Stroke = Ui.Muted, StrokeThickness = 1.5, Width = 11, Height = 7, Stretch = Stretch.Uniform };
        void Show()
        {
            body.IsVisible = !_closed.Contains(name);
            arrow.RenderTransform = new RotateTransform(body.IsVisible ? 0 : -90);
        }
        var head = new Button { Content = Ui.Row(arrow, new TextBlock { Text = name, FontWeight = FontWeight.SemiBold }), Background = Brushes.Transparent, Padding = new Thickness(2, 4), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(head, name);
        head.Click += (_, _) =>
        {
            if (!_closed.Remove(name)) _closed.Add(name);
            Show();
        };
        Show();
        return new StackPanel { Children = { new Border { Height = 1, Background = Ui.Line }, head, body } };
    }

    void ShowSide()
    {
        _textBox = null;
        var all = Doc is not { } d ? [] : Picked.ToList() is { Count: > 0 } chosen ? OfChosen(d, chosen) : OfProject(d);
        var column = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 14, 0) };
        column.Children.AddRange(all);
        _side.Content = new ScrollViewer { Content = column };
    }

    List<Control> OfProject(VideoDoc d)
    {
        var back = ColorOf("Background", d.Back, c =>
        {
            _keepSide = true;
            try { Push(Doc! with { Back = c }, "Change the background", true); }
            finally { _keepSide = false; }
        });
        return
        [
            Ui.Heading("Project"), Ui.Hint($"{d.Width} x {d.Height}, {d.Fps} frames per second"), Ui.Button("Change the shape…", AskShape, "Landscape, portrait or square, and the frames per second"), back,
            Tick("Ends stick to each other", _line.Snaps, on => { _line.Snaps = on; _model.Config.VideoLoose = !on; _model.Touch(); }, "While you drag. Alt does the opposite for a moment."),
            Tick("Texts and sounds follow", _line.Together, on => { _line.Together = on; _model.Config.VideoApart = !on; _model.Touch(); }, "When something before them is cut or moved, they stay with the piece that they are over"),
            new Border { Height = 1, Background = Ui.Line, Margin = new Thickness(0, 6) },
            Ui.Hint(d.IsEmpty ? "Add videos, images and music first. Then click a piece on the timeline to change it." : "Click a piece on the timeline to change it. Hold Ctrl to choose many."),
            Ui.Hint("Drag the ends of a piece to make it shorter. The yellow sign between two pieces chooses the transition.")
        ];
    }

    List<Control> OfChosen(VideoDoc d, List<TimeClip> chosen)
    {
        var c = chosen[0];
        bool one = chosen.Count == 1;
        _atEnd = one && c.To != null ? AtEnd(c) : null;
        List<Control> all = [new TextBlock { Text = one ? c.Kind == ClipKind.Text ? "Text" : c.Name : $"{chosen.Count} pieces", FontWeight = FontWeight.SemiBold, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis }];
        if (one && c.File.Length > 0) ToolTip.SetTip(all[0], c.File);

        if (chosen.FirstOrDefault(x => x.Kind == ClipKind.Text) is { } text) all.Add(OfText(text, one));
        if (chosen.All(x => x.Kind == ClipKind.Color)) all.Add(ColorOf("Color", c.Color, v => Set("Change the color", _ => true, x => x with { Color = v })));

        List<Control> time = [];
        if (chosen.FirstOrDefault(x => x.HasEnd) is { } quick) time.Add(Number("Speed", "%", (int)Math.Round(quick.Speed * 100), (int)(VideoEdit.Slowest * 100), (int)(VideoEdit.Fastest * 100), v => SetSpeed(v / 100.0), true));
        if (chosen.FirstOrDefault(x => !x.HasEnd) is { } still) time.Add(Seconds("Length", still.Length, VideoDoc.Second / 10, 3600 * VideoDoc.Second, SetLength));
        int at = one ? d.Main.FindIndex(x => x.Id == c.Id) : -1;
        if (at > 0) time.AddRange(OfPassage(c));
        all.Add(Group("Time", [.. time]));

        static bool Heard(TimeClip x) => x.Kind == ClipKind.Sound || x is { Kind: ClipKind.Video, HasSound: true, Still: false };
        if (chosen.FirstOrDefault(Heard) is { } sound)
            all.Add(Group("Sound", Number("Volume", "%", sound.Volume, 0, VideoEdit.Loudest, v => Set("Change the volume", Heard, x => x with { Volume = v })), Tick("Muted", sound.Muted, v => Set("Mute", Heard, x => x with { Muted = v }))));
        long longest = Math.Max(VideoDoc.Second / 10, c.Duration / 2);
        all.Add(Group("Fade", Seconds("In", c.FadeIn, 0, longest, v => Set("Fade in", _ => true, x => x with { FadeIn = Math.Min(v, x.Duration) })), Seconds("Out", c.FadeOut, 0, longest, v => Set("Fade out", _ => true, x => x with { FadeOut = Math.Min(v, x.Duration) }))));

        static bool Seen(TimeClip x) => x.HasPicture;
        static bool Filmed(TimeClip x) => x.Kind is ClipKind.Video or ClipKind.Image;
        if (chosen.FirstOrDefault(Seen) is { } p)
        {
            all.Add(OfMovement(p, one));
            string when = p.To == null ? "" : AtEnd(p) ? " at the end" : " at the start";
            p = Posed(p);
            List<Control> place = [Number("Opacity", "%", p.Opacity, 0, 100, v => Set("Change the opacity", Seen, x => x with { Opacity = v }))];
            if (p.Kind != ClipKind.Text) place.Add(Number("Size", "%", (int)Math.Round(p.Size * 100), 2, 1000, v => SetPose("Change the size", x => x.HasPicture && x.Kind != ClipKind.Text, x => x with { Size = v / 100.0 }), true));
            else if (p.To != null) place.Add(Number("Zoom", "%", (int)Math.Round(p.Size * 100), 2, 1000, v => SetPose("Change the size", x => x.To != null, x => x with { Size = v / 100.0 }), true));
            place.Add(Number("Turned", "°", (int)Math.Round(p.Turn), -180, 180, v => SetPose("Turn", Seen, x => x with { Turn = v })));
            place.Add(Number("Sideways", "%", (int)Math.Round(p.X * 100), -100, 200, v => SetPose("Move the picture", Seen, x => x with { X = v / 100.0 })));
            place.Add(Number("Up, down", "%", (int)Math.Round(p.Y * 100), -100, 200, v => SetPose("Move the picture", Seen, x => x with { Y = v / 100.0 })));
            if (chosen.Any(Filmed)) place.Add(Tick("Fill the whole video", p.Fill, v => Set("Fill the video", Filmed, x => x with { Fill = v }), "Leaves out what does not fit, so that there are no empty edges"));
            place.Add(Ui.Row(Tick("Mirror", p.MirrorX, v => Set("Mirror", Seen, x => x with { MirrorX = v })), Tick("Upside down", p.MirrorY, v => Set("Mirror", Seen, x => x with { MirrorY = v }))));
            place.Add(Ui.Button("Back to the middle", () =>
            {
                Set("Back to the middle", Seen, x => x with { X = 0.5, Y = 0.5, Size = 1, Turn = 0, To = null, PathFrom = 0, PathTo = 1, MirrorX = false, MirrorY = false, Fill = false });
                ShowSide();
            }));
            if (when.Length > 0) place.Insert(1, Ui.Hint($"Size, turn and place{when} of the movement:"));
            all.Add(Group("Place and shape", [.. place]));
        }
        if (chosen.FirstOrDefault(Filmed) is { } f)
        {
            Control Cut(string name, double now, Func<TimeClip, double, TimeClip> change) => Number(name, "%", (int)Math.Round(now * 100), 0, 49, v => Set("Cut the edges", Filmed, x => change(x, v / 100.0)));
            all.Add(OfKey(f, one));
            all.Add(Group("Cut the edges", Cut("Left", f.CutLeft, (x, v) => x with { CutLeft = v }), Cut("Right", f.CutRight, (x, v) => x with { CutRight = v }), Cut("Top", f.CutTop, (x, v) => x with { CutTop = v }), Cut("Bottom", f.CutBottom, (x, v) => x with { CutBottom = v })));
            Control Of(string name, int now, Func<TimeClip, int, TimeClip> change) => Number(name, "", now, -100, 100, v => Set($"Change {name.ToLowerInvariant()}", Filmed, x => change(x, v)));
            all.Add(Group("Colors", Pick("Look", Looks, f.Look, v => Set("Change the look", Filmed, x => x with { Look = v })), Of("Light", f.Light, (x, v) => x with { Light = v }), Of("Contrast", f.Contrast, (x, v) => x with { Contrast = v }), Of("Colors", f.Colors, (x, v) => x with { Colors = v }), Of("Warmth", f.Warmth, (x, v) => x with { Warmth = v }),
                Ui.Button("As they were", () =>
                {
                    Set("Colors as they were", Filmed, x => x with { Look = ColorLook.None, Light = 0, Contrast = 0, Colors = 0, Warmth = 0 });
                    ShowSide();
                })));
        }
        return all;
    }

    Control OfText(TimeClip c, bool one)
    {
        static bool Text(TimeClip x) => x.Kind == ClipKind.Text;
        // In the same font, because that changes them the most.
        var looks = Samples([.. TextLooks.Select(l => new VideoSample(l.Name, VideoSample.For(x => l.Make(x with { Font = c.Font })), l.Make(c) == c, () =>
        {
            Set("Change the look of the text", Text, l.Make);
            ShowSide();
        }))]);
        var body = Ui.Column(looks,
            Pick("Font", Fonts.Value, c.Font, v => Set("Change the font", Text, x => x with { Font = v })),
            Number("Size", "", c.FontSize, 8, 600, v => Set("Change the size", Text, x => x with { FontSize = v }), true),
            Ui.Row(Tick("Bold", c.Bold, v => Set("Bold", Text, x => x with { Bold = v })), Tick("Italic", c.Italic, v => Set("Italic", Text, x => x with { Italic = v })), Tick("Shadow", c.Shadow, v => Set("Shadow", Text, x => x with { Shadow = v }))),
            Pick("Lines", [("To the left", TextSide.Left), ("In the middle", TextSide.Middle), ("To the right", TextSide.Right)], c.Side, v => Set("Change the lines", Text, x => x with { Side = v })),
            ColorOf("Color", c.Color, v => Set("Change the color", Text, x => x with { Color = v })),
            MaybeColor("Edge", c.Edge, "#000000", v => Set("Change the edge", Text, x => x with { Edge = v })),
            MaybeColor("Box", c.Box, "#111827", v => Set("Change the box", Text, x => x with { Box = v })));
        if (!one) return body;
        _textBox = Ui.Input(c.Text, "Write here", v => Set("Write", Text, x => x with { Text = v }));
        (_textBox.AcceptsReturn, _textBox.MinHeight, _textBox.MaxHeight, _textBox.TextWrapping) = (true, 62, 160, TextWrapping.Wrap);
        AutomationProperties.SetName(_textBox, "Text");
        body.Children.Insert(0, _textBox);
        return body;
    }

    Control[] OfPassage(TimeClip c)
    {
        long longest = Math.Max(VideoDoc.Second / 10, Math.Min(5 * VideoDoc.Second, c.Duration / 2));
        long now = c.PassageLength > 0 ? c.PassageLength : VideoEdit.PassageLength;
        List<VideoSample> all = [];
        foreach (var (name, how) in Passages)
            all.Add(new(name, VideoSample.For(how), c.Passage == how, () =>
            {
                SetPassage(c.Id, how, null);
                foreach (var (i, s) in all.Index()) s.Chosen = Passages[i].Item2 == how;
            }));
        return [Ui.Hint("Transition"), Samples(all), Seconds("It takes", now, VideoDoc.Second / 10, longest, v => SetPassage(c.Id, null, v))];
    }

    static WrapPanel Samples(IEnumerable<VideoSample> all)
    {
        var row = new WrapPanel { Width = 282, ItemSpacing = 5, LineSpacing = 5, HorizontalAlignment = HorizontalAlignment.Left };
        row.Children.AddRange(all);
        return row;
    }

    // --- movement ----------------------------------------------------------------------

    /// <summary>The settings show the end of the movement (true) or its start. Null when nothing moves.</summary>
    bool? _atEnd;
    bool AtEnd(TimeClip c) => Doc?.PlaceOf(c.Id) is { } p && VideoEdit.IsEnd(c, p.Start, Here);

    /// <summary>The piece with the place and size that the settings are for.</summary>
    TimeClip Posed(TimeClip c)
    {
        if (c.To == null) return c;
        c = c.OwnPath();
        return AtEnd(c) ? c with { X = c.To!.X, Y = c.To.Y, Size = c.To.Size, Turn = c.To.Turn } : c;
    }

    void SetPose(string what, Func<TimeClip, bool> which, Func<TimeClip, TimeClip> change) => Set(what, which, c =>
    {
        if (c.To == null) return change(c);
        var (own, made) = (c.OwnPath(), change(Posed(c)));
        return AtEnd(c) ? own with { To = new(made.X, made.Y, made.Size, made.Turn) } : own with { X = made.X, Y = made.Y, Size = made.Size, Turn = made.Turn };
    });

    static readonly (string Name, Func<TimeClip, TimeClip> Make)[] Movements =
    [
        ("Zoom in", c => c with { To = new(c.X, c.Y, c.Size * 1.25, c.Turn) }),
        ("Zoom out", c => c with { Size = c.Size * 1.25, To = new(c.X, c.Y, c.Size, c.Turn) }),
        // A little bigger, so that the edges of the picture do not come in sight.
        ("To the left", c => c with { X = c.X + 0.08, Size = c.Size * 1.18, To = new(c.X - 0.08, c.Y, c.Size * 1.18, c.Turn) }),
        ("To the right", c => c with { X = c.X - 0.08, Size = c.Size * 1.18, To = new(c.X + 0.08, c.Y, c.Size * 1.18, c.Turn) })
    ];

    /// <summary>A movement is put on what was there before the last one.</summary>
    static TimeClip Still(TimeClip c)
    {
        if (c.To is not { } to) return c;
        c = c.OwnPath();
        to = c.To!;
        // One of the ready movements to a side is taken back whole.
        if (c.Size == to.Size && c.Y == to.Y && Math.Abs(Math.Abs(c.X - to.X) - 0.16) < 1e-6) return c with { X = (c.X + to.X) / 2, Size = c.Size / 1.18, To = null };
        return c with { Size = (c.X, c.Y) == (to.X, to.Y) ? Math.Min(c.Size, to.Size) : c.Size, To = null };
    }

    Control OfMovement(TimeClip c, bool one)
    {
        void Change(string what, Func<TimeClip, TimeClip> make)
        {
            Set(what, x => x.HasPicture, make);
            ShowSide();
            ShowView();
        }
        var ready = Ui.Wrap([.. Movements.Select(m => Ui.Button(m.Name, () => Change(m.Name, x => m.Make(Still(x)))))]);
        List<Control> all = [ready];
        if (c.To != null)
        {
            if (one)
            {
                void To(bool end)
                {
                    if (Doc is not { } d || d.PlaceOf(c.Id) is not { } p) return;
                    Go(end ? Math.Max(p.Start, p.End - d.Frame) : p.Start);
                    ShowSide();
                }
                Button start = Ui.Button("Start", () => To(false), "Shows the start of the movement, so that you can change it"), finish = Ui.Button("End", () => To(true), "Shows the end of the movement, so that you can change it");
                (_atEnd == true ? finish : start).Background = Ui.Chosen;
                all.Add(Ui.Row(Ui.Hint("Change"), start, finish));
                all.Add(Ui.Hint("Move, size and turn the picture with the mouse at the start and at the end. It goes from one to the other."));
            }
            all.Add(Tick("Starts and stops gently", !c.Even, on => Set("Change the movement", x => x.To != null, x => x with { Even = !on })));
            all.Add(Ui.Button("No movement", () => Change("No movement", Still)));
        }
        return Group("Movement and zoom", [.. all]);
    }

    // --- a color that goes away --------------------------------------------------------

    Control OfKey(TimeClip c, bool one)
    {
        static bool Filmed(TimeClip x) => x.Kind is ClipKind.Video or ClipKind.Image;
        List<Control> all = [Tick("Take a color away", c.Key.Length > 0, on =>
        {
            if (!on) Set("Keep the background", Filmed, x => x with { Key = "" });
            else if (one) _ = FindKey(c.Id, null);
            else Set("Take a color away", Filmed, x => x with { Key = "#00C800" });
            ShowSide();
        }, "For a video that was filmed in front of a green or blue background. What is under it shows through.")];
        if (c.Key.Length > 0)
        {
            all.Add(ColorOf("Color", c.Key, v => Set("Change the color that goes away", Filmed, x => x with { Key = v })));
            if (one) all.Add(Ui.Button("Pick it from the picture", () =>
            {
                Stop();
                Tell("Click the background in the picture.");
                _view.NextClick = at =>
                {
                    Tell("");
                    if (at is { } p) _ = FindKey(c.Id, p);
                };
            }));
            all.Add(Number("How much", "", c.KeyRange, 0, 100, v => Set("Change how much goes away", Filmed, x => x with { KeyRange = v })));
            all.Add(Number("Soft edge", "", c.KeySoft, 0, 100, v => Set("Change the soft edge", Filmed, x => x with { KeySoft = v })));
            if (one && Doc!.InMain(c.Id)) all.Add(Ui.Hint("This piece is on the main row, so the background color of the project shows through. Move it to a layer to put another picture under it."));
        }
        return Group("Green background", [.. all]);
    }

    /// <summary>Takes the color that goes away from the picture itself.</summary>
    /// <param name="at">A place in the video, or null to guess by the edges of the picture.</param>
    internal Task FindKey(string id, Point? at) => Work("Looking at the picture", async () =>
    {
        if (Doc is not { } d || d.PlaceOf(id) is not { } p) return;
        // Alone and as it was filmed, so that nothing covers it.
        long time = Math.Clamp(Here, p.Start, p.End - 1);
        var plain = at == null ? p.Clip with { X = 0.5, Y = 0.5, Size = 1, Turn = 0, To = null, Fill = true } : p.Clip.At(p.Start, time);
        plain = plain with { Key = "", Start = 0, From = p.Clip.InFile(p.Start, time), Still = p.Clip.Kind == ClipKind.Video, Speed = 1, Length = VideoDoc.Second, FadeIn = 0, FadeOut = 0, Passage = Passage.None, Opacity = 100, Look = ColorLook.None, Light = 0, Contrast = 0, Colors = 0, Warmth = 0 };
        var found = await Task.Run(() =>
        {
            using var b = VideoExport.Picture(d with { Main = [plain], Layers = [], Sounds = [] }, 0);
            return at is { } spot ? ColorKey.Around(b, (int)(spot.X * b.Width), (int)(spot.Y * b.Height)) : ColorKey.Guess(b);
        });
        if (Doc?.Find(id) == null) return;
        Push(Doc.Change([id], c => c with { Key = $"#{found.Red:X2}{found.Green:X2}{found.Blue:X2}" }), "Take a color away");
    });

    void SetPassage(string id, Passage? how, long? length)
    {
        if (Doc is not { } d) return;
        _keepSide = true;
        try
        {
            var made = d.Change([id], c => c with { Passage = how ?? c.Passage, PassageLength = length ?? (c.PassageLength > 0 ? c.PassageLength : VideoEdit.PassageLength) });
            Push((_line.Together ? VideoEdit.Follow(d, made) : made).Tidy(), "Transition", true);
        }
        finally { _keepSide = false; }
    }

    /// <summary>The choices for the sign between two pieces.</summary>
    void AskPassage(string id, Rect at)
    {
        if (Doc?.Find(id) is not { } c || _busy) return;
        var fly = new Flyout { Placement = PlacementMode.Pointer };
        fly.Content = Ui.Column([Ui.Heading("Transition to the next piece"), .. OfPassage(c), Ui.Button("The same between all pieces", () =>
        {
            fly.Hide();
            if (Doc?.Find(id) is not { } now) return;
            Do("Transitions", d => d with { Main = [.. d.Main.Select(x => x with { Passage = now.Passage, PassageLength = now.PassageLength })] });
        })]);
        fly.Closed += (_, _) => ShowSide();
        fly.ShowAt(_line, true);
    }

    void SetSpeed(double speed)
    {
        if (Doc is not { } d) return;
        _keepSide = true;
        try
        {
            var made = Picked.Where(c => c.HasEnd).Select(c => c.Id).ToList().Aggregate(d, (x, id) => x.SetSpeed(id, speed));
            Push(_line.Together ? VideoEdit.Follow(d, made) : made, "Change the speed", true);
        }
        catch (InvalidOperationException e) { Tell(e.Message, true); }
        finally { _keepSide = false; }
    }

    void SetLength(long length)
    {
        if (Doc is not { } d) return;
        _keepSide = true;
        try
        {
            var made = Picked.Where(c => !c.HasEnd).ToList().Aggregate(d, (x, c) => x.TrimEnd(c.Id, length - c.Duration));
            Push(_line.Together ? VideoEdit.Follow(d, made) : made, "Change the length", true);
        }
        finally { _keepSide = false; }
    }

    void OpenMenu(string? id)
    {
        if (_tab == null || _busy) return;
        var menu = new MenuFlyout { Placement = PlacementMode.Pointer };
        foreach (string name in id == null ? ["Paste", "Files…", "Text", "Color", "", "Select all"] : new[] { "Split", "Cut away the beginning", "Cut away the end", "", "Cut", "Copy", "Paste", "Duplicate", "Delete", "", "Mute or unmute", "Take the sound to its own row", "Move to a layer", "Move to the main row", "Find the file…" })
        {
            if (name.Length == 0)
            {
                menu.Items.Add(new Separator());
                continue;
            }
            var c = _commands.First(c => c.Name == name);
            var line = new MenuItem { Header = name, IsEnabled = c.On(), InputGesture = ImageKeys.Gesture(c.Keys(_model.Config)) };
            line.Click += (_, _) => Dispatcher.UIThread.Post(c.Act, DispatcherPriority.Background);
            menu.Items.Add(line);
        }
        menu.ShowAt(_line, true);
    }

    // --- windows -----------------------------------------------------------------------

    /// <summary>Opens a window of settings in its place. Used by tests.</summary>
    internal Func<Dialog, Task<bool>>? AskWith { get; set; }
    Task<bool> Ask(Dialog window) => AskWith?.Invoke(window) ?? window.Open(this);

    async void AskNew()
    {
        if (_busy) return;
        var ask = new VideoShapeWindow("New video", new());
        if (!await Ask(ask)) return;
        AddTab(ask.Made, "New video");
        _sized.Add(_tab!);
    }

    async void AskShape()
    {
        if (_busy || Doc is not { } d) return;
        var ask = new VideoShapeWindow("Shape of the video", d);
        if (!await Ask(ask) || Doc is not { } now) return;
        _sized.Add(_tab!);
        if ((now.Width, now.Height, now.Fps) != (ask.Made.Width, ask.Made.Height, ask.Made.Fps)) Push(now with { Width = ask.Made.Width, Height = ask.Made.Height, Fps = ask.Made.Fps }, "Change the shape");
    }

    async void ShowSettings() => await Ask(new VideoSettingsWindow(_model, _commands));

    // --- the finished video ------------------------------------------------------------

    async Task AskExport()
    {
        if (_busy || Doc is not { IsEmpty: false } d) return;
        Stop();
        var chosen = Picked.Select(c => d.PlaceOf(c.Id)!.Value).ToList();
        var ask = new VideoExportWindow(d, chosen.Count > 0 ? (chosen.Min(p => p.Start), chosen.Max(p => p.End)) : null);
        if (!await Ask(ask)) return;
        if (await PickPlace("Export the video", PlainTitle, [("MP4 video", ".mp4")], Environment.SpecialFolder.MyVideos) is not { } path) return;
        await Export(path, ask.Choice);
    }

    /// <summary>Makes the finished video. Meanwhile the picture has a bar that shows how far it is.</summary>
    public async Task<bool> Export(string file, ExportChoice how)
    {
        if (Doc is not { } d) return false;
        if (d.All.Any(c => c.File.Length > 0 && Path.GetFullPath(c.File).Equals(Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)))
        {
            Tell("That file is used in this project, so it can't be replaced. Choose another name.", true);
            return false;
        }
        bool done = false;
        await Work("Making the video", async () =>
        {
            var bar = new ProgressBar { Width = 360, Maximum = 1, Height = 8 };
            AutomationProperties.SetName(bar, "Progress");
            var left = Ui.Hint("Starting");
            using var job = _job = new CancellationTokenSource();
            _cover.Child = new StackPanel { Spacing = 14, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Children = { Ui.Heading("Making the video"), bar, left, Ui.Button("Cancel", job.Cancel) } };
            _cover.IsVisible = true;
            try
            {
                await Task.Run(() => VideoExport.Make(d, file, how, _shelf, p => Dispatcher.UIThread.Post(() =>
                {
                    bar.Value = p.Part;
                    left.Text = $"{Math.Floor(p.Part * 100)} %" + (p.Left is { } t ? $", about {Long(t)} left" : "");
                }), job.Token));
                done = true;
            }
            finally { (_job, _cover.IsVisible, _cover.Child) = (null, false, null); }
            long size = new FileInfo(file).Length;
            Tell($"The video is ready: {file} ({Size(size)})");
        });
        if (done)
        {
            Button Open(string text, string path) => Ui.Button(text, () =>
            {
                _ready?.Hide();
                _model.OpenInWindows(path);
            });
            _ready = new Flyout { Placement = PlacementMode.Center, Content = Ui.Column(Ui.Heading("The video is ready"), Ui.Hint(Path.GetFileName(file)), Ui.Row(Open("Watch it", file), Open("Open the folder", Path.GetDirectoryName(Path.GetFullPath(file))!), Ui.Button("Close", () => _ready?.Hide()))) };
            if (TopLevel.GetTopLevel(this) != null && _middle.IsEffectivelyVisible) _ready.ShowAt(_middle);
        }
        return done;
    }
    Flyout? _ready;

    static string Long(TimeSpan t) => t.TotalMinutes < 1 ? $"{Math.Max(1, (int)t.TotalSeconds)} seconds" : t.TotalHours < 1 ? $"{Math.Ceiling(t.TotalMinutes)} minutes" : $"{(int)t.TotalHours} h {t.Minutes} min";
    internal static string Size(long bytes) => bytes < 10_000_000 ? $"{Math.Max(0.1, Math.Round(bytes / 1e6, 1)).ToString(System.Globalization.CultureInfo.InvariantCulture)} MB" : bytes < 1_000_000_000 ? $"{bytes / 1_000_000} MB" : $"{Math.Round(bytes / 1e9, 1).ToString(System.Globalization.CultureInfo.InvariantCulture)} GB";

    async Task ExportSound()
    {
        if (_busy || Doc is not { } d) return;
        Stop();
        if (await PickPlace("Export the sound", PlainTitle, [("MP3", ".mp3"), ("WAV", ".wav"), ("M4A", ".m4a")], Environment.SpecialFolder.MyMusic) is not { } path) return;
        await Work("Making the sound", async () =>
        {
            await Task.Run(() => VideoExport.MakeSound(d, path, _shelf, default));
            Tell($"Saved: {path}");
        });
    }

    async Task SavePicture()
    {
        if (_busy || Doc is not { } d) return;
        Stop();
        long at = Here;
        if (await PickPlace("Save the picture", $"{PlainTitle} {TimelineView.TimeText(at).Replace(':', '.')}", [("PNG", ".png"), ("JPG", ".jpg")], Environment.SpecialFolder.MyPictures) is not { } path) return;
        await Work("Saving the picture", async () =>
        {
            await Task.Run(() => ImageFiles.Save(ImageDoc.Of(VideoExport.Picture(d, at)), path));
            Tell($"Saved: {path}");
        });
    }

    async Task PictureToImages()
    {
        if (_busy || Doc is not { } d) return;
        Stop();
        long at = Here;
        await Work("Taking the picture", async () => PictureAsked?.Invoke(await Task.Run(() => VideoExport.Picture(d, at)), $"{PlainTitle} {TimelineView.TimeText(at).Replace(':', '.')}"));
    }
}
