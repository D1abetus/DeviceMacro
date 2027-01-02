using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace DeviceMacro.App.Videos;

/// <summary>The picture of the video. The chosen clip can be moved, made bigger and turned with the mouse.</summary>
public sealed class VideoView : Control
{
    static readonly IBrush Dark = new SolidColorBrush(Color.Parse("#0B0C0E")).ToImmutable(), Accent = new SolidColorBrush(Color.Parse("#3D9BE9")).ToImmutable(), Guide = new SolidColorBrush(Color.Parse("#FFB454")).ToImmutable();
    static readonly IPen Frame = new Pen(Accent, 1.5), Around = new Pen(Accent, 1.5), GuideLine = new Pen(Guide, 1, new DashStyle([5, 4], 0)), Edge = new Pen(new SolidColorBrush(Color.Parse("#3A3F47")).ToImmutable());
    const double Square = 9, Stem = 24, Room = 10;

    enum Hold { None, Move, Size, Turn }

    Bitmap? _picture;
    VideoDoc _doc = new();
    TimeClip? _clip, _first;
    Hold _hold;
    Point _from;
    bool _moved;
    bool _guideX, _guideY;

    /// <summary>What shows at this moment, for choosing with a click.</summary>
    public Func<IReadOnlyList<TimeClip>>? Here { get; set; }
    public bool Locked { get; set; }
    /// <summary>The next click tells only its place in the video, from 0 to 1, or null outside it.</summary>
    public Action<Point?>? NextClick { get; set; }

    public event Action<string?>? Picked;
    /// <summary>The clip as it is during a drag. The flag tells that the drag has ended.</summary>
    public event Action<TimeClip, string, bool>? Changed;
    public event Action<string>? Opened;

    public VideoView()
    {
        (ClipToBounds, Focusable, FocusAdorner) = (true, true, null);
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.MediumQuality);
    }

    public void Show(Bitmap? b)
    {
        _picture = b;
        InvalidateVisual();
    }

    /// <param name="clip">The one that is chosen and shows now, or null.</param>
    public void Show(VideoDoc d, TimeClip? clip)
    {
        _doc = d;
        if (_hold == Hold.None) _clip = clip;
        InvalidateVisual();
    }

    /// <summary>Where the video is in this view.</summary>
    public Rect Place
    {
        get
        {
            double w = Math.Max(1, Bounds.Width - 2 * Room), h = Math.Max(1, Bounds.Height - 2 * Room), scale = Math.Min(w / _doc.Width, h / _doc.Height);
            return new Rect((Bounds.Width - _doc.Width * scale) / 2, (Bounds.Height - _doc.Height * scale) / 2, _doc.Width * scale, _doc.Height * scale);
        }
    }

    Point[] Corners(TimeClip c)
    {
        var size = new SKSizeI(_doc.Width, _doc.Height);
        var (m, b, all) = (VideoPaint.Place(c, size), VideoPaint.Box(c, size), Place);
        double scale = all.Width / _doc.Width;
        return [.. new SKPoint[] { new(b.Left, b.Top), new(b.Right, b.Top), new(b.Right, b.Bottom), new(b.Left, b.Bottom), new(b.MidX, c.MirrorY ? b.Bottom : b.Top), new(b.MidX, b.MidY) }.Select(m.MapPoint).Select(p => new Point(all.X + p.X * scale, all.Y + p.Y * scale))];
    }

    static bool Inside(Point[] c, Point p)
    {
        bool? side = null;
        for (int i = 0; i < 4; i++)
        {
            var (a, b) = (c[i], c[(i + 1) % 4]);
            bool now = (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X) >= 0;
            if (side != null && side != now) return false;
            side = now;
        }
        return true;
    }

    Point Handle(Point[] c)
    {
        var out_ = c[4] - c[5];
        double long_ = Math.Max(1, Math.Sqrt(out_.X * out_.X + out_.Y * out_.Y));
        // Inside the picture when there is no room above it.
        var to = c[4] + out_ / long_ * Stem;
        return new Rect(Bounds.Size).Deflate(6).Contains(to) ? to : c[4] - out_ / long_ * Stem;
    }

    static double Far(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    Hold At(Point p)
    {
        if (_clip == null || Locked) return Hold.None;
        var c = Corners(_clip);
        if (Far(Handle(c), p) < Square) return Hold.Turn;
        // A big one has its corners at the very edge or outside, so they are brought in sight.
        if (c.Take(4).Any(x => Far(Seen(x), p) < Square)) return Hold.Size;
        return Inside(c, p) ? Hold.Move : Hold.None;
    }

    Point Seen(Point p) => new(Math.Clamp(p.X, 6, Math.Max(6, Bounds.Width - 6)), Math.Clamp(p.Y, 6, Math.Max(6, Bounds.Height - 6)));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (Locked || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        var p = e.GetPosition(this);
        if (NextClick is { } click)
        {
            NextClick = null;
            click(Place is var all && all.Contains(p) ? new Point((p.X - all.X) / all.Width, (p.Y - all.Y) / all.Height) : null);
            return;
        }
        var hold = At(p);
        if (hold is Hold.None or Hold.Move)
        {
            // A layer on top of the chosen one is not taken while the chosen one is under the mouse too.
            var hit = hold == Hold.Move ? _clip : (Here?.Invoke() ?? []).LastOrDefault(c => Inside(Corners(c), p));
            if (hit?.Id != _clip?.Id) Picked?.Invoke(hit?.Id);
            if (hit == null) return;
            (_clip, hold) = (hit, Hold.Move);
        }
        if (e.ClickCount == 2)
        {
            Opened?.Invoke(_clip!.Id);
            return;
        }
        (_hold, _first, _from, _moved) = (hold, _clip, p, false);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_hold == Hold.None || _first is not { } f)
        {
            Cursor = new Cursor(NextClick != null ? StandardCursorType.Cross : At(p) switch { Hold.Turn => StandardCursorType.Hand, Hold.Size => StandardCursorType.SizeAll, Hold.Move => StandardCursorType.SizeAll, _ => StandardCursorType.Arrow });
            return;
        }
        if (!_moved && Far(p, _from) < 3) return;
        _moved = true;
        var all = Place;
        var middle = new Point(all.X + f.X * all.Width, all.Y + f.Y * all.Height);
        bool free = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        (_guideX, _guideY) = (false, false);
        switch (_hold)
        {
            case Hold.Move:
                double x = f.X + (p.X - _from.X) / all.Width, y = f.Y + (p.Y - _from.Y) / all.Height;
                // The middle of the video is easy to find.
                if (!free && Math.Abs(x - 0.5) * all.Width < 7) (x, _guideX) = (0.5, true);
                if (!free && Math.Abs(y - 0.5) * all.Height < 7) (y, _guideY) = (0.5, true);
                _clip = f with { X = Math.Clamp(x, -1, 2), Y = Math.Clamp(y, -1, 2) };
                break;
            case Hold.Size:
                double by = Math.Max(0.01, Far(p, middle) / Math.Max(1, Far(_from, middle)));
                _clip = f.Kind == ClipKind.Text ? f with { FontSize = (int)Math.Clamp(Math.Round(f.FontSize * by), 8, 600) } : f with { Size = Near(Math.Clamp(f.Size * by, VideoEdit.Smallest, VideoEdit.Biggest), 1, free ? 0 : 0.02) };
                break;
            case Hold.Turn:
                double angle = f.Turn + (Math.Atan2(p.Y - middle.Y, p.X - middle.X) - Math.Atan2(_from.Y - middle.Y, _from.X - middle.X)) * 180 / Math.PI;
                if (!free) angle = Near(angle, Math.Round(angle / 45) * 45, 3);
                _clip = f with { Turn = Math.Round((angle % 360 + 540) % 360 - 180, 1) };
                break;
        }
        Changed?.Invoke(_clip!, EditName, false);
        InvalidateVisual();
    }

    static double Near(double v, double to, double near) => Math.Abs(v - to) <= near ? to : v;
    string EditName => _hold switch { Hold.Move => "Move the picture", Hold.Size => "Change the size", _ => "Turn" };

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_hold == Hold.None) return;
        var (name, moved, clip) = (EditName, _moved, _clip);
        (_hold, _first, _guideX, _guideY) = (Hold.None, null, false, false);
        if (moved && clip != null) Changed?.Invoke(clip, name, true);
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_hold == Hold.None) return;
        var (first, name) = (_first!, EditName);
        (_hold, _clip, _first, _guideX, _guideY) = (Hold.None, first, null, false, false);
        Changed?.Invoke(first, name, false);
    }

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(Dark, new(Bounds.Size));
        if (_picture == null || _doc.IsEmpty)
        {
            var text = new FormattedText("Open a video, or drop files here", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Inter"), 17, Ui.DarkMuted);
            dc.DrawText(text, new((Bounds.Width - text.Width) / 2, (Bounds.Height - text.Height) / 2));
            return;
        }
        var all = Place;
        dc.DrawImage(_picture, new(_picture.Size), all);
        dc.DrawRectangle(null, Edge, all.Inflate(0.5));
        if (_guideX) dc.DrawLine(GuideLine, new(all.Center.X, all.Top), new(all.Center.X, all.Bottom));
        if (_guideY) dc.DrawLine(GuideLine, new(all.Left, all.Center.Y), new(all.Right, all.Center.Y));
        if (_clip == null || Locked) return;
        var c = Corners(_clip);
        dc.DrawGeometry(null, Around, new PolylineGeometry(c[..4], true));
        var handle = Handle(c);
        dc.DrawLine(Around, c[4], handle);
        dc.DrawEllipse(Brushes.White, Frame, handle, 5.5, 5.5);
        foreach (var p in c.Take(4).Select(Seen)) dc.DrawRectangle(Brushes.White, Frame, new Rect(p.X - Square / 2, p.Y - Square / 2, Square, Square), 2, 2);
    }
}
