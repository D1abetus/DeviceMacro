using System.Collections.Immutable;
using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>A part of an image that lies on the others. Nothing in it changes, so older versions stay as they were for Undo.</summary>
public sealed record ImageLayer
{
    public required string Name { get; init; }
    /// <summary>As big as the whole image. Null when the layer is a mark, which is drawn when it is needed.</summary>
    public SKBitmap? Pixels { get; init; }
    /// <summary>An arrow, a text or another thing that can be moved and changed later.</summary>
    public Mark? Mark { get; init; }
    /// <summary>Hides parts of the layer without deleting them. As big as the image, with nothing but opacity in it.</summary>
    public SKBitmap? Mask { get; init; }
    public bool Visible { get; init; } = true;
    /// <summary>In percent.</summary>
    public int Opacity { get; init; } = 100;
    public SKBlendMode Blend { get; init; } = SKBlendMode.SrcOver;
    /// <summary>A shadow, a glow and a border around what is on the layer.</summary>
    public LayerEffects Effects { get; init; } = LayerEffects.None;

    public void Draw(SKCanvas canvas)
    {
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(Opacity * 2.55)), BlendMode = Blend };
        if (Effects.Any)
        {
            canvas.SaveLayer(paint);
            Effects.Draw(canvas, this);
            DrawOwn(canvas);
            canvas.Restore();
            return;
        }
        Draw(canvas, paint);
    }

    /// <summary>Only what is on the layer, without what is around it, and as if nothing was below it.</summary>
    public void DrawOwn(SKCanvas canvas)
    {
        using var paint = new SKPaint { Color = SKColors.White };
        Draw(canvas, paint);
    }

    void Draw(SKCanvas canvas, SKPaint paint)
    {
        bool apart = Mask != null || Mark != null && (paint.Color.Alpha < 255 || paint.BlendMode != SKBlendMode.SrcOver);
        if (apart) canvas.SaveLayer(paint);
        if (Mark != null) Mark.Draw(canvas);
        else if (Pixels != null) canvas.DrawBitmap(Pixels, 0, 0, apart ? null : paint);
        if (Mask != null)
        {
            // As a picture, Skia would only draw where the mask is not empty, and leave what it should hide.
            using var all = SKShader.CreateBitmap(Mask, SKShaderTileMode.Decal, SKShaderTileMode.Decal);
            using var hide = new SKPaint { BlendMode = SKBlendMode.DstIn, Shader = all };
            canvas.DrawPaint(hide);
        }
        if (apart) canvas.Restore();
    }

    /// <summary>The layer alone as pixels, without its mask and opacity.</summary>
    public SKBitmap ToPixels(int width, int height)
    {
        if (Pixels != null) return Pixels;
        var b = Pixel.New(width, height);
        using var canvas = new SKCanvas(b);
        Mark?.Draw(canvas);
        return b;
    }
}

/// <summary>An image with its layers, the lowest first. Every edit makes a new one.</summary>
public sealed record ImageDoc(int Width, int Height, ImmutableList<ImageLayer> Layers, int Active = 0)
{
    public const int MostSide = 16384;
    public const long MostPixels = 100_000_000;

    public Selection? Selected { get; init; }
    /// <summary>The lines that help to put things in place.</summary>
    public ImmutableArray<Guide> Guides { get; init; } = [];
    public ImageLayer Layer => Layers[Active];

    public static ImageDoc Of(SKBitmap pixels, string name = "Background") => new(pixels.Width, pixels.Height, [new() { Name = name, Pixels = pixels }]);

    public static ImageDoc Empty(int width, int height, SKColor color)
    {
        Check(width, height);
        var b = Pixel.New(width, height);
        b.Erase(color);
        return Of(b);
    }

    public static void Check(long width, long height)
    {
        if (width < 1 || height < 1) throw new InvalidOperationException("The image must be at least 1 pixel wide and high.");
        if (width > MostSide || height > MostSide || width * height > MostPixels)
            throw new InvalidOperationException($"{width} x {height} pixels is too big. An image can be at most {MostSide} pixels wide and high, and {MostPixels / 1_000_000} million pixels in all.");
    }

    public ImageDoc With(ImageLayer layer) => this with { Layers = Layers.SetItem(Active, layer) };

    /// <summary>Puts a layer on top of the active one, and it becomes the active one.</summary>
    public ImageDoc Add(ImageLayer layer) => this with { Layers = Layers.Insert(Active + 1, layer), Active = Active + 1, Ticked = [] };

    /// <summary>The layers that have a check mark. They count only together with the active one, so a layer that is chosen in another way is alone.</summary>
    public ImmutableSortedSet<int> Ticked { get; init; } = [];
    /// <summary>The layers that are moved, deleted and changed together. The active one is always one of them.</summary>
    public ImmutableSortedSet<int> Chosen => Ticked.Count > 1 && Ticked.Contains(Active) && Ticked[^1] < Layers.Count ? Ticked : [Active];
    public bool Many => Chosen.Count > 1;

    public ImageDoc Choose(IEnumerable<int> layers, int active) => this with { Active = active, Ticked = [.. layers, active] };

    /// <summary>Adds a check mark or takes it away. One layer is always chosen.</summary>
    public ImageDoc Tick(int layer)
    {
        var now = Chosen;
        if (!now.Contains(layer)) return Choose(now.Add(layer), layer);
        now = now.Remove(layer);
        return now.Count == 0 ? this : Choose(now, layer == Active ? now[^1] : Active);
    }

    /// <summary>Changes all chosen layers.</summary>
    public ImageDoc WithEach(Func<ImageLayer, ImageLayer> change)
    {
        var all = Layers.ToBuilder();
        foreach (int i in Chosen) all[i] = change(all[i]);
        return this with { Layers = all.ToImmutable() };
    }

    public ImageDoc Delete()
    {
        var gone = Chosen;
        if (gone.Count == Layers.Count) throw new InvalidOperationException("The image needs at least one layer.");
        return this with { Layers = [.. Layers.Where((_, i) => !gone.Contains(i))], Active = Math.Max(0, gone[0] - 1), Ticked = [] };
    }

    /// <summary>Another one of each chosen layer, over them.</summary>
    public ImageDoc Twice()
    {
        var all = Chosen;
        int at = all[^1] + 1;
        return (this with { Layers = Layers.InsertRange(at, all.Select(i => Layers[i] with { Name = Layers[i].Name + " copy" })) }).Choose(Enumerable.Range(at, all.Count), at + all.IndexOf(Active));
    }

    /// <summary>Moves the chosen layers by one. Those that are at the end of the pile stay there.</summary>
    /// <param name="up">1 is up and -1 down.</param>
    public ImageDoc Move(int up)
    {
        var (layers, places, now) = (Layers.ToBuilder(), new SortedSet<int>(), Active);
        foreach (int i in up > 0 ? Chosen.Reverse() : Chosen)
        {
            int to = i + up;
            if (to < 0 || to >= layers.Count || places.Contains(to)) to = i;
            if (to != i) (layers[i], layers[to]) = (layers[to], layers[i]);
            if (i == Active) now = to;
            places.Add(to);
        }
        return places.SetEquals(Chosen) ? this : (this with { Layers = layers.ToImmutable() }).Choose(places, now);
    }

    /// <summary>Takes a layer to another place in the pile, and it becomes the active one. When it is one of many that are chosen, they all go there.</summary>
    /// <param name="to">Its place when it is there, counted from the lowest.</param>
    public ImageDoc MoveTo(int from, int to)
    {
        var all = Chosen.Contains(from) ? Chosen : [from];
        int gap = to > from ? to + 1 : to, at = gap - all.Count(i => i < gap);
        var layers = Layers.Where((_, i) => !all.Contains(i)).ToImmutableList().InsertRange(at, all.Select(i => Layers[i]));
        return (this with { Layers = layers }).Choose(Enumerable.Range(at, all.Count), at + all.IndexOf(from));
    }

    /// <summary>The layer that changes of an image are for. A mark has no pixels, so it is then the nearest image under it, or above it when there is none.</summary>
    public ImageDoc OnPixels()
    {
        if (Layer.Pixels != null) return this;
        int at = Layers.FindLastIndex(Active, l => l.Pixels != null);
        if (at < 0) at = Layers.FindIndex(l => l.Pixels != null);
        return at >= 0 ? this with { Active = at } : throw new InvalidOperationException("There is no layer with an image. Choose Image > Join all layers first.");
    }

    public ImageDoc MergeDown()
    {
        if (Many)
        {
            // They become one layer in the place of the lowest.
            var all = Chosen;
            var one = this with { Layers = [.. all.Select(i => Layers[i])], Ticked = [] };
            while (one.Layers.Count > 1) one = (one with { Active = 1 }).MergeDown();
            return this with { Layers = Layers.SetItem(all[0], one.Layers[0]).RemoveAll(l => all.Skip(1).Any(i => ReferenceEquals(Layers[i], l))), Active = all[0], Ticked = [] };
        }
        if (Active == 0) throw new InvalidOperationException("There is no layer below this one.");
        var (top, low) = (Layer, Layers[Active - 1]);
        if (!top.Visible || !low.Visible) throw new InvalidOperationException("A hidden layer can't be merged. Show it first.");
        var b = Pixel.New(Width, Height);
        using (var canvas = new SKCanvas(b))
        {
            // The lower one keeps its mode, but its mask and opacity are drawn into it, or the upper one would fade too.
            (low with { Blend = SKBlendMode.SrcOver }).Draw(canvas);
            top.Draw(canvas);
        }
        return this with { Layers = Layers.RemoveAt(Active).SetItem(Active - 1, low with { Pixels = b, Mark = null, Mask = null, Opacity = 100, Effects = LayerEffects.None }), Active = Active - 1, Ticked = [] };
    }

    /// <summary>The chosen layers alone.</summary>
    public SKBitmap RenderChosen() => (this with { Layers = [.. Chosen.Select(i => Layers[i])], Active = 0, Ticked = [] }).Render();

    public ImageDoc Flatten() => Of(Render()) with { Selected = Selected, Guides = Guides };

    public void Draw(SKCanvas canvas)
    {
        foreach (var l in Layers) if (l.Visible) l.Draw(canvas);
    }

    /// <summary>All visible layers together.</summary>
    public SKBitmap Render()
    {
        var b = Pixel.New(Width, Height);
        using var canvas = new SKCanvas(b);
        Draw(canvas);
        return b;
    }

    public IEnumerable<SKBitmap> Bitmaps => Layers.SelectMany(l => new[] { l.Pixels, l.Mask }).Append(Selected?.Mask).OfType<SKBitmap>();
}

/// <summary>One thing that was done, and the image after it.</summary>
/// <param name="ofMark">What was drawn or changed, when it was a mark.</param>
public sealed class HistoryStep(ImageDoc doc, string what, MarkKind? ofMark = null)
{
    public ImageDoc Doc { get; internal set; } = doc;
    public string What { get; } = what;
    public MarkKind? OfMark { get; } = ofMark;
}

/// <summary>What was done, for Undo and Redo.</summary>
public sealed class ImageHistory
{
    /// <summary>How much memory the older versions can take together.</summary>
    public long Most { get; init; } = 1_000_000_000;
    readonly List<HistoryStep> _all = [];
    int _at;

    public ImageDoc Now => _all[_at].Doc;
    public string? Undoes => _at > 0 ? _all[_at].What : null;
    public string? Redoes => _at < _all.Count - 1 ? _all[_at + 1].What : null;

    public IReadOnlyList<HistoryStep> Steps => _all;
    /// <summary>The step that shows now. Those after it were taken back.</summary>
    public int At => _at;

    /// <param name="what">Where the image came from.</param>
    public ImageHistory(ImageDoc first, string what = "New image") => _all.Add(new(first, what));

    public void Add(ImageDoc doc, string what, MarkKind? ofMark = null)
    {
        _all.RemoveRange(_at + 1, _all.Count - _at - 1);
        _all.Add(new(doc, what, ofMark));
        _at++;
        // The one before the last always stays, so that a mistake can be taken back.
        while (_at > 1 && Size > Most)
        {
            _all.RemoveAt(0);
            _at--;
        }
    }

    /// <summary>Changes the newest version without a step of its own, for choosing a layer.</summary>
    public void Replace(ImageDoc doc) => _all[_at].Doc = doc;

    public bool Undo() => _at > 0 && --_at >= 0;
    public bool Redo() => _at < _all.Count - 1 && ++_at > 0;

    long Size => _all.SelectMany(a => a.Doc.Bitmaps).Distinct().Sum(b => (long)b.ByteCount);
}
