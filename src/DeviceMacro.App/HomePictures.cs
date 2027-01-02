using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using DeviceMacro.App.Images;
using DeviceMacro.App.Videos;
using DeviceMacro.Core;
using NAudio.Wave;
using SkiaSharp;

namespace DeviceMacro.App;

/// <summary>What a thing in the list of the home page looks like: an image or a video in small, the wave of a sound, or the steps of a macro. Files are read in the background.</summary>
sealed class RecentPicture : Border
{
    public const double Wide = 76, High = 50;
    const int Bars = 30, MostKept = 60;
    /// <summary>In pixels. Enough for a screen with a big scale.</summary>
    const int Detail = 200;
    /// <summary>Reading a bigger one would take long only for a small picture.</summary>
    const long MostBytes = 150_000_000;

    /// <summary>A bitmap or the heights of a wave, and null for a file that has no picture. A file that changes is read again.</summary>
    static readonly ConcurrentDictionary<(string File, DateTime Written), object?> Known = [];
    /// <summary>One at a time, so that the home page never loads the whole computer.</summary>
    static readonly SemaphoreSlim One = new(1);

    public RecentPicture(RecentItem item, Macro? macro, PartIcon icon)
    {
        (Width, Height, CornerRadius, ClipToBounds, Background) = (Wide, High, new(6), true, Ui.Well);
        Child = new Viewbox { Child = icon, Width = 34 };
        if (macro != null)
        {
            if (Steps(macro) is { } steps) (Child, Background) = (steps, null);
        }
        else if (item.Kind != RecentKind.Macro) _ = Load(item);
    }

    /// <summary>A small picture for each kind of step. Null when there are no steps.</summary>
    static Control? Steps(Macro m)
    {
        const int most = 6;
        var groups = MacroCard.StepGroups(m);
        if (groups.Count == 0) return null;
        var icons = new WrapPanel { ItemSpacing = 4, LineSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (var g in groups.Take(groups.Count > most ? most - 1 : most))
            icons.Children.Add(new Border { Width = 22, Height = 22, CornerRadius = new(6), Background = g.Key.Tint, Child = new MacroEditor.Icon(g.Key.Shape, g.Key.Brush, 15) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
        if (groups.Count > most) icons.Children.Add(new TextBlock { Text = $"+{groups.Count - most + 1}", Foreground = Ui.Muted, FontSize = 12, Width = 22, TextAlignment = TextAlignment.Center, Margin = new(0, 3, 0, 0) });
        return icons;
    }

    async Task Load(RecentItem item)
    {
        object? made;
        try { made = await Task.Run(() => Of(item)); }
        catch (Exception e)
        {
            // A damaged file is told when it is opened.
            Log.Once($"No small picture of {item.Id}: {e.Message}");
            return;
        }
        if (made is Bitmap b) Child = new Image { Source = b, Stretch = Stretch.UniformToFill };
        else if (made is float[] bars) Child = new Bar(bars);
    }

    internal static async Task<object?> Of(RecentItem item)
    {
        // Also asking for a file can take long on a drive of the network.
        await One.WaitAsync();
        try
        {
            var file = new FileInfo(item.Id);
            if (!file.Exists) return null;
            var key = (item.Id, file.LastWriteTimeUtc);
            if (Known.TryGetValue(key, out var has)) return has;
            object? made = null;
            try { made = item.Kind == RecentKind.Sound ? Peaks(item.Id) : item.Kind == RecentKind.Image && file.Length > MostBytes ? null : Small(item); }
            finally
            {
                // One that can't be read is not tried again and again.
                if (Known.Count >= MostKept) Known.Clear();
                Known[key] = made;
            }
            return made;
        }
        finally { One.Release(); }
    }

    static Bitmap? Small(RecentItem item)
    {
        if (item.Kind == RecentKind.Image) return SmallImage(item.Id);
        if (!VideoProjects.IsProject(item.Id)) return Frame(item.Id, 0);
        var doc = VideoProjects.Open(item.Id);
        var clip = doc.Main.Concat(doc.Layers).FirstOrDefault(c => c.Kind is ClipKind.Video or ClipKind.Image && File.Exists(c.File));
        return clip == null ? null : clip.Kind == ClipKind.Image ? SmallImage(clip.File) : Frame(clip.File, clip.From);
    }

    static Bitmap? Frame(string file, long at)
    {
        using var feed = new VideoFeed(file, Detail);
        // The very first picture is often black.
        return feed.At(at + Math.Min(VideoDoc.Second, feed.Info.Length / 10)) is { } b ? VideoThumbs.ToBitmap(b) : null;
    }

    static Bitmap SmallImage(string file)
    {
        var doc = ImageFiles.Open(file);
        using var all = doc.Render();
        foreach (var b in doc.Bitmaps) if (b != all) b.Dispose();
        var (w, h) = VideoIo.Fit(all.Width, all.Height, Detail);
        using var small = Pixel.New(w, h);
        all.ScalePixels(small, SKFilterQuality.Medium);
        return VideoThumbs.ToBitmap(small);
    }

    /// <summary>How loud the sound is along its length, 0 to 1. Of a long sound only short pieces are listened to.</summary>
    internal static float[]? Peaks(string file)
    {
        const int rate = 8000;
        var (stream, samples) = SoundFiles.Stream(file, rate);
        using var _ = stream;
        double seconds = stream.TotalTime.TotalSeconds;
        if (!(seconds > 0)) return null;
        var bars = new float[Bars];
        bool whole = seconds < 60;
        // Two channels.
        var part = new float[(int)Math.Max(2, (whole ? seconds / Bars : 0.15) * rate) * 2];
        for (int i = 0; i < Bars; i++)
        {
            if (!whole) stream.CurrentTime = TimeSpan.FromSeconds(seconds * i / Bars);
            int had = 0;
            for (int n; had < part.Length && (n = samples.Read(part.AsSpan(had))) > 0;) had += n;
            for (int k = 0; k < had; k++) bars[i] = Math.Max(bars[i], Math.Abs(part[k]));
            if (had == 0 && whole) break;
        }
        // A quiet sound has a shape too.
        float top = bars.Max();
        return top <= 0 ? bars : [.. bars.Select(b => b / top)];
    }

    sealed class Bar(float[] bars) : Control
    {
        // Here and not above, because brushes can be made only on the window's own thread, and files are read on others.
        static readonly IBrush Wave = Themes.Tone("#3CCB7F");

        public override void Render(DrawingContext dc)
        {
            double step = (Bounds.Width - 8) / bars.Length, middle = Bounds.Height / 2;
            for (int i = 0; i < bars.Length; i++)
                if (Math.Max(1, bars[i] * (middle - 5)) is var h) dc.DrawRectangle(Wave, null, new Rect(4 + i * step, middle - h, Math.Max(1, step - 1), 2 * h), 0.8, 0.8);
        }
    }
}
