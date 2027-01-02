namespace DeviceMacro.Core;

/// <summary>What ImageMacro does with an image that is pasted or dropped while another one is open.</summary>
public enum ImageAdd { Ask, Tab, Expand, Keep }

public sealed partial class Config
{
    public ImageAdd ImageAdd { get; set; }
    public bool ImageRulers { get; set; }
    public bool ImageGrid { get; set; }
    /// <summary>In pixels of the image.</summary>
    public int ImageGridSize { get; set; } = 50;
    /// <summary>What is moved sticks to edges, middles and guides.</summary>
    public bool ImageSnap { get; set; } = true;
    /// <summary>The ready sizes that were given a star, as the group and the name.</summary>
    public List<string> ImageSizes { get; set; } = [];
    /// <summary>Shortcuts that capture the screen in every program.</summary>
    public List<string> ScreenPartKeys { get; set; } = [];
    public List<string> ScreenAllKeys { get; set; } = [];
    public List<string> ScreenScrollKeys { get; set; } = [];
    /// <summary>The shortcuts of ImageMacro that the person has changed, by what they do. An empty one was taken away.</summary>
    public Dictionary<string, string> ImageKeys { get; set; } = [];
}
