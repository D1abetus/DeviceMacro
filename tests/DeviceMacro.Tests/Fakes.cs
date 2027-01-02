using System.Collections.Concurrent;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

sealed class FakeInput : IInputSender
{
    public readonly ConcurrentQueue<string> Log = new();
    /// <summary>What another program does when a key goes down or up.</summary>
    public Action<string>? Did;
    public void Key(InputKey key, bool down)
    {
        string what = (down ? "+" : "-") + key.Id;
        Log.Enqueue(what);
        Did?.Invoke(what);
    }
    public void Text(string text) => Log.Enqueue("text:" + text);
    public void Mouse(MouseButton button, bool down) => Log.Enqueue((down ? "+" : "-") + button);
    public void MoveMouse(int x, int y) => Log.Enqueue($"move:{x},{y}");
    public void Scroll(int vertical, int horizontal) => Log.Enqueue($"scroll:{vertical},{horizontal}");
    public void Media(MediaAction action) => Log.Enqueue("media:" + action);
    public void Focus(string program, string title) => Log.Enqueue("focus:" + program);
    public bool Opened = true;
    public Func<bool> Launch(string target, string arguments, bool admin = false)
    {
        if (target.EndsWith(".exe")) throw new InvalidOperationException("not found: " + target);
        Log.Enqueue((admin ? "admin:" : "open:") + target);
        return () => Opened;
    }
}

sealed class FakeKeyboard : IKeyboardLink, IKeyboardFinder
{
    public readonly ConcurrentQueue<byte[]> Written = new();
    public int Opens;
    public bool Present { get; set; } = true;
    public bool Disposed;
    /// <summary>When set, the keyboard answers questions about its memory.</summary>
    public FakeMemory? Memory;
    public string Name => "Fake K95";
    public event Action<byte[]>? Report;
    public event Action? Lost;

    public IKeyboardLink? Open(out string reason)
    {
        reason = Present ? "" : "not found";
        if (!Present) return null;
        Opens++;
        return this;
    }
    public void Start() { }
    public void Write(byte[] packet)
    {
        Written.Enqueue(packet);
        if (Memory?.Handle(packet) is { } reply) Report?.Invoke(reply);
    }
    public void Dispose() => Disposed = true;
    public void Unplug() { Present = false; Lost?.Invoke(); }

    /// <summary>Sends a report as Windows delivers it, with a leading zero for the missing report id.</summary>
    public void Hold(params int[] keys)
    {
        var r = new byte[65];
        r[1] = 3;
        foreach (int k in keys) r[2 + k / 8] |= (byte)(1 << (k % 8));
        Report?.Invoke(r);
    }
    public void Raw(byte[] r) => Report?.Invoke(r);
}

static class Wait
{
    public static async Task Until(Func<bool> done, string what, int seconds = 3)
    {
        for (int i = 0; i < seconds * 100; i++)
        {
            if (done()) return;
            await Task.Delay(10);
        }
        Assert.Fail("Timed out waiting for: " + what);
    }
}

/// <summary>A screen of 400 by 300 pixels, a clipboard and some windows.</summary>
sealed class FakeDesktop : IDesktop
{
    public readonly Picture Screen = new(400, 300, new byte[400 * 300 * 4]);
    public (int X, int Y) Mouse = (10, 20);
    public Area? Front = new Area(100, 50, 200, 200);
    public string Clipboard = "";
    public readonly HashSet<string> Open = [], Running = [];
    public string InFront = "";
    public readonly List<string> Done = [];

    public void Fill(Area a, Rgb c)
    {
        for (int y = a.Y; y < a.Y + a.Height; y++)
            for (int x = a.X; x < a.X + a.Width; x++) new byte[] { c.B, c.G, c.R, 255 }.CopyTo(Screen.Pixels, (y * 400 + x) * 4);
    }

    public (int X, int Y)? MousePosition() => Mouse;
    public Area Screens() => new(0, 0, 400, 300);
    public Area? FrontWindow() => Front;
    public FrontProgram? Program;
    public FrontProgram? ProgramInFront() => Program;
    public bool Locked;
    public bool IsLocked() => Locked;
    public Picture Look(Area area) => Screen.Cut(area);
    /// <summary>Where a window of this app is.</summary>
    public Area Ours;
    public Picture LookWithoutOurs(Area area)
    {
        var p = new Picture(area.Width, area.Height, Look(area).Pixels, true);
        for (int i = 0; i < area.Width * area.Height; i++) p.Pixels[i * 4 + 3] = (byte)(new Area(area.X + i % area.Width, area.Y + i / area.Width, 1, 1).Within(Ours).IsEmpty ? 255 : 0);
        return p;
    }
    public readonly List<ScreenWord[]> Lines = [];
    public IReadOnlyList<IReadOnlyList<ScreenWord>> ReadText(Area area, CancellationToken stop = default) => [.. Lines.Select(l => l.Where(w => w.Area.Within(area) == w.Area).ToArray())];
    public IReadOnlyList<IReadOnlyList<ScreenWord>> ReadText(Picture picture) => Lines;
    /// <summary>How the person draws an area.</summary>
    public Func<int, CancellationToken, Task<Area?>> Draws = (_, _) => Task.FromResult<Area?>(null);
    public Task<Area?> DrawArea(int timeout, CancellationToken stop) => Draws(timeout, stop);
    public IReadOnlyList<ScreenCode> ReadCodes(Area area) => [.. CodeReader.Read(Look(area)).Select(c => c with { Area = c.Area with { X = c.Area.X + area.X, Y = c.Area.Y + area.Y } })];
    public List<ScreenObject> Objects = [];
    public int Prepared;
    public Task PrepareObjects(Action<double> progress, CancellationToken stop) { Prepared++; progress(1); return Task.CompletedTask; }
    public IReadOnlyList<ScreenObject> FindObjects(Area area, CancellationToken stop = default) => [.. Objects.Where(o => o.Area.Within(area) == o.Area)];
    public bool IsWindowOpen(string program, string title) => Open.Contains(program);
    public bool IsWindowInFront(string program, string title) => InFront == program;
    public Area? WindowArea(string program, string title) => Open.Contains(program) ? Front : null;
    public string Title = "";
    public (string Title, Area? Area)? SeeWindow(string program, string title, bool front) => (front ? InFront == program : Open.Contains(program)) ? (Title, Front) : null;
    public void PlaceWindow(string program, string title, int? x, int? y, int? width, int? height) => Done.Add($"place {program} {x},{y} {width}x{height}");
    public void ChangeWindow(string program, string title, WindowChange change, Turn turn, int seeThrough) =>
        Done.Add($"{change} {program}{(change == WindowChange.OnTop ? $" {turn}" : change == WindowChange.SeeThrough ? $" {turn} {seeThrough}" : "")}");
    public void CloseWindow(string program, string title) => Done.Add("close " + program);
    public bool Leaves = true;
    public bool LeaveFront()
    {
        lock (Done) Done.Add("leave front");
        return Leaves;
    }
    public bool IsRunning(string program) => Running.Contains(program);
    public BatteryLevel? Battery;
    public BatteryLevel? ComputerBattery() => Battery;
    public readonly HashSet<NetworkKind> Networks = [];
    public bool IsOnline(NetworkKind network) => Networks.Contains(network);
    public readonly Dictionary<Load, int> Loads = [];
    public Task<int?> Load(Load what, CancellationToken stop) => Task.FromResult(Loads.TryGetValue(what, out int now) ? now : (int?)null);
    public long Idle;
    public long IdleTime() => Idle;
    public IReadOnlyList<string> SoundPrograms() => ["chrome", "spotify"];
    public bool ChangeSound(string program, int? volume, Turn turn)
    {
        if (!SoundPrograms().Contains(program)) return false;
        Done.Add($"sound {program} {(volume is { } v ? v : turn)}");
        return true;
    }
    public int? Loud = 40;
    public int? SystemVolume() => Loud;
    public void SetSystemVolume(int? volume, Turn turn) => Done.Add($"volume {(volume is { } v ? v : turn)}");
    public void SetMicrophone(Turn turn) => Done.Add($"microphone {turn}");
    public void UseSoundDevice(string name, bool playing) => Done.Add($"use {name} {(playing ? "out" : "in")}");
    public Task SetBrightness(int percent, CancellationToken stop) { Done.Add($"brightness {percent}"); return Task.CompletedTask; }
    public void TurnScreenOff() => Done.Add("screen off");
    public void SetDarkMode(Turn turn) => Done.Add($"dark {turn}");
    public void KeepAwake(Turn turn) => Done.Add($"awake {turn}");
    public IReadOnlyList<string> Cameras() => ["HD Webcam"];
    public Picture TakePhoto(string? camera, CancellationToken stop) { Done.Add($"photo {camera}"); return Screen.Cut(new(0, 0, 40, 30)); }
    public Task ShowPicture(Picture picture, string title, CancellationToken stop) { lock (Done) Done.Add($"show {title} {picture.Width}"); return Task.CompletedTask; }
    public void Recycle(string path) => Done.Add("recycle " + path);
    public string ClipboardText() => Clipboard;
    public void SetClipboard(string? text) { Clipboard = text ?? ""; Copies++; }
    public volatile uint Copies;
    public uint ClipboardChanges() => Copies;
    public void Power(PowerAction action) => Done.Add(action.ToString());
    public Func<(int, int)?> Desktops = () => (1, 1);
    public (int Current, int Count)? VirtualDesktops() => Desktops();
    public Task Wallpaper(string file, WallpaperFit fit, int? screen, CancellationToken stop)
    {
        Done.Add($"wallpaper {Path.GetFileName(file)} {fit} on {(screen == null ? "all" : $"screen {screen}")}");
        return Task.CompletedTask;
    }
    public Task ScreenKeyboard(Turn turn, CancellationToken stop) { Done.Add($"on-screen keyboard {turn}"); return Task.CompletedTask; }
    public IReadOnlyList<string> Printers() => ["HP LaserJet", "Microsoft Print to PDF"];
    public Task Print(string file, string? printer, CancellationToken stop)
    {
        Done.Add($"print {Path.GetFileName(file)} on {printer ?? "the default"}");
        return Task.CompletedTask;
    }
    public Task Print(Picture picture, string name, string? printer, CancellationToken stop)
    {
        Done.Add($"print {picture.Width}x{picture.Height} on {printer ?? "the default"}");
        return Task.CompletedTask;
    }
    public string Output = "";
    /// <summary>What a PowerShell command does. Null is that it goes well.</summary>
    public Func<CancellationToken, Task<string?>>? Command;
    public Task<string?> PowerShell(string command, bool admin, CancellationToken stop, Action<string>? output = null)
    {
        output?.Invoke(Output);
        Done.Add((admin ? "admin powershell " : "powershell ") + command);
        return Command?.Invoke(stop) ?? Task.FromResult<string?>(null);
    }
    /// <summary>The servers that answer.</summary>
    public readonly HashSet<string> Servers = [];
    public Task<int?> Ping(string host, int timeout, CancellationToken stop) { Done.Add($"ping {host} {timeout}"); return Task.FromResult<int?>(Servers.Contains(host) ? 23 : null); }
    public readonly FakeNetwork Net = new();
    public INetworkControl Network => Net;
    /// <summary>What DNS knows.</summary>
    public readonly Dictionary<string, string> Names = [];
    public Task<System.Net.IPAddress?> Lookup(string name, int timeout, CancellationToken stop) { Done.Add($"dns {name} {timeout}"); return Task.FromResult(Names.TryGetValue(name, out var ip) ? System.Net.IPAddress.Parse(ip) : null); }
    /// <summary>What the person answers to a question, and null when they give up. The second text is the answer that is there at first.</summary>
    public Func<string, string, CancellationToken, Task<string?>> Answers = (_, _, _) => Task.FromResult<string?>(null);
    public Task<string?> AskText(string question, string first, CancellationToken stop) { lock (Done) Done.Add("ask " + question); return Answers(question, first, stop); }
    public async Task<bool> AskYesNo(string question, CancellationToken stop, Task? listening = null) { lock (Done) Done.Add("yes or no " + question); return await Answers(question, "", stop) == "yes"; }
    public Task<string?> Choose(MacroStep s, CancellationToken stop) { lock (Done) Done.Add($"choose {s.Choice} {s.Text}"); return Answers(s.Text ?? "", string.Join("|", Choices.Lines(s)), stop); }
    /// <summary>Why Windows shows no notifications.</summary>
    public Func<string?> Notifies = () => null;
    public string? Notify(string title, string text, bool silent) { lock (Done) Done.Add($"notify {title}: {text}{(silent ? " silently" : "")}"); return Notifies(); }
    public Task Message(string text, CancellationToken stop) { Done.Add("message " + text); return Task.CompletedTask; }
}

sealed class FakeNetwork : INetworkControl
{
    public readonly List<string> Done = [];
    /// <summary>What is saved or paired, and what of it is connected now.</summary>
    public readonly HashSet<string> Saved = [], Connected = [];
    /// <summary>How many tries fail before a saved one connects.</summary>
    public int Fails;
    /// <summary>The strengths of Wi-Fi, one for each time it is asked. The last one stays.</summary>
    public readonly Queue<int> Signals = new([0]);
    public int WifiSignal() => Signals.Count > 1 ? Signals.Dequeue() : Signals.Peek();
    public readonly List<Nearby> Near = [];
    public Task<IReadOnlyList<Nearby>> Scan(Wireless what, bool again, CancellationToken stop) { Done.Add($"scan {what}{(again ? "" : " last")}"); return Task.FromResult<IReadOnlyList<Nearby>>(Near); }
    public Task<Nearby?> Find(Wireless what, string name, bool again, CancellationToken stop) { Done.Add($"find {what}{(again ? "" : " last")}"); return Task.FromResult(Near.FirstOrDefault(n => name.Length == 0 ? n.Known : n.Name == name)); }
    public readonly Dictionary<string, string> Macs = [];
    public Task Switch(Wireless what, Turn turn, CancellationToken stop) { Done.Add($"{what} {turn}"); return Task.CompletedTask; }
    public Task<IReadOnlyList<string>> Known(Wireless what, CancellationToken stop) => Task.FromResult<IReadOnlyList<string>>([.. Saved.Order()]);
    public Task<bool> IsConnected(Wireless what, string name, CancellationToken stop) => Task.FromResult(name.Length == 0 ? Connected.Count > 0 : Connected.Contains(name));
    public Task<string?> Connect(Wireless what, string name, CancellationToken stop)
    {
        Done.Add($"connect {what} {name}");
        if (!Saved.Contains(name)) throw new InvalidOperationException($"{name} is not known.");
        return Task.FromResult(Fails-- > 0 ? $"{name} is far away." : null);
    }
    public Task<System.Net.NetworkInformation.PhysicalAddress?> FindMac(string host, CancellationToken stop) => Task.FromResult(WakeOnLan.Read(Macs.GetValueOrDefault(host)));
    public Task Wake(System.Net.NetworkInformation.PhysicalAddress mac, CancellationToken stop) { Done.Add("wake " + mac); return Task.CompletedTask; }
}

sealed class FakeWatcher : IInputWatcher
{
    readonly List<(bool Keys, bool Mouse, Func<SeenInput, bool> Seen)> _all = [];
    public int Count { get { lock (_all) return _all.Count; } }

    sealed class End(Action end) : IDisposable { public void Dispose() => end(); }

    public IDisposable Watch(bool keys, bool mouse, Func<SeenInput, bool> seen)
    {
        var w = (keys, mouse, seen);
        lock (_all) _all.Add(w);
        return new End(() => { lock (_all) _all.Remove(w); });
    }

    /// <summary>True when somebody kept it from other programs.</summary>
    public bool Send(SeenInput e)
    {
        (bool Keys, bool Mouse, Func<SeenInput, bool> Seen)[] now;
        lock (_all) now = [.. _all];
        bool kept = false;
        foreach (var w in now) if (e.Kind == SeenKind.Key ? w.Keys : w.Mouse) kept |= w.Seen(e);
        return kept;
    }

    public bool Key(string key, bool down, long time = 0) => Send(new(SeenKind.Key, key, default, down, 0, 0, 0, false, false, false, time));
    public bool Button(DeviceMacro.Core.MouseButton b, bool down, int x, int y, long time = 0) => Send(new(SeenKind.Button, null, b, down, x, y, 0, false, false, false, time));
    public bool Move(int x, int y, long time = 0) => Send(new(SeenKind.Move, null, default, false, x, y, 0, false, false, false, time));
}

sealed class FakeNameless : INamelessButtons
{
    sealed class End(Action end) : IDisposable { public void Dispose() => end(); }
    volatile Action? _happened;
    public bool Watched => _happened != null;
    public int Product;
    public void Send() => _happened?.Invoke();
    public IDisposable Watch(int product, string plug, Action happened)
    {
        (Product, _happened) = (product, happened);
        return new End(() => _happened = null);
    }
}

sealed class FakeStartup : DeviceMacro.App.IStartup
{
    public bool On { get; private set; }
    public bool Refuses;
    public void Set(bool on)
    {
        if (Refuses) throw new UnauthorizedAccessException("no");
        On = on;
    }
}
