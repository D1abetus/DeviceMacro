namespace DeviceMacro.Core;

/// <summary>What a family of Logitech devices shares: how its models are known.</summary>
/// <param name="ByProduct">The model with this id on USB or on the radio, or null for another device.</param>
/// <param name="ByName">The model by the name that the device tells, or null for another device.</param>
/// <param name="Places">How many devices a receiver can have.</param>
public sealed record HidppFamily(string First, Func<int, string?> ByProduct, Func<string, string?> ByName, int Places);

/// <summary>
/// Tells the devices of one family apart, so that each has a session of its own. It looks for new ones and asks each for the number that
/// no other device has. A session gets only its own device from <see cref="For"/>, and nobody asks a device that a session is using.
/// </summary>
public sealed class HidppHub : IDisposable
{
    /// <summary>One cable, or one place in a receiver.</summary>
    readonly record struct Spot(int Product, string Plug, byte Place);

    sealed class Held
    {
        public int? Paired;
        public string? Serial, Key, Asleep;
        public long Order;
    }

    static readonly TimeSpan Often = TimeSpan.FromSeconds(3), Seldom = TimeSpan.FromSeconds(30);

    readonly IMouseFinder _finder;
    readonly HidppFamily _family;
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    readonly Lock _lock = new();
    readonly Dictionary<Spot, Held> _spots = [];
    readonly Dictionary<string, (string Id, string Model)> _known = [];
    HashSet<(int, string)> _seen = [];
    string _problem = "";
    long _order;
    DateTime _looked;
    volatile bool _quit, _now;

    /// <summary>A device that has no id yet: its own number, and its model. Answer with <see cref="Bind"/>.</summary>
    public event Action<string, string>? Found;
    /// <summary>The device with this id is here, or has come in another way.</summary>
    public event Action<string>? Ready;
    public event Action<string>? Detail;

    public HidppHub(IMouseFinder finder, HidppFamily family)
    {
        (_finder, _family) = (finder, family);
        _thread = new Thread(Loop) { IsBackground = true, Name = $"Devices like {family.First}" };
    }

    public void Start() => _thread.Start();

    /// <summary>From now on the device with this number of its own has this id.</summary>
    public void Bind(string key, string id, string model)
    {
        bool here;
        lock (_lock)
        {
            _known[key] = (id, model);
            here = _spots.Values.Any(s => s.Key == key);
        }
        if (here) Ready?.Invoke(id);
    }

    /// <summary>Looks at once, for example when a mouse was just paired.</summary>
    public void LookNow()
    {
        _now = true;
        _wake.Set();
    }

    /// <summary>Finds only the device that has this id.</summary>
    public IMouseFinder For(string id) => new Own(this, id);

    void Loop()
    {
        while (!_quit)
        {
            try { if (IsNeeded()) Look(); }
            catch (Exception e) { Detail?.Invoke($"Looking for devices failed: {e.Message}"); }
            if (!_quit) _wake.WaitOne(Often);
        }
    }

    /// <summary>Opening the receivers again and again is left out while nothing has changed.</summary>
    bool IsNeeded()
    {
        if (_now || DateTime.UtcNow - _looked > Seldom || _finder.Look() is not { } here || !_seen.SetEquals(here)) return true;
        lock (_lock) return _problem.Length > 0 || _spots.Values.All(s => s.Key == null) || _spots.Values.Any(s => s.Asleep != null);
    }

    void Look()
    {
        _now = false;
        _looked = DateTime.UtcNow;
        _seen = [.. _finder.Look() ?? []];
        var links = _finder.Open(out string problem);
        try
        {
            Prune(links);
            lock (_lock) _problem = problem;
            foreach (var link in links)
            {
                bool started = false;
                foreach (byte place in Places(link))
                {
                    if (_quit) return;
                    var spot = SpotOf(link, place);
                    lock (_lock) if (!link.IsReceiver && _spots.GetValueOrDefault(spot)?.Key != null) continue;
                    var channel = new HidppChannel(link, place);
                    link.Report += channel.OnReport;
                    try
                    {
                        if (!started) link.Start();
                        started = true;
                        Identify(spot, link, channel);
                    }
                    catch (HidppException e) { Detail?.Invoke(e.Message); }
                    catch (Exception e) when (e is IOException or ObjectDisposedException or TimeoutException) { Detail?.Invoke($"Not identified: {e.Message}"); }
                    finally { link.Report -= channel.OnReport; }
                }
            }
        }
        finally
        {
            foreach (var l in links) l.Dispose();
        }
    }

    IEnumerable<byte> Places(IHidppLink link) => link.IsReceiver ? Enumerable.Range(1, _family.Places).Select(p => (byte)p) : [HidppChannel.Cable];

    static Spot SpotOf(IHidppLink link, byte place) => new(link.Product, link.Plug, place);

    /// <summary>Forgets what was behind cables and receivers that are gone.</summary>
    void Prune(IReadOnlyList<IHidppLink> links)
    {
        var here = links.SelectMany(l => Places(l).Select(p => SpotOf(l, p))).ToHashSet();
        lock (_lock)
            foreach (var gone in _spots.Keys.Where(s => !here.Contains(s)).ToList()) _spots.Remove(gone);
    }

    void Identify(Spot spot, IHidppLink link, HidppChannel channel)
    {
        Held? held;
        lock (_lock) held = _spots.GetValueOrDefault(spot);
        // The receiver itself answers these, so they disturb nobody who uses the device.
        int? paired = link.IsReceiver ? channel.PairedModel() : null;
        string? model = _family.ByProduct(link.IsReceiver ? paired ?? 0 : link.Product);
        if (paired != null && model == null)
        {
            Drop(spot);
            return;
        }
        string? serial = paired == null ? null : channel.ReadSerial();
        if (held?.Key != null)
        {
            if (paired == null || paired == held.Paired && (serial == null || serial == held.Serial)) return;
            Drop(spot); // another device has been paired in its place
        }

        string? unit = null;
        try
        {
            if (_family.ByName(channel.ReadName()) is not { } named)
            {
                Drop(spot);
                return;
            }
            model = named;
            unit = channel.ReadUnit();
        }
        catch (HidppException e) when (e.Unreachable)
        {
            bool known;
            lock (_lock)
            {
                known = serial != null && _known.ContainsKey(serial);
                if (!known && model != null) _spots[spot] = new() { Paired = paired, Serial = serial, Asleep = model };
                else if (!known) _spots.Remove(spot);
            }
            if (!known) return;
        }
        catch (HidppException e) when (model != null) { Detail?.Invoke($"The number of the {model} not read: {e.Message}"); }

        string key;
        string? id;
        lock (_lock)
        {
            key = new[] { unit, serial }.FirstOrDefault(k => k != null && _known.ContainsKey(k)) ?? unit ?? serial ?? Guess(spot, model!);
            id = _known.TryGetValue(key, out var k) ? k.Id : null;
            _spots[spot] = new() { Paired = paired, Serial = serial, Key = key, Order = ++_order };
        }
        Detail?.Invoke($"{model} is {id ?? "new"}, unit {unit ?? "not told"}, serial {serial ?? "not told"}, {(link.IsReceiver ? $"place {spot.Place} of receiver" : "cable")} {spot.Product:X4}");
        if (id != null) Ready?.Invoke(id);
        else Found?.Invoke(key, model!);
    }

    /// <summary>For a device that has no number of its own: the only one of its model, or else the plug tells them apart.</summary>
    string Guess(Spot spot, string model)
    {
        string byPlug = $"{model}@{spot.Plug}/{spot.Place}";
        if (_known.ContainsKey(byPlug)) return byPlug;
        // One device can be on its cable and behind a receiver, but never twice on the same kind.
        var taken = _spots.Where(s => s.Key != spot && (s.Key.Place == HidppChannel.Cable) == (spot.Place == HidppChannel.Cable)).Select(s => s.Value.Key).ToHashSet();
        var free = _known.Where(k => k.Value.Model == model && !taken.Contains(k.Key)).Select(k => k.Key).ToList();
        if (free.Count == 1) return free[0];
        return free.Count == 0 && !taken.Contains(model) && !_known.ContainsKey(model) ? model : byPlug;
    }

    void Drop(Spot spot)
    {
        lock (_lock) _spots.Remove(spot);
    }

    /// <summary>What to say about a device that has not been identified.</summary>
    string TextFor(string id)
    {
        lock (_lock)
        {
            string? ModelOf(string i) => _known.Values.FirstOrDefault(k => k.Id == i).Model;
            bool IsHere(string i) => _spots.Values.Any(s => s.Key != null && _known.GetValueOrDefault(s.Key).Id == i);
            string? own = ModelOf(id);
            foreach (string model in _spots.Values.Select(s => s.Asleep).OfType<string>())
            {
                // Which of them it is shows only when it wakes up.
                string? first = _known.Values.Where(k => k.Model == model && !IsHere(k.Id)).Select(k => k.Id).FirstOrDefault();
                if (first == id || first == null && own == null) return "The mouse is asleep or off. Move it to wake it up.";
            }
            return id == _family.First ? _problem : "";
        }
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread.IsAlive) _thread.Join(3000);
    }

    sealed class Own(HidppHub hub, string id) : IMouseFinder
    {
        List<(Spot Spot, long Order)> Mine()
        {
            lock (hub._lock) return [.. hub._spots.Where(s => s.Value.Key is { } key && hub._known.GetValueOrDefault(key).Id == id).Select(s => (s.Key, s.Value.Order))];
        }

        public bool CablePresent => hub._finder.CablePresent && Mine().Any(m => m.Spot.Place == HidppChannel.Cable);

        public IReadOnlyList<IHidppLink> Open(out string problem)
        {
            problem = "";
            if (Mine().Count == 0)
            {
                problem = hub.TextFor(id);
                return [];
            }
            var links = hub._finder.Open(out _);
            hub.Prune(links);
            var mine = Mine();
            var chosen = new List<(IHidppLink Link, long Order)>();
            foreach (var link in links)
            {
                // The place where it was found last, when it is paired in two.
                var at = mine.Where(m => m.Spot.Product == link.Product && m.Spot.Plug == link.Plug && (m.Spot.Place == HidppChannel.Cable) == !link.IsReceiver).OrderByDescending(m => m.Order).ToList();
                if (at.Count == 0) link.Dispose();
                else chosen.Add((new Placed(link, at[0].Spot.Place), at[0].Order));
            }
            return [.. chosen.OrderBy(c => c.Link.IsReceiver).ThenByDescending(c => c.Order).Select(c => c.Link)];
        }
    }

    /// <summary>A receiver of which only one place is used.</summary>
    sealed class Placed(IHidppLink link, byte place) : IHidppLink
    {
        public bool IsReceiver => link.IsReceiver;
        public int Product => link.Product;
        public string Plug => link.Plug;
        public byte? Place => place;
        public event Action<byte[]>? Report { add => link.Report += value; remove => link.Report -= value; }
        public event Action? Lost { add => link.Lost += value; remove => link.Lost -= value; }
        public void Start() => link.Start();
        public void Write(byte[] report) => link.Write(report);
        public void Dispose() => link.Dispose();
    }
}
