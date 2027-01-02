using System.Text.Json.Serialization;

namespace DeviceMacro.Core;

/// <summary>How the mouse is recorded: clicks that jump to their place, clicks with a wandering way between them, or every movement.</summary>
public enum MouseRecording { Clicks, Paths, Movement }

/// <summary>What a playing macro does when the computer is locked.</summary>
public enum LockAction { KeepPlaying, Pause, Stop }

/// <summary>Auto makes the lines lower when the macro does not fit in the window otherwise.</summary>
public enum RowSize { Auto, Large, Medium, Small }

/// <summary>The settings window of the Macro Recorder. Playback settings are for Play in the recorder; a device's button follows its macro.</summary>
public sealed class RecorderSettings
{
    /// <summary>0 repeats until stopped.</summary>
    public int Repeat { get; set; } = 1;
    /// <summary>-10 to 10. 0 changes nothing.</summary>
    public int Speed { get; set; }
    public bool BlockKeyboard { get; set; }
    public bool BlockMouse { get; set; }
    public bool PauseOnMouse { get; set; }
    public bool RestoreMouse { get; set; }
    /// <summary>Unlocking does not make a paused macro go on, because the person may have something else to do first.</summary>
    [JsonPropertyName("WhenLocked")]
    public LockAction OnLock { get; set; } = LockAction.Stop;
    /// <summary>Settings of 0.49.0 and older. "Keep playing" was written there without anyone having chosen it, so only the two others are taken from it.</summary>
    [JsonPropertyName("OnLock")]
    public LockAction? LockBefore { get; set; }
    /// <summary>The window stays in sight while Play plays any macro. Off, it goes out of the way of a macro that uses the mouse or looks at the screen.</summary>
    public bool KeepWindow { get; set; }
    /// <summary>The Mouse Path Overlay: the movements are drawn on the screen.</summary>
    public bool ShowMousePath { get; set; }
    /// <summary>Macros open in Block mode, as boxes joined with lines, and not as a list.</summary>
    public bool Blocks { get; set; }
    /// <summary>The step menus on the left edge are only pictures, without their names.</summary>
    public bool SmallMenus { get; set; }
    /// <summary>How high the lines of the steps are.</summary>
    public RowSize Rows { get; set; }

    public bool RecordKeyboard { get; set; } = true;
    public bool RecordMouse { get; set; } = true;
    public bool RecordPauses { get; set; } = true;
    public MouseRecording Mouse { get; set; }
    /// <summary>The spots of recorded clicks count from the corner of the window in front, so that the window can be somewhere else when the macro is played.</summary>
    public bool RecordInWindow { get; set; }
    /// <summary>A small picture is taken around every recorded click, and the macro finds the button by it, see <see cref="MacroStep.Aim"/>.</summary>
    public bool RecordPictures { get; set; }
    /// <summary>0 to 100, for <see cref="MouseRecording.Paths"/>.</summary>
    public int Wander { get; set; } = 30;

    /// <summary>Starts a recording and stops it.</summary>
    public List<string> RecordKeys { get; set; } = ["F9"];
    /// <summary>Plays the macro and stops it.</summary>
    public List<string> PlayKeys { get; set; } = ["F10"];
    /// <summary>These start something, pause it and let it go on.</summary>
    public List<string> RecordPauseKeys { get; set; } = [];
    public List<string> PlayPauseKeys { get; set; } = [];
    /// <summary>These do only one thing, for a recording and for what the recorder plays.</summary>
    public List<string> OnlyRecordKeys { get; set; } = [];
    public List<string> OnlyPlayKeys { get; set; } = [];
    public List<string> OnlyStopKeys { get; set; } = [];
    public List<string> OnlyPauseKeys { get; set; } = [];
    /// <summary>Does the next step of a macro that is debugged. It is left to other programs at all other times.</summary>
    public List<string> StepKeys { get; set; } = ["F11"];
    /// <summary>Stops every macro, whatever started it.</summary>
    public List<string> StopAllKeys { get; set; } = [];

    /// <summary>The shortcut that must stop a macro that blocks the keyboard or mouse. It is the one that is tested before that is allowed.</summary>
    public List<string> BlockStopKeys() => PlayKeys.Count > 0 ? PlayKeys : OnlyStopKeys;
    /// <summary>The other shortcuts that work while a macro plays.</summary>
    public List<string> WhilePlayingKeys() => [.. PlayKeys, .. OnlyStopKeys, .. PlayPauseKeys, .. OnlyPauseKeys, .. OnlyPlayKeys];
    /// <summary>All that the recorder itself reacts to.</summary>
    public List<string> OwnKeys() => [.. RecordKeys, .. RecordPauseKeys, .. OnlyRecordKeys, .. WhilePlayingKeys()];

    /// <summary>How the recorder plays a macro with these settings.</summary>
    /// <param name="stop">The shortcut that stops it. None means that nothing is blocked.</param>
    public PlayOptions Options(IReadOnlyCollection<string> stop, MousePath? path = null) =>
        new(Repeat, PauseFactor(Speed), BlockKeyboard, BlockMouse, PauseOnMouse, RestoreMouse, [.. stop], path, WhilePlayingKeys(), OnLock: OnLock);

    /// <summary>How the recorder debugs a macro: one round, and the keyboard and mouse stay with the person, who needs them for going on.</summary>
    public PlayOptions DebugOptions(MacroDebugger debug, MousePath? path = null) =>
        new(1, PauseFactor(Speed), false, false, false, false, [.. BlockStopKeys()], path, [.. WhilePlayingKeys(), .. StepKeys], debug, OnLock);

    /// <summary>What pauses are multiplied by: 10 is sixteen times as fast, -10 sixteen times as slow.</summary>
    public static double PauseFactor(int speed) => Math.Pow(2, -Math.Clamp(speed, -10, 10) / 2.5);

    internal static List<string> Known(List<string>? keys) => [.. (keys ?? []).Where(k => InputKeys.Find(k) != null)];

    internal void Repair()
    {
        Repeat = Math.Clamp(Repeat, 0, 1_000_000);
        Speed = Math.Clamp(Speed, -10, 10);
        if (LockBefore is LockAction.Pause or LockAction.Stop) OnLock = LockBefore.Value;
        LockBefore = null;
        if (!Enum.IsDefined(OnLock)) OnLock = LockAction.Stop;
        if (!Enum.IsDefined(Rows)) Rows = RowSize.Auto;
        Wander = Math.Clamp(Wander, 0, 100);
        (RecordKeys, PlayKeys, StopAllKeys) = (Known(RecordKeys), Known(PlayKeys), Known(StopAllKeys));
        (RecordPauseKeys, PlayPauseKeys) = (Known(RecordPauseKeys), Known(PlayPauseKeys));
        (OnlyRecordKeys, OnlyPlayKeys, OnlyStopKeys, OnlyPauseKeys) = (Known(OnlyRecordKeys), Known(OnlyPlayKeys), Known(OnlyStopKeys), Known(OnlyPauseKeys));
        StepKeys = Known(StepKeys);
        // Nobody may be locked out of their own keyboard.
        if (BlockStopKeys().Count == 0) BlockKeyboard = BlockMouse = false;
    }
}

public sealed partial class Config
{
    public RecorderSettings Recorder { get; set; } = new();
}
