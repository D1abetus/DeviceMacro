using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>The row above the image, the layers, and the small windows that take their place.</summary>
public sealed partial class ImagePart
{
    static string Hex(SKColor c) => $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}";

    // --- what the tool uses ------------------------------------------------------------

    static readonly string[] Palette = ["#000000", "#FFFFFF", "#EF5350", "#F59E42", "#FFE93B", "#3CCB7F", "#2EC4D6", "#3D9BE9", "#8B7CF6", "#F472B6"];

    Control ColorChoice(SKColor now, Action<SKColor> changed)
    {
        void Set(string hex) => changed(SKColor.Parse(hex));
        var pick = Ui.PickColor(Hex(now), Set);
        AutomationProperties.SetName(pick, "Color");
        var row = Ui.Row(pick);
        row.Spacing = 3;
        foreach (string hex in Palette)
        {
            var b = new Button { Width = 20, Height = 20, Padding = new Thickness(0), Background = new SolidColorBrush(Color.Parse(hex)), BorderBrush = Ui.Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) };
            AutomationProperties.SetName(b, hex);
            b.Click += (_, _) => pick.Color = Color.Parse(hex);
            row.Children.Add(b);
        }
        return row;
    }

    /// <summary>A name, a number and a slider in one row. The wheel and the arrow keys change it by one.</summary>
    /// <param name="fine">Small numbers have more room on the slider than big ones.</param>
    internal static Control Number(string name, string unit, int now, int least, int most, Action<int> changed, double wide = 240, bool fine = false)
    {
        // The slider has its own scale, and the number beside it tells the value.
        const double Whole = 10000;
        double Place(int v) => Whole * (fine ? Math.Sqrt((v - least) / (double)(most - least)) : (v - least) / (double)(most - least));
        int Value(double at) => least + (int)Math.Round((most - least) * (fine ? at / Whole * (at / Whole) : at / Whole));
        var bar = new Slider { Minimum = 0, Maximum = Whole, Value = Place(now), Width = wide, VerticalAlignment = VerticalAlignment.Center };
        bar.Resources["SliderTrackThemeHeight"] = 6.0;
        var box = new NumericUpDown { Value = now, Minimum = least, Maximum = most, Increment = 1, FormatString = "0", Width = 60, ShowButtonSpinner = false };
        AutomationProperties.SetName(box, name);
        AutomationProperties.SetName(bar, name + " slider");
        box.ValueChanged += (_, e) =>
        {
            if (e.NewValue is not { } v || (int)v == now) return;
            now = (int)v;
            if (Value(bar.Value) != now) bar.Value = Place(now);
            changed(now);
        };
        bar.ValueChanged += (_, e) => { if (Value(e.NewValue) is var v && v != now) box.Value = v; };
        void By(int step) => box.Value = Math.Clamp(now + step, least, most);
        bar.AddHandler(KeyDownEvent, (_, e) =>
        {
            int step = e.Key switch { Key.Left or Key.Down => -1, Key.Right or Key.Up => 1, _ => 0 };
            if (step == 0) return;
            e.Handled = true;
            By(step);
        }, RoutingStrategies.Tunnel);
        var row = Ui.Row(Ui.Hint(name), box, Ui.Hint(unit), bar);
        row.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            e.Handled = true;
            if (e.Delta.Y != 0) By(e.Delta.Y > 0 ? 1 : -1);
        }, RoutingStrategies.Tunnel);
        ToolTip.SetTip(bar, "The wheel and the arrow keys change it by one");
        return row;
    }

    static CheckBox Check(string text, bool now, Action<bool> changed, string? tip = null)
    {
        var c = new CheckBox { Content = text, IsChecked = now };
        c.IsCheckedChanged += (_, _) => changed(c.IsChecked == true);
        if (tip != null) ToolTip.SetTip(c, tip);
        return c;
    }

    static Lazy<(string, string)[]> Fonts { get; } = new(() => [("Inter", ""), .. SKFontManager.Default.FontFamilies.Where(f => f.Length > 0 && f != "Inter" && f[0] != '@').Distinct().Order(StringComparer.CurrentCultureIgnoreCase).Select(f => (f, f))]);

    void ShowOptions()
    {
        // A slider of the row that moves now would go away with it.
        if (_keepOptions) return;
        var s = _view.Settings;
        _options.Children.Clear();
        void Add(params Control[] all) => _options.Children.AddRange(all.Select(c => { c.VerticalAlignment = VerticalAlignment.Center; return c; }));
        var tool = _view.Tool;
        if (_written is { } written)
        {
            ShowMark(written, Add);
            return;
        }
        // With the move tool the row is for the mark that is chosen.
        if (tool == ImageTool.Move)
        {
            if (Image?.Layer.Mark is { } m) ShowMark(m, Add);
            else Add(Ui.Hint(Image == null ? "" : "Drag to move the layer. The small squares change the size, and Shift lets the corners change the shape."));
            return;
        }
        Control Color() => ColorChoice(tool == ImageTool.Highlight ? s.MarkerColor : s.Color, c => { if (tool == ImageTool.Highlight) s.MarkerColor = c; else s.Color = c; });
        Control Brush() => Number("Size", "", s.BrushSize, 1, 500, v => { s.BrushSize = v; _view.InvalidateVisual(); }, tool == ImageTool.Brush ? 185 : 240, true);
        Control Opacity() => Number("Opacity", "%", s.Opacity, 1, 100, v => s.Opacity = v, 80);
        Control Hard() => Number("Hardness", "%", s.Hardness, 0, 100, v => s.Hardness = v, 80);
        Control How() => Group(Enum.GetValues<SelectHow>().Select(h => ImageTools.HowButton(h, h == s.How, () => { s.How = h; ShowOptions(); })));
        static StackPanel Group(IEnumerable<Control> buttons)
        {
            var row = Ui.Row([.. buttons]);
            row.Spacing = 3;
            return row;
        }
        Button Pick(string name, string tip, bool now, Action set)
        {
            var b = Ui.Button(name, () => { set(); ShowOptions(); }, tip);
            if (now) b.Background = Ui.Chosen;
            return b;
        }
        Control Side(string name, int now, Action<int> set)
        {
            var n = new NumericUpDown { Value = now, Minimum = 1, Maximum = ImageDoc.MostSide, Increment = 1, FormatString = "0", Width = 74, ShowButtonSpinner = false };
            AutomationProperties.SetName(n, name);
            n.ValueChanged += (_, e) => { if (e.NewValue is { } v) set((int)v); };
            return n;
        }
        Control Size()
        {
            var how = Ui.Choice([("Any size", SelectSize.Any), ("Fixed size", SelectSize.Fixed), ("Fixed ratio", SelectSize.Ratio)], s.Size, v => { s.Size = v; ShowOptions(); });
            AutomationProperties.SetName(how, "Size of the selection");
            (how.MinWidth, how.Width) = (0, 124);
            if (s.Size == SelectSize.Any) return how;
            bool ratio = s.Size == SelectSize.Ratio;
            var (w, h) = ratio ? s.FixedRatio : s.FixedSize;
            void Set(int wide, int high) { if (ratio) s.FixedRatio = (wide, high); else s.FixedSize = (wide, high); }
            return Group([how, Side("Selection width", w, v => Set(w = v, h)), Ui.Hint(ratio ? ":" : "x"), Side("Selection height", h, v => Set(w, h = v)),
                ClipTools.Tool("Turn", ImageTools.Swap, "Changes the width and the height with each other", () => { Set(h, w); ShowOptions(); })]);
        }
        Control[] Near() => [Number("Tolerance", "%", s.Tolerance, 0, 100, v => { s.Tolerance = v; if (tool == ImageTool.Wand) _view.Rewand(); }, tool == ImageTool.Fill ? 205 : 240), Check("Only what touches", s.Touching, v => { s.Touching = v; if (tool == ImageTool.Wand) _view.Rewand(); }, "Off takes the color from the whole image")];
        Control[] Writing() => [Color(), Number("Text size", "", s.FontSize, 6, 400, v => s.FontSize = v, 180, true), FontChoice(s.Font, v => s.Font = v), LetterButtons(s.Letters, v => s.Letters = v)];
        switch (tool)
        {
            case ImageTool.SelectBox or ImageTool.SelectEllipse: Add(How(), Size(), Ui.Hint(s.Size == SelectSize.Fixed ? "Click the place of the selection, or drag it there." : "Shift adds and Alt takes away.")); break;
            case ImageTool.Lasso: Add(How(), Ui.Hint("Shift adds and Alt takes away.")); break;
            case ImageTool.MoveSelection: Add(Ui.Hint("Drag the selection to another place, or its small squares to change its size. Shift keeps the shape, and the arrow keys move it too. The image stays as it is.")); break;
            case ImageTool.Wand: Add([How(), .. Near()]); break;
            case ImageTool.Fill: Add([Color(), .. Near(), Opacity()]); break;
            case ImageTool.Gradient:
                Add(Color(), Group([Pick("Line", "From one side to the other", !s.Round, () => s.Round = false), Pick("Circle", "From the middle to all sides", s.Round, () => s.Round = true)]));
                if (!s.Fades)
                {
                    var second = Ui.PickColor(Hex(s.SecondColor), hex => s.SecondColor = SKColor.Parse(hex));
                    AutomationProperties.SetName(second, "Second color");
                    Add(Ui.Hint("to"), second, ClipTools.Tool("Change the colors with each other", ImageTools.Swap, "", () => { (s.Color, s.SecondColor) = (s.SecondColor, s.Color); ShowOptions(); }));
                }
                Add(Check("To see-through", s.Fades, v => { s.Fades = v; ShowOptions(); }, "The color fades out, and what is below shows"), Opacity());
                break;
            case ImageTool.Crop: ShowCrop(); break;
            case ImageTool.Picker: Add(Color()); break;
            case ImageTool.Brush: Add(Color(), Brush(), Hard(), Opacity()); break;
            case ImageTool.Eraser:
                Button Tip(string name, string shape, bool square)
                {
                    var b = ClipTools.Tool(name, shape, "The shape of the eraser", () => { s.SquareEraser = square; ShowOptions(); });
                    if (s.SquareEraser == square) b.Background = Ui.Chosen;
                    return b;
                }
                Add(Group([Tip("Round", "M18,10 A8,8 0 1 1 2,10 A8,8 0 1 1 18,10 Z", false), Tip("Box", "M3,3 H17 V17 H3 Z", true)]), Brush(), Hard(), Opacity());
                break;
            case ImageTool.Clone: Add(Brush(), Hard(), Opacity()); break;
            case ImageTool.Heal: Add(Brush()); break;
            case ImageTool.Text or ImageTool.Bubble: Add(Writing()); break;
            case ImageTool.Step: Add([ShapeChoice(s.Shape, v => s.Shape = v), .. Writing()]); break;
            case ImageTool.Arrow or ImageTool.Line: Add(Color(), Number("Thickness", "", s.LineSize, 1, 100, v => s.LineSize = v, fine: true)); break;
            case ImageTool.Rectangle or ImageTool.Ellipse: Add(Color(), Number("Thickness", "", s.LineSize, 1, 100, v => s.LineSize = v, fine: true), Check("Filled", s.Filled, v => s.Filled = v)); break;
            case ImageTool.Figure:
                Add(FigureChoice(s.Figure, v => s.Figure = v), TurnButton(() => s.Quarters = (s.Quarters + 1) % 4, s.Quarters), Color(), Number("Thickness", "", s.LineSize, 1, 100, v => s.LineSize = v, fine: true), Check("Filled", s.Filled, v => s.Filled = v));
                break;
            case ImageTool.Highlight: Add(Color()); break;
            case ImageTool.Hide:
                Add(Group([Pick("Pixelate", "Big squares hide secrets better than blur", !s.Blurs, () => s.Blurs = false), Pick("Blur", "Makes it unclear", s.Blurs, () => s.Blurs = true)]),
                    Group([Pick("Pen", "Draw over what you want to hide", s.HideWith == HideWith.Pen, () => s.HideWith = HideWith.Pen), Pick("Box", "Drag a box over what you want to hide", s.HideWith == HideWith.Box, () => s.HideWith = HideWith.Box), Pick("Layer", "The whole layer, or the selected part of it", s.HideWith == HideWith.Layer, () => s.HideWith = HideWith.Layer)]));
                if (s.HideWith == HideWith.Layer)
                {
                    var apply = Ui.Button("Apply", HideLayer, "Changes the chosen layer, or the selected part of it");
                    apply.Classes.Add("accent");
                    Add(apply);
                }
                Add(Number("Strength", "pixels", s.Strength, 2, 100, v => { s.Strength = v; if (s.HideWith == HideWith.Layer) PreviewHide(); }));
                if (s.HideWith == HideWith.Pen) Add(Brush());
                if (s.HideWith == HideWith.Layer) PreviewHide();
                else EndHidePreview();
                break;
        }
    }

    /// <summary>Bold, italic, underline and strikethrough.</summary>
    StackPanel LetterButtons(Letters now, Action<Letters> changed)
    {
        var row = Ui.Row();
        row.Spacing = 3;
        void Add(Letters look, string text, string tip, Action<TextBlock> style)
        {
            // Without the room a leaning letter is cut.
            var letter = new TextBlock { Text = text, FontSize = 15, Padding = new Thickness(4, 0) };
            style(letter);
            var b = new Button { Content = letter, Width = text.Length > 1 ? 40 : 32, Height = 31, Padding = default, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(b, look.ToString());
            ToolTip.SetTip(b, tip);
            void Show() { if (now.HasFlag(look)) b.Background = Ui.Chosen; else b.ClearValue(BackgroundProperty); }
            b.Click += (_, _) =>
            {
                changed(now ^= look);
                Show();
                // The writing goes on.
                _box?.Focus();
            };
            Show();
            row.Children.Add(b);
        }
        Add(Letters.Bold, "B", "Bold. Ctrl+B while you write.", t => t.FontWeight = FontWeight.Bold);
        Add(Letters.Italic, "I", "Italic. Ctrl+I while you write.", t => t.FontStyle = FontStyle.Italic);
        Add(Letters.Underline, "U", "Underline. Ctrl+U while you write.", t => t.TextDecorations = TextDecorations.Underline);
        Add(Letters.Strikethrough, "abc", "Strikethrough", t => t.TextDecorations = TextDecorations.Strikethrough);
        return row;
    }

    /// <summary>A button with a picture of the shape of the steps. It opens the other ones, with the arrows in the directions where they point.</summary>
    Button ShapeChoice(StepShape now, Action<StepShape> changed)
    {
        static Avalonia.Controls.Image Picture(StepShape shape, double side)
        {
            var color = Ui.Outline is ISolidColorBrush { Color: var c } ? new SKColor(c.R, c.G, c.B) : SKColors.Gray;
            var m = new Mark { Kind = MarkKind.Step, Shape = shape, Text = "1", FontSize = 40, Color = color, Letters = Letters.Bold };
            const int Pixels = 96;
            using var b = new SKBitmap(Pixels, Pixels);
            using (var canvas = new SKCanvas(b))
            {
                canvas.Clear();
                var box = m.Bounds;
                // All are drawn in the same size, when they have room.
                canvas.Scale(Math.Min(1.15f, (Pixels - 4) / Math.Max(box.Width, box.Height)));
                canvas.Translate(Pixels / 2f / canvas.TotalMatrix.ScaleX - box.MidX, Pixels / 2f / canvas.TotalMatrix.ScaleX - box.MidY);
                m.Draw(canvas);
            }
            return new() { Source = ToBitmap(b), Width = side, Height = side };
        }
        return PictureChoice("Shape of the step", "The shape of the numbered step", now, changed, s => Picture(s, 26), s => Picture(s, 38), 48, 3, Mark.NameOf, false,
            ("Shapes", [StepShape.Number, StepShape.Circle, StepShape.Box, StepShape.Triangle, StepShape.Hexagon, StepShape.Star, StepShape.Heart, StepShape.Gear, StepShape.Check, StepShape.Cross, StepShape.Question, StepShape.Exclamation]),
            ("Arrows", [StepShape.UpLeft, StepShape.Up, StepShape.UpRight, StepShape.Left, null, StepShape.Right, StepShape.DownLeft, StepShape.Down, StepShape.DownRight]));
    }

    /// <summary>The same for the Shapes tool.</summary>
    Button FigureChoice(Figure now, Action<Figure> changed)
    {
        static Control Picture(Figure figure, double side)
        {
            using var path = Mark.PathOf(figure, (float)side, (float)side);
            var drawn = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse((path.FillType == SKPathFillType.EvenOdd ? "F0 " : "F1 ") + path.ToSvgPathData()), Fill = Ui.Accent, Stroke = Ui.Outline, StrokeThickness = 1.3, StrokeJoin = PenLineJoin.Round };
            var all = new Panel { Width = side, Height = side, Children = { drawn } };
            // They look much like each other.
            if (figure is >= Figure.Pentagon and <= Figure.Octagon) all.Children.Add(new TextBlock { Text = (figure - Figure.Pentagon + 5).ToString(CultureInfo.InvariantCulture), FontSize = side * 0.45, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            return all;
        }
        return PictureChoice("Shape", "What the tool draws", now, changed, f => Picture(f, 18), f => Picture(f, 24), 38, 8, Mark.NameOf, true, [.. Mark.FigureGroups.Select(g => (g.Name, g.Figures.Select(f => (Figure?)f).ToArray()))]);
    }

    /// <summary>Turns the shape by a quarter. Its arrow shows where the top of the shape is now.</summary>
    static Button TurnButton(Action turn, int quarters)
    {
        Button? b = null;
        b = ClipTools.Tool("Turn the shape", ImageTools.Up, "A quarter to the right. The arrow shows where its top is.", () =>
        {
            turn();
            quarters = (quarters + 1) % 4;
            Show();
        });
        void Show() => ((Control)b!.Content!).RenderTransform = new RotateTransform(quarters * 90);
        Show();
        return b;
    }

    /// <summary>A button with the picture of what is chosen. It opens the others in groups.</summary>
    /// <param name="below">The groups are below each other, and not side by side.</param>
    Button PictureChoice<T>(string name, string tip, T now, Action<T> changed, Func<T, Control> small, Func<T, Control> big, double side, int columns, Func<T, string> nameOf, bool below, params (string Name, T?[] Items)[] groups) where T : struct, Enum
    {
        var open = new Button { Height = 31, Padding = new Thickness(6, 0), VerticalContentAlignment = VerticalAlignment.Center };
        void Show() => open.Content = Ui.Row(small(now), new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,0 L5,5 L10,0"), Stroke = Ui.Outline, StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center });
        AutomationProperties.SetName(open, name);
        ToolTip.SetTip(open, tip);
        Show();
        open.Click += (_, _) =>
        {
            var fly = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            Control Table(T?[] items)
            {
                var grid = new Avalonia.Controls.Primitives.UniformGrid { Columns = columns, ColumnSpacing = 4, RowSpacing = 4, Width = columns * (side + 4) - 4, HorizontalAlignment = HorizontalAlignment.Left };
                foreach (var item in items)
                {
                    if (item is not { } one)
                    {
                        grid.Children.Add(new Panel());
                        continue;
                    }
                    var b = new Button { Width = side, Height = side, Padding = default, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Content = big(one) };
                    if (one.Equals(now)) b.Background = Ui.Chosen;
                    AutomationProperties.SetName(b, nameOf(one));
                    ToolTip.SetTip(b, nameOf(one));
                    b.Click += (_, _) =>
                    {
                        fly.Hide();
                        changed(now = one);
                        Show();
                        _box?.Focus();
                    };
                    grid.Children.Add(b);
                }
                return grid;
            }
            fly.Content = new StackPanel { Orientation = below ? Orientation.Vertical : Orientation.Horizontal, Spacing = below ? 10 : 20 };
            ((StackPanel)fly.Content).Children.AddRange(groups.Select(g => Ui.Field(g.Name, Table(g.Items))));
            fly.ShowAt(open);
        };
        return open;
    }

    static Control FontChoice(string now, Action<string> changed)
    {
        var box = Ui.Choice(Fonts.Value, now, changed);
        box.MaxDropDownHeight = 360;
        AutomationProperties.SetName(box, "Font");
        return box;
    }

    int _hideAsked;
    bool _hideShown;

    /// <summary>Shows how the layer would look. Nothing changes before Apply.</summary>
    async void PreviewHide()
    {
        int mine = ++_hideAsked;
        await Task.Delay(40);
        if (mine != _hideAsked || Image is not { } d || _busy || _inPanel || _view.Busy) return;
        var (blurs, strength) = (_view.Settings.Blurs, _view.Settings.Strength);
        try
        {
            var made = await Task.Run(() => Changed(d, b => ImageView.Hidden(b, blurs, strength)));
            if (mine != _hideAsked || Image != d || _inPanel || _view.Tool != ImageTool.Hide) return;
            _hideShown = true;
            _view.Preview(made);
        }
        catch (InvalidOperationException e) { Tell(e.Message, true); }
    }

    void EndHidePreview()
    {
        _hideAsked++;
        if (!_hideShown) return;
        _hideShown = false;
        _view.Preview(null);
    }

    void HideLayer()
    {
        EndHidePreview();
        var (blurs, strength) = (_view.Settings.Blurs, _view.Settings.Strength);
        Change(blurs ? "Blur" : "Pixelate", b => ImageView.Hidden(b, blurs, strength));
    }

    void ShowCrop()
    {
        var s = _view.Settings;
        _options.Children.Clear();
        var crop = Ui.Button("Crop", Crop, "Keeps only what is inside the box (Enter)");
        crop.Classes.Add("accent");
        crop.IsEnabled = _view.CropBox != null;
        var all = Ui.Row(Ui.Hint("Shape"), Ui.Choice([("Free", 0.0), ("1 : 1", 1.0), ("16 : 9", 16 / 9.0), ("4 : 3", 4 / 3.0), ("3 : 2", 1.5), ("9 : 16", 9 / 16.0)], s.Ratio, v => s.Ratio = v), crop,
            Ui.Hint(_view.CropBox is { } b ? $"{b.Width} x {b.Height}" : "Drag over what you want to keep"));
        _options.Children.Add(all);
    }

    void ShowMark(Mark m, Action<Control[]> add)
    {
        // Follows the newest version, because the row is not made again while a slider in it moves.
        // The color and the thickness are for all chosen marks, and the rest for those of the same kind.
        void Set(Func<Mark, Mark> change, bool all = false)
        {
            if (_written is { } text)
            {
                var (next, s) = (change(text), _view.Settings);
                (s.Font, s.FontSize, s.Shape) = (next.Font, (int)next.FontSize, next.Kind == MarkKind.Step ? next.Shape : s.Shape);
                SetWriting(next);
                return;
            }
            if (Image is not { Layer.Mark: { } now } d) return;
            _keepOptions = true;
            try { Push(d.WithEach(l => l.Mark is { } old && (all || old.Kind == now.Kind) && change(old) is var mark ? l with { Mark = mark, Name = l.Name == old.Name ? mark.Name : l.Name } : l), "Change the mark", true); }
            finally { _keepOptions = false; }
        }
        _shownLook = LookNow;
        List<Control> all = [ColorChoice(_written != null ? LookNow.Color : m.Color, c => { if (_written is { } text) SetColor(text, c); else Set(x => x.WithColor(c), true); })];
        if (m.Kind == MarkKind.Step) all.Insert(0, ShapeChoice(m.Shape, v => Set(x => x with { Shape = v })));
        if (m.Kind == MarkKind.Figure) all.InsertRange(0, [FigureChoice(m.Figure, v => Set(x => x with { Figure = v })), TurnButton(() => Set(x => x.Turned(1)), m.Quarters)]);
        if (m.HasText)
        {
            all.Add(Number("Text size", "", (int)m.FontSize, 6, 400, v => Set(x => x with { FontSize = v }), 180, true));
            all.Add(FontChoice(m.Font, v => Set(x => x with { Font = v })));
            all.Add(LetterButtons(_written != null ? LookNow.Letters : m.Letters, v => { if (_written != null) SetLetters(v); else Set(x => x.WithLetters(v)); }));
            if (_written != null) all.Add(Ui.Hint(m.Kind == MarkKind.Step ? "Esc when ready" : "Choose a word to change it. Esc when ready."));
            else all.Add(Ui.Button(m.Kind == MarkKind.Step ? "Edit" : "Change the text", () => { if (Image?.Layer.Mark is { } now) Write(now, false); }, m.Kind == MarkKind.Step ? "Changes the number. Two clicks on it do the same." : "Two clicks on the text do the same"));
        }
        else if (m.Kind != MarkKind.Highlight) all.Add(Number("Thickness", "", (int)m.Size, 1, 100, v => Set(x => x with { Size = v }, true), fine: true));
        if (m.Kind is MarkKind.Rectangle or MarkKind.Ellipse or MarkKind.Figure) all.Add(Check("Filled", m.Filled, v => Set(x => x with { Filled = v })));
        add([.. all]);
    }
    bool _keepOptions;

    // --- layers ------------------------------------------------------------------------

    static readonly (string, SKBlendMode)[] Modes =
    [
        ("Normal", SKBlendMode.SrcOver), ("Multiply (darker)", SKBlendMode.Multiply), ("Screen (lighter)", SKBlendMode.Screen), ("Overlay (stronger)", SKBlendMode.Overlay), ("Soft light", SKBlendMode.SoftLight),
        ("Darken", SKBlendMode.Darken), ("Lighten", SKBlendMode.Lighten), ("Add", SKBlendMode.Plus), ("Difference", SKBlendMode.Difference), ("Color", SKBlendMode.Color), ("Hue", SKBlendMode.Hue)
    ];

    Control LayerPanel()
    {
        Button Tool(string name, string shape, string tip, Action act)
        {
            var b = ClipTools.Tool(name, shape, tip, () => Run(act));
            _needImage.Add(b);
            return b;
        }
        var buttons = Ui.Row(
            Tool("New layer", ImageTools.Plus, "An empty layer on top of the chosen one", () => Do("New layer", d => d.Add(new() { Name = $"Layer {d.Layers.Count + 1}", Pixels = Pixel.New(d.Width, d.Height) }))),
            Tool("Copy the layer", ClipTools.Copy, "Makes another one like it, or like each one that has a check mark", () => Do(Called("Copy the layer", "Copy layers"), d => d.Twice())),
            Tool("Layer up", ImageTools.Up, "Over the next one", () => Do(Called("Move the layer", "Move layers"), d => d.Move(1))), Tool("Layer down", ImageTools.Down, "Under the next one", () => Do(Called("Move the layer", "Move layers"), d => d.Move(-1))),
            Tool("Join with the one below", ImageTools.Merge, "Makes one layer of the two. When many have a check mark, they become one.", () => Do("Join layers", d => d.MergeDown())),
            Tool("Join all layers", ImageTools.MergeAll, "Makes one layer of all of them, as the image looks now", () => Whole("Join all layers", d => d.Flatten(), true)), Tool("Delete the layer", ClipTools.Delete, "Ctrl+Z brings it back", () => Do(Called("Delete the layer", "Delete layers"), d => d.Delete())));
        buttons.Spacing = 4;
        var list = new Border { Background = Ui.Well, CornerRadius = new CornerRadius(6), Padding = new Thickness(6), Child = new ScrollViewer { Content = new RowDrag(_layers, (from, to) => Run(() => Do(Called("Move the layer", "Move layers"), d => d.MoveTo(d.Layers.Count - 1 - from, d.Layers.Count - 1 - to)))) } };
        // Ctrl+A is for the layers after a click on them.
        AddHandler(PointerPressedEvent, (_, e) => _inLayers = e.Source is Visual v && (v == list || list.IsVisualAncestorOf(v)), RoutingStrategies.Tunnel, true);
        var all = new Grid { RowDefinitions = new("Auto,*,Auto,Auto"), RowSpacing = 8, Children = { Ui.Heading("Layers"), list, buttons, _layerSettings } };
        foreach (var (i, c) in all.Children.Index()) Grid.SetRow(c, i);
        return all;
    }

    bool _inLayers;
    /// <summary>A layer that was pressed when many were chosen. It is chosen alone when it is let go, if it was not dragged.</summary>
    int _pressed = -1;

    string Called(string one, string many) => Image?.Many == true ? many : one;

    void ChooseAllLayers()
    {
        if (Image is not { } d) return;
        ChooseLayers(d.Choose(Enumerable.Range(0, d.Layers.Count), d.Active));
        Tell(d.Layers.Count == 1 ? "The image has only one layer." : $"All {d.Layers.Count} layers are chosen. Click one to choose it alone.");
    }

    void ChooseLayers(ImageDoc d)
    {
        FinishText();
        if (_history == null || _busy || _inPanel || _view.Busy) return;
        _history.Replace(d);
        _chosenSince = true;
        SetOnMask(false);
        ShowAll();
    }
    /// <summary>Other layers were chosen after the last edit, so the next one is not a part of it.</summary>
    bool _chosenSince;

    void Choose(int layer)
    {
        FinishText();
        if (_history == null || Image is not { } d || layer == d.Active && !d.Many || _busy || _inPanel) return;
        _history.Replace(d with { Active = layer, Ticked = [] });
        _chosenSince = true;
        // The saved version is the same image.
        SetOnMask(false);
        ShowAll();
    }

    void SetOnMask(bool on)
    {
        _view.OnMask = on && Image?.Layer.Mask != null;
        ShowLayers();
    }

    void ShowLayers()
    {
        _layers.Children.Clear();
        if (Image is not { } d)
        {
            _layerSettings.Content = null;
            return;
        }
        if (d.Layer.Mask == null) _view.OnMask = false;
        for (int i = d.Layers.Count - 1; i >= 0; i--) _layers.Children.Add(LayerRow(d, i));
        if (!_keepOptions) ShowLayerSettings(d);
    }

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Bitmap> _small = [];

    /// <summary>A small picture of a layer. It is made again only when the layer has changed.</summary>
    Bitmap Small(object of, Func<SKBitmap> pixels)
    {
        if (_small.TryGetValue(of, out var known)) return known;
        var from = pixels();
        float scale = Math.Min(40f / from.Width, 30f / from.Height);
        var b = Pixel.New(40, 30);
        using (var canvas = new SKCanvas(b))
        {
            canvas.Clear(new SKColor(0xB8, 0xBE, 0xC6));
            canvas.Translate((40 - from.Width * scale) / 2, (30 - from.Height * scale) / 2);
            canvas.Scale(scale);
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.Medium, Color = SKColors.White };
            if (from.ColorType == SKColorType.Alpha8) canvas.DrawRect(0, 0, from.Width, from.Height, new SKPaint { Color = SKColors.Black });
            canvas.DrawBitmap(from, 0, 0, paint);
        }
        var made = new Bitmap(new MemoryStream(ImageFiles.Encode(b, ".png")));
        _small.Add(of, made);
        return made;
    }

    Control LayerRow(ImageDoc d, int i)
    {
        var l = d.Layers[i];
        bool chosen = i == d.Active, ticked = d.Chosen.Contains(i);
        var tick = new CheckBox { IsChecked = ticked, MinWidth = 0, MinHeight = 0, Padding = default, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
        AutomationProperties.SetName(tick, "Choose " + l.Name);
        ToolTip.SetTip(tick, "Choose many layers, and they are moved, copied and deleted together. Shift and a click chooses all between, and Ctrl+A all of them.");
        tick.Click += (_, _) =>
        {
            if (Image is { } now) ChooseLayers(now.Tick(i));
            _view.Focus();
        };
        var eye = ClipTools.Tool(l.Visible ? "Hide the layer" : "Show the layer", l.Visible ? ImageTools.Eye : ImageTools.NoEye, l.Name, () => Do(l.Visible ? "Hide a layer" : "Show a layer", x => x.Chosen.Contains(i) ? x.WithEach(y => y with { Visible = !l.Visible }) : x with { Layers = x.Layers.SetItem(i, x.Layers[i] with { Visible = !l.Visible }) }));
        (eye.Width, eye.Height, eye.Background, eye.VerticalAlignment, eye.Margin) = (28, 28, Brushes.Transparent, VerticalAlignment.Center, default);
        Border Picture(Bitmap b, bool edge) => new() { BorderBrush = edge ? Ui.Accent : Ui.Edge, BorderThickness = new Thickness(edge ? 2 : 1), Child = new Avalonia.Controls.Image { Source = b, Width = 40, Height = 30 } };
        var row = Ui.Row(tick, eye, Picture(Small((object?)l.Pixels ?? l.Mark!, () => l.ToPixels(d.Width, d.Height)), chosen && !_view.OnMask && l.Mask != null));
        row.Spacing = 6;
        if (l.Mask != null)
        {
            var mask = Picture(Small(l.Mask, () => l.Mask), chosen && _view.OnMask);
            ToolTip.SetTip(mask, "The mask. Click it, and the brush shows and the eraser hides parts of the layer.");
            mask.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                Choose(i);
                SetOnMask(true);
                if (_view.Tool is not (ImageTool.Brush or ImageTool.Eraser)) Use(ImageTool.Brush);
                Tell("The brush shows and the eraser hides parts of the layer now. Click the picture of the layer to paint on the image again.");
            };
            row.Children.Add(mask);
        }
        row.Children.Add(new TextBlock { Text = l.Name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = l.Mask != null ? 64 : 106, VerticalAlignment = VerticalAlignment.Center, Opacity = l.Visible ? 1 : 0.5 });
        var all = new Border { Background = chosen ? Ui.Chosen : ticked && Ui.Chosen is ISolidColorBrush { Color: var c } ? new SolidColorBrush(c, 0.45) : Brushes.Transparent, CornerRadius = new CornerRadius(5), Padding = new Thickness(4, 3), Child = row };
        AutomationProperties.SetName(all, "Layer " + l.Name);
        all.PointerPressed += (_, e) =>
        {
            if (e.Handled || _busy || _inPanel) return;
            if (e.ClickCount == 2)
            {
                Ui.AskName(all, l.Name, name => Do("Rename the layer", x => x.With(x.Layer with { Name = name })));
                return;
            }
            _pressed = -1;
            if (Image is not { } now) return;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) ChooseLayers(now.Choose(Enumerable.Range(Math.Min(i, now.Active), Math.Abs(i - now.Active) + 1), now.Active));
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) ChooseLayers(now.Tick(i));
            else if (now.Many && now.Chosen.Contains(i)) _pressed = i;
            else if (i == now.Active) SetOnMask(false);
            else Choose(i);
            // The shortcuts are for the image from now on.
            _view.Focus();
        };
        all.PointerReleased += (_, _) =>
        {
            if (_pressed == i) Choose(i);
            _pressed = -1;
        };
        return all;
    }

    void ShowLayerSettings(ImageDoc d)
    {
        void Set(string what, Func<ImageLayer, ImageLayer> change)
        {
            if (Image is not { } now) return;
            _keepOptions = true;
            try { Push(now.WithEach(change), what, true); }
            finally { _keepOptions = false; }
        }
        var mode = Ui.Choice(Modes, d.Layer.Blend, v => Set("Change how layers mix", l => l with { Blend = v }));
        mode.HorizontalAlignment = HorizontalAlignment.Stretch;
        ToolTip.SetTip(mode, "How the layer mixes with the ones below it");
        AutomationProperties.SetName(mode, "Mix");
        var all = Ui.Column(Number("Opacity", "%", d.Layer.Opacity, 0, 100, v => Set("Change the opacity", l => l with { Opacity = v }), 88), mode);
        var around = Ui.Button("Shadow, glow and border…", () => Run(AskEffects), "What is around the layer or the text. It can be changed later.");
        (around.HorizontalAlignment, around.HorizontalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Center);
        if (d.Layer.Effects.Any) around.Background = Ui.Chosen;
        all.Children.Add(around);
        all.IsEnabled = !_inPanel;
        _layerSettings.Content = all;
    }

    // --- small windows in the place of the layers --------------------------------------

    Action? _cancelPanel;

    /// <summary>Opens settings beside the image, so that the image can be seen meanwhile.</summary>
    /// <param name="ok">Returns whether the panel closes.</param>
    void Panel(string title, string okText, Func<bool> ok, params Control[] body)
    {
        FinishText();
        EndHidePreview();
        if (_busy || _inPanel || _view.Busy) return;
        _view.Cancel();
        _inPanel = true;
        void Leave()
        {
            _inPanel = false;
            _cancelPanel = null;
            (_codes, _saveCode, _codeNow) = (null, null, null);
            (_side.Content, _side.Width, _cover.IsVisible, _cover.Child) = (_layerPanel, 272, false, null);
            _closed?.Invoke();
            (_closed, _copyPanel, _view.Frames) = (null, null, []);
            _view.Locked = false;
            _view.Preview(null);
            ShowButtons();
            ShowLayers();
            _view.Focus();
        }
        _cancelPanel = Leave;
        var yes = Ui.Button(okText, () =>
        {
            if (_busy) return;
            bool done;
            // The edit comes after the panel has closed.
            try { done = ok(); }
            catch (InvalidOperationException e)
            {
                Tell(e.Message, true);
                return;
            }
            if (done && _inPanel) Leave();
        });
        yes.Classes.Add("accent");
        var all = Ui.Column([Ui.Heading(title), .. body]);
        // Room for the bar that scrolls it.
        all.Margin = new Thickness(0, 0, 14, 0);
        _side.Width = 320;
        _side.Content = new DockPanel { Children = { Docked(okText == "Close" ? Ui.Row(yes) : Ui.Row(yes, Ui.Button("Cancel", AskLeave)), Dock.Bottom), new ScrollViewer { Content = all, Margin = new Thickness(0, 0, 0, 10) } } };
        ShowButtons();
    }

    void ClosePanel() => _cancelPanel?.Invoke();

    /// <summary>For Cancel and Esc.</summary>
    void AskLeave()
    {
        if (_codes != null) LeaveCodes(() => { });
        else ClosePanel();
    }

    /// <summary>What opened the panel that makes or reads codes. Unlike the other panels, it goes away when something else is chosen.</summary>
    Action? _codes;
    /// <summary>What is in the code that is being made, and what was in the one that was last saved, copied or put in the editor.</summary>
    object? _codeNow, _codeKept;
    Func<Task<bool>>? _saveCode;

    bool LosesCode => _saveCode != null && _codeNow != null && !_codeNow.Equals(_codeKept);

    void OpenCodes(Action from, Func<Task<bool>>? save)
    {
        (_codes, _saveCode) = (from, save);
        ShowButtons();
    }

    /// <summary>The code is in use now, so nothing is lost with the panel.</summary>
    void KeepCode()
    {
        _codeKept = _codeNow;
        ClosePanel();
    }

    /// <summary>Closes the codes and goes on. It asks first about a code that was made but not saved.</summary>
    void LeaveCodes(Action then)
    {
        if (!LosesCode || _saveCode is not { } save)
        {
            ClosePanel();
            then();
            return;
        }
        async Task First()
        {
            // A save that failed or was cancelled keeps the code open.
            if (!await save() || _codes == null) return;
            ClosePanel();
            then();
        }
        AskToSave("This code is not saved. Do you want to save it?", ("Save…", () => _ = First()), ("Don't save", () => { KeepCode(); then(); }));
    }

    static Control Under(string name, string unit, int now, int least, int most, Action<int> changed)
    {
        var row = (StackPanel)Number(name, unit, now, least, most, changed, 130);
        var label = row.Children[0];
        row.Children.RemoveAt(0);
        return new StackPanel { Spacing = 2, Children = { label, row } };
    }

    /// <summary>Settings that show on the image at once. Only the newest is worked out when they change fast.</summary>
    /// <returns>What to call when a setting has changed.</returns>
    Action Live(string title, Func<Func<SKBitmap, SKBitmap>?> make, params Control[] body)
    {
        if (Image is not { } d || _busy || _inPanel || _view.Busy) return () => { };
        try { d.OnPixels(); }
        catch (InvalidOperationException e)
        {
            Tell(e.Message, true);
            return () => { };
        }
        bool again = false, runs = false, open = true;
        ImageDoc? made = null;
        Func<SKBitmap, SKBitmap>? madeWith = null;
        async void Show()
        {
            again = true;
            if (runs) return;
            runs = true;
            while (again && open)
            {
                again = false;
                var change = make();
                ImageDoc? now = null;
                try { if (change != null) now = await Task.Run(() => Changed(d, change)); }
                // Too little memory for a big image, for example. OK tries once more and tells the same.
                catch (Exception e)
                {
                    Log.Write($"ImageMacro could not show {title}: {e}");
                    Tell(e.Message, true);
                }
                (made, madeWith) = (now, change);
                if (open && _inPanel) _view.Preview(now);
            }
            runs = false;
        }
        Panel(title, "OK", () =>
        {
            open = false;
            var change = make();
            ClosePanel();
            if (change == null) return true;
            if (made != null && !again && !runs) Push(made, title);
            else Change(title, change);
            return true;
        }, body);
        // One that is still being worked out must not show on top of the next panel.
        _closed = () => open = false;
        Show();
        return Show;
    }

    void AskOne(string title, string name, string unit, int now, int least, int most, Func<SKBitmap, int, SKBitmap> change)
    {
        Action show = () => { };
        show = Live(title, () => { int v = now; return b => change(b, v); }, Under(name, unit, now, least, most, v => { now = v; show(); }));
    }

    void AskEffects()
    {
        if (Image is not { } d || _busy || _inPanel || _view.Busy) return;
        var was = d.Layer.Effects;
        // What is turned off remembers its settings as long as this is open.
        var (shadow, glow, border) = (was.Shadow ?? new(SKColors.Black), was.Glow ?? new(new(0xFF, 0xE9, 0x3B)), was.Border ?? new(SKColors.White));
        var (hasShadow, hasGlow, hasBorder) = (was.Shadow != null, was.Glow != null, was.Border != null);
        ImageDoc Now()
        {
            var next = new LayerEffects(hasShadow ? shadow : null, hasGlow ? glow : null, hasBorder ? border : null);
            return d.WithEach(l => l with { Effects = next });
        }
        bool again = false, runs = false, open = true;
        async void Show()
        {
            again = true;
            if (runs) return;
            runs = true;
            while (again && open)
            {
                again = false;
                var now = Now();
                // Drawn once beside the window, and then it is ready for it.
                try { await Task.Run(() => { using var _ = now.Render(); }); }
                catch (Exception e)
                {
                    Log.Write($"ImageMacro could not show the effects: {e}");
                    Tell(e.Message, true);
                }
                if (open && _inPanel) _view.Preview(now);
            }
            runs = false;
        }
        Control Part(string name, bool on, Action<bool> set, SKColor color, Action<SKColor> paint, params Control[] settings)
        {
            var pick = Ui.PickColor(Hex(color), hex => { paint(SKColor.Parse(hex)); Show(); });
            AutomationProperties.SetName(pick, $"Color of the {name.ToLowerInvariant()}");
            var more = Ui.Column([pick, .. settings]);
            (more.IsVisible, more.Margin) = (on, new Thickness(0, 0, 0, 8));
            return new StackPanel { Spacing = 4, Children = { Check(name, on, v => { set(v); more.IsVisible = v; Show(); }), more } };
        }
        bool full = d.Chosen.Any(i => d.Layers[i] is { Mark: null, Mask: null, Pixels: { } p } && Pixel.Bounds(p) == p.Info.Rect);
        var body = new List<Control>
        {
            Part("Shadow", hasShadow, v => hasShadow = v, shadow.Color, c => shadow = shadow with { Color = c },
                Under("To the right", "pixels", shadow.X, -200, 200, v => { shadow = shadow with { X = v }; Show(); }), Under("Down", "pixels", shadow.Y, -200, 200, v => { shadow = shadow with { Y = v }; Show(); }),
                Under("Softness", "pixels", shadow.Blur, 0, 200, v => { shadow = shadow with { Blur = v }; Show(); }), Under("Strength of the shadow", "%", shadow.Strength, 1, 100, v => { shadow = shadow with { Strength = v }; Show(); })),
            Part("Glow", hasGlow, v => hasGlow = v, glow.Color, c => glow = glow with { Color = c },
                Under("Size of the glow", "pixels", glow.Size, 1, 200, v => { glow = glow with { Size = v }; Show(); }), Under("Strength of the glow", "%", glow.Strength, 1, 100, v => { glow = glow with { Strength = v }; Show(); })),
            Part("Border", hasBorder, v => hasBorder = v, border.Color, c => border = border with { Color = c },
                Under("Width of the border", "pixels", border.Width, 1, 100, v => { border = border with { Width = v }; Show(); }))
        };
        if (full) body.Add(Ui.Hint("This layer fills the whole image, so there is no room around it. Make it smaller with the move tool, or drag the white squares around the image to get more room."));
        Panel("Shadow, glow and border", "OK", () =>
        {
            var now = Now();
            ClosePanel();
            if (!now.Chosen.All(i => now.Layers[i].Effects == d.Layers[i].Effects)) Do("Shadow, glow and border", _ => now);
            return true;
        }, [.. body]);
        _closed = () => open = false;
    }

    void AskLight()
    {
        int bright = 0, contrast = 0;
        Action show = () => { };
        show = Live("Brightness and contrast", () => { var c = Adjust.Light(bright, contrast); return (bright, contrast) == (0, 0) ? null : b => Pixel.Each(b, c); },
            Under("Brightness", "", 0, -100, 100, v => { bright = v; show(); }), Under("Contrast", "", 0, -100, 100, v => { contrast = v; show(); }));
    }

    void AskColor()
    {
        int hue = 0, strong = 0, light = 0;
        Action show = () => { };
        show = Live("Colors", () => { var c = Adjust.Color(hue, strong, light); return (hue, strong, light) == (0, 0, 0) ? null : b => Pixel.Each(b, c); },
            Under("Hue", "°", 0, -180, 180, v => { hue = v; show(); }), Under("How strong", "", 0, -100, 100, v => { strong = v; show(); }), Under("Lightness", "", 0, -100, 100, v => { light = v; show(); }));
    }

    void AskLevels()
    {
        if (Image is not { } d) return;
        if (d.Layers.All(l => l.Pixels == null))
        {
            Live("Levels", () => null);
            return;
        }
        var pixels = PixelsOf(d.OnPixels());
        int black = 0, white = 255, middle = 100;
        int[] histogram = Pixel.Histogram(pixels, d.Selected);
        var picture = new HistogramView(histogram);
        Action show = () => { };
        void Set()
        {
            picture.Ends = (black, white);
            show();
        }
        var body = new ContentControl();
        void Fill() => body.Content = Ui.Column(Under("Black begins at", "", black, 0, 254, v => { black = v; Set(); }), Under("White begins at", "", white, 1, 255, v => { white = v; Set(); }), Under("Middle", "%", middle, 20, 400, v => { middle = v; Set(); }));
        Fill();
        show = Live("Levels", () =>
        {
            if (white <= black) return null;
            var c = Adjust.Levels(black, white, middle / 100.0);
            return (black, white, middle) == (0, 255, 100) ? null : b => Pixel.Each(b, c);
        }, picture, body, Ui.Button("Automatic", () =>
        {
            (black, white) = Adjust.AutoLevels(histogram);
            Fill();
            Set();
        }, "Spreads the light from black to white"));
    }

    void AskCurves()
    {
        if (Image is not { } d) return;
        if (d.Layers.All(l => l.Pixels == null))
        {
            Live("Curves", () => null);
            return;
        }
        var pixels = PixelsOf(d.OnPixels());
        var curve = new CurveView(Pixel.Histogram(pixels, d.Selected));
        var show = Live("Curves", () => { if (curve.Plain) return null; var c = curve.Change; return b => Pixel.Each(b, c); },
            Ui.Choice([("Light", 0), ("Red", 1), ("Green", 2), ("Blue", 3)], 0, v => curve.Channel = v), curve, Ui.Hint("Click the line to add a point and drag it. Drag a point out of the box to delete it."), Ui.Button("Straight again", curve.Reset));
        curve.Changed += show;
    }

    void AskGrid()
    {
        int size = _model.Config.ImageGridSize;
        Panel("Size of the grid", "OK", () =>
        {
            (_model.Config.ImageGridSize, _model.Config.ImageGrid) = (size, true);
            _model.Touch();
            ClosePanel();
            return true;
        }, Under("Between the lines", "pixels", size, 2, 500, v => _view.GridSize = size = v), Ui.Hint("The grid helps you to put things in line. It is not in the ready file."));
        if (!_inPanel) return;
        // It is seen behind the panel, and the old one comes back with Cancel.
        (_view.Grid, _closed) = (true, ShowAids);
    }

    void AskFeather()
    {
        int soft = 10;
        Panel("Soft edge", "OK", () => { ClosePanel(); Do("Soft edge", d => d with { Selected = d.Selected?.Feather(soft) }); return true; }, Under("Width", "pixels", soft, 1, 200, v => soft = v), Ui.Hint("What you then delete, move or change fades out at the edge."));
    }

    static NumericUpDown Size(string name, int now, Action<int> changed)
    {
        var n = Ui.Number(now, 1, ImageDoc.MostSide, 1, changed);
        AutomationProperties.SetName(n, name);
        n.HorizontalAlignment = HorizontalAlignment.Left;
        return n;
    }

    void AskResize()
    {
        if (Image is not { } d) return;
        int w = d.Width, h = d.Height;
        bool same = true, smooth = true, mine = false;
        NumericUpDown wide = null!, high = null!;
        void Set(bool first, int v)
        {
            if (first) w = v; else h = v;
            if (!same || mine) return;
            mine = true;
            if (first) high.Value = h = Math.Clamp((int)Math.Round((double)v * d.Height / d.Width), 1, ImageDoc.MostSide);
            else wide.Value = w = Math.Clamp((int)Math.Round((double)v * d.Width / d.Height), 1, ImageDoc.MostSide);
            mine = false;
        }
        wide = Size("Width", w, v => Set(true, v));
        high = Size("Height", h, v => Set(false, v));
        var half = Ui.Row([.. new[] { 25, 50, 200 }.Select(p => Ui.Button($"{p} %", () =>
        {
            mine = true;
            (wide.Value, high.Value) = (Math.Clamp(d.Width * p / 100, 1, ImageDoc.MostSide), Math.Clamp(d.Height * p / 100, 1, ImageDoc.MostSide));
            mine = false;
        }))]);
        Panel("Change the size", "OK", () =>
        {
            ImageDoc.Check(w, h);
            ClosePanel();
            if ((w, h) != (d.Width, d.Height)) Whole("Change the size", x => ImageEdit.Resize(x, w, h, smooth));
            return true;
        }, Ui.Field("Width in pixels", wide), Ui.Field("Height in pixels", high), Check("Keep the shape", same, v => same = v), half, Check("Smooth", smooth, v => smooth = v, "Off keeps hard pixels, for pixel art"));
    }

    void AskCanvas()
    {
        if (Image is not { } d) return;
        int w = d.Width, h = d.Height;
        double x = 0.5, y = 0.5;
        var places = new UniformGridOf9((a, b) => (x, y) = (a, b));
        Panel("Room around the image", "OK", () =>
        {
            ImageDoc.Check(w, h);
            ClosePanel();
            if ((w, h) != (d.Width, d.Height)) Whole("Room around the image", i => ImageEdit.Canvas(i, w, h, x, y));
            return true;
        }, Ui.Field("Width in pixels", Size("Width", w, v => w = v)), Ui.Field("Height in pixels", Size("Height", h, v => h = v)), Ui.Field("Where the image goes", places));
    }

    void AskRotate()
    {
        if (Image is not { } d) return;
        int angle = 0, asked = 0;
        async void Show()
        {
            int mine = ++asked;
            await Task.Delay(60);
            if (mine != asked || !_inPanel) return;
            int a = angle;
            try
            {
                // What goes over the edges is not seen here, so the size does not matter before OK.
                var doc = a == 0 ? d : await Task.Run(() => ImageEdit.Turned(ImageDoc.Of(d.Render()), a / 10.0));
                if (mine == asked && _inPanel) _view.Preview(doc);
            }
            catch (Exception e)
            {
                Log.Write($"ImageMacro could not show the angle: {e}");
                if (mine == asked && _inPanel) Tell(e.Message, true);
            }
        }
        var number = new NumericUpDown { Value = 0, Minimum = -180, Maximum = 180, Increment = 1, FormatString = "0.0", Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(number, "Angle");
        var bar = new Slider { Minimum = -45, Maximum = 45, Value = 0, Width = 236 };
        number.ValueChanged += (_, e) =>
        {
            if (e.NewValue is not { } v) return;
            angle = (int)Math.Round(v * 10);
            bar.Value = (double)v;
            Show();
        };
        bar.ValueChanged += (_, e) => { if (Math.Abs(e.NewValue - Math.Clamp(angle / 10.0, -45, 45)) > 0.06) number.Value = (decimal)Math.Round(e.NewValue, 1); };
        Panel("Turn by an angle", "OK", () =>
        {
            ClosePanel();
            if (angle != 0) Whole("Turn", x => ImageEdit.Rotate(x, angle / 10.0));
            return true;
        }, Ui.Field("Degrees to the right", number), bar, Ui.Hint("The image grows so that its corners fit. Crop it afterwards if you want straight edges."));
        _closed = () => asked++;
    }

    void AskBackground()
    {
        if (Image is not { } d || _model.Backgrounds is not { } remover)
        {
            Tell("Backgrounds can't be removed here.", true);
            return;
        }
        Panel("Remove the background", "Remove", () =>
        {
            ClosePanel();
            _ = RemoveBackground(remover);
            return true;
        }, Ui.Hint("Finds the main thing in the layer, such as a person, an animal or a product, and hides everything else with a mask. Nothing is deleted: paint on the mask to bring parts back. The image does not leave this computer."
            + (remover.Ready ? "" : $" The first time, the network that does it is downloaded from GitHub ({BackgroundRemover.Megabytes} MB).")));
    }

    public async Task RemoveBackground(IBackgroundRemover remover)
    {
        if (Image is not { } d) return;
        using var job = _job = new();
        await Work("Removing the background", async () =>
        {
            // With a mark chosen it is the image under it that is meant.
            d = d.OnPixels();
            var pixels = PixelsOf(d);
            int shown = -1;
            await Task.Run(() => remover.Prepare(part =>
            {
                int percent = (int)(part * 100);
                if (Interlocked.Exchange(ref shown, percent) != percent) Dispatcher.UIThread.Post(() => { if (_busy) Tell($"Downloading what is needed for it: {percent} %"); });
            }, job.Token));
            Tell("Removing the background…");
            var mask = await Task.Run(() => MaskOf(remover.Look(ToPicture(pixels), job.Token), d));
            if (Pixel.Bounds(mask).IsEmpty) throw new InvalidOperationException("Nothing was found that stands out from the background.");
            Push(d.With(d.Layer with { Mask = mask }), "Remove the background");
            SetOnMask(true);
            // Others under it can still show the same things.
            bool more = d.Layers.Take(d.Active).Any(l => l is { Visible: true, Pixels: not null });
            Tell("The background is hidden. If something is missing, paint it back with the brush, or hide more with the eraser." + (more ? $" The layers under \"{d.Layer.Name}\" still show behind it. Hide them with the eye, if you want only this one." : ""));
        });
        _job = null;
    }

    static unsafe SKBitmap MaskOf(byte[] main, ImageDoc d)
    {
        var mask = Pixel.NewMask(d.Width, d.Height);
        for (int y = 0; y < d.Height; y++) main.AsSpan(y * d.Width, d.Width).CopyTo(new Span<byte>(Pixel.Row(mask, y), d.Width));
        // What a mask hid before stays hidden.
        if (d.Layer.Mask is { } old)
            for (int y = 0; y < d.Height; y++)
            {
                byte* a = Pixel.Row(mask, y), b = Pixel.Row(old, y);
                for (int x = 0; x < d.Width; x++) a[x] = Math.Min(a[x], b[x]);
            }
        return mask;
    }

    /// <summary>For the parts of the app that do not know layers. White comes behind what is see-through, or its place is marked as a hole.</summary>
    static unsafe Picture ToPicture(SKBitmap b, bool holes = false)
    {
        var all = new byte[b.Width * b.Height * 4];
        bool any = false;
        for (int y = 0; y < b.Height; y++)
        {
            byte* p = Pixel.Row(b, y);
            for (int x = 0, i = y * b.Width * 4; x < b.Width; x++, i += 4, p += 4)
            {
                if (holes && p[3] != 255)
                {
                    any = true;
                    continue;
                }
                int white = 255 - p[3];
                (all[i], all[i + 1], all[i + 2], all[i + 3]) = ((byte)(p[0] + white), (byte)(p[1] + white), (byte)(p[2] + white), 255);
            }
        }
        return new(b.Width, b.Height, all, any);
    }

    // --- out of here -------------------------------------------------------------------

    /// <summary>What comes behind see-through parts in a file that can't have them. Null chooses it from the image.</summary>
    SKColor? _back { get => _tab != null ? _tab.Back : _looseBack; set { if (_tab != null) _tab.Back = value; else _looseBack = value; } }
    /// <summary>For Convert files, when nothing is open.</summary>
    SKColor? _looseBack;
    SKColor _ownBack = SKColors.White;
    /// <summary>It was chosen for the image that is open.</summary>
    bool _backChosen { get => _tab?.BackChosen == true; set { if (_tab != null) _tab.BackChosen = value; } }

    /// <summary>Automatic or a color of one's own.</summary>
    Control BackChoice(Action changed, out Action<string> tell)
    {
        var about = Ui.Hint("");
        var own = (StackPanel)ColorChoice(_ownBack, c =>
        {
            _back = _ownBack = c;
            changed();
        });
        AutomationProperties.SetName(own.Children[0], "Background color");
        own.IsVisible = _back != null;
        var how = Ui.Choice([("Automatic", false), ("Choose a color", true)], _back != null, v =>
        {
            _back = v ? _ownBack : null;
            own.IsVisible = v;
            changed();
        });
        AutomationProperties.SetName(how, "Background");
        ToolTip.SetTip(how, "Automatic continues the background that is left around the image. When there is none, it is white, or black behind a light image.");
        tell = text => about.Text = text;
        return Ui.Column(Ui.Field("Background instead of see-through", how), own, about);
    }

    /// <summary>Asks for the background before a file is saved that can't be see-through.</summary>
    /// <returns>False when the person cancels.</returns>
    Task<bool> AskBack(SKBitmap image, string kind)
    {
        var done = new TaskCompletionSource<bool>();
        var auto = new Lazy<SKColor>(() => BackColor.For(image));
        Action<string> tell = _ => { };
        void Show()
        {
            var color = _back ?? auto.Value;
            tell(_back == null ? $"Chosen from the image: {Hex(color)}" : "");
            _view.Preview(ImageDoc.Of(BackColor.Flat(image, color)));
        }
        var choice = BackChoice(Show, out tell);
        Panel("Background", "Save", () =>
        {
            _backChosen = true;
            done.TrySetResult(true);
            return true;
        }, Ui.Hint($"The image has see-through parts, and {kind} can't have them. Save as PNG or WebP to keep them see-through."), choice);
        if (!_inPanel) return Task.FromResult(false);
        _closed = () => done.TrySetResult(false);
        Show();
        return done.Task;
    }

    void AskExport()
    {
        if (Image is not { } d) return;
        string ending = ".png";
        int quality = ImageFiles.UsualQuality, longest = Math.Max(d.Width, d.Height), asked = 0;
        SKBitmap? whole = null;
        bool holes = false;
        SKColor auto = SKColors.White;
        Action<string> tell = _ => { };
        Control back = null!;
        var about = Ui.Hint("");
        byte[] Make(string kind, int q, int side, SKColor? behind)
        {
            using var all = d.Render();
            var (w, h) = Fitted(all.Width, all.Height, side);
            if ((w, h) == (all.Width, all.Height)) return ImageFiles.Encode(all, kind, q, behind);
            using var small = ImageEdit.Scaled(all, w, h);
            return ImageFiles.Encode(small, kind, q, behind);
        }
        Control level = null!;
        level = Under("Quality", "%", quality, 1, 100, v => { quality = v; Show(); });
        async void Show()
        {
            level.IsVisible = ending is ".jpg" or ".webp";
            int mine = ++asked;
            about.Text = "";
            await Task.Delay(250);
            if (mine != asked) return;
            try
            {
                if (whole == null)
                {
                    var (image, open, color) = await Task.Run(() => { var b = d.Render(); return (b, BackColor.IsNeeded(b), BackColor.For(b)); });
                    (whole, holes, auto) = (image, open, color);
                    if (mine != asked) return;
                }
                bool flat = holes && !ImageFiles.CanSeeThrough(ending);
                var behind = _back ?? auto;
                back.IsVisible = flat;
                tell(_back == null ? $"Chosen from the image: {Hex(auto)}" : "");
                _view.Preview(flat ? ImageDoc.Of(BackColor.Flat(whole, behind)) : null);
                long size = (await Task.Run(() => Make(ending, quality, longest, behind))).Length;
                if (mine != asked) return;
                var (w, h) = Fitted(d.Width, d.Height, longest);
                about.Text = $"{w} x {h} pixels, {(size < 1_000_000 ? $"{Math.Max(1, size / 1000)} kB" : string.Create(CultureInfo.InvariantCulture, $"{size / 1e6:0.0} MB"))}";
            }
            catch (InvalidOperationException e) { about.Text = e.Message; }
        }
        back = BackChoice(Show, out tell);
        back.IsVisible = false;
        Panel("Export", "Save…", () =>
        {
            asked++;
            ClosePanel();
            _ = Export();
            return true;
        }, Ui.Field("Format", Ui.Choice(ImageFiles.Writes.Where(w => w.Ending != ImageFiles.Own), ending, v => { ending = v; Show(); })), level, back, Ui.Field("Longest side in pixels", Size("Longest side", longest, v => { longest = Math.Min(v, Math.Max(d.Width, d.Height)); Show(); })), about);
        _closed = () => asked++;
        Show();

        async Task Export()
        {
            if (await PickPlace(ending) is not { } path) return;
            await Work("Saving", async () =>
            {
                await Task.Run(() => File.WriteAllBytes(path, Make(Path.GetExtension(path), quality, longest, _back ?? auto)));
                Tell($"Saved: {path}");
            });
        }
    }

    internal static (int Width, int Height) Fitted(int width, int height, int longest)
    {
        double scale = Math.Min(1, (double)longest / Math.Max(width, height));
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    async Task AskConvert()
    {
        if (_busy || _inPanel || TopLevel.GetTopLevel(this) is not { } top) return;
        var picked = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose the images to convert", AllowMultiple = true, FileTypeFilter = [new("Images") { Patterns = ImageFiles.Reads }] });
        string[] files = [.. picked.Select(f => f.TryGetLocalPath()).OfType<string>()];
        if (files.Length == 0) return;
        string ending = ".jpg";
        int quality = ImageFiles.UsualQuality, longest = ImageDoc.MostSide;
        bool smaller = false;
        var side = Size("Longest side", 1920, v => longest = v);
        side.IsEnabled = false;
        var back = BackChoice(() => { }, out var tell);
        tell("Only for images with see-through parts. Automatic chooses for each image on its own.");
        Panel("Convert files", "Convert", () =>
        {
            int most = smaller ? longest == ImageDoc.MostSide ? 1920 : longest : ImageDoc.MostSide;
            ClosePanel();
            _ = Convert(files, ending, quality, most, _back);
            return true;
        }, Ui.Hint(files.Length == 1 ? "1 image" : $"{files.Length} images"), Ui.Field("Format", Ui.Choice(ImageFiles.Writes.Where(w => w.Ending != ImageFiles.Own), ending, v => { ending = v; back.IsVisible = !ImageFiles.CanSeeThrough(v); })), back, Under("Quality of JPG and WebP", "%", quality, 1, 100, v => quality = v),
            Check("Make big ones smaller", smaller, v => side.IsEnabled = smaller = v), Ui.Field("Longest side in pixels", side), Ui.Hint("The copies go beside the originals, which stay as they are."));
    }

    public Task Convert(IReadOnlyList<string> files, string ending, int quality, int longest, SKColor? back = null) => Work("Converting", async () =>
    {
        int done = 0;
        List<string> bad = [];
        foreach (string file in files)
        {
            Tell($"Converting {done + bad.Count + 1} of {files.Count}");
            try
            {
                await Task.Run(() =>
                {
                    using var all = ImageFiles.Open(file).Render();
                    var (w, h) = Fitted(all.Width, all.Height, longest);
                    byte[] data;
                    var behind = ImageFiles.CanSeeThrough(ending) ? (SKColor?)null : back ?? BackColor.For(all);
                    if ((w, h) == (all.Width, all.Height)) data = ImageFiles.Encode(all, ending, quality, behind);
                    else
                    {
                        using var small = ImageEdit.Scaled(all, w, h);
                        data = ImageFiles.Encode(small, ending, quality, behind);
                    }
                    string start = Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file)), to = start + ending;
                    for (int n = 2; File.Exists(to); n++) to = $"{start} {n}{ending}";
                    File.WriteAllBytes(to, data);
                });
                done++;
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                bad.Add(Path.GetFileName(file));
                Log.Write($"ImageMacro could not convert an image: {e.Message}");
            }
        }
        Tell((done == 1 ? "1 image was converted." : $"{done} images were converted.") + (bad.Count > 0 ? $" These could not be: {string.Join(", ", bad)}." : ""), bad.Count > 0);
    });

    /// <summary>All layers together, or the selected part of them.</summary>
    SKBitmap? Chosen() => Image is { } d ? PartOf(d.Render(), d.Selected ?? Selection.All(d.Width, d.Height)) : null;

    void MakeMacro()
    {
        if (Chosen() is not { } b) return;
        if (Math.Max(b.Width, b.Height) > Picture.MostSide)
        {
            Tell($"A macro can look for an image of at most {Picture.MostSide} x {Picture.MostSide} pixels, and this is {b.Width} x {b.Height}. Select only the part to look for.", true);
            return;
        }
        var picture = ToPicture(b, true);
        if (Pixel.Bounds(b).IsEmpty || picture.HasHoles && Enumerable.Range(0, b.Width * b.Height).All(i => picture.Pixels[i * 4 + 3] == 0))
        {
            Tell("It is see-through all over, so there is nothing to look for.", true);
            return;
        }
        var c = _model.Config;
        var macro = new Macro { Id = Macro.NewId(), Name = c.FreeMacroName($"Find {Path.GetFileNameWithoutExtension(_title)}"), Folder = Config.General, Steps = [new() { Kind = StepKind.FindImage, Image = picture.ToText(), Tolerance = 0, Area = SearchArea.Screen, MoveThere = true, TimeoutMs = 5000 }] };
        c.Macros.Add(macro);
        _model.Touch();
        Tell($"The macro \"{macro.Name}\" finds this on the screen and moves the mouse there. It is in the folder General of the Macro Recorder.");
    }

    void AskDeck()
    {
        if (Chosen() is { } image) AskDeck(image.Width == image.Height, (deck, place) => ToDeck(deck, place, image));
    }

    async void AskGif()
    {
        if (_busy || _inPanel || _view.Busy) return;
        FinishText();
        var w = new GifWindow(Image, _model.Devices.OfType<DeckSession>().Any(), ImagePlaces.Folder(_model.Config));
        await w.Open(this);
        if (w is { ToDeck: true, Made: { } made }) AskDeck(made.Frames[0].Picture is var p && p.Width == p.Height, (deck, place) => ToDeck(deck, place, made.File, ".gif"));
    }

    void AskDeck(bool square, Action<DeckSession, DeckPlace> put)
    {
        var decks = _model.Devices.OfType<DeckSession>().ToList();
        if (decks.Count == 0) return;
        var deck = decks.FirstOrDefault(x => x.Status.Present) ?? decks[0];
        string page = deck.Page;
        var keys = new ContentControl();
        void Show()
        {
            var profile = _model.ProfileOf(deck.Device);
            if (profile.DeckPages.All(p => p.Id != page)) page = profile.DeckPages[0].Id;
            var grid = new Avalonia.Controls.Primitives.UniformGrid { Columns = deck.Model.Columns, Rows = deck.Model.Rows, ColumnSpacing = 4, RowSpacing = 4, HorizontalAlignment = HorizontalAlignment.Left };
            double side = Math.Min(44, 236.0 / deck.Model.Columns - 4);
            for (int y = 0; y < deck.Model.Rows; y++)
                for (int x = 0; x < deck.Model.Columns; x++)
                {
                    var place = new DeckPlace(page, $"{x},{y}");
                    bool used = profile.DeckLookOf(place)?.Image != null;
                    var b = new Button { Width = side, Height = side, Padding = new Thickness(0), BorderBrush = used ? Ui.Accent : Ui.Edge, BorderThickness = new Thickness(1) };
                    AutomationProperties.SetName(b, place.Name);
                    ToolTip.SetTip(b, used ? $"{place.Name}. It has a picture already, and the new one takes its place." : place.Name);
                    b.Click += (_, _) =>
                    {
                        ClosePanel();
                        put(deck, place);
                    };
                    grid.Children.Add(b);
                }
            List<Control> all = [];
            if (decks.Count > 1) all.Add(Ui.Field("Device", Ui.Choice(decks.Select(x => (_model.TitleOf(x.Device), x)), deck, v => { deck = v; page = v.Page; Show(); })));
            if (profile.DeckPages.Count > 1) all.Add(Ui.Field("Page", Ui.Choice(profile.DeckPages.Select(p => (p.Name, p.Id)), page, v => { page = v; Show(); })));
            all.Add(grid);
            keys.Content = Ui.Column([.. all]);
        }
        Show();
        Panel("To a Stream Deck key", "Close", () => true, Ui.Hint(square ? "Click the key." : "Click the key. Keys are square, so a square image fills them best."), keys);
    }

    public void ToDeck(DeckSession deck, DeckPlace place, SKBitmap image) => ToDeck(deck, place, ImageFiles.Encode(image, ".png"), ".png");

    void ToDeck(DeckSession deck, DeckPlace place, byte[] image, string ending)
    {
        string file = Path.Combine(Path.GetTempPath(), $"ImageMacro-{Guid.NewGuid():N}{ending}");
        try
        {
            File.WriteAllBytes(file, image);
            if (DeckPainter.Keep(file) is not { } name) return;
            var profile = _model.ProfileOf(deck.Device);
            profile.SetDeckLook(place, (profile.DeckLookOf(place) ?? new DeckLook()) with { Image = name });
            _model.Touch();
            Tell($"The image is on the Stream Deck: {place.Name}.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Tell($"The image could not be put on the key: {e.Message}", true); }
        finally { File.Delete(file); }
    }
}

/// <summary>Chooses one of nine places.</summary>
sealed class UniformGridOf9 : Avalonia.Controls.Primitives.UniformGrid
{
    static readonly string[] Names = ["Top left", "Top", "Top right", "Left", "Middle", "Right", "Bottom left", "Bottom", "Bottom right"];

    public UniformGridOf9(Action<double, double> chosen)
    {
        (Columns, Rows, ColumnSpacing, RowSpacing, HorizontalAlignment) = (3, 3, 4, 4, HorizontalAlignment.Left);
        for (int i = 0; i < 9; i++)
        {
            int at = i;
            var b = new Button { Width = 34, Height = 28, Background = i == 4 ? Ui.Chosen : Ui.Line };
            AutomationProperties.SetName(b, Names[i]);
            ToolTip.SetTip(b, Names[i]);
            b.Click += (_, _) =>
            {
                foreach (var c in Children.OfType<Button>()) c.Background = c == b ? Ui.Chosen : Ui.Line;
                chosen(at % 3 / 2.0, at / 3 / 2.0);
            };
            Children.Add(b);
        }
    }
}
