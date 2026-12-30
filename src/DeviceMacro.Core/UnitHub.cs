namespace DeviceMacro.Core;

/// <summary>A device that is plugged in.</summary>
/// <param name="Key">What no other device has. It begins with @ when it comes only from the place where the device is, and so can change.</param>
/// <param name="Model">What its model is called.</param>
public sealed record Unit(string Key, string Model)
{
    /// <summary>Whether a key belongs to the device itself, and not to its place.</summary>
    public static bool IsSure(string key) => !key.StartsWith('@');
}

/// <summary>Finds the devices of one kind.</summary>
public interface IUnitFinder<TLink> where TLink : class, IDisposable
{
    /// <summary>Opens the first one, or returns null. The problem is empty when none is connected.</summary>
    TLink? Open(out string problem);
    /// <summary>All that are connected, without opening them. Null when only one of the kind can be used at a time.</summary>
    IReadOnlyList<Unit>? Units() => null;
    /// <summary>Opens the one that has this key.</summary>
    TLink? Open(string key, out string problem) => Open(out problem);
}

/// <summary>Tells the devices of one kind apart by what Windows knows of them.</summary>
public sealed class UnitHub<TLink> : IDeviceHub where TLink : class, IDisposable
{
    readonly IUnitFinder<TLink> _finder;
    readonly string _first;
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    readonly Lock _lock = new();
    volatile bool _quit;

    // Guarded by the lock.
    readonly List<(string Key, string Id, string Model)> _known = [];
    readonly Dictionary<string, string> _here = [];

    internal static int Often { get; set; } = 3000;

    public event Action<string, string>? Found;
    public event Action<string>? Ready;
    public event Action<string, string>? Moved;
    public event Action<string>? Detail;

    /// <param name="first">The id of the first device of the kind.</param>
    public UnitHub(IUnitFinder<TLink> finder, string first)
    {
        (_finder, _first) = (finder, first);
        _thread = new Thread(Loop) { IsBackground = true, Name = $"Devices like {first}" };
    }

    public void Start() => _thread.Start();

    public void Bind(string key, string id, string model)
    {
        lock (_lock)
        {
            _known.RemoveAll(k => k.Id == id);
            _known.Add((key, id, model));
        }
        _wake.Set();
    }

    public void LookNow() => _wake.Set();

    void Loop()
    {
        while (!_quit)
        {
            try { Look(); }
            catch (Exception e) { Detail?.Invoke($"Looking for devices failed: {e.Message}"); }
            if (!_quit) _wake.WaitOne(Often);
        }
    }

    void Look()
    {
        var units = (_finder.Units() ?? []).DistinctBy(u => u.Key).ToList();
        var (ready, moved, found) = (new List<string>(), new List<(string Id, string Key)>(), new List<Unit>());
        lock (_lock)
        {
            foreach (string gone in _here.Keys.Except(units.Select(u => u.Key)).ToList()) _here.Remove(gone);
            var fresh = units.Where(u => !_here.ContainsKey(u.Key)).ToList();
            void Here(Unit u, string id)
            {
                _here[u.Key] = id;
                ready.Add(id);
            }
            foreach (var u in fresh.ToList())
                if (_known.FirstOrDefault(k => k.Key == u.Key).Id is { } id && !_here.ContainsValue(id))
                {
                    Here(u, id);
                    fresh.Remove(u);
                }
            foreach (var u in fresh)
            {
                // It was in another place before, unless both have a number of their own.
                int at = _known.FindIndex(k => k.Model == u.Model && !_here.ContainsValue(k.Id) && !(Unit.IsSure(k.Key) && Unit.IsSure(u.Key)));
                if (at < 0)
                {
                    found.Add(u);
                    continue;
                }
                var known = _known[at];
                Here(u, known.Id);
                // A number of its own is kept, because it is better than a place.
                if (Unit.IsSure(known.Key)) continue;
                _known[at] = known with { Key = u.Key };
                moved.Add((known.Id, u.Key));
            }
        }
        foreach (var (id, key) in moved) Moved?.Invoke(id, key);
        foreach (string id in ready) Ready?.Invoke(id);
        foreach (var u in found) Found?.Invoke(u.Key, u.Model);
    }

    /// <summary>Opens only the device that has this id.</summary>
    public TLink? Open(string id, out string problem)
    {
        string? key;
        lock (_lock) key = _here.FirstOrDefault(h => h.Value == id).Key;
        if (key != null) return _finder.Open(key, out problem);
        problem = "";
        // The finder can know why there is none.
        if (id == _first && _finder.Units() is { Count: 0 }) _finder.Open(out problem)?.Dispose();
        return null;
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread.IsAlive) _thread.Join(3000);
    }
}

// Each of these is a finder that knows only one device.
sealed class OneBox(UnitHub<IBoxLink> hub, string id) : IBoxFinder
{
    public IBoxLink? Open(out string problem) => hub.Open(id, out problem);
}

sealed class OneDeck(UnitHub<IDeckLink> hub, string id) : IDeckFinder
{
    public IDeckLink? Open(out string problem) => hub.Open(id, out problem);
}

sealed class OneLaunchpad(UnitHub<ILaunchpadLink> hub, string id) : ILaunchpadFinder
{
    public ILaunchpadLink? Open(out string problem) => hub.Open(id, out problem);
}

sealed class OneKeyboard(UnitHub<IKeyboardLink> hub, IKeyboardFinder all, string id) : IKeyboardFinder
{
    public bool Present { get; private set; }

    public IKeyboardLink? Open(out string reason)
    {
        var link = hub.Open(id, out reason);
        Present = link != null || reason.Length > 0 && (DeviceIds.KindOf(id) != id || all.Present);
        return link;
    }
}

public static class UnitHubs
{
    /// <summary>What finds only the device with this id, or the finder itself while its kind can have only one.</summary>
    public static IBoxFinder For(this IBoxFinder all, IDeviceHub? hub, string id) => hub is UnitHub<IBoxLink> h ? new OneBox(h, id) : all;
    public static IDeckFinder For(this IDeckFinder all, IDeviceHub? hub, string id) => hub is UnitHub<IDeckLink> h ? new OneDeck(h, id) : all;
    public static ILaunchpadFinder For(this ILaunchpadFinder all, IDeviceHub? hub, string id) => hub is UnitHub<ILaunchpadLink> h ? new OneLaunchpad(h, id) : all;
    public static IKeyboardFinder For(this IKeyboardFinder all, IDeviceHub? hub, string id) => hub is UnitHub<IKeyboardLink> h ? new OneKeyboard(h, all, id) : all;

    /// <summary>Null when the finder can't tell the devices apart.</summary>
    public static IDeviceHub? Hub<TLink>(this IUnitFinder<TLink> all, string first) where TLink : class, IDisposable => all.Units() == null ? null : new UnitHub<TLink>(all, first);
}
