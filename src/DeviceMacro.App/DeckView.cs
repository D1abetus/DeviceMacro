using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Draws one page of the Stream Deck. A key can be clicked, or dragged onto another one, and a picture can be dropped on it.</summary>
public sealed class DeckView : Control
{
    static readonly IBrush Back = Brush("#0E1012"), Empty = Brush("#1B1E23"), Knob = Brush("#30343B");
    static readonly IPen Edge = new Pen(Brush("#3A4049"), 1), Chosen = new Pen(Brushes.White, 2.5), Target = new Pen(Brush("#F0A63A"), 2.5);
    const double DragStart = 8, Gap = 0.12, MostCell = 150;

    static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color)).ToImmutable();

    readonly Cursor _hand = new(StandardCursorType.Hand);
    readonly DeckPainter _painter;
    readonly Dictionary<string, DeckFace> _shown = [];
    readonly Dictionary<(DeckFace, int, int), Bitmap> _images = [];
    /// <summary>Where everything is, in widths of a key.</summary>
    readonly Dictionary<string, Rect> _places = [];
    Rect _window;
    Size _size;
    string? _pressed, _over, _fileOver;
    Point _from;
    bool _dragging;

    public DeckModel Model { get; private set; } = DeckModel.Standard;
    public Func<string, DeckFace> FaceOf { get; set; } = _ => DeckFace.Empty;
    public Func<string, Rgb> LightOf { get; set; } = _ => Rgb.Black;
    /// <summary>Whether something is chosen for the place.</summary>
    public Func<string, bool> IsUsed { get; set; } = _ => false;
    public string Selected { get; private set; } = "0,0";
    public event Action? SelectionChanged;
    /// <summary>Carries the point below the place that was clicked.</summary>
    public event Action<Point>? Clicked;
    public event Action<string, string>? Dropped;
    public event Action<string, string>? PictureDropped;

    public DeckView(DeckPainter painter)
    {
        _painter = painter;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        Arrange();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            string? over = PictureIn(e) == null ? null : Hit(e.GetPosition(this));
            if (over != null && !CanShow(over)) over = null;
            e.DragEffects = over == null ? DragDropEffects.None : DragDropEffects.Copy;
            e.Handled = true;
            ShowFileOver(over);
        });
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ShowFileOver(null));
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            ShowFileOver(null);
            e.Handled = true;
            if (PictureIn(e) is not { } file || Hit(e.GetPosition(this)) is not { } key || !CanShow(key)) return;
            Select(key);
            PictureDropped?.Invoke(key, file);
        });
    }

    static string? PictureIn(DragEventArgs e) => (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().FirstOrDefault(DeckPainter.IsPicture);

    void ShowFileOver(string? over)
    {
        if (over == _fileOver) return;
        _fileOver = over;
        InvalidateVisual();
    }

    /// <summary>Keys and the touch strip are small displays. Dials and touch keys are not.</summary>
    public bool CanShow(string key) => Model.HasImages && key[0] is not ('d' or 'n');

    public void Show(DeckModel model)
    {
        if (model == Model) return;
        Model = model;
        Arrange();
        _shown.Clear();
        if (!_places.ContainsKey(Selected)) Select("0,0");
        Update();
        InvalidateVisual();
    }

    void Arrange()
    {
        _places.Clear();
        _window = default;
        var m = Model;
        double tall = m.HasImages ? (double)m.KeyHeight / m.KeyWidth : 1, wide = m.Columns + (m.Columns - 1) * Gap, y = 0;
        double part = m.Dials > 0 ? wide / m.Dials : 0;
        if (m.HasScreen)
        {
            Dials();
            Strip();
        }
        for (int row = 0; row < m.Rows; row++, y += tall + Gap)
            for (int x = 0; x < m.Columns; x++) _places[$"{x},{row}"] = new(x * (1 + Gap), y, 1, tall);
        if (m.TouchKeys > 0)
        {
            double width = 2 + Gap, height = width * m.WindowHeight / m.WindowWidth;
            _window = new((wide - width) / 2, y, width, height);
            _places["n1"] = new(0.2, y + height * 0.2, 0.6, height * 0.6);
            _places["n2"] = new(wide - 0.8, y + height * 0.2, 0.6, height * 0.6);
            y += height + Gap;
        }
        if (!m.HasScreen)
        {
            Strip();
            Dials();
        }
        _size = new(wide, y - Gap);

        void Strip()
        {
            if (!m.HasStrip) return;
            double height = wide * m.WindowHeight / m.WindowWidth;
            for (int i = 0; i < m.Dials; i++) _places[$"t{i + 1}"] = new(i * part, y, part, height);
            y += height + Gap;
        }

        // Turning left, pressing and turning right, side by side.
        void Dials()
        {
            for (int i = 0; i < m.Dials; i++)
            {
                double middle = (i + 0.5) * part;
                _places[$"d{i + 1}-"] = new(middle - 0.51, y + 0.07, 0.24, 0.36);
                _places[$"d{i + 1}"] = new(middle - 0.25, y, 0.5, 0.5);
                _places[$"d{i + 1}+"] = new(middle + 0.27, y + 0.07, 0.24, 0.36);
            }
            if (m.Dials > 0) y += 0.5 + Gap;
        }
    }

    double Scale => Math.Clamp(Math.Min((Bounds.Width - 48) / _size.Width, (Bounds.Height - 48) / _size.Height), 1, MostCell);

    Rect Real(Rect r)
    {
        double s = Scale;
        return new(Math.Round((Bounds.Width - _size.Width * s) / 2 + r.X * s), Math.Round((Bounds.Height - _size.Height * s) / 2 + r.Y * s), Math.Round(r.Width * s), Math.Round(r.Height * s));
    }

    /// <summary>Where a place is in this control.</summary>
    public Point PointOf(string key) => Real(_places[key]).Center;
    Point Below(string key) => Real(_places[key]).BottomLeft + new Point(0, 4);
    string? Hit(Point p) => _places.Where(x => Real(x.Value).Contains(p)).Select(x => x.Key).FirstOrDefault();

    public void Select(string key)
    {
        if (key == Selected || !_places.ContainsKey(key)) return;
        Selected = key;
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    /// <summary>Draws again if anything looks different now.</summary>
    public void Update()
    {
        bool changed = false;
        foreach (string key in _places.Keys)
        {
            var face = FaceOf(key);
            if (_shown.TryGetValue(key, out var old) && old == face) continue;
            _shown[key] = face;
            changed = true;
        }
        if (changed) InvalidateVisual();
    }

    Bitmap ImageOf(DeckFace face, int width, int height)
    {
        if (_images.TryGetValue((face, width, height), out var known)) return known;
        // Bitmaps that are still drawn somewhere must not be disposed, so the collector takes the old ones.
        if (_images.Count > 400) _images.Clear();
        using var b = _painter.Draw(face, width, height);
        return _images[(face, width, height)] = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, b.GetPixels(), new PixelSize(b.Width, b.Height), new Vector(96, 96), b.RowBytes);
    }

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Back, null, new Rect(Bounds.Size), 10, 10);
        // Twice the size of the real key, so that it is sharp here too.
        foreach (var (key, place) in _places)
        {
            var area = Real(place);
            var face = _shown.GetValueOrDefault(key) ?? DeckFace.Empty;
            double round = CanShow(key) ? Math.Min(area.Width, area.Height) * 0.1 : 8;
            if (CanShow(key) && face != DeckFace.Empty)
            {
                var (w, h) = key[0] == 't' ? (2 * Model.WindowWidth / Model.Dials, 2 * Model.WindowHeight) : (2 * Model.KeyWidth, 2 * Model.KeyHeight);
                using (dc.PushClip(new RoundedRect(area, round))) dc.DrawImage(ImageOf(face, w, h), area);
            }
            else if (key[0] == 'd') Dial(dc, key, area);
            else if (key[0] == 'n')
            {
                var c = LightOf(key);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)), Edge, area, round, round);
            }
            else if (!Model.HasImages && face.Text.Length > 0)
            {
                using (dc.PushClip(new RoundedRect(area, round))) dc.DrawImage(ImageOf(face with { Color = "#30343B", Image = null }, 240, 240), area);
            }
            else dc.DrawRectangle(Empty, Edge, area, round, round);
            if (key == Selected) dc.DrawRectangle(null, Chosen, area.Inflate(3), round + 3, round + 3);
            if (_dragging && _over == key && _over != _pressed || _fileOver == key) dc.DrawRectangle(null, Target, area.Inflate(3), round + 3, round + 3);
        }
        if (_window.Width > 0)
        {
            var area = Real(_window);
            using (dc.PushClip(new RoundedRect(area, 8))) dc.DrawImage(ImageOf(FaceOf("window"), 2 * Model.WindowWidth, 2 * Model.WindowHeight), area);
        }
    }

    void Dial(DrawingContext dc, string key, Rect area)
    {
        var color = IsUsed(key) ? Ui.DarkAccent : Ui.DarkMuted;
        if (key[^1] is not ('-' or '+'))
        {
            double r = Math.Min(area.Width, area.Height) / 2;
            dc.DrawEllipse(Knob, new Pen(color, 2.5), area.Center, r, r);
            return;
        }
        int way = key[^1] == '+' ? 1 : -1;
        double size = area.Width * 0.22;
        var pen = new Pen(color, 3, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        dc.DrawLine(pen, area.Center + new Point(-way * size, -size * 1.6), area.Center + new Point(way * size, 0));
        dc.DrawLine(pen, area.Center + new Point(way * size, 0), area.Center + new Point(-way * size, size * 1.6));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _from = e.GetPosition(this);
        _pressed = Hit(_from);
        _dragging = false;
        if (_pressed is { } key) Select(key);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var at = e.GetPosition(this);
        string? over = Hit(at);
        if (_pressed is { } p && !_dragging && Point.Distance(at, _from) > DragStart && IsUsed(p)) _dragging = true;
        // Something that shows nothing can't take a picture and a text.
        if (_dragging && over != null && CanShow(over) != CanShow(_pressed!)) over = null;
        if (over == _over) return;
        _over = over;
        Cursor = over == null ? Cursor.Default : _hand;
        if (_dragging) InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_pressed is not { } from) return;
        bool dragged = _dragging;
        (_pressed, _dragging) = (null, false);
        InvalidateVisual();
        if (Hit(e.GetPosition(this)) is not { } to) return;
        if (from != to)
        {
            if (!dragged || CanShow(from) != CanShow(to)) return;
            Dropped?.Invoke(from, to);
            Select(to);
        }
        else if (!dragged) Clicked?.Invoke(Below(to));
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        (_pressed, _dragging) = (null, false);
        InvalidateVisual();
    }
}
