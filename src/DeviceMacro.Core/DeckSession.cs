using System.Collections.Concurrent;

namespace DeviceMacro.Core;

public interface IDeckFinder : IUnitFinder<IDeckLink>;

public interface IDeckLink : IDisposable
{
    DeckModel Model { get; }
    /// <summary>False once the device is unplugged.</summary>
    bool Present { get; }
    /// <summary>Comes on a thread that must not be kept waiting.</summary>
    event Action<byte[]>? Report;
    void Start();
    void Write(byte[] message);
    void SetFeature(byte[] message);
}

/// <summary>Draws keys in the form that the model wants. Used from the session's thread.</summary>
public interface IDeckPainter
{
    byte[] Key(DeckModel model, DeckFace face);
    /// <summary>The strip or small display, with its parts side by side.</summary>
    byte[] Window(DeckModel model, IReadOnlyList<DeckFace> parts);
    /// <summary>Which image of an animation to show at a time in milliseconds, or null for a picture that stands still. Used from any thread.</summary>
    int? FrameOf(string image, long time) => null;
}

/// <summary>What macro steps can do to a device with pages.</summary>
public interface IPageControl
{
    string Device { get; }
    bool HasPage(string page);
    void GoToPage(string page);
    void ToggleStealth();
}

/// <summary>What macro steps can do to the Stream Deck.</summary>
public interface IDeckControl : IPageControl;

public static class PageControls
{
    /// <summary>The device whose button started the macro, if it can do this. Otherwise all that can, or the first one, which says why it can't.</summary>
    public static IEnumerable<T> For<T>(this IReadOnlyList<T> all, string slot, Func<T, bool>? can = null) where T : IPageControl
    {
        var able = all.Where(c => can?.Invoke(c) ?? true).ToList();
        return able.FirstOrDefault(c => slot.StartsWith(MacroPlayer.Slot(c.Device, ""))) is { } own ? [own] : able.Count > 0 ? able : all.Take(1);
    }
}

/// <summary>Keeps a Stream Deck connected, turns its keys and dials into macros and draws its keys.</summary>
public sealed class DeckSession : IDeviceSession, IDeckControl, IDisposable
{
    const string NotFound = "Stream Deck not found. Check its cable.";
    /// <summary>Notches that wait for their turn. More would go on long after the dial has stopped.</summary>
    const int MostWaiting = 10;
    /// <summary>How long a counter, stopwatch or timer is held to start over.</summary>
    const int HoldMs = 700;
    /// <summary>The color that a finished timer blinks in.</summary>
    const string OverColor = "#DC2626";
    const int MostKept = 1500;

    readonly IDeckFinder _finder;
    readonly IDeckPainter _painter;
    readonly MacroPlayer _player;
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    readonly ConcurrentQueue<byte[]> _reports = new();
    readonly Lock _lock = new();
    volatile bool _quit, _again, _off, _stealth;

    public string Device { get; }
    public bool Off
    {
        get => _off;
        set { _off = value; _wake.Set(); }
    }

    // Guarded by the lock.
    DeckSetup _setup;
    string _page;
    /// <summary>What counters, stopwatches and timers have reached, of all profiles.</summary>
    readonly Dictionary<string, DeckTally> _tallies = [];
    /// <summary>Finished timers that were told about.</summary>
    readonly HashSet<string> _over = [];

    // Used by the session's thread only.
    /// <summary>The macro started by each key or dial that is down. The page may change before it comes up.</summary>
    readonly Dictionary<string, string> _held = [];
    /// <summary>The counters, stopwatches and timers that are down, and since when. The time is null once they have started over.</summary>
    readonly Dictionary<string, (DeckTool Tool, long? Since)> _tools = [];
    readonly Dictionary<string, (Macro Macro, int Count)> _waiting = [];
    readonly Dictionary<DeckFace, byte[]> _images = [];
    bool[] _keys = [], _dials = [];
    /// <summary>The open page has an animation.</summary>
    bool _moving;

    public event Action<SessionStatus>? StatusChanged;
    public event Action<DeckPlace>? KeyPressed;
    /// <summary>A counter, stopwatch or timer has changed, and this is to be saved under its name.</summary>
    public event Action<string, DeckTally>? Tallied;
    /// <summary>A timer has just finished.</summary>
    public event Action? TimeIsUp;
    /// <summary>Another page is open, stealth went on or off, or another model is connected.</summary>
    public event Action? ViewChanged;
    /// <summary>Technical details for the log.</summary>
    public event Action<string>? Detail;

    public SessionStatus Status { get; private set; } = new(false, "Looking for the Stream Deck", false);
    /// <summary>The connected model, or the last one.</summary>
    public DeckModel Model { get; private set; }
    public ILoadMeter? Meter { get; init; }
    public IDeckFacts? Facts { get; init; }
    /// <summary>A key that answers Claude Code was pressed.</summary>
    public event Action<bool>? ClaudeAnswered;
    /// <summary>The crossed over form of an icon, or null when it has none.</summary>
    public Func<string, string?> CrossedIcon { get; init; } = _ => null;
    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.Now;
    public string Page { get { lock (_lock) return _page; } }

    public DeckSession(IDeckFinder finder, IDeckPainter painter, MacroPlayer player, DeckSetup setup, string device = DeviceIds.StreamDeck, DeckModel? model = null)
    {
        (Device, Model) = (device, model ?? DeckModel.Standard);
        (_finder, _painter, _player, _setup, _page) = (finder, painter, player, setup, setup.Pages[0].Id);
        _thread = new Thread(Loop) { IsBackground = true, Name = "Stream Deck" };
        AddTallies(setup);
        // One that finished while the app was closed only blinks.
        foreach (var (id, t) in _tallies) if (t.IsOver(DateTimeOffset.Now)) _over.Add(id);
        player.Ended += slot => { if (slot.StartsWith(MacroPlayer.Slot(Device, ""))) _wake.Set(); };
    }

    public void Start() => _thread.Start();

    public void LookNow() => _wake.Set();

    public void Reconnect()
    {
        _again = true;
        _wake.Set();
    }

    public void SetUp(DeckSetup setup)
    {
        bool moved;
        lock (_lock)
        {
            _setup = setup;
            AddTallies(setup);
            moved = !setup.Pages.Any(p => p.Id == _page);
            if (moved) _page = setup.Pages[0].Id;
        }
        if (moved) ViewChanged?.Invoke();
        _wake.Set();
    }

    /// <summary>Only unknown ones, because this session knows best how far the others are.</summary>
    void AddTallies(DeckSetup setup)
    {
        foreach (var (id, t) in setup.Tallies ?? new Dictionary<string, DeckTally>()) _tallies.TryAdd(id, t);
    }

    /// <summary>Counts, starts or stops.</summary>
    void Use(DeckTool tool) => Change(tool.Id, t => tool.Press(t, Now()));

    /// <summary>Puts a counter, stopwatch or timer back to its start.</summary>
    public void StartToolOver(string id) => Change(id, _ => new());

    void Change(string id, Func<DeckTally, DeckTally> change)
    {
        DeckTally now;
        lock (_lock)
        {
            now = _tallies[id] = change(_tallies.GetValueOrDefault(id) ?? new());
            _over.Remove(id);
        }
        Tallied?.Invoke(id, now);
        _wake.Set();
    }

    void FindFinished()
    {
        bool any = false;
        lock (_lock)
            foreach (var (id, t) in _tallies)
                if (t.IsOver(Now()) && _over.Add(id)) any = true;
        if (any) TimeIsUp?.Invoke();
    }

    /// <summary>Another profile starts on its first page.</summary>
    public void StartOver()
    {
        string first;
        lock (_lock) first = _setup.Pages[0].Id;
        GoToPage(first);
    }

    public bool HasPage(string page)
    {
        lock (_lock) return page is DeckPage.Next or DeckPage.Previous || _setup.Pages.Any(p => p.Id == page);
    }

    /// <summary>Opens a page by its id, or the next or previous one, going round at the ends.</summary>
    public void GoToPage(string page)
    {
        lock (_lock)
        {
            var ids = _setup.Pages.Select(p => p.Id).ToList();
            if (page is DeckPage.Next or DeckPage.Previous)
                page = ids[(ids.IndexOf(_page) + (page == DeckPage.Next ? 1 : ids.Count - 1)) % ids.Count];
            if (page == _page) return;
            if (!ids.Contains(page)) throw new InvalidOperationException("That page does not exist in this profile.");
            _page = page;
        }
        _wake.Set();
        ViewChanged?.Invoke();
    }

    /// <summary>All displays and lights are dark, while the keys keep working.</summary>
    public bool Stealth => _stealth;

    public void ToggleStealth()
    {
        _stealth = !_stealth;
        _wake.Set();
        ViewChanged?.Invoke();
    }

    /// <summary>What the place shows right now, also while no Stream Deck is connected. Stealth is left to the caller.</summary>
    public DeckFace FaceOf(DeckPlace p)
    {
        DeckFace? face;
        DeckTally tally = new();
        lock (_lock)
        {
            face = _setup.Pages.FirstOrDefault(x => x.Id == p.Page)?.Faces.GetValueOrDefault(p.Key);
            if (face?.Tool is { } t) tally = _tallies.GetValueOrDefault(t.Id) ?? tally;
        }
        if (face?.Tool is { } tool)
        {
            var now = Now();
            bool over = tally.IsOver(now), blink = over && now.Millisecond < 500;
            face = face with { Text = $"{tool.Text(tally, now)}\n{face.Text}", Color = blink ? OverColor : face.Color };
            // The white edge shows that it runs, as it does for macros.
            return face with { Active = over ? blink : tally.Since != null, Frame = FrameOf(face) };
        }
        if (face == null) return DeckFace.Empty;
        if (face.Text.Contains('{') && Facts != null) face = face with { Text = Facts.Fill(face.Text) };
        if (face.Watch is { } watch && Facts?.Of(watch) is { } fact) face = Following(face, watch, fact);
        return face with
        {
            Text = face.Load is { } load ? $"{(Meter?.Value(load) is { } value ? $"{value}{load.Unit()}" : "–")}\n{(face.Text.Length > 0 ? face.Text : load.Name())}"
                : face.Clock is { } clock ? DeckClock.Text(clock, face.Text, Now().LocalDateTime) : face.Text,
            Active = _player.IsRunning(MacroPlayer.Slot(Device, p.Id)),
            Frame = FrameOf(face)
        };
    }

    DeckFace Following(DeckFace face, DeckWatch watch, DeckFact fact)
    {
        bool lit = fact.On == true;
        switch (watch.Kind)
        {
            case DeckWatchKind.Variable: return face with { Text = $"{fact.Text}\n{face.Text}" };
            // The picture chosen for the key is for when nothing plays.
            case DeckWatchKind.Song: return fact.Text == null ? face.Text.Length > 0 || face.Image != null || face.Icon != null ? face : face with { Text = "No music" }
                : face with { Text = fact.Text, Image = fact.Image ?? face.Image, Icon = fact.Image != null ? null : face.Icon, Lit = lit };
            case DeckWatchKind.Claude: face = face with { Text = fact.Text == null ? face.Text : $"{fact.Text}{(face.Text.Length > 0 ? $"\n{face.Text}" : "")}" }; break;
        }
        return !lit ? face : face with { Lit = true, Color = face.OnColor ?? face.Color, Image = face.OnImage ?? (face.OnIcon != null ? null : face.Image), Icon = face.OnIcon ?? (face.Icon is { } icon ? CrossedOver(watch) ? CrossedIcon(icon) ?? icon : icon : null) };
    }

    /// <summary>Being on means that something does not work, such as the microphone.</summary>
    static bool CrossedOver(DeckWatch w) => w is { Obs: ObsAction.Sound or ObsAction.Source } or { Discord: DiscordAction.Microphone or DiscordAction.Deafen };

    int? FrameOf(DeckFace face) => face.Image == null ? null : _painter.FrameOf(face.Image, Environment.TickCount64);

    /// <summary>The parts of the strip above the dials, or the page's name on the small display.</summary>
    IReadOnlyList<DeckFace> Window(DeckModel model, string page)
    {
        if (model.HasStrip) return [.. Enumerable.Range(1, model.Dials).Select(i => FaceOf(new(page, $"t{i}")))];
        lock (_lock) return [new(_setup.Pages.FirstOrDefault(p => p.Id == page)?.Name ?? "", "#000000")];
    }

    /// <summary>The touch keys are lit when they do something.</summary>
    public Rgb TouchKeyColor(DeckPlace p)
    {
        lock (_lock)
        {
            if (_setup.Pages.FirstOrDefault(x => x.Id == p.Page)?.Faces.GetValueOrDefault(p.Key) is { } face && Rgb.TryParse(face.Color, out var c)) return c;
            return !_setup.Buttons.ContainsKey(p.Id) && _setup.Pages.Count > 1 ? new(120, 120, 120) : Rgb.Black;
        }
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
            FindFinished(); // also while it is unplugged
            IDeckLink? link = null;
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
                Detail?.Invoke($"Stream Deck connection failed: {e}");
                SetStatus(false, $"Lost the Stream Deck: {e.Message}", link?.Present == true);
            }
            finally
            {
                _held.Clear();
                _tools.Clear();
                _waiting.Clear();
                _player.StopAll(Device);
                try { link?.Dispose(); }
                catch (Exception e) { Detail?.Invoke($"Closing the Stream Deck failed: {e.Message}"); }
            }
            if (!_quit && !_again && !_off) _wake.WaitOne(wait);
        }
    }

    void Drive(IDeckLink link)
    {
        var model = link.Model;
        void Keep(byte[] report)
        {
            _reports.Enqueue(report);
            _wake.Set();
        }
        _reports.Clear();
        _images.Clear();
        (_keys, _dials) = (new bool[model.KeyCount + model.TouchKeys], new bool[model.Dials]);
        link.Report += Keep;
        try
        {
            link.Start();
            if (Model != model)
            {
                Model = model;
                ViewChanged?.Invoke();
            }
            if (model.IsDock) foreach (var m in DeckModel.DockStart()) link.Write(m);
            SetStatus(true, model.Name, true);
            var shown = new Dictionary<string, object>();
            long seen = Environment.TickCount64, pinged = 0;
            while (!_quit && !_again && !_off)
            {
                long now = Environment.TickCount64;
                // A long gap means the PC slept, and the Stream Deck may have lost its images.
                if (now - seen > 10_000) _again = true;
                seen = now;
                if (!link.Present) return;
                Ping(link, ref pinged);
                Listen(model);
                FindFinished();
                Show(link, shown, ref pinged);
                // Macros of this app report when they end, so this only has to be quick enough for their start.
                _wake.WaitOne(_moving ? 20 : 50);
            }
            if (model.HasImages) Command(link, model.Logo());
            if (model.IsDock) link.Write(DeckModel.DockShow());
        }
        finally { link.Report -= Keep; }
    }

    static void Ping(IDeckLink link, ref long pinged)
    {
        long now = Environment.TickCount64;
        if (link.Model.PingMs == 0 || now - pinged < link.Model.PingMs - 100) return;
        Command(link, link.Model.Ping());
        pinged = now;
    }

    /// <summary>A Stream Dock takes its commands the same way as its images.</summary>
    static void Command(IDeckLink link, byte[] message)
    {
        if (link.Model.IsDock) link.Write(message);
        else link.SetFeature(message);
    }

    // --- showing -----------------------------------------------------------------------

    /// <summary>Sends what looks different now. Keys pressed meanwhile are answered between two images.</summary>
    void Show(IDeckLink link, Dictionary<string, object> shown, ref long pinged)
    {
        var model = link.Model;
        if (!model.HasImages) return;
        string page = Page;
        bool dark = _stealth;
        int brightness;
        lock (_lock) brightness = _setup.Brightness;
        bool New(string what, object now)
        {
            if (shown.TryGetValue(what, out var old) && old.Equals(now)) return false;
            shown[what] = now;
            return true;
        }
        _moving = false;
        if (dark) brightness = 0;
        if (New("brightness", brightness)) Command(link, model.Brightness(brightness));
        for (int i = 0; i < model.KeyCount; i++)
        {
            var face = dark ? DeckFace.Empty : FaceOf(new(page, $"{i % model.Columns},{i / model.Columns}"));
            _moving |= face.Frame != null;
            if (!New($"key {i}", face)) continue;
            foreach (var message in model.KeyImage(i, Image(face, () => _painter.Key(model, face)))) link.Write(message);
            if (model.IsDock) link.Write(DeckModel.DockShow());
            Listen(model);
            Ping(link, ref pinged);
            if (_quit || page != Page || dark != _stealth) return; // the next round draws the new page
        }
        for (int i = 0; i < model.TouchKeys; i++)
        {
            var color = dark ? Rgb.Black : TouchKeyColor(new(page, $"n{i + 1}"));
            if (New($"touch {i}", color)) link.SetFeature(model.TouchKeyLight(i, color));
        }
        if (model.WindowWidth == 0) return;
        IReadOnlyList<DeckFace> parts = dark ? [DeckFace.Empty] : Window(model, page);
        _moving |= parts.Any(p => p.Frame != null);
        if (New("window", string.Join('\n', parts)))
            foreach (var message in model.WindowImage(_painter.Window(model, parts))) link.Write(message);
    }

    /// <summary>Drawing takes longer than sending, and pages are opened again and again.</summary>
    byte[] Image(DeckFace face, Func<byte[]> draw)
    {
        if (_images.TryGetValue(face, out var image)) return image;
        if (_images.Count >= MostKept) _images.Clear();
        return _images[face] = draw();
    }

    // --- pressing ----------------------------------------------------------------------

    void Listen(DeckModel model)
    {
        while (_reports.TryDequeue(out var raw))
        {
            if (model.Decode(raw) is not { } r) continue;
            if (r.Keys != null)
                Follow(_keys, r.Keys, i => i < model.KeyCount ? $"{i % model.Columns},{i / model.Columns}" : $"n{i - model.KeyCount + 1}");
            if (r.Tapped is { } tapped)
            {
                string Name(int i) => $"{i % model.Columns},{i / model.Columns}";
                var down = new bool[_keys.Length];
                down[tapped] = true;
                Follow(_keys, down, Name);
                Follow(_keys, new bool[_keys.Length], Name);
            }
            if (r.Dials != null) Follow(_dials, r.Dials, i => $"d{i + 1}");
            if (r.Turns != null)
                for (int i = 0; i < r.Turns.Length; i++)
                    if (r.Turns[i] != 0) Turn(i + 1, r.Turns[i]);
            if (r.Touch is { } x && model.HasStrip) Tap($"t{Math.Clamp(x * model.Dials / model.WindowWidth, 0, model.Dials - 1) + 1}", 1, r.Long);
            if (r.Swipe != 0) GoToPage(r.Swipe > 0 ? DeckPage.Next : DeckPage.Previous);
        }
        foreach (var (key, (tool, since)) in _tools.ToList())
        {
            if (since == null || Environment.TickCount64 - since < HoldMs) continue;
            _tools[key] = (tool, null);
            StartToolOver(tool.Id);
        }
        foreach (var (slot, (macro, count)) in _waiting.ToList())
        {
            if (_player.IsRunning(slot)) continue;
            _player.Press(slot, macro);
            if (count > 1) _waiting[slot] = (macro, count - 1);
            else _waiting.Remove(slot);
        }
    }

    void Follow(bool[] was, bool[] now, Func<int, string> name)
    {
        for (int i = 0; i < was.Length; i++)
        {
            if (was[i] == now[i]) continue;
            was[i] = now[i];
            string key = name(i);
            if (!now[i])
            {
                // A counter goes up when it is let go, so that holding it does not count first.
                if (_tools.Remove(key, out var down) && down is ({ Kind: ActionKind.Counter }, not null)) Use(down.Tool);
                if (_held.Remove(key, out var started)) _player.Release(started);
                continue;
            }
            var (place, macro) = Find(key);
            KeyPressed?.Invoke(place);
            if (ToolAt(place) is { } tool)
            {
                _tools[key] = (tool, Environment.TickCount64);
                if (tool.Kind != ActionKind.Counter) Use(tool);
                continue;
            }
            if (AnswersClaude(place) is { } allow)
            {
                ClaudeAnswered?.Invoke(allow);
                continue;
            }
            if (macro == null) continue;
            string slot = MacroPlayer.Slot(Device, place.Id);
            _held[key] = slot;
            _player.Press(slot, macro, pad: true);
        }
    }

    DeckTool? ToolAt(DeckPlace p)
    {
        lock (_lock) return _setup.Pages.FirstOrDefault(x => x.Id == p.Page)?.Faces.GetValueOrDefault(p.Key)?.Tool;
    }

    /// <summary>Whether the key allows or denies what Claude Code asks, or null for other keys.</summary>
    bool? AnswersClaude(DeckPlace p)
    {
        lock (_lock) return _setup.Pages.FirstOrDefault(x => x.Id == p.Page)?.Faces.GetValueOrDefault(p.Key)?.Watch?.Claude switch { ClaudeKey.Allow => true, ClaudeKey.Deny => false, _ => null };
    }

    /// <summary>The open page has a key that answers Claude Code, and it can be seen.</summary>
    public bool ShowsClaude
    {
        get
        {
            if (_stealth || _off || !Status.Connected) return false;
            lock (_lock) return _setup.Pages.FirstOrDefault(x => x.Id == _page)?.Faces.Values.Any(f => f.Watch?.Claude is ClaudeKey.Allow or ClaudeKey.Deny) == true;
        }
    }

    (DeckPlace Place, Macro? Macro) Find(string key)
    {
        lock (_lock)
        {
            var place = new DeckPlace(_page, key);
            if (!_setup.Buttons.TryGetValue(place.Id, out var macro) && key[0] == 'n')
                macro = new() { Steps = [new() { Kind = StepKind.DeckPage, Page = key == "n1" ? DeckPage.Previous : DeckPage.Next }] };
            return (place, macro);
        }
    }

    void Turn(int dial, int notches)
    {
        // Turning back ends what is left of the other way.
        _waiting.Remove(MacroPlayer.Slot(Device, new DeckPlace(Page, $"d{dial}{(notches > 0 ? '-' : '+')}").Id));
        Tap($"d{dial}{(notches > 0 ? '+' : '-')}", Math.Abs(notches));
    }

    /// <summary>For things that are over at once, so there is nothing to hold. Each one is played, also when they come faster than the macro.</summary>
    void Tap(string key, int times, bool hold = false)
    {
        var (place, macro) = Find(key);
        KeyPressed?.Invoke(place);
        if (ToolAt(place) is { } tool)
        {
            if (hold) StartToolOver(tool.Id);
            else Use(tool);
            return;
        }
        if (AnswersClaude(place) is { } allow)
        {
            ClaudeAnswered?.Invoke(allow);
            return;
        }
        if (macro == null) return;
        macro = macro.ForNotch();
        string slot = MacroPlayer.Slot(Device, place.Id);
        // A second tap or turn stops a macro that would go on by itself.
        if (macro.Repeat == RepeatMode.Toggle) _player.Press(slot, macro);
        else _waiting[slot] = (macro, Math.Min(MostWaiting, _waiting.GetValueOrDefault(slot).Count + times));
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread.IsAlive) _thread.Join(3000);
    }
}
