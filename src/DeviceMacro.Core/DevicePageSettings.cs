namespace DeviceMacro.Core;

/// <summary>How the pages of devices look and what they tell.</summary>
public sealed partial class Config
{
    /// <summary>The lights show faintly in the picture also where buttons are chosen.</summary>
    public bool LightsInPictures { get; set; }
    /// <summary>No small notice at the edge of the screen when the profile or the speed of a mouse changes.</summary>
    public bool NoChangeNotices { get; set; }
    /// <summary>No notice when something new is plugged in.</summary>
    public bool NoNewDeviceNotices { get; set; }
    /// <summary>What has been plugged in, so that each device is told about only once. Null until the first look.</summary>
    public List<string>? SeenDevices { get; set; }
}
