namespace DeviceMacro.Core;

/// <summary>What ImageMacro does with an image that is pasted or dropped while another one is open.</summary>
public enum ImageAdd { Ask, Tab, Expand, Keep }

public sealed partial class Config
{
    public ImageAdd ImageAdd { get; set; }
    /// <summary>The shortcuts of ImageMacro that the person has changed, by what they do. An empty one was taken away.</summary>
    public Dictionary<string, string> ImageKeys { get; set; } = [];
}
