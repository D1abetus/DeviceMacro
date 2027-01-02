using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Keeps copies of work that is not saved yet, so that it is there again after a crash or a power cut.</summary>
/// <param name="part">The part of the app, which is also the name of its folder.</param>
/// <param name="ending">The ending of its files.</param>
sealed class Rescue(string part, string ending)
{
    /// <summary>A copy that another run of the program has left.</summary>
    /// <param name="File">The file that it was opened from or saved to, if any.</param>
    public sealed record Left(string Copy, string Title, string? File);

    string Folder => Path.Combine(Paths.Folder, part);
    /// <summary>Windows gives the number of a program again to another one later, so the time of the start is there too.</summary>
    static readonly string Mine = $"{Environment.ProcessId}-{DateTime.UtcNow.Ticks:x}-";
    readonly Lock _lock = new();
    /// <summary>Which copy of each is wanted. One that was asked for before it is not.</summary>
    readonly Dictionary<string, int> _wanted = [];

    string FileOf(string id) => Path.Combine(Folder, $"{Mine}{id}{ending}");
    static string NoteOf(string copy) => copy + ".json";

    /// <summary>Writes a copy beside the window's thread. False when it could not be written. One that is not wanted any more counts as written.</summary>
    /// <param name="write">Makes the file. What it takes must not change any more.</param>
    public Task<bool> Keep(string id, string title, string? file, Action<string> write)
    {
        int mine;
        lock (_lock) mine = _wanted[id] = _wanted.GetValueOrDefault(id) + 1;
        return Task.Run(() =>
        {
            string copy = FileOf(id), half = Path.Combine(Folder, $"{Mine}{id}.{mine}.half{ending}");
            try
            {
                lock (_lock) if (_wanted[id] != mine) return true;
                Directory.CreateDirectory(Folder);
                write(half);
                lock (_lock)
                {
                    // It was saved, closed or changed meanwhile.
                    if (_wanted[id] != mine) return true;
                    File.Move(half, copy, true);
                    File.WriteAllText(NoteOf(copy), new JsonObject { ["title"] = title, ["file"] = file }.ToJsonString(), new UTF8Encoding(false));
                }
                return true;
            }
            catch (Exception e)
            {
                Log.Once($"{part} could not keep a copy of unsaved work: {e.Message}");
                return false;
            }
            finally { Delete(half); }
        });
    }

    /// <summary>The copy is not needed any more.</summary>
    public void Drop(string id)
    {
        lock (_lock)
        {
            _wanted[id] = _wanted.GetValueOrDefault(id) + 1;
            Remove(FileOf(id));
        }
    }

    public void Remove(string copy)
    {
        Delete(copy);
        Delete(NoteOf(copy));
    }

    void Delete(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Once($"{part} could not delete {file}: {e.Message}"); }
    }

    /// <summary>What a run that ended without asking has left, the newest first.</summary>
    public List<Left> All()
    {
        var all = new List<Left>();
        try
        {
            if (!Directory.Exists(Folder)) return all;
            foreach (string copy in Directory.GetFiles(Folder, "*" + ending).Where(f => !Path.GetFileName(f).StartsWith(Mine, StringComparison.Ordinal)).OrderByDescending(File.GetLastWriteTimeUtc))
            {
                // It was being written when the power went.
                if (Path.GetFileName(copy).Contains(".half")) Delete(copy);
                else all.Add(Note(copy));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Once($"{part} could not look for unsaved work: {e.Message}"); }
        return all;
    }

    static Left Note(string copy)
    {
        try
        {
            var note = JsonNode.Parse(File.ReadAllText(NoteOf(copy)));
            return new(copy, (string?)note?["title"] is { Length: > 0 } title ? title : "Recovered", (string?)note?["file"]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { return new(copy, "Recovered", null); }
    }

    /// <summary>Shows a bar about what was left, or hides it when there is nothing.</summary>
    /// <param name="what">What one of them is called, such as "sound".</param>
    /// <param name="open">Opens one. Its copy goes only when that worked.</param>
    public void Show(Border bar, string what, Func<Left, Task<bool>> open)
    {
        var all = All();
        bar.IsVisible = all.Count > 0;
        if (all.Count == 0) return;
        string names = string.Join(", ", all.Take(3).Select(l => $"\"{l.Title}\"")) + (all.Count > 3 ? $" and {all.Count - 3} more" : "");
        var buttons = Ui.Row();
        buttons.Children.AddRange([Ui.Button("Open", () => _ = Open(), "Opens them again. They are still not saved."), Ui.Button("Delete", () =>
        {
            foreach (var l in all) Remove(l.Copy);
            bar.IsVisible = false;
        })]);
        async Task Open()
        {
            buttons.IsEnabled = false;
            // Another window may have opened it already.
            foreach (var l in all.Where(l => File.Exists(l.Copy)))
                if (await open(l)) Remove(l.Copy);
            Show(bar, what, open);
            buttons.IsEnabled = true;
        }
        var text = new TextBlock { Text = $"{part} closed before {(all.Count == 1 ? $"{(what[0] is 'i' ? "an" : "a")} {what} was" : $"{all.Count} {what}s were")} saved: {names}", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, Margin = new(0, 0, 12, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        bar.Child = new DockPanel { Children = { buttons, text } };
    }

    public static Border NewBar() => new() { IsVisible = false, Background = Ui.Notice, CornerRadius = new(6), Padding = new(12, 8), Margin = new(0, 0, 0, 10) };
}
