using DeviceMacro.Core;

namespace DeviceMacro.App.Videos;

/// <summary>A project that is open, with everything that was done to it.</summary>
public sealed class VideoTab
{
    const int Most = 200;
    readonly List<(VideoDoc Doc, string What)> _all;
    int _at;

    public VideoTab(VideoDoc doc, string title, string? file = null)
    {
        (_all, Title, File, SavedDoc) = ([(doc, "")], title, file, file != null || doc.IsEmpty ? doc : null);
    }

    public string Title { get; set; }
    public string? File { get; set; }
    /// <summary>The version that is in the file.</summary>
    public VideoDoc? SavedDoc { get; set; }
    public bool Saved => ReferenceEquals(SavedDoc, Now);
    /// <summary>The line and what was seen of the timeline when another one was chosen.</summary>
    public long Time { get; set; }
    public (long First, long Shown)? Look { get; set; }
    internal string Id { get; } = TimeClip.NewId();

    public VideoDoc Now => _all[_at].Doc;
    public string? Undoes => _at > 0 ? _all[_at].What : null;
    public string? Redoes => _at < _all.Count - 1 ? _all[_at + 1].What : null;
    public IEnumerable<string> Files => _all.SelectMany(d => d.Doc.All).Select(c => c.File).Where(f => f.Length > 0).Distinct();

    /// <param name="merge">A slider that moves is one edit.</param>
    public void Add(VideoDoc doc, string what, bool merge = false)
    {
        _all.RemoveRange(_at + 1, _all.Count - _at - 1);
        if (merge && _at > 0 && _all[_at].What == what && !Saved) _all[_at] = (doc, what);
        else _all.Add((doc, what));
        if (_all.Count > Most) _all.RemoveAt(0);
        _at = _all.Count - 1;
    }

    public bool Undo() => Move(-1);
    public bool Redo() => Move(1);
    bool Move(int by)
    {
        if (_at + by < 0 || _at + by >= _all.Count) return false;
        _at += by;
        return true;
    }
}

/// <summary>Keeps unsaved projects on the disk while they are edited, so that a power cut does not take them.</summary>
static class VideoRescue
{
    static string Folder => Path.Combine(Paths.Folder, "VideoMacro");
    static string Mine => $"{Environment.ProcessId}-";
    static string FileOf(VideoTab t) => Path.Combine(Folder, $"{Mine}{t.Id}{VideoProjects.Own}");

    public static void Keep(VideoTab t)
    {
        try
        {
            if (t.Saved)
            {
                Drop(t);
                return;
            }
            Directory.CreateDirectory(Folder);
            VideoProjects.Save(t.Now, FileOf(t));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Once($"VideoMacro could not keep a copy of an unsaved project: {e.Message}"); }
    }

    public static void Drop(VideoTab t) => Delete(FileOf(t));

    public static void Delete(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Once($"VideoMacro could not delete {file}: {e.Message}"); }
    }

    /// <summary>What a program that ended without asking has left.</summary>
    public static List<string> Left()
    {
        try
        {
            if (!Directory.Exists(Folder)) return [];
            return [.. Directory.GetFiles(Folder, "*" + VideoProjects.Own).Where(f => !Path.GetFileName(f).StartsWith(Mine, StringComparison.Ordinal)).OrderByDescending(File.GetLastWriteTimeUtc)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}

/// <summary>The projects that are open, each on a tab.</summary>
public sealed partial class VideoPart
{
    readonly List<VideoTab> _tabs = [];
    readonly PartTabs _tabRow = new() { OneRow = true };
    VideoTab? _tab;

    public int Tabs => _tabs.Count;
    public VideoDoc? Doc => _tab?.Now;
    public string? OpenFile => _tab?.File;
    public bool AllSaved => _tabs.All(t => t.Saved);
    public bool HasFile(string file) => _tabs.Any(t => file.Equals(t.File, StringComparison.OrdinalIgnoreCase));

    void ShowTabs() => _tabRow.Show([.. _tabs.Select(t => new PartTab(t, t.Title, t.File ?? "Not in a file yet", null, !t.Saved))], _tab);

    public void AddTab(VideoDoc doc, string title, string? file = null) => Insert(_tab == null ? _tabs.Count : _tabs.IndexOf(_tab) + 1, new(doc, title, file));
    /// <summary>Takes a project that was open in another window.</summary>
    internal void TakeTab(VideoTab tab) => Insert(_tabs.Count, tab);

    void Insert(int at, VideoTab tab)
    {
        if (tab.File != null) _model.Remember(RecentKind.Video, tab.File);
        _tabs.Insert(at, tab);
        tab.Look = null;
        SwitchTo(tab);
    }

    void SwitchTo(VideoTab? tab)
    {
        Stop();
        if (_tab != null && _tab != tab) (_tab.Time, _tab.Look) = (_line.Time, (_line.First, _line.Shown));
        _tab = tab;
        Tell("");
        _line.Show(Doc ?? new(), []);
        _line.Time = tab?.Time ?? 0;
        if (tab?.Look is var (first, shown)) _line.Look(first, shown);
        else _line.ShowAll();
        ShowAll();
    }

    void ShowTab(VideoTab tab)
    {
        if (_busy || tab == _tab) return;
        SwitchTo(tab);
        _view.Focus();
    }

    public void ShowFile(string file)
    {
        if (_tabs.FirstOrDefault(t => file.Equals(t.File, StringComparison.OrdinalIgnoreCase)) is { } tab) ShowTab(tab);
    }

    void MoveTab(object tab, object? before)
    {
        var t = (VideoTab)tab;
        _tabs.Remove(t);
        _tabs.Insert(before is VideoTab b ? _tabs.IndexOf(b) : _tabs.Count, t);
        ShowTabs();
    }

    void MoveOut(VideoTab tab)
    {
        if (_busy) return;
        Remove(tab);
        MovedOut?.Invoke(tab);
    }

    void Close()
    {
        if (_tab != null) CloseTab(_tab);
    }

    void CloseTab(VideoTab tab)
    {
        if (_busy) return;
        if (!tab.Saved) ShowTab(tab);
        void Gone()
        {
            Remove(tab);
            VideoRescue.Drop(tab);
        }
        if (tab.Saved) Gone();
        else IfSaved(Gone);
    }

    void Remove(VideoTab tab)
    {
        int at = _tabs.IndexOf(tab);
        if (at < 0) return;
        _tabs.RemoveAt(at);
        if (tab == _tab) SwitchTo(_tabs.Count == 0 ? null : _tabs[Math.Min(at, _tabs.Count - 1)]);
        else ShowTabs();
        _shelf.Keep(_tabs.SelectMany(t => t.Files));
        // The files of a closed project can be moved and deleted again.
        _player?.Frames.Clear();
    }

    /// <summary>Asks about each project that is not saved, one after another, and then goes on.</summary>
    public void IfAllSaved(Action then, int next = 0)
    {
        if (_busy)
        {
            Tell(_job != null ? "A video is being made. Wait until it is ready, or press Cancel first." : "Wait a moment until this is ready.", true);
            return;
        }
        int at = _tabs.FindIndex(Math.Min(next, _tabs.Count), t => !t.Saved);
        if (at < 0)
        {
            // The person has answered about all of them. If something else keeps the program open, the copies come back.
            foreach (var t in _tabs) VideoRescue.Drop(t);
            Kept();
            then();
            return;
        }
        if (_tabs[at] != _tab) SwitchTo(_tabs[at]);
        IfSaved(() => IfAllSaved(then, at + 1));
    }
}
