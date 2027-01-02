using DeviceMacro.Core;

namespace DeviceMacro.App.Videos;

/// <summary>Sounds and images of a video that are edited in the other parts. Saving there updates the video.</summary>
public sealed partial class VideoPart
{
    /// <param name="From">The place in the original file where the copy begins.</param>
    /// <param name="Length">How long the piece was then.</param>
    sealed record Link(VideoTab Tab, string Clip, string File, long From, long Length);
    readonly List<Link> _links = [];

    /// <summary>A file should be opened in ClipMacro or ImageMacro.</summary>
    internal event Action<RecentItem>? FileAsked;

    /// <summary>Where the edited copies go: beside the project, or to the person's videos. The original files never change.</summary>
    string MediaFolder => _tab?.File is { } file ? Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file) + " files")
        : Path.Combine(Paths.Videos, "VideoMacro files");

    static string FreeFile(string folder, string name, string ending)
    {
        Directory.CreateDirectory(folder);
        name = Screenshots.Clean(Path.GetFileNameWithoutExtension(name)) is { Length: > 0 } clean ? clean : "Piece";
        string file = Path.Combine(folder, name + ending);
        for (int i = 2; File.Exists(file); i++) file = Path.Combine(folder, $"{name} ({i}){ending}");
        return file;
    }

    /// <summary>Made here before, so it can be opened again without a new copy.</summary>
    static bool IsCopy(string file) => Path.GetFileName(Path.GetDirectoryName(file)) is { } folder && (folder == "VideoMacro files" || folder.EndsWith(" files", StringComparison.Ordinal)) && Path.GetFileNameWithoutExtension(file).Contains(" edited", StringComparison.Ordinal);

    async Task EditSound()
    {
        if (ChosenOne is not { } c || _tab is not { } tab) return;
        Stop();
        string? made = null;
        await Work("Taking the sound", async () =>
        {
            string file = c.File;
            long from = 0;
            if (!(c.Kind == ClipKind.Sound && IsCopy(file)))
            {
                file = FreeFile(MediaFolder, Path.GetFileNameWithoutExtension(c.Name) + " edited", ".wav");
                from = c.From;
                await Task.Run(() => VideoExport.TakeSound(c, file, _shelf));
            }
            Remember(new(tab, c.Id, file, from, c.Length));
            made = file;
        });
        if (made == null) return;
        FileAsked?.Invoke(new(RecentKind.Sound, made, DateTime.UtcNow));
        Tell("Edit the sound in ClipMacro. When you press Save there, it comes to this video.");
    }

    async Task EditImage()
    {
        if (ChosenOne is not { Kind: ClipKind.Image } c || _tab is not { } tab) return;
        Stop();
        string? made = null;
        await Work("Opening the image", async () =>
        {
            string file = c.File;
            if (!IsCopy(file))
            {
                file = FreeFile(MediaFolder, Path.GetFileNameWithoutExtension(c.Name) + " edited", ".png");
                await Task.Run(() =>
                {
                    using var b = Images.ImageFiles.Read(c.File);
                    File.WriteAllBytes(file, Images.ImageFiles.Encode(b, ".png"));
                });
            }
            Remember(new(tab, c.Id, file, 0, 0));
            made = file;
        });
        if (made == null) return;
        FileAsked?.Invoke(new(RecentKind.Image, made, DateTime.UtcNow));
        Tell("Edit the image in ImageMacro. When you press Save there, it comes to this video.");
    }

    void Remember(Link link)
    {
        _links.RemoveAll(l => l.Tab == link.Tab && l.Clip == link.Clip);
        _links.Add(link);
    }

    /// <summary>A part that saves does not wait for this.</summary>
    void OnSaved(string file)
    {
        // Also those that were saved earlier, such as in another project or after Undo.
        if (_links.Any(l => Same(l.File, file)) || _tabs.Any(t => t.Files.Any(f => Same(f, file)))) _ = Update(file);
    }

    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    async Task Update(string file)
    {
        TimeClip now;
        try { now = await Task.Run(() => VideoExport.Look(file)); }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Tell(e.Message, true);
            return;
        }
        // What was read from the file before is not what is in it now.
        _shelf.Forget(file);
        _thumbs.Forget(file);
        _player?.Frames.Forget(file);
        foreach (var tab in _tabs.ToList())
        {
            var d = tab.Now;
            foreach (var l in _links.Where(l => l.Tab == tab && Same(l.File, file)))
                if (d.PlaceOf(l.Clip) is { } p) d = Take(d, p, now, l);
            // The pieces that use the file already.
            var ids = d.All.Where(c => Same(c.File, file)).Select(c => c.Id).ToList();
            d = d.Change(ids, c => c.Kind == ClipKind.Image ? c with { FileWidth = now.FileWidth, FileHeight = now.FileHeight }
                : c with { FileLength = now.FileLength, From = Math.Min(c.From, Math.Max(0, now.FileLength - VideoDoc.Shortest)) } is var x ? x with { Length = c.From == 0 && c.Length == c.FileLength ? now.FileLength : Math.Min(x.Length, now.FileLength - x.From) } : c);
            if (tab == _tab)
            {
                if (ids.Count == 0) continue;
                if (d.Main.SequenceEqual(tab.Now.Main) && d.Layers.SequenceEqual(tab.Now.Layers) && d.Sounds.SequenceEqual(tab.Now.Sounds)) ShowAll();
                else Push(d, now.Kind == ClipKind.Image ? "Image from ImageMacro" : "Sound from ClipMacro");
                _line.InvalidateVisual();
                Tell(now.Kind == ClipKind.Image ? "The image in the video is what was saved in ImageMacro." : "The sound in the video is what was saved in ClipMacro.");
            }
            else if (ids.Count > 0) tab.Add(d, "Update a file");
        }
        ShowTabs();
    }

    /// <summary>Puts the edited copy in the place of the original.</summary>
    static VideoDoc Take(VideoDoc d, Placed p, TimeClip now, Link l)
    {
        var c = p.Clip;
        if (Same(c.File, l.File)) return d;
        if (now.Kind == ClipKind.Image) return c.Kind != ClipKind.Image ? d : d.With(c with { File = l.File, Name = now.Name, FileWidth = now.FileWidth, FileHeight = now.FileHeight });
        // It may have been cut after it was opened in ClipMacro.
        long from = Math.Clamp(c.From - l.From, 0, Math.Max(0, now.FileLength - VideoDoc.Shortest)), length = c.From == l.From && c.Length == l.Length ? now.FileLength : Math.Min(c.Length, now.FileLength - from);
        if (c.Kind == ClipKind.Sound)
        {
            var made = c with { File = l.File, Name = now.Name, FileLength = now.FileLength, From = from, Length = length };
            return d.With(made with { Row = VideoEdit.FreeRow(d.Sounds, made, c.Row) });
        }
        // The sound came already, and its piece was deleted or is there. Only once.
        if (c.Muted || d.Sounds.Any(s => Same(s.File, l.File))) return d;
        return d.With(c with { Muted = true }).AddSound(new() { Kind = ClipKind.Sound, Name = now.Name, File = l.File, FileLength = now.FileLength, HasSound = true, From = from, Length = length, Speed = c.Speed, Start = p.Start, Volume = c.Volume, FadeIn = c.FadeIn, FadeOut = c.FadeOut });
    }
}
