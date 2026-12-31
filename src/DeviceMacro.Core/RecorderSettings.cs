namespace DeviceMacro.Core;

/// <summary>How the mouse is recorded: clicks that jump to their place, clicks with a wandering way between them, or every movement.</summary>
public enum MouseRecording { Clicks, Paths, Movement }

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
    /// <summary>The window stays in sight while Play plays any macro. Off, it goes out of the way of a macro that uses the mouse or looks at the screen.</summary>
    public bool KeepWindow { get; set; }
    /// <summary>The Mouse Path Overlay: the movements are drawn on the screen.</summary>
    public bool ShowMousePath { get; set; }

    public bool RecordKeyboard { get; set; } = true;
    public bool RecordMouse { get; set; } = true;
    public bool RecordPauses { get; set; } = true;
    public MouseRecording Mouse { get; set; }
    /// <summary>0 to 100, for <see cref="MouseRecording.Paths"/>.</summary>
    public int Wander { get; set; } = 30;

    public List<string> RecordKeys { get; set; } = ["F9"];
    public List<string> PlayKeys { get; set; } = ["F10"];
    public List<string> StopAllKeys { get; set; } = [];

    /// <summary>What pauses are multiplied by: 10 is sixteen times as fast, -10 sixteen times as slow.</summary>
    public static double PauseFactor(int speed) => Math.Pow(2, -Math.Clamp(speed, -10, 10) / 2.5);

    internal static List<string> Known(List<string>? keys) => [.. (keys ?? []).Where(k => InputKeys.Find(k) != null)];

    internal void Repair()
    {
        Repeat = Math.Clamp(Repeat, 0, 1_000_000);
        Speed = Math.Clamp(Speed, -10, 10);
        Wander = Math.Clamp(Wander, 0, 100);
        (RecordKeys, PlayKeys, StopAllKeys) = (Known(RecordKeys), Known(PlayKeys), Known(StopAllKeys));
        // Nobody may be locked out of their own keyboard.
        if (PlayKeys.Count == 0) BlockKeyboard = BlockMouse = false;
    }
}

public sealed partial class Config
{
    public RecorderSettings Recorder { get; set; } = new();
}
