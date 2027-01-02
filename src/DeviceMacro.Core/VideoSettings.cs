namespace DeviceMacro.Core;

public sealed partial class Config
{
    /// <summary>The shortcuts of VideoMacro that the person has changed, by what they do. An empty one was taken away.</summary>
    public Dictionary<string, string> VideoKeys { get; set; } = [];
    /// <summary>Moved clips of VideoMacro do not stick to the ends of others.</summary>
    public bool VideoLoose { get; set; }
    /// <summary>Texts and sounds of VideoMacro stay where they are when the clips under them move.</summary>
    public bool VideoApart { get; set; }
}
