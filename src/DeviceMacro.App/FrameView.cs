using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Shows an image and a red frame on it, which can be moved, resized and drawn anew with the mouse.</summary>
public sealed class FrameView : Control
{
    /// <summary>How far from an edge of the frame the mouse still takes it, and the room around the image for that.</summary>
    const double Grip = 8;
    /// <summary>Smaller frames come from accidents, and match nearly anywhere.</summary>
    const int LeastSide = 4;

    static readonly IBrush Red = new SolidColorBrush(Color.Parse("#ED1C24")), Shade = new SolidColorBrush(Color.Parse("#99000000"));

    readonly WriteableBitmap _bitmap;
    readonly int _width, _height;
    Point _from;
    Area _before;
    /// <summary>Which edges follow the mouse: -1 is left or top, 1 is right or bottom. All of the frame follows when both are 0.</summary>
    (int X, int Y)? _hold;
    bool _anew;

    /// <summary>In pixels of the image.</summary>
    public Area Frame { get; private set; }
    public event Action<Area>? Changed;

    public FrameView(Picture picture, Area frame)
    {
        (_bitmap, _width, _height, Frame) = (ScreenPick.ToBitmap(picture), picture.Width, picture.Height, frame);
        (Width, Height, ClipToBounds) = (280, 190, true);
        // Enlarged pixels stay sharp, so that the frame can be set exactly.
        RenderOptions.SetBitmapInterpolationMode(this, Scale > 1 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality);
    }

    public Area Whole => new(0, 0, _width, _height);

    double Scale => Math.Min(8, Math.Min((Width - 2 * Grip) / _width, (Height - 2 * Grip) / _height));

    /// <summary>Where an area of the image is in this control.</summary>
    public Rect Shown(Area a) => new((Width - _width * Scale) / 2 + a.X * Scale, (Height - _height * Scale) / 2 + a.Y * Scale, a.Width * Scale, a.Height * Scale);

    public void Set(Area frame)
    {
        if (frame == Frame) return;
        Frame = frame;
        InvalidateVisual();
        Changed?.Invoke(frame);
    }

    /// <summary>The edges at the point, 0, 0 inside the frame and null outside it.</summary>
    (int X, int Y)? Hit(Point p)
    {
        var r = Shown(Frame);
        if (!r.Inflate(Grip).Contains(p)) return null;
        // The middle third of a small frame is left for moving it.
        static int Edge(double at, double low, double high)
        {
            double inside = Math.Min(Grip, (high - low) / 3);
            return at < low + inside ? -1 : at > high - inside ? 1 : 0;
        }
        return (Edge(p.X, r.Left, r.Right), Edge(p.Y, r.Top, r.Bottom));
    }

    static StandardCursorType CursorOf((int X, int Y)? hit, bool whole) => hit switch
    {
        null => StandardCursorType.Cross,
        (0, 0) => whole ? StandardCursorType.Cross : StandardCursorType.SizeAll,
        (0, _) => StandardCursorType.SizeNorthSouth,
        (_, 0) => StandardCursorType.SizeWestEast,
        var (x, y) => x == y ? StandardCursorType.TopLeftCorner : StandardCursorType.TopRightCorner
    };

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        (_from, _before) = (e.GetPosition(this), Frame);
        _hold = Hit(_from) ?? (0, 0);
        // A frame around all of the image has nowhere to move.
        _anew = Hit(_from) == null || _hold == (0, 0) && Frame == Whole;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_hold is not var (hx, hy))
        {
            Cursor = new Cursor(CursorOf(Hit(p), Frame == Whole));
            return;
        }
        if (_anew)
        {
            // A click without dragging leaves the frame as it was.
            if (Math.Abs(p.X - _from.X) < 3 && Math.Abs(p.Y - _from.Y) < 3) return;
            var origin = Shown(Whole);
            var (x, w) = Between(_from.X - origin.X, p.X - origin.X, _width);
            var (y, h) = Between(_from.Y - origin.Y, p.Y - origin.Y, _height);
            Set(new(x, y, w, h));
            return;
        }
        int dx = (int)Math.Round((p.X - _from.X) / Scale), dy = (int)Math.Round((p.Y - _from.Y) / Scale);
        if ((hx, hy) == (0, 0))
        {
            Set(_before with { X = Math.Clamp(_before.X + dx, 0, _width - _before.Width), Y = Math.Clamp(_before.Y + dy, 0, _height - _before.Height) });
            return;
        }
        var (left, wide) = Stretch(_before.X, _before.Width, hx, dx, _width);
        var (top, high) = Stretch(_before.Y, _before.Height, hy, dy, _height);
        Set(new(left, top, wide, high));
    }

    (int Start, int Length) Between(double a, double b, int all)
    {
        int least = Math.Min(LeastSide, all);
        int low = Math.Clamp((int)Math.Floor(Math.Min(a, b) / Scale), 0, all - least), high = Math.Clamp((int)Math.Ceiling(Math.Max(a, b) / Scale), low + least, all);
        return (low, high - low);
    }

    static (int Start, int Length) Stretch(int start, int length, int edge, int by, int all)
    {
        int least = Math.Min(LeastSide, length), end = start + length;
        if (edge < 0) start = Math.Clamp(start + by, 0, end - least);
        else if (edge > 0) end = Math.Clamp(end + by, start + least, all);
        return (start, end - start);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _hold = null;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _hold = null;
    }

    public override void Render(DrawingContext dc)
    {
        // Also lets the mouse take the frame from the empty room around the image.
        dc.DrawRectangle(Ui.Line, null, new Rect(Bounds.Size), 4, 4);
        Rect all = Shown(Whole), r = Shown(Frame);
        dc.DrawImage(_bitmap, all);
        dc.DrawRectangle(Shade, null, new Rect(all.Left, all.Top, all.Width, r.Top - all.Top));
        dc.DrawRectangle(Shade, null, new Rect(all.Left, r.Bottom, all.Width, all.Bottom - r.Bottom));
        dc.DrawRectangle(Shade, null, new Rect(all.Left, r.Top, r.Left - all.Left, r.Height));
        dc.DrawRectangle(Shade, null, new Rect(r.Right, r.Top, all.Right - r.Right, r.Height));
        dc.DrawRectangle(null, new Pen(Red, 2), r.Inflate(1));
        foreach (double x in new[] { r.Left, r.Center.X, r.Right })
            foreach (double y in new[] { r.Top, r.Center.Y, r.Bottom })
                if (x != r.Center.X || y != r.Center.Y) dc.DrawRectangle(Red, null, new Rect(x - 3, y - 3, 6, 6));
    }
}
