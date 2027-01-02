using System.Collections.Concurrent;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Macros that start by themselves when something happens on the computer.</summary>
public sealed partial class AppModel
{
    const string EventSlot = "event";
    readonly EventWatch? _events;
    readonly DispatcherTimer _eventTimer;
    /// <summary>What last started a macro, by its id. For the bar at the top, which can ask on any thread.</summary>
    readonly ConcurrentDictionary<string, string> _eventTexts = [];
    bool _looking;

    /// <summary>Null where events can't be seen.</summary>
    public IEventSource? Events { get; }

    /// <summary>Nothing is looked at until some macro has an event.</summary>
    void WatchEvents() => _eventTimer.IsEnabled = _events != null && !_disposed && Config.Macros.Any(m => m.Events?.Any(e => e.On) == true);

    /// <summary>The devices of this app that have been here, for choosing one.</summary>
    public IEnumerable<(string Device, string Name)> KnownDevices => ProfileParts.Where(p => p.Part is not (DeviceIds.MacroPad or DeviceIds.Sound or DeviceIds.Voice));

    /// <summary>Starts the macros whose event has happened since the last look.</summary>
    internal async Task LookAtEvents(long? now = null)
    {
        // A slow drive can take longer than the time between two looks.
        if (_events == null || _looking || _disposed) return;
        _looking = true;
        try
        {
            var events = Config.Macros.SelectMany(m => (m.Events ?? []).Where(e => e.On).Select(e => (m.Id, e.Copy()))).ToList();
            var connected = Devices.ToDictionary(d => d.Device, d => d.Off ? (bool?)null : d.Status.Connected);
            var busy = Running.Where(r => !r.OnlySound).Select(r => r.Id).ToHashSet();
            bool aside = Recorder.Aside || Recorder.State == RecorderState.Recording;
            var found = await Task.Run(() => _events.Look(events, connected, busy, aside, now ?? Environment.TickCount64));
            if (_disposed) return;
            foreach (var (id, e) in found) StartBy(id, e);
        }
        catch (Exception e) { Log.Once($"Events not read: {e.Message}"); }
        finally { _looking = false; }
    }

    void StartBy(string id, MacroEvent e)
    {
        if (Config.FindMacro(id) is not { } macro) return;
        string what = MacroText.Event(e);
        Log.Macro($"Playing \"{macro.Name}\", because {what}");
        _eventTexts[id] = what;
        var copy = macro.Copy();
        copy.Repeat = RepeatMode.Once;
        _player.Press(MacroPlayer.Slot(EventSlot, id), copy);
    }
}
