using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The frequencies in colors in place of the curve: low sounds at the bottom, high ones at the top, and the loudest the brightest.</summary>
public sealed partial class WaveView
{
    static readonly IBrush Seen = new SolidColorBrush(Color.Parse("#8FC3FF"), 0.28), TextBack = new SolidColorBrush(Color.Parse("#111316"), 0.72);

    bool _spectrum;
    public bool ShowSpectrum
    {
        get => _spectrum;
        set
        {
            _spectrum = value;
            if (!value) Forget();
            InvalidateVisual();
        }
    }

    /// <summary>What a picture is of.</summary>
    sealed record SpectrumKey(SoundData Sound, double First, double Shown, int Width, int Height);
    (SpectrumKey Key, Bitmap[] Lanes)? _drawn;
    SpectrumKey? _making;
    CancellationTokenSource? _makes;
    /// <summary>The picture is of what shows now. Used by tests.</summary>
    internal bool SpectrumReady => _drawn != null && _making == null;

    void Forget()
    {
        _makes?.Cancel();
        (_drawn, _making, _makes) = (null, null, null);
    }

    /// <summary>Draws the newest picture, and has a new one made when it is of something else. False before there is any.</summary>
    bool DrawSpectrum(DrawingContext dc, SoundData sound, Rect box)
    {
        var key = new SpectrumKey(sound, First, Shown, Math.Max(1, (int)Bounds.Width), Math.Max(1, (int)Lane - 2));
        if (_drawn?.Key != key && _making != key) Dispatcher.UIThread.Post(() => _ = MakeSpectrum(key));
        // One of an older sound or of before an edit would be in a wrong place.
        if (_drawn is not var (its, lanes) || its.Sound != sound && lanes.Length != sound.Channels.Length) return false;
        using (dc.PushClip(box.Intersect(new Rect(Bounds.Size))))
            foreach (var (c, picture) in lanes.Index())
            {
                // While the view moves, the old picture moves and stretches with it.
                double left = XOf(its.First * _times), right = XOf((its.First + its.Shown) * _times);
                dc.DrawImage(picture, new Rect(picture.Size), new Rect(left, Top + Lane * c + 1, Math.Max(1, right - left), Math.Max(1, Lane - 2)));
            }
        return true;
    }

    async Task MakeSpectrum(SpectrumKey key)
    {
        if (!_spectrum || _making == key) return;
        _makes?.Cancel();
        var stop = _makes = new();
        _making = key;
        try
        {
            var lanes = await Task.Run(() =>
            {
                var all = new List<uint[]>();
                for (int c = 0; c < key.Sound.Channels.Length; c++)
                    all.Add(Array.ConvertAll(Spectrogram.Make(key.Sound, c, key.First, key.Shown, key.Width, key.Height, stop.Token), b => Colors[(int)(b * 255)]));
                return all;
            }, stop.Token);
            if (stop.IsCancellationRequested) return;
            _drawn = (key, [.. lanes.Select(points => Picture(points, key.Width, key.Height))]);
        }
        catch (OperationCanceledException) { return; }
        finally { if (_makes == stop) (_making, _makes) = (null, null); }
        InvalidateVisual();
    }

    static Bitmap Picture(uint[] points, int width, int height)
    {
        var b = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var to = b.Lock();
        for (int y = 0; y < height; y++) Marshal.Copy((int[])(object)points, y * width, to.Address + y * to.RowBytes, width);
        return b;
    }

    /// <summary>From dark over blue, purple and orange to light yellow.</summary>
    static readonly uint[] Colors = [.. Enumerable.Range(0, 256).Select(i =>
    {
        (double At, int R, int G, int B)[] stops = [(0, 0x11, 0x13, 0x16), (0.25, 0x1F, 0x2A, 0x5C), (0.45, 0x6A, 0x2C, 0x8C), (0.62, 0xC2, 0x3B, 0x6A), (0.78, 0xF0, 0x7B, 0x3A), (0.92, 0xFB, 0xD1, 0x5B), (1, 0xFF, 0xFB, 0xDD)];
        double at = i / 255.0;
        int k = Math.Min(stops.Length - 2, Array.FindLastIndex(stops, s => s.At <= at));
        var (a, b) = (stops[k], stops[k + 1]);
        double part = (at - a.At) / (b.At - a.At);
        uint Mix(int x, int y) => (uint)Math.Round(x + (y - x) * part);
        return 0xFF000000 | Mix(a.R, b.R) << 16 | Mix(a.G, b.G) << 8 | Mix(a.B, b.B);
    })];

    Point? _under;
    void Under(Point? place)
    {
        if (!_spectrum || _under == place) return;
        _under = place;
        InvalidateVisual();
    }

    internal static string Hertz(double hz) => hz >= 1000 ? $"{(hz / 1000).ToString(hz >= 10000 ? "0" : "0.0", System.Globalization.CultureInfo.InvariantCulture)} kHz" : $"{Math.Round(hz)} Hz";

    /// <summary>The names of some frequencies on the left, and the one under the mouse beside it.</summary>
    void DrawFrequencies(DrawingContext dc, SoundData sound, double width)
    {
        double lane = Lane - 2;
        void Write(string s, double x, double y)
        {
            var text = Text(s, 11);
            y = Math.Clamp(y - text.Height / 2, Top, Math.Max(Top, Bounds.Height - Below - text.Height));
            if (x + text.Width + 6 > width) x = width - text.Width - 6;
            dc.DrawRectangle(TextBack, null, new Rect(x, y, text.Width + 6, text.Height), 3, 3);
            text.SetForegroundBrush(Brushes.White);
            dc.DrawText(text, new(x + 3, y));
        }
        for (int c = 0; c < sound.Channels.Length; c++)
        {
            double bottom = Top + Lane * c + 1 + lane;
            foreach (double hz in lane > 110 ? [50.0, 200, 1000, 5000, 15000] : new double[] { 200, 5000 })
                if (hz < Spectrogram.Highest(sound.Rate)) Write(Hertz(hz), 4, bottom - Spectrogram.PlaceOf(hz, sound.Rate) * lane);
        }
        if (_under is not { } p || p.Y <= Top || p.Y >= Bounds.Height - Below) return;
        double inside = (p.Y - Top) % Lane;
        Write(Hertz(Spectrogram.FrequencyAt(Math.Clamp(1 - (inside - 1) / lane, 0, 1), sound.Rate)), p.X + 14, p.Y);
    }
}
