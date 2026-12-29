namespace DeviceMacro.Core;

/// <summary>Decides when a battery is low enough to tell about: once at the chosen level and once more at half of it.</summary>
public sealed class BatteryWatch
{
    /// <summary>How far above the level a battery must be before a new warning, because the levels jump up and down a little.</summary>
    const int Slack = 5;
    readonly Dictionary<string, int> _told = [];

    /// <summary>True when the person should hear about this level now. An unknown level changes nothing, because devices sleep and wake up.</summary>
    public bool IsNews(string device, BatteryLevel? level, int warnAt)
    {
        if (level == null) return false;
        if (level.Charging || level.Percent > warnAt + Slack) _told.Remove(device);
        if (level.Charging || level.Percent > warnAt) return false;
        int step = level.Percent <= warnAt / 2 ? warnAt / 2 : warnAt;
        if (_told.TryGetValue(device, out int told) && told <= step) return false;
        _told[device] = step;
        return true;
    }

    public void Forget(string device) => _told.Remove(device);
}

public sealed partial class Config
{
    /// <summary>Devices whose low battery the person does not want to hear about.</summary>
    public List<string> BatteryWarningsOff { get; set; } = [];
    /// <summary>The percentage at which a battery is low.</summary>
    public int BatteryWarnAt { get; set => field = Math.Clamp(value, 5, 50); } = 20;
}
