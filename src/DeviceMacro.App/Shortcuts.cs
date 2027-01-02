using Avalonia.Controls;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Every shortcut of the app: what each is for, and what to do when the same keys are wanted for two things.</summary>
public static class Shortcuts
{
    /// <summary>Something that has a shortcut.</summary>
    /// <param name="Set">Gives it other keys, or none. Nothing else about it changes.</param>
    public sealed record Place(string Name, List<string> Keys, Action<List<string>> Set);

    /// <summary>Those of the Macro Recorder, in the order that the settings show them.</summary>
    public static readonly HotKeys.Use[] OfRecorder =
        [HotKeys.Use.RecordPause, HotKeys.Use.Record, HotKeys.Use.PlayPause, HotKeys.Use.Play, HotKeys.Use.OnlyRecord, HotKeys.Use.OnlyPlay, HotKeys.Use.OnlyStop, HotKeys.Use.OnlyPause, HotKeys.Use.Step];

    /// <summary>Those of ClipMacro, in the same way.</summary>
    public static readonly HotKeys.Use[] OfClips =
        [HotKeys.Use.ClipRecordPause, HotKeys.Use.ClipRecordStop, HotKeys.Use.ClipPlayPause, HotKeys.Use.ClipPlayStop, HotKeys.Use.ClipRecord, HotKeys.Use.ClipPlay, HotKeys.Use.ClipStop, HotKeys.Use.ClipPause, HotKeys.Use.ClipSaveLast];

    /// <summary>Those that capture the screen to ImageMacro.</summary>
    public static readonly HotKeys.Use[] OfScreen = [HotKeys.Use.ScreenPart, HotKeys.Use.ScreenAll, HotKeys.Use.ScreenScroll];

    /// <summary>What Windows' own Snipping Tool has.</summary>
    public static readonly string[] Snipping = ["MetaLeft", "ShiftLeft", "KeyS"];

    /// <summary>The name with the part that it belongs to, because both parts have the same names.</summary>
    public static string FullName(HotKeys.Use use) => use is HotKeys.Use.StopAll or HotKeys.Use.Wheel or HotKeys.Use.AutoClick || OfScreen.Contains(use) ? NameOf(use) : $"{NameOf(use)} in {(OfClips.Contains(use) ? "ClipMacro" : "the Macro Recorder")}";

    public static string NameOf(HotKeys.Use use) => use switch
    {
        HotKeys.Use.ClipRecordPause => "Record / Pause", HotKeys.Use.ClipRecordStop => "Record / Stop", HotKeys.Use.ClipPlayPause => "Play / Pause", HotKeys.Use.ClipPlayStop => "Play / Stop",
        HotKeys.Use.ClipRecord => "Record", HotKeys.Use.ClipPlay => "Play", HotKeys.Use.ClipStop => "Stop", HotKeys.Use.ClipPause => "Pause",
        HotKeys.Use.ScreenPart => "Capture a part of the screen", HotKeys.Use.ScreenAll => "Capture the whole screen", HotKeys.Use.ScreenScroll => "Capture while scrolling", HotKeys.Use.ClipSaveLast => "Save the last 30 seconds",
        HotKeys.Use.RecordPause => "Record / Pause", HotKeys.Use.Record => "Record / Stop", HotKeys.Use.PlayPause => "Play / Pause", HotKeys.Use.Play => "Play / Stop",
        HotKeys.Use.OnlyRecord => "Record", HotKeys.Use.OnlyPlay => "Play", HotKeys.Use.OnlyStop => "Stop", HotKeys.Use.OnlyPause => "Pause", HotKeys.Use.Step => "Debug: next step", HotKeys.Use.Wheel => "Wheel menu", HotKeys.Use.AutoClick => "Auto clicker", _ => "Stop all macros"
    };

    public static string About(HotKeys.Use use) => use switch
    {
        HotKeys.Use.ClipRecordPause => "Starts a recording, pauses it, and goes on with the same recording.",
        HotKeys.Use.ClipRecordStop => "Starts a recording and stops it.",
        HotKeys.Use.ClipPlayPause => "Plays the clip, pauses it, and goes on from where it was. The same as Space in ClipMacro.",
        HotKeys.Use.ClipPlayStop => "Plays the clip and stops it.",
        HotKeys.Use.ClipRecord => "Only starts a recording, or goes on with a paused one.",
        HotKeys.Use.ClipPlay => "Only plays the clip, or goes on with a paused one.",
        HotKeys.Use.ClipStop => "Stops the recording or the clip.",
        HotKeys.Use.ClipPause => "Pauses the recording or the clip. Again, and it goes on.",
        HotKeys.Use.ScreenPart => "Draw the part of the screen to capture.",
        HotKeys.Use.ScreenAll => "Takes a picture of all screens.",
        HotKeys.Use.ScreenScroll => "Draw the part that scrolls, and it is scrolled to its end.",
        HotKeys.Use.ClipSaveLast => "Saves what was heard just now as a clip. Works always when the last 30 seconds are kept, see Settings > Audio.",
        HotKeys.Use.RecordPause => "Starts a recording, pauses it, and goes on with the same recording.",
        HotKeys.Use.Record => "Starts a recording and stops it.",
        HotKeys.Use.PlayPause => "Plays the macro, pauses it, and goes on from where it was.",
        HotKeys.Use.Play => "Plays the macro and stops it.",
        HotKeys.Use.OnlyRecord => "Only starts a recording, or goes on with a paused one.",
        HotKeys.Use.OnlyPlay => "Only plays the macro, or goes on with a paused one.",
        HotKeys.Use.OnlyStop => "Stops the recording, or the macro that was started in the Macro Recorder.",
        HotKeys.Use.OnlyPause => "Pauses the recording, or the macro that was started in the Macro Recorder. Again, and it goes on.",
        HotKeys.Use.Step => "Does the next step of a macro that is being debugged. Other programs have these keys at all other times.",
        HotKeys.Use.Wheel => "Opens the wheel menu at the mouse. Works always.",
        HotKeys.Use.AutoClick => "Starts and stops the automatic clicks while the window Auto clicker is open.",
        _ => "Stops every macro, also those that a device, SoundMacro or VoiceMacro started. Works always."
    };

    public static List<string> Keys(Config c, HotKeys.Use use)
    {
        var s = c.Recorder;
        var clips = c.ClipKeys;
        return use switch
        {
            HotKeys.Use.Wheel => c.WheelKeys, HotKeys.Use.AutoClick => c.AutoClick.Keys,
            HotKeys.Use.ClipRecordPause => clips.RecordPause, HotKeys.Use.ClipRecordStop => clips.RecordStop, HotKeys.Use.ClipPlayPause => clips.PlayPause, HotKeys.Use.ClipPlayStop => clips.PlayStop,
            HotKeys.Use.ClipRecord => clips.Record, HotKeys.Use.ClipPlay => clips.Play, HotKeys.Use.ClipStop => clips.Stop, HotKeys.Use.ClipPause => clips.Pause,
            HotKeys.Use.ScreenPart => c.ScreenPartKeys, HotKeys.Use.ScreenAll => c.ScreenAllKeys, HotKeys.Use.ScreenScroll => c.ScreenScrollKeys, HotKeys.Use.ClipSaveLast => clips.SaveLast,
            HotKeys.Use.RecordPause => s.RecordPauseKeys, HotKeys.Use.Record => s.RecordKeys, HotKeys.Use.PlayPause => s.PlayPauseKeys, HotKeys.Use.Play => s.PlayKeys,
            HotKeys.Use.OnlyRecord => s.OnlyRecordKeys, HotKeys.Use.OnlyPlay => s.OnlyPlayKeys, HotKeys.Use.OnlyStop => s.OnlyStopKeys, HotKeys.Use.OnlyPause => s.OnlyPauseKeys, HotKeys.Use.Step => s.StepKeys, _ => s.StopAllKeys
        };
    }

    /// <summary>The answer is what else changed because of it, or nothing.</summary>
    public static string Set(Config c, HotKeys.Use use, List<string> keys)
    {
        var s = c.Recorder;
        var clips = c.ClipKeys;
        var stop = s.BlockStopKeys();
        switch (use)
        {
            case HotKeys.Use.Wheel: c.WheelKeys = keys; break;
            case HotKeys.Use.AutoClick: c.AutoClick.Keys = keys; break;
            case HotKeys.Use.ClipRecordPause: clips.RecordPause = keys; break;
            case HotKeys.Use.ClipRecordStop: clips.RecordStop = keys; break;
            case HotKeys.Use.ClipPlayPause: clips.PlayPause = keys; break;
            case HotKeys.Use.ClipPlayStop: clips.PlayStop = keys; break;
            case HotKeys.Use.ClipRecord: clips.Record = keys; break;
            case HotKeys.Use.ClipPlay: clips.Play = keys; break;
            case HotKeys.Use.ClipStop: clips.Stop = keys; break;
            case HotKeys.Use.ClipPause: clips.Pause = keys; break;
            case HotKeys.Use.ScreenPart: c.ScreenPartKeys = keys; break;
            case HotKeys.Use.ScreenAll: c.ScreenAllKeys = keys; break;
            case HotKeys.Use.ScreenScroll: c.ScreenScrollKeys = keys; break;
            case HotKeys.Use.ClipSaveLast: clips.SaveLast = keys; break;
            case HotKeys.Use.RecordPause: s.RecordPauseKeys = keys; break;
            case HotKeys.Use.Record: s.RecordKeys = keys; break;
            case HotKeys.Use.PlayPause: s.PlayPauseKeys = keys; break;
            case HotKeys.Use.Play: s.PlayKeys = keys; break;
            case HotKeys.Use.OnlyRecord: s.OnlyRecordKeys = keys; break;
            case HotKeys.Use.OnlyPlay: s.OnlyPlayKeys = keys; break;
            case HotKeys.Use.OnlyStop: s.OnlyStopKeys = keys; break;
            case HotKeys.Use.OnlyPause: s.OnlyPauseKeys = keys; break;
            case HotKeys.Use.Step: s.StepKeys = keys; break;
            default: s.StopAllKeys = keys; break;
        }
        if (!s.BlockKeyboard && !s.BlockMouse || stop.SequenceEqual(s.BlockStopKeys())) return "";
        // The new one has not been tested.
        s.BlockKeyboard = s.BlockMouse = false;
        return "Blocking was turned off, because the shortcut that stops the macro changed.";
    }

    /// <summary>Which of the recorder's shortcuts must be tested before the keyboard or mouse is blocked.</summary>
    public static HotKeys.Use BlockStop(RecorderSettings s) => s.PlayKeys.Count == 0 && s.OnlyStopKeys.Count > 0 ? HotKeys.Use.OnlyStop : HotKeys.Use.Play;

    /// <summary>The first of these that has keys, for a button that they work like. Null when none has.</summary>
    public static List<string>? First(Config c, params HotKeys.Use[] uses) => uses.Select(u => Keys(c, u)).FirstOrDefault(k => HotKeys.Parse(k) != null);

    public static List<string>? ForRecord(Config c, bool paused) => paused ? First(c, HotKeys.Use.OnlyRecord, HotKeys.Use.RecordPause, HotKeys.Use.OnlyPause) : First(c, HotKeys.Use.OnlyRecord, HotKeys.Use.Record, HotKeys.Use.RecordPause);
    public static List<string>? ForPlay(Config c, bool paused) => paused ? First(c, HotKeys.Use.OnlyPlay, HotKeys.Use.PlayPause, HotKeys.Use.OnlyPause) : First(c, HotKeys.Use.OnlyPlay, HotKeys.Use.Play, HotKeys.Use.PlayPause);
    public static List<string>? ForPause(Config c, bool recording) => First(c, HotKeys.Use.OnlyPause, recording ? HotKeys.Use.RecordPause : HotKeys.Use.PlayPause);
    public static List<string>? ForStop(Config c, bool recording) => recording ? First(c, HotKeys.Use.OnlyStop, HotKeys.Use.Record, HotKeys.Use.Play) : First(c, HotKeys.Use.OnlyStop, HotKeys.Use.Play);

    /// <summary>A button's text with its shortcut in brackets.</summary>
    public static string With(string text, IReadOnlyCollection<string>? keys) => keys is { Count: > 0 } ? $"{text} ({MacroText.Keys(keys)})" : text;

    /// <summary>What uses the same shortcut already.</summary>
    /// <param name="mine">The keys that the same action has now, which are not a clash.</param>
    /// <remarks>The auto clicker is not here, because its shortcut is free when its window is closed, and when the window opens it finds another one.</remarks>
    /// <param name="inUse">Leaves out those of VoiceMacro and SoundMacro that are turned off.</param>
    public static List<Place> Clashes(Config c, IReadOnlyList<string> keys, IReadOnlyList<string> mine, bool inUse = false)
    {
        if (HotKeys.Parse(keys) is not { } wanted) return [];
        var all = new List<Place>();
        if (!inUse || c.VoiceKey) all.Add(new("VoiceMacro", c.VoiceKeys, k => c.VoiceKeys = k));
        if (!inUse || c.SoundKey) all.Add(new("SoundMacro", c.SoundKeys, k => c.SoundKeys = k));
        all.AddRange(OfRecorder.Concat(OfClips).Concat(OfScreen).Concat([HotKeys.Use.StopAll, HotKeys.Use.Wheel]).Select(u => new Place(FullName(u), Keys(c, u), k => Set(c, u, k))));
        all.AddRange(c.Macros.Where(m => m.HotKey != null).Select(m => new Place($"the macro \"{m.Name}\"", m.HotKey!.Keys, k =>
        {
            if (k.Count == 0) m.HotKey = null;
            else if (m.HotKey is { } hot) hot.Keys = k;
        })));
        return [.. all.Where(p => !ReferenceEquals(p.Keys, mine) && HotKeys.Parse(p.Keys) == wanted)];
    }

    /// <summary>What is wrong with a shortcut, or nothing.</summary>
    public static string Problem(Config c, IReadOnlyList<string> keys, IReadOnlyList<string> mine, bool inUse = false) =>
        Shape(keys) is { Length: > 0 } wrong ? wrong : Clashes(c, keys, mine, inUse) is [var other, ..] ? $"This shortcut is already used for: {other.Name}." : "";

    /// <summary>What is wrong with the keys themselves, or nothing.</summary>
    public static string Shape(IReadOnlyList<string> keys) => keys.Count > 0 && HotKeys.Parse(keys) == null ? "A shortcut needs one key, and Ctrl, Shift, Alt or Win can be with it."
        // No program can have these.
        : HotKeys.Parse(keys) is (8, 0x4C) ? "Win + L always locks the computer, so it can't be used here." : HotKeys.Parse(keys) is (3, 0x2E) ? "Ctrl + Alt + Delete belongs to Windows, so it can't be used here." : "";

    /// <summary>
    /// When the keys are used for something else, tells where and asks what to do. The answer makes room for them when it is run, and null means that they are not taken after all.
    /// </summary>
    /// <param name="mine">The keys that the action has now. They go to the other one in a swap.</param>
    public static async Task<Action?> MakeRoom(Config c, Control from, IReadOnlyList<string> keys, List<string> mine)
    {
        var others = Clashes(c, keys, mine);
        if (others.Count == 0) return () => { };
        var ask = new ShortcutClashWindow(c, keys, others, mine);
        if (!await ask.Open(from)) return null;
        List<string> given = ask.Swaps ? [.. mine] : [];
        return () => { foreach (var o in others) o.Set([.. given]); };
    }
}

/// <summary>Tells where a shortcut is used already, and asks what to do.</summary>
public sealed class ShortcutClashWindow : Dialog
{
    /// <summary>The other one gets the keys that this one had.</summary>
    public bool Swaps { get; private set; }

    internal ShortcutClashWindow(Config c, IReadOnlyList<string> keys, List<Shortcuts.Place> others, List<string> mine) : base("Shortcut in use", ok: "Unbind")
    {
        TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Width = 440 };
        string name = MacroText.Keys(keys), where = string.Join(", ", others.Select(o => o.Name));
        var title = Line($"{name} is already used for: {where}.");
        (title.FontSize, title.FontWeight) = (16, FontWeight.SemiBold);
        bool can = others.Count == 1 && HotKeys.Parse(mine) != null;
        var body = Ui.Column(title, Line(can ? $"Swap: {others[0].Name} gets {MacroText.Keys(mine)} instead." : others.Count > 1 ? "Swap is not possible with more than one." : "Swap is not possible, because there is no old shortcut to give in its place."),
            Line($"Unbind: {where} {(others.Count == 1 ? "is" : "are")} left without a shortcut."));
        var s = c.Recorder;
        if ((s.BlockKeyboard || s.BlockMouse) && others.Any(o => ReferenceEquals(o.Keys, s.BlockStopKeys())))
        {
            var warning = Line("Blocking the keyboard and mouse is also turned off, because this shortcut is the one that stops the macro then.");
            warning.Foreground = Ui.Warning;
            body.Children.Add(warning);
        }
        SetBody(body);
        // Neither is a guess that Enter may make.
        OkButton.IsDefault = false;
        OkButton.Classes.Remove("accent");
        var swap = new Button { Content = "Swap", MinWidth = 90, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsEnabled = can };
        swap.Click += (_, _) =>
        {
            Swaps = true;
            Close(true);
        };
        Ends.Children.Clear();
        Ends.Children.AddRange([CancelButton!, swap, OkButton]);
    }
}
