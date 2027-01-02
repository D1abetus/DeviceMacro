using System.Collections.Concurrent;

namespace DeviceMacro.Core;

public interface ILaunchpadFinder : IUnitFinder<ILaunchpadLink>;

public interface ILaunchpadLink : IDisposable
{
    LaunchpadModel Model { get; }
    /// <summary>False once the device is unplugged.</summary>
    bool Present { get; }
    /// <summary>A short message: status, number and value. Comes on a thread that must not be kept waiting.</summary>
    event Action<byte, byte, byte>? Message;
    void Start();
    void Send(byte[] message);
    /// <summary>The next long message from the device, or null when none comes in this many milliseconds.</summary>
    byte[]? Receive(int milliseconds);
}

/// <summary>What macro steps can do to the Launchpad.</summary>
public interface IPadControl : IPageControl
{
    /// <summary>Gives the pad that started this macro another look, or its own one back when it has that look already or the color is null.</summary>
    void Recolor(string slot, string? color, PadEffect effect);
    /// <summary>Shows an animation over the lights of the pads, so many rounds or until it is stopped with 0.</summary>
    void PlayShow(PadShow show, int rounds);
    /// <summary>Ends the animation with this id, or any when it is null.</summary>
    void StopShow(string? id = null);
    bool ShowRuns(string id);
}

/// <summary>Keeps a Launchpad connected, turns its pads into macros and lights them.</summary>
public sealed class LaunchpadSession : IDeviceSession, IPadControl, IDisposable
{
    const string NotFound = "Launchpad not found. Check its cable.";
    static readonly Rgb Running = new(255, 255, 255);

    readonly ILaunchpadFinder _finder;
    readonly MacroPlayer _player;
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    readonly ConcurrentQueue<(byte Status, byte Number, byte Value)> _messages = new();
    readonly Lock _lock = new();
    readonly long _start = Environment.TickCount64;
    volatile bool _quit, _again, _stealth, _off;

    public string Device { get; }
    public bool Off
    {
        get => _off;
        set { _off = value; _wake.Set(); }
    }

    // Guarded by the lock.
    LaunchpadSetup _setup;
    string _page;
    /// <summary>Looks that macros gave to pads, each with the look the pad had then. Editing the pad ends it.</summary>
    readonly Dictionary<string, (PadLook Own, PadLook Now)> _looks = [];
    /// <summary>Pads whose running macro changed their look, which shows instead of white.</summary>
    readonly HashSet<string> _recolored = [];

    /// <summary>Rings and lines sent out by pressed pads, each on its own page.</summary>
    readonly Ripples _ripples = new();
    const double RippleSeconds = 0.9, RippleReach = 12, RippleWidth = 1.3;

    /// <summary>The macro started by each pad that is down. The page may change before the pad comes up.</summary>
    readonly Dictionary<(int, int), string> _held = [];

    public event Action<SessionStatus>? StatusChanged;
    public event Action<PadPlace>? PadPressed;
    /// <summary>Another page is open, or stealth went on or off.</summary>
    public event Action? ViewChanged;
    /// <summary>Technical details for the log.</summary>
    public event Action<string>? Detail;

    /// <summary>The connected Launchpad, or the last one that was.</summary>
    public LaunchpadModel? Model { get; private set; }
    readonly ConcurrentQueue<(Action<PadMemory> Run, TaskCompletionSource Done)> _jobs = new();

    public SessionStatus Status { get; private set; } = new(false, "Looking for the Launchpad", false);
    public bool Stealth => _stealth;
    public string Page { get { lock (_lock) return _page; } }

    public LaunchpadSession(ILaunchpadFinder finder, MacroPlayer player, LaunchpadSetup setup, string device = DeviceIds.Launchpad)
    {
        Device = device;
        (_finder, _player, _setup, _page) = (finder, player, setup, setup.Pages[0].Id);
        _thread = new Thread(Loop) { IsBackground = true, Name = "Launchpad" };
    }

    public void Start() => _thread.Start();

    public void LookNow() => _wake.Set();

    public void Reconnect()
    {
        _again = true;
        _wake.Set();
    }

    public void SetUp(LaunchpadSetup setup)
    {
        bool moved;
        lock (_lock)
        {
            _setup = setup;
            moved = !setup.Pages.Any(p => p.Id == _page);
            if (moved) _page = setup.Pages[0].Id;
        }
        if (moved) ViewChanged?.Invoke();
        _wake.Set();
    }

    /// <summary>Another profile starts on its first page, with its own colors.</summary>
    public void StartOver()
    {
        ResetLooks();
        string first;
        lock (_lock) first = _setup.Pages[0].Id;
        GoToPage(first);
    }

    public void ResetLooks()
    {
        lock (_lock) _looks.Clear();
    }

    public bool HasPage(string page)
    {
        lock (_lock) return page is PadPage.Next or PadPage.Previous || _setup.Pages.Any(p => p.Id == page);
    }

    public void GoToPage(string page)
    {
        lock (_lock)
        {
            var ids = _setup.Pages.Select(p => p.Id).ToList();
            if (page is PadPage.Next or PadPage.Previous)
                page = ids[(ids.IndexOf(_page) + (page == PadPage.Next ? 1 : ids.Count - 1)) % ids.Count];
            if (page == _page) return;
            if (!ids.Contains(page)) throw new InvalidOperationException("That page does not exist in this profile.");
            _page = page;
        }
        _wake.Set();
        ViewChanged?.Invoke();
    }

    public void ToggleStealth()
    {
        _stealth = !_stealth;
        _wake.Set();
        ViewChanged?.Invoke();
    }

    public void Recolor(string slot, string? color, PadEffect effect)
    {
        if (!slot.StartsWith(MacroPlayer.Slot(Device, "")) || PadPlace.Parse(MacroPlayer.PlainSlot(slot)[(Device.Length + 1)..]) is not { } place)
            throw new InvalidOperationException("Only a macro on a Launchpad pad can change the pad's color.");
        lock (_lock)
        {
            slot = MacroPlayer.PlainSlot(slot);
            var own = OwnLook(place);
            var now = LookNow(slot, own);
            if (color == null || now.Effect == effect && now.Color.Equals(color, StringComparison.OrdinalIgnoreCase)) _looks.Remove(slot);
            else _looks[slot] = (own, own with { Color = color, Effect = effect });
            _recolored.Add(slot);
        }
        _wake.Set();
    }

    volatile Playing? _show;
    sealed record Playing(PadShow Show, int Rounds, long Since)
    {
        public Dictionary<string, string>? Now => Show.FrameAt(Environment.TickCount64 - Since, Rounds) is { } i ? Show.Frames[i] : null;
    }

    public void PlayShow(PadShow show, int rounds)
    {
        _show = new(show.Copy(), rounds, Environment.TickCount64);
        _wake.Set();
    }

    public void StopShow(string? id = null)
    {
        if (id == null || _show?.Show.Id == id) _show = null;
        _wake.Set();
    }

    public bool ShowRuns(string id) => _show is { } s && s.Show.Id == id && s.Now != null;

    /// <summary>What the music shows.</summary>
    public ILightFeed? Feed { get; init; }

    /// <summary>A bar for each column, from the bottom up.</summary>
    internal static Rgb MusicAt(PadPage page, IReadOnlyList<double> bands, int x, int y)
    {
        const int size = PadPlace.Size - 1;
        if (x == size || y == 0 || bands.Count == 0) return Rgb.Black;
        int from = x * bands.Count / size, to = Math.Max(from + 1, (x + 1) * bands.Count / size);
        double level = Enumerable.Range(from, to - from).Max(i => bands[Math.Min(i, bands.Count - 1)]), up = size - y;
        if (!Rgb.TryParse(page.MusicLow, out var low)) low = new(34, 197, 94);
        if (!Rgb.TryParse(page.MusicHigh, out var high)) high = new(239, 68, 68);
        return LightRenderer.Mix(low, high, up / (size - 1)).Scale(Math.Clamp(level * size - up, 0, 1));
    }

    PadLook OwnLook(PadPlace p) => _setup.Pages.FirstOrDefault(x => x.Id == p.Page)?.Pads.GetValueOrDefault(p.Key) ?? new();

    PadLook LookNow(string slot, PadLook own) => _looks.TryGetValue(slot, out var l) && l.Own == own ? l.Now : own;

    /// <summary>The color of a pad right now, also while no Launchpad is connected. Stealth is left to the caller.</summary>
    public Rgb ColorOf(PadPlace p)
    {
        var color = PlainColorOf(p);
        if (!_ripples.Any) return color;
        var rings = _ripples.Now(RippleSeconds).Where(r => r.Place == p.Page);
        return Ripples.Over(color, rings, p.X, p.Y, RippleSeconds, RippleReach, RippleWidth, Environment.TickCount64);
    }

    Rgb PlainColorOf(PadPlace p)
    {
        string slot = MacroPlayer.Slot(Device, p.Id);
        if (_show is { } show && show.Now is { } image)
        {
            if (image.TryGetValue(p.Key, out var hex) && Rgb.TryParse(hex, out var drawn)) return drawn;
            if (!show.Show.Over) return Rgb.Black;
        }
        lock (_lock)
        {
            if (Feed is { } feed && _setup.Pages.FirstOrDefault(x => x.Id == p.Page) is { Music: true } page && !p.IsRound) return MusicAt(page, feed.Bands, p.X, p.Y);
            var look = LookNow(slot, OwnLook(p));
            if (PadLights.IsDark(look.Effect)) return Rgb.Black;
            return !_recolored.Contains(slot) && _player.IsRunning(slot) ? Running
                : PadLights.At(look, p.X, p.Y, (Environment.TickCount64 - _start) / 1000.0);
        }
    }

    /// <summary>Runs work on the Launchpad's own memory. The pads and lights rest meanwhile.</summary>
    public Task UseMemory(Action<PadMemory> work)
    {
        if (!Status.Connected) return Task.FromException(new PadMemoryException("Connect the Launchpad first."));
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _jobs.Enqueue((work, done));
        _wake.Set();
        return done.Task;
    }

    void RunJobs(ILaunchpadLink link)
    {
        foreach (string slot in _held.Values) _player.Release(slot);
        _held.Clear();
        // Custom modes are not there while programs light the pads.
        link.Send(link.Model.Leave());
        Thread.Sleep(50);
        while (_jobs.TryDequeue(out var job))
        {
            try
            {
                job.Run(new PadMemory(link.Model, link.Send, link.Receive, text => Detail?.Invoke(text)));
                job.Done.SetResult();
            }
            catch (Exception e) { job.Done.SetException(e); }
        }
        link.Send(link.Model.Enter());
        Thread.Sleep(50);
        // Pads pressed meanwhile sent what the custom mode says.
        _messages.Clear();
    }

    void SetStatus(bool connected, string text, bool present)
    {
        var s = new SessionStatus(connected, text, present);
        if (s == Status) return;
        Status = s;
        StatusChanged?.Invoke(s);
    }

    void Loop()
    {
        while (!_quit)
        {
            if (_off)
            {
                SetStatus(false, SessionStatus.OffText, true);
                _wake.WaitOne();
                continue;
            }
            _again = false;
            ILaunchpadLink? link = null;
            int wait = 3000;
            try
            {
                link = _finder.Open(out string problem);
                if (link == null) SetStatus(false, problem.Length > 0 ? problem : NotFound, problem.Length > 0);
                else
                {
                    Drive(link);
                    wait = 500; // Long enough for Windows to notice an unplugged device.
                }
            }
            catch (Exception e)
            {
                Detail?.Invoke($"Launchpad connection failed: {e}");
                SetStatus(false, $"Lost the Launchpad: {e.Message}", link?.Present == true);
            }
            finally
            {
                _held.Clear();
                _player.StopAll(Device);
                while (_jobs.TryDequeue(out var job)) job.Done.SetException(new PadMemoryException("The Launchpad was disconnected."));
                try { link?.Dispose(); }
                catch (Exception e) { Detail?.Invoke($"Closing the Launchpad failed: {e.Message}"); }
            }
            if (!_quit && !_again && !_off) _wake.WaitOne(wait);
        }
    }

    void Drive(ILaunchpadLink link)
    {
        var model = link.Model;
        void Keep(byte status, byte number, byte value)
        {
            _messages.Enqueue((status, number, value));
            _wake.Set();
        }
        _messages.Clear();
        link.Message += Keep;
        try
        {
            link.Start();
            link.Send(model.Enter());
            Thread.Sleep(50);
            Model = model;
            SetStatus(true, model.Name, true);
            var shown = new Dictionary<(int, int), Rgb>();
            long seen = Environment.TickCount64, check = seen;
            while (!_quit && !_again && !_off)
            {
                long now = Environment.TickCount64;
                // A long gap means the PC slept, and the Launchpad may have forgotten its setup.
                if (now - seen > 10_000) _again = true;
                seen = now;
                if (now - check > 1500)
                {
                    check = now;
                    if (!link.Present) return;
                }
                if (!_jobs.IsEmpty)
                {
                    RunJobs(link);
                    shown.Clear();
                    seen = Environment.TickCount64;
                }
                while (_messages.TryDequeue(out var m))
                    if (model.Decode(m.Status, m.Number, m.Value) is var (x, y, down)) OnPad(x, y, down);

                string page;
                int brightness;
                lock (_lock) (page, brightness) = (_page, _setup.Brightness);
                bool dark = _stealth;
                var changed = new List<(int, int, Rgb)>();
                foreach (var (x, y) in PadPlace.All)
                {
                    var color = dark ? Rgb.Black : model.Dim(ColorOf(new(page, x, y)), brightness);
                    // The first round sets every light, because the device may still show something else.
                    if (shown.TryGetValue((x, y), out var old) && old == color) continue;
                    shown[(x, y)] = color;
                    changed.Add((x, y, color));
                }
                foreach (var message in model.Lights(changed)) link.Send(message);
                _wake.WaitOne(1000 / PadLights.FramesPerSecond);
            }
            foreach (var message in model.Lights([.. PadPlace.All.Select(p => (p.X, p.Y, Rgb.Black))])) link.Send(message);
            link.Send(model.Leave());
        }
        finally { link.Message -= Keep; }
    }

    void OnPad(int x, int y, bool down)
    {
        if (!down)
        {
            if (_held.Remove((x, y), out var started)) _player.Release(started);
            return;
        }
        PadPlace place;
        Macro? macro;
        lock (_lock)
        {
            place = new(_page, x, y);
            _setup.Buttons.TryGetValue(place.Id, out macro);
            var look = LookNow(MacroPlayer.Slot(Device, place.Id), OwnLook(place));
            if (PadLights.Sends(look.Effect) is { } shape && Rgb.TryParse(look.Color, out var color)) _ripples.Add(x, y, color, place.Page, shape);
        }
        PadPressed?.Invoke(place);
        if (macro == null) return;
        string slot = MacroPlayer.Slot(Device, place.Id);
        if (!_player.IsRunning(slot)) lock (_lock) _recolored.Remove(slot);
        _held[(x, y)] = slot;
        _player.Press(slot, macro, pad: true);
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread.IsAlive) _thread.Join(3000);
    }
}
