using System.Collections.Concurrent;
using System.Diagnostics;

namespace DeviceMacro.Core;

/// <summary>The first Powerplay mat. It has a LIGHTSPEED receiver inside; the Powerplay 2 only charges and is not seen by the computer as one.</summary>
public static class Powerplay
{
    public const int Product = 0xC53A;

    /// <summary>What a mouse is called by its id on the radio, from the Solaar and libratbag projects.</summary>
    public static string NameOf(int model) => G502X.ByProduct(model)?.Name ?? model switch
    {
        0x4070 => "G703", 0x4086 => "G703 HERO", 0x4067 => "G903", 0x4087 => "G903 HERO", 0x4079 => "G PRO Wireless", 0x4093 => "PRO X SUPERLIGHT", 0x40A9 => "PRO X SUPERLIGHT 2",
        _ => $"a mouse ({model:X4})"
    };
}

/// <summary>
/// Shows which mouse is paired with the mat, sets the color of its light, and pairs another mouse when the person asks for it.
/// The commands are those of Solaar (register 0xB2 opens and closes pairing). The light belongs to
/// a chip of its own in the mat, which the receiver has in place seven. Only its working state is changed.
/// </summary>
public sealed class PowerplaySession(IMouseFinder finder, MouseLight? light = null) : IDeviceSession, IDisposable
{
    const byte Receiver = 0xFF, Write = 0x80, Read = 0x81, Error = 0x8F, Notifications = 0x00, Pairing = 0xB2, Chip = 7, LockChanged = 0x4A, DeviceSeen = 0x41;
    const string NotFound = "Powerplay not found. Check its cable.";
    public const int Seconds = 30;

    readonly AutoResetEvent _wake = new(false);
    readonly BlockingCollection<byte[]> _reports = [];
    Thread? _thread;
    volatile bool _quit, _off, _lost, _again, _pair, _cancel, _newLight = true;
    volatile MouseLight? _light = light;
    ColorLeds? _leds;

    public string Device => DeviceIds.Powerplay;
    public bool Off
    {
        get => _off;
        set { _off = value; _cancel = true; _wake.Set(); }
    }

    public event Action<SessionStatus>? StatusChanged;
    /// <summary>Technical details for the log.</summary>
    public event Action<string>? Detail;
    /// <summary>Pairing began or ended, or the mouse on the mat is another one.</summary>
    public event Action? Changed;
    /// <summary>A mouse was paired just now.</summary>
    public event Action? Paired;

    public SessionStatus Status { get; private set; } = new(false, "Looking for the mat", false);
    /// <summary>The paired mouse, or null when there is none.</summary>
    public int? Model { get; private set; }
    public bool IsPairing { get; private set; }
    /// <summary>Whether the mat has a light that can be set. Null until it has been asked.</summary>
    public bool? HasLight { get; private set; }
    /// <summary>How the last pairing ended.</summary>
    public string? Result { get; private set; }

    public void Start()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "Powerplay" };
        _thread.Start();
    }

    /// <summary>Changes the light, or gives it back to the mat when this is null.</summary>
    public void SetLight(MouseLight? now)
    {
        // Most changes in a profile are about something else.
        if (now == null ? _light == null : _light is { } old && MouseProfile.Light(old).SequenceEqual(MouseProfile.Light(now))) return;
        (_light, _newLight) = (now?.Copy(), true);
        _wake.Set();
    }

    public void LookNow() => _wake.Set();

    public void Reconnect()
    {
        // Pairing under way is not cut off by looking for other devices.
        if (IsPairing) return;
        _again = true;
        _wake.Set();
    }

    /// <summary>Lets the mat take a mouse for half a minute. Only call this when the person asks for it, because the old mouse is probably replaced.</summary>
    public void Pair()
    {
        if (!Status.Connected || IsPairing) return;
        _cancel = false;
        _pair = true;
        _wake.Set();
    }

    public void Cancel() => _cancel = true;

    void SetStatus(SessionStatus s)
    {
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
                SetStatus(new(false, SessionStatus.OffText, true));
                _wake.WaitOne();
                continue;
            }
            _again = _lost = false;
            _newLight = true;
            IReadOnlyList<IHidppLink> links = [];
            try
            {
                links = finder.Open(out string problem);
                if (links.FirstOrDefault(l => l.IsReceiver) is { } link) Use(link);
                if (!_again && !_quit && !_off) SetStatus(new(false, problem.Length > 0 ? problem : NotFound, problem.Length > 0));
            }
            catch (Exception e) { SetStatus(new(false, $"Lost the mat: {e.Message}", Status.Present)); }
            finally
            {
                foreach (var l in links) l.Dispose();
                if (IsPairing) End("The connection to the mat was lost, so pairing stopped.");
            }
            if (!_quit && !_again && !_off) _wake.WaitOne(3000);
        }
    }

    void Use(IHidppLink link)
    {
        while (_reports.TryTake(out _)) { }
        link.Lost += () => { _lost = true; _wake.Set(); };
        link.Report += r => { if (r.Length >= HidppChannel.ShortLength) _reports.Add(r); };
        link.Start();
        var chip = new HidppChannel(link, Chip);
        link.Report += chip.OnReport;
        _leds = null;
        HasLight = null;
        try { Watch(link, chip); }
        finally
        {
            if (!_lost) Light("handing it back", () => _leds?.Leave());
            link.Report -= chip.OnReport;
        }
    }

    /// <summary>The mat works also when its light does not answer.</summary>
    void Light(string what, Action a)
    {
        try { a(); }
        catch (Exception e) when (e is HidppException or IOException or TimeoutException) { Detail?.Invoke($"Powerplay light, {what}: {e.Message}"); }
    }

    void FindLight(HidppChannel chip)
    {
        bool answered = false;
        Light("looking for it", () => { _leds = ColorLeds.Find(chip); answered = true; });
        if (HasLight == (_leds != null)) return;
        HasLight = _leds != null;
        Detail?.Invoke($"Powerplay light: {_leds?.ToString() ?? (answered ? "none" : "no answer")}");
        Changed?.Invoke();
    }

    void Watch(IHidppLink link, HidppChannel chip)
    {
        while (!_quit && !_off && !_lost && !_again)
        {
            Look(link);
            // Only questions and pairing read these. A mouse in use sends them all the time.
            while (_reports.TryTake(out _)) { }
            // The chip can be slow to wake up, so it is asked again until it answers.
            if (_leds == null) FindLight(chip);
            if (_leds != null && _newLight)
            {
                _newLight = false;
                Light("setting it", () => { if (_light is { } wanted) _leds.Give(wanted); else _leds.Leave(); });
            }
            if (_pair)
            {
                _pair = false;
                RunPairing(link);
                continue;
            }
            // Slow, because the mouse can only change here by pairing.
            var asked = DateTime.UtcNow;
            _wake.WaitOne(10_000);
            // The PC slept, and the mat may show its own light again.
            if (DateTime.UtcNow - asked > TimeSpan.FromSeconds(20)) { _leds?.Forget(); _newLight = true; }
        }
    }

    void Look(IHidppLink link)
    {
        var channel = new HidppChannel(link, 1);
        link.Report += channel.OnReport;
        int? model;
        try { model = channel.PairedModel() is > 0 and var m ? m : null; }
        finally { link.Report -= channel.OnReport; }
        bool other = model != Model;
        Model = model;
        SetStatus(new(true, model is { } id ? $"Powerplay, paired with {Powerplay.NameOf(id)}" : "Powerplay, no mouse paired", true));
        if (other) Changed?.Invoke();
    }

    /// <summary>Sends a short question to the receiver and returns its answer, or null when it refuses or stays silent.</summary>
    byte[]? Ask(IHidppLink link, byte kind, byte register, byte a = 0, byte b = 0, byte c = 0)
    {
        link.Write([HidppChannel.Short, Receiver, kind, register, a, b, c]);
        var clock = Stopwatch.StartNew();
        while (_reports.TryTake(out var r, Math.Max(0, 1000 - (int)clock.ElapsedMilliseconds)))
        {
            if (r[1] != Receiver) continue;
            if (r[2] == kind && r[3] == register) return r;
            if (r[2] == Error && r[3] == kind && r[4] == register)
            {
                Detail?.Invoke($"Powerplay refused {kind:X2} {register:X2}: code {r[5]}");
                return null;
            }
            // The word that pairing is open can come before the answer.
            if (r[2] == LockChanged) _early = r;
        }
        return null;
    }

    byte[]? _early;

    void End(string result)
    {
        (IsPairing, Result) = (false, result);
        Detail?.Invoke($"Powerplay pairing: {result}");
        Changed?.Invoke();
    }

    void RunPairing(IHidppLink link)
    {
        (IsPairing, Result, _early) = (true, null, null);
        Changed?.Invoke();
        while (_reports.TryTake(out _)) { }
        // The mat tells about pairing only when it has been asked to report such things.
        var before = Ask(link, Read, Notifications);
        if (before != null) Ask(link, Write, Notifications, before[4], (byte)(before[5] | 1), before[6]);
        try
        {
            if (Ask(link, Write, Pairing, 1, 0, Seconds) == null)
            {
                End("The mat did not accept the pairing command. Nothing was changed.");
                return;
            }
            string? result = null;
            bool seen = false, told = false;
            var clock = Stopwatch.StartNew();
            while (result == null && !_quit && !_lost && !_off)
            {
                byte[]? r = _early;
                _early = null;
                if (r == null && !_reports.TryTake(out r, 200)) r = null;
                if (_cancel)
                {
                    Ask(link, Write, Pairing, 2);
                    result = "Pairing was stopped.";
                }
                else if (r is [_, Receiver, LockChanged, _, ..])
                {
                    told = true;
                    Detail?.Invoke($"Powerplay lock: {Convert.ToHexString(r)}");
                    if ((r[3] & 1) == 0) result = r[4] switch
                    {
                        0 => seen ? "" : "No mouse was found.",
                        1 or 6 => "No mouse was found in time. Switch it off and on while pairing is open, and keep it near the mat.",
                        2 => "The mat does not accept this mouse.",
                        3 => "The mat already has a mouse and does not replace it. Nothing was changed.",
                        _ => $"Pairing failed (code {r[4]})."
                    };
                }
                // A device that was paired already also reports itself when it is switched on, but then the lock stays open.
                else if (r is [_, not Receiver, DeviceSeen, ..])
                {
                    Detail?.Invoke($"Powerplay device: {Convert.ToHexString(r)}");
                    seen = true;
                }
                if (result == null && clock.Elapsed.TotalSeconds > Seconds + 3) result = told || !seen ? "No mouse was found in time." : "";
            }
            if (_quit || _lost || _off)
            {
                if (!_lost) Ask(link, Write, Pairing, 2);
                End("Pairing was stopped.");
                return;
            }
            Look(link);
            if (result == "" && Model is not { }) result = "The mat did not keep the mouse.";
            End(result != "" ? result! : $"{Upper(Powerplay.NameOf(Model!.Value))} is now paired with the mat.");
            if (result == "") Paired?.Invoke();
        }
        finally
        {
            if (before != null && !_lost) Ask(link, Write, Notifications, before[4], before[5], before[6]);
        }
    }

    static string Upper(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    public void Dispose()
    {
        _quit = _cancel = true;
        _wake.Set();
        if (_thread is { IsAlive: true }) _thread.Join(3000);
    }
}
