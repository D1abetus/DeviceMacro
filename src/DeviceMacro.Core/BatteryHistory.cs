using System.Text.Json;

namespace DeviceMacro.Core;

/// <summary>How full a battery was at one moment.</summary>
public sealed record BatteryPoint(DateTime At, int Percent, bool Charging);

/// <summary>
/// The charge of each battery during the last days, and from it how long the battery lasts at the speed it is used. Kept in a file of its own on this computer.
/// </summary>
public sealed class BatteryHistory(string? file)
{
    public const int Days = 14;
    const int UsedDays = 7, MostPoints = 600;
    /// <summary>Levels jump up by this much by themselves. More than that means it was charged, maybe while this app did not run.</summary>
    const int Jump = 5;
    /// <summary>Devices tell a new level now and then, and some go back and forth between two.</summary>
    static readonly TimeSpan Least = TimeSpan.FromMinutes(5);
    static readonly TimeSpan LeastKnown = TimeSpan.FromHours(2);
    const int LeastDrop = 5;

    readonly Dictionary<string, List<BatteryPoint>> _all = Load(file);

    static Dictionary<string, List<BatteryPoint>> Load(string? file)
    {
        try
        {
            if (file != null && File.Exists(file))
                return JsonSerializer.Deserialize(File.ReadAllText(file), ConfigJson.Default.DictionaryStringListBatteryPoint)?.Where(d => d.Value != null)
                    .ToDictionary(d => d.Key, d => d.Value.Where(p => p != null).OrderBy(p => p.At).ToList()) ?? [];
        }
        // It only starts over.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return [];
    }

    public IReadOnlyList<BatteryPoint> Of(string device) => _all.GetValueOrDefault(device) ?? [];

    /// <summary>True when the level was new and was kept.</summary>
    public bool Add(string device, BatteryLevel level, DateTime now)
    {
        if (!_all.TryGetValue(device, out var points)) _all[device] = points = [];
        if (points is [.., var last])
        {
            if (last.At > now) return false; // the clock was turned back
            bool same = last.Percent == level.Percent && last.Charging == level.Charging;
            if (same || last.Charging == level.Charging && now - last.At < Least && Math.Abs(last.Percent - level.Percent) < Jump) return false;
        }
        points.Add(new(now, level.Percent, level.Charging));
        points.RemoveAll(p => p.At < now.AddDays(-Days));
        if (points.Count > MostPoints) points.RemoveRange(0, points.Count - MostPoints);
        if (file != null) SafeFile.Write(file, JsonSerializer.Serialize(_all, ConfigJson.Default.DictionaryStringListBatteryPoint));
        return true;
    }

    /// <summary>How long the battery lasts from now, when it is used like during the last days. Null while it is charged, and while too little is known.</summary>
    public TimeSpan? Left(string device, BatteryLevel now, DateTime at)
    {
        if (now.Charging) return null;
        var points = Of(device).Where(p => p.At >= at.AddDays(-UsedDays)).ToList();
        double drop = 0;
        var time = TimeSpan.Zero;
        foreach (var (a, b) in points.Zip(points.Skip(1)))
        {
            if (a.Charging || b.Percent > a.Percent + Jump) continue;
            drop += a.Percent - b.Percent;
            time += b.At - a.At;
        }
        // The level has stayed the same since the last one.
        if (points is [.., { Charging: false } last]) time += at - last.At;
        return drop < LeastDrop || time < LeastKnown ? null : time * (now.Percent / drop);
    }
}
