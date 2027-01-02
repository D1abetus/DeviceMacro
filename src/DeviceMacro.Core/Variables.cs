using System.Text;
using System.Text.RegularExpressions;

namespace DeviceMacro.Core;

/// <summary>
/// The variables of macros: texts that have a name. All macros share them, and they are gone when the app closes, unless a step has asked to keep them.
/// Capitals do not count in the names. In the texts of a step, {name} is the value of a variable.
/// </summary>
public sealed partial class MacroVariables
{
    /// <summary>A macro that adds to a text in every round must not take all of the memory.</summary>
    public const int MostLetters = 5_000_000;

    readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> _places = [];
    readonly Lock _lock = new();

    /// <summary>The value, or null when there is no such variable.</summary>
    public string? Get(string? name)
    {
        lock (_lock) return _values.GetValueOrDefault(Clean(name));
    }

    /// <summary>All that have a value now. A copy, which does not change.</summary>
    public IReadOnlyDictionary<string, string> All()
    {
        lock (_lock) return new Dictionary<string, string>(_values, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Gives the variable a value, and makes it first when there is none.</summary>
    public void Set(string? name, string value)
    {
        string clean = Clean(name);
        if (clean.Length == 0) throw new InvalidOperationException("No variable is chosen.");
        if (value.Length > MostLetters) throw new InvalidOperationException($"The text is too long for the variable \"{clean}\".");
        bool kept;
        lock (_lock)
        {
            kept = _remembered.Contains(clean) && _values.GetValueOrDefault(clean) != value;
            _values[clean] = value;
        }
        if (kept) RememberedChanged?.Invoke();
    }

    readonly HashSet<string> _remembered = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>A variable that is kept after the app closes, or the list of them, has changed. Called on any thread.</summary>
    public event Action? RememberedChanged;

    /// <summary>Keeps a variable also after the app closes, or not any more.</summary>
    public void Remember(string? name, bool on = true)
    {
        string clean = Clean(name);
        lock (_lock) if (clean.Length == 0 || !(on ? _remembered.Add(clean) : _remembered.Remove(clean))) return;
        RememberedChanged?.Invoke();
    }

    /// <summary>The variables that are kept, with their values.</summary>
    public Dictionary<string, string> Remembered()
    {
        lock (_lock) return _remembered.Where(_values.ContainsKey).Order(StringComparer.OrdinalIgnoreCase).ToDictionary(n => n, n => _values[n]);
    }

    /// <summary>Brings back what <see cref="Remembered"/> gave the last time.</summary>
    public void Recall(IReadOnlyDictionary<string, string> kept)
    {
        lock (_lock)
            foreach (var (name, value) in kept)
                if (Clean(name) is { Length: > 0 } clean && value?.Length <= MostLetters)
                {
                    _remembered.Add(clean);
                    _values.TryAdd(clean, value);
                }
    }

    /// <summary>What a key is called, in a variable that gets what was pressed and in one that tells what to press.</summary>
    public Func<string, string> KeyName { get; set; } = InputKeys.Label;
    /// <summary>The id of the macro with this name or id, or null.</summary>
    internal Func<string, string?> MacroNamed { get; set; } = _ => null;
    /// <summary>Reads an image to look for from a file.</summary>
    public Func<string, Picture>? ReadImage { get; set; }

    (string Path, DateTime Written, long Length, string Image)? _image;

    /// <summary>The image in a file, as <see cref="MacroStep.Image"/> has it. The last one is kept, for a step that is played over and over.</summary>
    internal string ImageOf(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) throw new InvalidOperationException($"The image file {path} was not found.");
        var (written, length) = (file.LastWriteTimeUtc, file.Length);
        lock (_lock) if (_image is var (p, w, l, kept) && (p, w, l) == (path, written, length)) return kept;
        string image = (ReadImage ?? throw new InvalidOperationException("Image files can't be read here."))(path).ToText();
        lock (_lock) _image = (path, written, length, image);
        return image;
    }

    /// <summary>A name as it is kept: without the braces that mark it in a text.</summary>
    public static string Clean(string? name) => string.Concat((name ?? "").Where(c => c is not ('{' or '}') && !char.IsControl(c))).Trim();

    /// <summary>The text with values in the place of {names}. What is not a variable stays as it is.</summary>
    public string Fill(string text) => !text.Contains('{') ? text : Marks().Replace(text, m => Get(m.Groups[1].Value) ?? m.Value);

    /// <summary>Whether there is nothing but one {name} in the text.</summary>
    public static bool IsOneVariable(string? text) => text?.Trim() is { } t && Marks().Match(t) is { Success: true, Index: 0 } m && m.Length == t.Length;

    /// <summary>The step as it is played now: with values in the place of the {names} in its texts, and with its calculated numbers.</summary>
    public MacroStep Fill(MacroStep s)
    {
        // A calculation reads its variables itself, and the lines of a data list are taken as they are.
        // Only a REPEAT whose whole list is one variable goes through the lines of its value.
        // A value that came from outside, such as from the clipboard, must never become a part of a command.
        bool text = s.Kind is not (StepKind.Calculate or StepKind.DataList or StepKind.PowerShell) && (s.Each != true || IsOneVariable(s.Text));
        static bool Has(string? t) => t?.Contains('{') == true;
        if (s.Numbers == null && s.Words == null && !(text && Has(s.Text) || Has(s.Target) || Has(s.Arguments) || Has(s.Title) || Has(s.To) || s.Texts?.Any(Has) == true)) return s;
        string? Put(string? t) => t == null ? null : Fill(t);
        s = s.Copy();
        if (text) s.Text = Put(s.Text);
        (s.Target, s.Arguments, s.Title, s.To) = (Put(s.Target), Put(s.Arguments), Put(s.Title), Put(s.To));
        s.Texts = s.Texts?.Select(t => Fill(t)).ToList();
        StepNumbers.Work(s, this);
        StepWords.Work(s, this);
        return s;
    }

    /// <summary>The question of an "IF variable" step, whose text has been filled. A variable that does not exist is empty and has no number.</summary>
    public bool Matches(MacroStep s)
    {
        string name = Clean(s.Variable);
        if (name.Length == 0) throw new InvalidOperationException("No variable is chosen.");
        string now = (Get(name) ?? "").ReplaceLineEndings("\n"), wanted = (s.Text ?? "").ReplaceLineEndings("\n");
        switch (s.Test)
        {
            case TextTest.Empty: return now.Length == 0;
            case TextTest.Contains: return now.Contains(wanted, StringComparison.OrdinalIgnoreCase);
            case TextTest.More or TextTest.Less or TextTest.AtLeast or TextTest.AtMost:
                if (Get(name) == null) return false;
                double a = Calculator.Number(name, now), b = Calculator.Read(wanted) ?? throw new InvalidOperationException($"The variable \"{name}\" is compared with \"{wanted}\", which is not a number.");
                return s.Test switch { TextTest.More => a > b, TextTest.Less => a < b, TextTest.AtLeast => a >= b, _ => a <= b };
            // 5 and 5.0 are the same number.
            default: return now == wanted || Calculator.Read(now) is { } x && Calculator.Read(wanted) is { } y && x == y;
        }
    }

    [GeneratedRegex(@"\{([^{}\r\n]+)\}")]
    private static partial Regex Marks();

    /// <summary>The names of the variables that the steps make or change, in their order.</summary>
    public static List<string> Of(IEnumerable<MacroStep> steps) => [.. steps.SelectMany(MadeBy).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The names of the variables that a step makes or changes.</summary>
    public static IEnumerable<string> MadeBy(MacroStep s)
    {
        if (s.Kind is not (StepKind.SaveVariable or StepKind.IfVariable) && Clean(s.Variable) is { Length: > 0 }) foreach (string own in Own(s)) yield return own;
        if (Clean(s.FoundVariable) is { Length: > 0 } found) yield return found;
        foreach (string place in Place(s)) yield return place;
        if (s.If != null) foreach (string made in MadeBy(s.If)) yield return made;
    }

    /// <summary>What comes after the name of <see cref="MacroStep.Variable"/> in the variables that a step fills.</summary>
    public static IReadOnlyList<string> Ends(StepKind kind) => kind switch
    {
        StepKind.IfBattery or StepKind.IfCharging => ["_percent", "_charging"],
        StepKind.IfWindow or StepKind.IfWindowActive or StepKind.WaitWindow => ["_title", "_left", "_top", "_width", "_height"],
        _ => [""]
    };

    /// <summary>All the variables that come from the name in <see cref="MacroStep.Variable"/>.</summary>
    public static List<string> Own(MacroStep s) => Clean(s.Variable) is { Length: > 0 } name ? [.. EndsOf(s).Select(e => name + e)] : [];

    /// <summary>The first columns of a row of Excel. The later ones get a variable too, but lists of variables would be too long with them.</summary>
    static readonly string[] Columns = [.. "ABCDEFGHIJ".Select(c => $"_{c}")];

    /// <summary>The step goes through the rows of an Excel file.</summary>
    public static bool IsExcelRows(MacroStep s) => s.Each == true && s.Target?.Trim().Trim('"') is { } file && OfficeFiles.IsExcel(file);

    static IReadOnlyList<string> EndsOf(MacroStep s) => IsExcelRows(s) ? ["", "_row", .. Columns] : s is { Kind: StepKind.ReadExcel, Cells: ExcelPart.Row } ? ["", .. Columns] : Ends(s.Kind);

    /// <summary>The names of the variables that get the place of what a step finds, or null when it is not saved.</summary>
    public static (string X, string Y)? Spot(MacroStep s) => s.SavesSpot != false && Clean(s.SpotVariable) is { Length: > 0 } name ? ($"{name}_x", $"{name}_y") : null;

    /// <summary>The same for the area of an object.</summary>
    public static (string Left, string Top, string Width, string Height)? AreaOf(MacroStep s) =>
        s.SavesArea == true && Clean(s.SpotVariable) is { Length: > 0 } name ? ($"{name}_left", $"{name}_top", $"{name}_width", $"{name}_height") : null;

    /// <summary>All the variables that get the place of what a step finds.</summary>
    public static List<string> Place(MacroStep s) =>
        [.. Spot(s) is var (x, y) ? new[] { x, y } : [], .. AreaOf(s) is var (left, top, width, height) ? new[] { left, top, width, height } : []];

    /// <summary>
    /// Gives a new step the variables that come with it, under names that no macro has yet: pixel, pixel2 and so on.
    /// Every macro shares the variables, so the same name would change what another one found.
    /// </summary>
    /// <param name="steps">The steps of all macros.</param>
    /// <param name="place">Also what the step can do without, such as the place of what it finds. A new step does not save that until the person chooses so.</param>
    public static void GiveNames(MacroStep s, IEnumerable<MacroStep> steps, bool place = false)
    {
        var taken = Of(steps).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string Free(string wish, params string[] ends) =>
            Enumerable.Range(1, taken.Count + 1).Select(n => n == 1 ? wish : $"{wish}{n}").First(name => !ends.Any(e => taken.Contains(name + e)));
        string? spot = !place ? null : s.Kind switch
        {
            StepKind.FindPixel => "pixel",
            StepKind.FindImage or StepKind.IfImage or StepKind.WaitImage => "image",
            StepKind.FindText or StepKind.IfText => "text",
            StepKind.ScanCode or StepKind.IfCode => "code",
            StepKind.FindObject or StepKind.IfObject or StepKind.WaitObject => "object",
            _ => null
        };
        if (spot != null) s.SpotVariable ??= Free(spot, "_x", "_y", "_left", "_top", "_width", "_height");
        if (place && s.Kind == StepKind.IfDns) s.Variable ??= Free("dns_ip", "");
        if (s.Kind == StepKind.ReadSignal || place && s.Kind is StepKind.WaitSignal or StepKind.IfSignal) s.Variable ??= Free("wifi_signal", "");
        if (s.Kind == StepKind.ScanWifi) s.Variable ??= Free("wifi_networks", "");
        if (place && s.Kind == StepKind.IfNearWifi) s.Variable ??= Free("network_signal", "");
        if (s.Kind == StepKind.ScanBluetooth) s.Variable ??= Free("bluetooth_devices", "");
        if (s.Kind == StepKind.IfCode && place) s.Variable ??= Free("code_text", "");
        if (s.Kind == StepKind.Ask) s.Variable ??= Free("answer", "");
        if (s.Kind == StepKind.Choose) s.Variable ??= Free(s.Choice switch { ChoiceOf.File => "file", ChoiceOf.Folder => "folder", ChoiceOf.Date => "date", ChoiceOf.Color => "color", ChoiceOf.Duration => "duration", _ => "choice" }, "");
        if (s.Kind == StepKind.ReadZone) s.Variable ??= Free("time_zone", "");
        if (s.Kind == StepKind.ChangeText) s.Variable ??= Free("new_text", "");
        if (s.Kind == StepKind.ReadFile) s.Variable ??= Free("file_text", "");
        if (s.Kind == StepKind.ListFolder) s.Variable ??= Free("files", "");
        if (s.Kind == StepKind.ReadExcel) s.Variable ??= Free(s.Cells switch { ExcelPart.Row => "row", ExcelPart.LastRow => "last_row", _ => "cell" }, [.. EndsOf(s)]);
        if (place && s.Kind == StepKind.WaitVoice) s.Variable ??= Free("command", "");
        if (s.Kind == StepKind.Dictate) s.Variable ??= Free("dictation", "");
        if (place && s.Kind == StepKind.WaitSound) s.Variable ??= Free("sound", "");
        if (s.Kind == StepKind.SaveLoad) s.Variable ??= Free((s.Load ?? Load.Cpu).Variable(), "");
        if (s.Each == true) s.Variable ??= Free(IsExcelRows(s) ? "row" : "line", [.. EndsOf(s)]);
        string? told = !place ? null : s.Kind switch
        {
            StepKind.IfBattery or StepKind.IfCharging => "battery",
            StepKind.IfWindow or StepKind.IfWindowActive or StepKind.WaitWindow => "window",
            StepKind.IfLoad => (s.Load ?? Load.Cpu).Variable(),
            StepKind.IfPing => "ping_ms",
            StepKind.IfIdle => "idle_seconds",
            StepKind.Screenshot => "screenshot_file",
            StepKind.Record => "recording_file",
            StepKind.RecordScreen => "video_file",
            StepKind.PowerShell => "command_output",
            StepKind.WaitInput => "pressed",
            StepKind.SystemVolume => "volume_before",
            StepKind.MakeCode => "code_file",
            StepKind.CameraPicture => "photo_file",
            _ => null
        };
        if (told != null) s.Variable ??= Free(told, [.. Ends(s.Kind)]);
    }

    /// <summary>
    /// Gives pasted steps new names for the variables that came with them, when the steps they were copied from are still there.
    /// The other pasted steps that use such a variable follow it to its new name.
    /// </summary>
    /// <param name="there">The steps of all macros before pasting.</param>
    public static void Renew(IReadOnlyList<MacroStep> pasted, IEnumerable<MacroStep> there)
    {
        List<MacroStep> all = [.. there];
        var taken = Of(all).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var s in pasted.Select(p => p.If ?? p))
        {
            if ((s.Kind.SavesMore() || s.Kind is StepKind.ReadSignal or StepKind.WaitSignal or StepKind.IfSignal or StepKind.ScanWifi or StepKind.IfNearWifi or StepKind.ScanBluetooth or StepKind.IfDns or StepKind.IfCode or StepKind.Ask or StepKind.Choose or StepKind.WaitVoice or StepKind.Dictate or StepKind.WaitSound or StepKind.ReadZone or StepKind.SaveLoad
                or StepKind.IfBattery or StepKind.IfCharging or StepKind.IfWindow or StepKind.IfWindowActive or StepKind.WaitWindow or StepKind.IfLoad or StepKind.IfPing or StepKind.IfIdle or StepKind.Screenshot or StepKind.Record or StepKind.RecordScreen or StepKind.PowerShell or StepKind.WaitInput
                || s.Each == true) && Own(s) is { Count: > 0 } old && old.Any(taken.Contains))
            {
                string? spot = s.SpotVariable;
                s.Variable = null;
                GiveNames(s, all.Concat(pasted), true);
                // A step that does not save the place does not begin to.
                s.SpotVariable = spot;
                foreach (var (from, to) in old.Zip(Own(s)))
                    foreach (var p in pasted) Follow(p, from, to);
            }
            var before = Place(s);
            if (!before.Any(taken.Contains)) continue;
            string? was = s.SpotVariable;
            s.SpotVariable = null;
            GiveNames(s, all.Concat(pasted), true);
            if (s.SpotVariable == null) s.SpotVariable = was;
            else foreach (var (from, to) in before.Zip(Place(s)))
                foreach (var p in pasted) Follow(p, from, to);
        }
    }

    /// <summary>Changes the name of a variable everywhere in a step that reads it.</summary>
    static void Follow(MacroStep s, string old, string now)
    {
        string? In(string? t) => t == null || !t.Contains('{') ? t : Marks().Replace(t, m => string.Equals(Clean(m.Groups[1].Value), old, StringComparison.OrdinalIgnoreCase) ? $"{{{now}}}" : m.Value);
        if (string.Equals(Clean(s.Variable), old, StringComparison.OrdinalIgnoreCase)) s.Variable = now;
        (s.Text, s.Target, s.Arguments, s.Title, s.To) = (In(s.Text), In(s.Target), In(s.Arguments), In(s.Title), In(s.To));
        s.Texts = s.Texts?.Select(t => In(t)!).ToList();
        s.Numbers = s.Numbers?.ToDictionary(n => n.Key, n => In(n.Value)!);
        s.Words = s.Words?.ToDictionary(w => w.Key, w => In(w.Value)!);
        if (s.If != null) Follow(s.If, old, now);
    }

    /// <summary>The name, or the first one after it that is not taken: text, text2 and so on.</summary>
    public static string Free(string name, IReadOnlyCollection<string> taken) =>
        Enumerable.Range(1, taken.Count + 1).Select(n => n == 1 ? name : $"{name}{n}").First(n => !taken.Contains(n, StringComparer.OrdinalIgnoreCase));

    /// <summary>Where a data list goes on the next time that its macro is played.</summary>
    internal int this[string list]
    {
        get { lock (_lock) return _places.GetValueOrDefault(list); }
        set { lock (_lock) _places[list] = value; }
    }

    // --- files -------------------------------------------------------------------------

    /// <summary>Throws when a value could not be saved to the file, for a step that takes long before it saves.</summary>
    internal static void Check(string path, bool append, bool create)
    {
        if (path.Length == 0) throw new InvalidOperationException("Choose the file that the text is saved to.");
        if (!File.Exists(path))
        {
            if (!create) throw new InvalidOperationException($"The file {path} does not exist.");
            return;
        }
        try { using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw NotWritten(path, e); }
        if (append && (OfficeFiles.IsWord(path) || OfficeFiles.IsExcel(path))) OfficeFiles.With(path, File.ReadAllBytes(path), "");
    }

    /// <summary>These files are read and written whole, so two macros that add to the same one must take turns.</summary>
    static readonly Lock OfficeLock = new();

    static InvalidOperationException NotWritten(string path, Exception e) => new($"{path} can't be written to. If it is open in another program, such as Word or Excel, close it there. ({e.Message})", e);

    /// <param name="change">Gets what is in the file now, or null when there is no file, and gives what goes there.</param>
    internal static void ChangeOffice(string path, Func<byte[]?, byte[]> change)
    {
        lock (OfficeLock) Change(path, change);
    }

    static void Change(string path, Func<byte[]?, byte[]> change)
    {
        // Only a whole file takes the place of the old one.
        string half = $"{path}.{Guid.NewGuid():N}.part";
        try
        {
            File.WriteAllBytes(half, change(File.Exists(path) ? File.ReadAllBytes(path) : null));
            File.Move(half, path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw NotWritten(path, e); }
        finally { File.Delete(half); }
    }

    /// <summary>Writes a value to a file: to a Word or an Excel file when its name ends in .docx or .xlsx, and otherwise to a text file.</summary>
    /// <param name="append">Adds it to the end, on a line of its own, instead of replacing what is there.</param>
    /// <param name="create">Makes the file and its folder when they do not exist.</param>
    internal static void Save(string value, string path, bool append, bool create)
    {
        if (path.Length == 0) throw new InvalidOperationException("Choose the file that the variable is saved to.");
        bool there = File.Exists(path);
        if (!there)
        {
            if (!create) throw new InvalidOperationException($"The file {path} does not exist.");
            if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
        }
        if (OfficeFiles.IsWord(path) || OfficeFiles.IsExcel(path))
        {
            ChangeOffice(path, old => OfficeFiles.With(path, append ? old : null, value));
            return;
        }
        if (!append)
        {
            File.WriteAllText(path, value);
            return;
        }
        // What is added must be in the same encoding as the rest.
        Encoding encoding = new UTF8Encoding(false);
        bool newLine = false;
        if (there && new FileInfo(path).Length > 0)
        {
            using (var reader = new StreamReader(path, encoding, true))
            {
                reader.Peek();
                encoding = reader.CurrentEncoding;
            }
            using var file = File.OpenRead(path);
            var end = new byte[Math.Min(file.Length, encoding.GetByteCount("\n"))];
            file.Seek(-end.Length, SeekOrigin.End);
            file.ReadExactly(end);
            newLine = encoding.GetString(end) != "\n";
        }
        File.AppendAllText(path, (newLine ? Environment.NewLine : "") + value + Environment.NewLine, encoding);
    }

    /// <summary>The lines of a data list, from its file or as they were written. Empty lines at the end do not count.</summary>
    /// <param name="file">Null when the lines are in the step.</param>
    public static List<string> Lines(MacroStep s, string? file)
    {
        if (file is { Length: 0 }) throw new InvalidOperationException("Choose the file of the data list.");
        if (file != null && !File.Exists(file)) throw new InvalidOperationException($"The file {file} was not found.");
        if (file != null && OfficeFiles.IsExcel(file))
        {
            // Every line has as many parts, so that the variable of an empty cell is emptied.
            var rows = OfficeFiles.Rows(file, s.Title).Skip(s.SkipFirst == true ? 1 : 0).ToList();
            int wide = rows.Select(r => r.Count).DefaultIfEmpty(0).Max();
            return [.. rows.Select(r => OfficeFiles.Line(r.Concat(Enumerable.Repeat("", wide - r.Count))))];
        }
        List<string> lines = file != null ? [.. File.ReadAllLines(file)] : [.. (s.Text ?? "").ReplaceLineEndings("\n").Split('\n')];
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1])) lines.RemoveAt(lines.Count - 1);
        return lines;
    }
}
