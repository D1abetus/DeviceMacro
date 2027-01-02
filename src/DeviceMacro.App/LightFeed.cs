using DeviceMacro.Core;
using NAudio.CoreAudioApi;

namespace DeviceMacro.App;

/// <summary>What the lights show of this computer. Nothing is measured while no light asks.</summary>
sealed class LightFeed(ILoadMeter? load, SoundMeter? sound) : ILightFeed, IDisposable
{
    const int VolumeMs = 150;
    readonly Lock _lock = new();
    long _asked;
    Task? _asking;
    double? _volume;
    /// <summary>The timers that run now. Replaced as a whole.</summary>
    volatile IReadOnlyList<DeckTally> _timers = [];
    volatile bool _batteryLow;

    /// <summary>Tells the volume of Windows from 0 to 1, or null when it can't be told.</summary>
    internal Func<double?> AskVolume { get; init; } = WindowsVolume;
    internal Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.Now;

    public IReadOnlyList<double> Bands => sound?.Bands ?? [];
    public bool BatteryLow { get => _batteryLow; set => _batteryLow = value; }

    public void UseTimers(IEnumerable<DeckTally> all) => _timers = [.. all.Where(t => t is { Since: not null, Seconds: > 0 })];

    public double? Meter(KeyMeter what) => what switch
    {
        KeyMeter.Volume => Volume(),
        KeyMeter.Timer => Timer(),
        KeyMeter.Cpu => load?.Value(Load.Cpu) / 100.0,
        KeyMeter.Gpu => load?.Value(Load.Gpu) / 100.0,
        KeyMeter.Ram => load?.Value(Load.Ram) / 100.0,
        _ => null
    };

    /// <summary>What is left of the timer that ends first.</summary>
    double? Timer()
    {
        var now = Now();
        var first = _timers.Where(t => !t.IsOver(now)).MinBy(t => t.Seconds * 1000L - t.Passed(now));
        return first == null ? null : 1 - first.Passed(now) / (first.Seconds * 1000.0);
    }

    double? Volume()
    {
        lock (_lock)
        {
            if (_asking is not { IsCompleted: false } && Environment.TickCount64 - _asked > VolumeMs)
            {
                _asked = Environment.TickCount64;
                // Windows can take its time, and the lights must not wait for it.
                _asking = Task.Run(() =>
                {
                    double? now = null;
                    try { now = AskVolume(); }
                    catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException or InvalidOperationException) { }
                    lock (_lock) _volume = now;
                });
            }
            return _volume;
        }
    }

    static double? WindowsVolume()
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var device = Sounds.Find("");
        using var volume = device.AudioEndpointVolume;
        return volume.Mute ? 0 : volume.MasterVolumeLevelScalar;
    }

    public void Dispose() => sound?.Dispose();
}
