using System.Text.Json.Serialization;

namespace DeviceMacro.Core;

/// <summary>Records the screen to a video for the steps of macros.</summary>
public interface IScreenRecorder
{
    /// <summary>The step would begin a new recording now, and not pause, continue or stop one.</summary>
    bool Begins(MacroStep s);
    /// <param name="drawn">The area that the person drew for this recording.</param>
    /// <returns>The video that was stopped, or null.</returns>
    Task<string?> Do(MacroStep s, Area? drawn, CancellationToken stop);
}

/// <summary>How the screen is recorded, also when a button or a macro starts it.</summary>
public sealed class ScreenSettings
{
    public const int Least = 1, Most = 60;
    public int Fps { get; set; } = 30;
    /// <summary>The shorter side of the picture is at most this many pixels. 0 is as on the screen.</summary>
    public int Height { get; set; } = 1080;
    public bool ComputerSound { get; set; } = true;
    public bool Microphone { get; set; }
    /// <summary>Empty is the one that Windows uses.</summary>
    public string MicrophoneName { get; set; } = "";
    public bool Cursor { get; set; } = true;
    /// <summary>The graphics card packs the video.</summary>
    public bool Hardware { get; set; }
    /// <summary>Null is the usual folder.</summary>
    public string? Folder { get; set; }

    [JsonIgnore] public int GoodFps => Math.Clamp(Fps, Least, Most);
}

public sealed partial class Config
{
    public ScreenSettings ScreenRecording { get => field ??= new(); set; }
}
