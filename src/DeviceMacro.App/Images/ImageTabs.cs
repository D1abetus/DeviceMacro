using Avalonia.Input;
using Avalonia.Media.Imaging;
using DeviceMacro.Core;
using SkiaSharp;

namespace DeviceMacro.App.Images;

/// <summary>An image that is open, with everything that was done to it.</summary>
sealed class ImageTab(ImageHistory history, string title)
{
    public ImageHistory History { get; } = history;
    public string Id { get; } = Guid.NewGuid().ToString("N");
    /// <summary>The layers that there is a copy of for a crash.</summary>
    public object? Kept { get; set; }
    /// <summary>The version that is in the file.</summary>
    public ImageDoc? SavedDoc { get; set; }
    public string? File { get; set; }
    public string Title { get; set; } = title;
    /// <summary>What comes behind see-through parts in a file that can't have them. Null chooses it from the image.</summary>
    public SKColor? Back { get; set; }
    public bool BackChosen { get; set; }
    /// <summary>What was seen of it when another one was chosen.</summary>
    public (double Zoom, Avalonia.Point At, bool Fit, bool Free)? Look { get; set; }
    public (object Of, Bitmap Picture)? Small { get; set; }
    /// <summary>Choosing a layer or a part is not an edit.</summary>
    public bool Saved => SavedDoc is { } s && ReferenceEquals(s.Layers, History.Now.Layers);
}

/// <summary>The images that are open, each on a tab.</summary>
public sealed partial class ImagePart
{
    readonly List<ImageTab> _tabs = [];
    readonly PartTabs _tabRow = new() { OneRow = true };
    ImageTab? _tab;

    ImageHistory? _history => _tab?.History;
    ImageDoc? _saved => _tab?.SavedDoc;
    string? _file => _tab?.File;
    string _title => _tab?.Title ?? "";

    public int Tabs => _tabs.Count;
    /// <summary>Nothing that is open in any of the tabs would be lost.</summary>
    public bool AllSaved
    {
        get
        {
            FinishText();
            return !LosesCode && _tabs.All(t => t.Saved);
        }
    }

    public bool HasFile(string file) => _tabs.Any(t => file.Equals(t.File, StringComparison.OrdinalIgnoreCase));

    void ShowTabs() => _tabRow.Show([.. _tabs.Select(t => new PartTab(t, t.Title, t.File ?? "Not in a file yet", SmallOf(t), !t.Saved))], _tab);

    static Bitmap SmallOf(ImageTab t)
    {
        var d = t.History.Now;
        if (t.Small is { } s && ReferenceEquals(s.Of, d.Layers)) return s.Picture;
        float scale = Math.Min(1, Math.Min(128f / d.Width, 72f / d.Height));
        var b = Pixel.New(Math.Max(1, (int)(d.Width * scale)), Math.Max(1, (int)(d.Height * scale)));
        using (var canvas = new SKCanvas(b))
        {
            canvas.Clear(new SKColor(0xB8, 0xBE, 0xC6));
            canvas.Scale(scale);
            d.Draw(canvas);
        }
        var made = ToBitmap(b);
        t.Small = (d.Layers, made);
        return made;
    }

    static ImageTab NewTab(ImageDoc doc, string name, string? file) => new(new(doc, file != null ? "Open the image" : "New image"), name) { SavedDoc = file != null ? doc : null, File = file };

    /// <summary>Opens an image in the place of the one that is chosen.</summary>
    /// <param name="file">What is from a file is saved. A screenshot or something pasted is not.</param>
    public void SetImage(ImageDoc doc, string name, string? file = null)
    {
        FinishText();
        int at = _tab == null ? _tabs.Count : _tabs.IndexOf(_tab);
        if (_tab != null)
        {
            DropCopy(_tab);
            _tabs.RemoveAt(at);
        }
        Insert(at, NewTab(doc, name, file));
    }

    /// <summary>Opens an image on a tab of its own.</summary>
    public void AddTab(ImageDoc doc, string name, string? file = null) => Insert(_tab == null ? _tabs.Count : _tabs.IndexOf(_tab) + 1, NewTab(doc, name, file));

    /// <summary>Takes an image that was open in another window.</summary>
    internal void TakeTab(ImageTab tab) => Insert(_tabs.Count, tab);

    void Insert(int at, ImageTab tab)
    {
        if (tab.File != null) _model.Remember(RecentKind.Image, tab.File);
        _tabs.Insert(at, tab);
        tab.Look = null;
        SwitchTo(tab);
    }

    void SwitchTo(ImageTab? tab)
    {
        FinishText();
        EndHidePreview();
        if (_tab != null && _tab != tab) _tab.Look = _view.Look;
        _tab = tab;
        _view.OnMask = false;
        Tell("");
        ShowAll();
        if (tab?.Look is { } look) _view.Look = look;
        else _view.Fit();
    }

    void ShowTab(ImageTab tab)
    {
        if (_busy || _inPanel || _view.Busy || tab == _tab) return;
        SwitchTo(tab);
        _view.Focus();
    }

    /// <summary>Shows a file that is open in one of the tabs.</summary>
    public void ShowFile(string file)
    {
        if (_tabs.FirstOrDefault(t => file.Equals(t.File, StringComparison.OrdinalIgnoreCase)) is { } tab) ShowTab(tab);
    }

    void MoveTab(object tab, object? before)
    {
        var t = (ImageTab)tab;
        _tabs.Remove(t);
        _tabs.Insert(before is ImageTab b ? _tabs.IndexOf(b) : _tabs.Count, t);
        ShowTabs();
    }

    void MoveOut(ImageTab tab)
    {
        if (_busy || _inPanel || _view.Busy) return;
        Remove(tab);
        MovedOut?.Invoke(tab);
    }

    void Close()
    {
        if (_tab != null) CloseTab(_tab);
    }

    void CloseTab(ImageTab tab)
    {
        if (_busy || _inPanel || _view.Busy) return;
        // The question is about the image that is seen.
        if (!tab.Saved) ShowTab(tab);
        if (tab.Saved) Remove(tab);
        else IfSaved(() => Remove(tab));
    }

    void Remove(ImageTab tab)
    {
        int at = _tabs.IndexOf(tab);
        if (at < 0) return;
        DropCopy(tab);
        _tabs.RemoveAt(at);
        if (tab == _tab) SwitchTo(_tabs.Count == 0 ? null : _tabs[Math.Min(at, _tabs.Count - 1)]);
        else ShowTabs();
    }

    /// <summary>Asks about each image that is not saved, one after another, and then goes on.</summary>
    public void IfAllSaved(Action then, int next = 0)
    {
        FinishText();
        if (_codes != null)
        {
            LeaveCodes(() => IfAllSaved(then, next));
            return;
        }
        int at = _tabs.FindIndex(Math.Min(next, _tabs.Count), t => !t.Saved);
        if (at < 0)
        {
            DropCopies();
            then();
            return;
        }
        if (_tabs[at] != _tab) SwitchTo(_tabs[at]);
        IfSaved(() => IfAllSaved(then, at + 1));
    }

    // --- after a crash -----------------------------------------------------------------

    static readonly Rescue Copies = new("ImageMacro", ImageFiles.Own);
    readonly Avalonia.Controls.Border _left = Rescue.NewBar();
    readonly Avalonia.Threading.DispatcherTimer _keep = new() { Interval = TimeSpan.FromSeconds(3) };

    /// <summary>Keeps copies of the images that are not saved. One that has not changed since the last time is not written again.</summary>
    internal Task KeepCopies() => Task.WhenAll(_tabs.Select(KeepCopy));

    static Task<bool> KeepCopy(ImageTab t)
    {
        if (t.Saved)
        {
            DropCopy(t);
            return Task.FromResult(true);
        }
        var doc = t.History.Now;
        if (ReferenceEquals(t.Kept, doc.Layers)) return Task.FromResult(true);
        t.Kept = doc.Layers;
        return Copies.Keep(t.Id, t.Title, t.File, file => ImageFiles.Save(doc, file));
    }

    static void DropCopy(ImageTab t)
    {
        if (t.Kept == null) return;
        t.Kept = null;
        Copies.Drop(t.Id);
    }

    /// <summary>The person has answered what is done with them. If the program stays open after all, they are kept again.</summary>
    void DropCopies()
    {
        foreach (var t in _tabs) DropCopy(t);
        _keep.Stop();
        _keep.Start();
    }

    void ShowLeft() => Copies.Show(_left, "image", async left =>
    {
        if (!Free) return false;
        ImageTab? made = null;
        await Work("Opening", async () =>
        {
            var doc = await Task.Run(() => ImageFiles.Open(left.Copy));
            TakeTab(made = new(new(doc, "Recovered"), left.Title) { File = left.File });
        });
        // The old copy goes only when there is a new one.
        return made != null && await KeepCopy(made);
    });

    // --- more images -------------------------------------------------------------------

    void AddLayer(ImageDoc doc, string name, bool whole = false) => Do("Add a layer", d => _view.Place(d, Flat(doc), name, whole));

    static SKBitmap Flat(ImageDoc doc) => doc.Layers.Count == 1 && doc.Layer is { Pixels: { } b, Mask: null, Visible: true, Opacity: 100 } ? b : doc.Render();

    /// <summary>Opens files that were dropped or pasted. When something is open already, it asks where they go.</summary>
    public async Task Add(IReadOnlyList<string> files, string title = "Add an image")
    {
        if (_busy || _inPanel) return;
        List<(ImageDoc Doc, string Name, string? File)> all = [];
        foreach (string file in files)
            await Work("Opening", async () => all.Add((await Task.Run(() => ImageFiles.Open(file)), Path.GetFileName(file), file)));
        if (all.Count > 0) await AskAdd(title, all);
    }

    /// <summary>Answers the question about new images by itself. Used by tests.</summary>
    internal Func<AddImageWindow, Task<bool>>? AskWhere { get; set; }

    async Task AskAdd(string title, IReadOnlyList<(ImageDoc Doc, string Name, string? File)> all)
    {
        var (how, window) = (_model.Config.ImageAdd, false);
        if (Image == null) how = ImageAdd.Tab;
        else if (how == ImageAdd.Ask)
        {
            var (first, name, _) = all[0];
            var ask = new AddImageWindow(title, SmallOf(NewTab(first, name, null)), all.Count > 1 ? $"{all.Count} images" : $"{name}\n{first.Width} x {first.Height} pixels", all.All(a => a.Doc.Width <= Image.Width && a.Doc.Height <= Image.Height));
            if (!await (AskWhere?.Invoke(ask) ?? ask.Open(this)) || ask.Choice == ImageAdd.Ask) return;
            (how, window) = (ask.Choice, ask.OwnWindow);
            if (ask.Always && !window)
            {
                _model.Config.ImageAdd = how;
                _model.Touch();
            }
        }
        foreach (var (doc, name, file) in all)
        {
            if (how == ImageAdd.Tab)
            {
                if (window) NewWindow?.Invoke((doc, name, file));
                else if (file != null && HasFile(file)) ShowFile(file);
                else AddTab(doc, name, file);
            }
            else if (how == ImageAdd.Keep) AddLayer(doc, Path.GetFileNameWithoutExtension(name), true);
            else
                Do("Add a layer", d =>
                {
                    var box = new SKRectI(0, 0, Math.Max(d.Width, doc.Width), Math.Max(d.Height, doc.Height));
                    return _view.Place((box.Width, box.Height) == (d.Width, d.Height) ? d : ImageEdit.Canvas(d, box), Flat(doc), Path.GetFileNameWithoutExtension(name));
                });
        }
        if (how != ImageAdd.Tab) Use(ImageTool.Move);
    }

    /// <summary>Opens the window for a new image in its place. Used by tests.</summary>
    internal Func<NewFileWindow, Task<bool>>? AskSize { get; set; }

    bool _asksNew;
    async void AskNew()
    {
        if (_asksNew || _busy || _inPanel || _view.Busy) return;
        _asksNew = true;
        var copied = await CopiedSize();
        _asksNew = false;
        if (_busy || _inPanel || _view.Busy) return;
        var ask = new NewFileWindow(_model, copied);
        if (!await (AskSize?.Invoke(ask) ?? ask.Open(this))) return;
        try
        {
            var doc = ImageDoc.Empty(ask.Size.Width, ask.Size.Height, ask.Back switch { "white" => SKColors.White, "black" => SKColors.Black, "color" => _view.Settings.Color, _ => SKColors.Transparent });
            if (ask.OwnWindow) NewWindow?.Invoke((doc, "New image", null));
            else AddTab(doc, "New image");
        }
        catch (InvalidOperationException e) { Tell(e.Message, true); }
    }
}
