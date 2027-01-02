namespace DeviceMacro.Core;

/// <summary>How much one macro has been played.</summary>
public sealed class PlayCount
{
    public long Times { get; set; }
    /// <summary>About how long the same would have taken by hand, in milliseconds, less the time that the macro took.</summary>
    public double SavedMs { get; set; }
}

/// <summary>How many times macros have been played, and about how much time that saved. It stays on this computer.</summary>
public sealed class PlayStatistics
{
    public bool Off { get; set; }
    /// <summary>When counting began, in UTC.</summary>
    public DateTime? Since { get; set; }
    /// <summary>By the id of the macro. Those of deleted macros are only in the sums.</summary>
    public Dictionary<string, PlayCount> Macros { get; set; } = [];
    public long Times { get; set; }
    public double SavedMs { get; set; }

    public void Add(string macro, double savedMs, DateTime now)
    {
        if (Off) return;
        Since ??= now;
        if (!Macros.TryGetValue(macro, out var its)) Macros[macro] = its = new();
        its.Times++;
        its.SavedMs += savedMs;
        Times++;
        SavedMs += savedMs;
    }

    public void Clear() => (Since, Macros, Times, SavedMs) = (null, [], 0, 0);

    internal void Repair()
    {
        Macros = (Macros ?? []).Where(m => m.Value is { Times: > 0 }).ToDictionary();
        if (!double.IsFinite(SavedMs)) SavedMs = 0;
    }

    /// <summary>
    /// About how long a step takes by hand, in milliseconds: a key press and a click with finding its place are about a second, and typing is five letters in a second.
    /// A guess on purpose, and a low one. Waiting and looking save nothing.
    /// </summary>
    public static double ByHand(MacroStep s) => s.Kind switch
    {
        StepKind.Text or StepKind.SetClipboard => Math.Min((s.Text?.Length ?? 0) * 200.0, 600_000),
        StepKind.TypeDate => 2000,
        StepKind.KeyPress or StepKind.KeyDown or StepKind.Media or StepKind.MouseDown => 300,
        StepKind.Shortcut or StepKind.PasteClipboard or StepKind.Scroll => 600,
        StepKind.Click or StepKind.MousePath => 1200,
        StepKind.Launch or StepKind.Url or StepKind.Focus or StepKind.CloseWindow or StepKind.ChangeWindow or StepKind.PlaceWindow or StepKind.VirtualDesktop => 3000,
        StepKind.CopyFile or StepKind.MoveFile or StepKind.DeleteFile or StepKind.Print or StepKind.PrintWindow or StepKind.Screenshot or StepKind.Office => 8000,
        StepKind.Wifi or StepKind.ConnectWifi or StepKind.Bluetooth or StepKind.ConnectBluetooth or StepKind.Wallpaper or StepKind.Power or StepKind.Headset or StepKind.Obs or StepKind.Discord => 4000,
        StepKind.ReadText or StepKind.ReadCode or StepKind.ScanCode => 8000,
        _ => 0
    };
}
