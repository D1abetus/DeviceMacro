namespace DeviceMacro.Core;

/// <summary>What a "Wait for a file" step waits for.</summary>
public enum FileEvent { Changes, Appears, Gone }

/// <summary>Remembers how the screen, the clipboard or a file is, and tells when it is no longer so. For the steps that wait for a change.</summary>
public sealed class ChangeWatch
{
    readonly IDesktop _desk;
    readonly MacroStep _step;
    Area _area;
    Picture? _picture;
    uint _copies, _lastCopies;
    string? _file;

    /// <param name="step">With the values of its variables in it.</param>
    public ChangeWatch(IDesktop desk, MacroStep step)
    {
        (_desk, _step) = (desk, step);
        if (step.Kind == StepKind.WaitFile && MacroRunner.FilePath(step.Target).Length == 0) throw new InvalidOperationException("No file to wait for is chosen.");
        Begin();
    }

    public static bool Is(MacroStep s) => s.Kind is StepKind.WaitScreen or StepKind.WaitClipboard or StepKind.WaitFile;

    /// <summary>
    /// A program can answer these so fast that it has done so before the next step begins. When that one waits for a change, it counts from before these.
    /// </summary>
    public static bool CanCause(MacroStep s) => s.Kind is StepKind.KeyPress or StepKind.KeyDown or StepKind.KeyUp or StepKind.Shortcut or StepKind.Office or StepKind.PasteClipboard or StepKind.Text or StepKind.TypeDate
        or StepKind.Click or StepKind.MouseDown or StepKind.MouseUp or StepKind.Launch or StepKind.Url or StepKind.PowerShell;

    void Begin()
    {
        if (_step.Kind == StepKind.WaitScreen) LookFirst();
        else if (_step.Kind == StepKind.WaitClipboard) _copies = _lastCopies = _desk.ClipboardChanges();
        else _file = State();
    }

    /// <summary>After a pause, when the person has had the computer. What they did on the screen and copied is not what the macro waits for, but a file counts all the same.</summary>
    public void AfterPause()
    {
        if (_step.Kind != StepKind.WaitFile) Begin();
    }

    public bool Happened()
    {
        switch (_step.Kind)
        {
            case StepKind.WaitScreen:
                // A window of this app that closes at the very moment of looking would be taken for a change, so it is looked at twice.
                if (_picture != null) return Differs(_picture) && Differs(_picture);
                LookFirst();
                return false;
            case StepKind.WaitClipboard:
                // A program can put the same thing there in many forms, one after another.
                uint now = _desk.ClipboardChanges();
                bool still = now == _lastCopies;
                _lastCopies = now;
                return still && now != _copies;
            default: return FileIsReady();
        }
    }

    /// <summary>When there is nothing to look at yet, such as no window in front, the first picture is taken later.</summary>
    void LookFirst()
    {
        _area = _desk.AreaOf(_step);
        _picture = _area.IsEmpty ? null : _desk.LookWithoutOurs(_area);
    }

    bool Differs(Picture before)
    {
        // The screens can have changed meanwhile.
        if (_area.Within(_desk.Screens()) != _area)
        {
            LookFirst();
            return false;
        }
        return before.Changed(_desk.LookWithoutOurs(_area), _step.Tolerance ?? 0) is > 0 and var changed && changed * 100.0 >= (double)(_step.Count ?? 0) * _area.Width * _area.Height;
    }

    string Path => MacroRunner.FilePath(_step.Target);

    bool FileIsReady()
    {
        string? now = State();
        bool so = (_step.Event ?? FileEvent.Changes) switch { FileEvent.Appears => now != null, FileEvent.Gone => now == null, _ => now != _file };
        return so && !(_step.Finish == true && now != null && IsWritten(Path));
    }

    string? State()
    {
        try { return StateOf(Path); }
        // Something went away while it was looked at. The next look tells.
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return _file; }
    }

    /// <summary>Changes whenever the file, or something that is right in the folder, does. Null when it does not exist.</summary>
    internal static string? StateOf(string path)
    {
        static string Of(FileSystemInfo i) => $"{i.LastWriteTimeUtc.Ticks} {(i as FileInfo)?.Length}";
        if (new FileInfo(path) is { Exists: true } file) return Of(file);
        if (new DirectoryInfo(path) is not { Exists: true } folder) return null;
        return string.Join('\n', folder.EnumerateFileSystemInfos().Select(i => $"{i.Name} {Of(i)}").Order(StringComparer.Ordinal));
    }

    /// <summary>Whether a program has the file open for writing.</summary>
    internal static bool IsWritten(string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return false;
        }
        catch (UnauthorizedAccessException) { return false; } // Nobody can tell.
        catch (IOException) { return true; }
    }
}
