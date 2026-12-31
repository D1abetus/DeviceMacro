namespace DeviceMacro.Core;

/// <summary>
/// The Razer BlackWidow V4 Pro. Its commands have the same form as those of <see cref="Naga"/>. What its macro keys tell is from the openrazer-win
/// and OpenRazer projects.
/// </summary>
public static class BlackWidow
{
    public const string Name = "BlackWidow V4 Pro";
    public const int Product = 0x028D, KeyReport = 0x04;
    const byte Sender = 0x1F, DriverMode = 3;
    const uint KeyPage = 0xFFF3_0000;

    static readonly (BoxControl Control, int Code)[] Keys =
        [.. Enumerable.Range(0, 5).Select(i => (new BoxControl($"M{i + 1}", $"M{i + 1} key"), 0x20 + i)), .. Enumerable.Range(0, 3).Select(i => (new BoxControl($"Side{i + 1}", $"Side button {i + 1}"), 0x63 + i)), (new("DialPress", "Dial press"), 0x60)];
    public static readonly IReadOnlyList<BoxControl> Controls = [.. Keys.Select(k => k.Control)];
    public static BoxControl Find(string id) => Controls.First(c => c.Id == id);

    public static byte[] AskFirmware() => Naga.Command(0x00, 0x81, 2, Sender);
    public static byte[] AskMode() => Naga.Command(0x00, 0x84, 2, Sender);
    /// <summary>In this mode the macro keys tell programs about themselves instead of doing what is stored in the keyboard.</summary>
    public static byte[] Take(bool on) => Naga.Command(0x00, 0x04, 2, Sender, on ? DriverMode : (byte)0, 0);
    public static bool IsTaken(byte[] answer) => answer[0] == DriverMode;

    /// <summary>A report lists the keys that are down now.</summary>
    public static IReadOnlyList<BoxValue> Values(byte[] report) =>
        report.Length < 2 || report[0] != KeyReport ? [] : [.. Keys.Select(k => new BoxValue(KeyPage | (uint)k.Code, Array.IndexOf(report, (byte)k.Code, 1) > 0 ? 1 : 0, 0, 1))];

    public static IEnumerable<(string Id, bool Down)> Read(BoxValue v)
    {
        foreach (var (control, code) in Keys)
            if (v.Usage == (KeyPage | (uint)code)) yield return (control.Id, v.Value != 0);
    }
}

/// <summary>Keeps a BlackWidow V4 Pro connected. It is left alone until one of its macro keys has something set.</summary>
public sealed class BlackWidowSession(IBoxFinder finder, MacroPlayer player, DeviceSetup setup, string device = DeviceIds.BlackWidow)
    : BoxSession(finder, player, setup, device, BlackWidow.Name, "BlackWidow V4 Pro not found. Check its cable.")
{
    bool _taken;
    long _seen;

    protected override void Begin(IBoxLink link)
    {
        (_taken, _seen) = (false, Environment.TickCount64);
        var a = NagaSession.Ask((IRazerLink)link, BlackWidow.AskFirmware());
        Say($"{BlackWidow.Name}: firmware {a[0]}.{a[1]}");
    }

    protected override void Work(IBoxLink link)
    {
        long now = Environment.TickCount64;
        // The PC slept, and the keyboard may have gone back to its own mode.
        if (now - _seen > 10_000) _taken = false;
        _seen = now;
        bool want = BlackWidow.Controls.Any(c => Setup.Buttons.ContainsKey(c.Id));
        if (want == _taken) return;
        Switch(link, want);
        if (want && !BlackWidow.IsTaken(NagaSession.Ask((IRazerLink)link, BlackWidow.AskMode()))) throw new RazerException("It does not give its macro keys to programs.");
    }

    void Switch(IBoxLink link, bool on)
    {
        NagaSession.Ask((IRazerLink)link, BlackWidow.Take(on));
        _taken = on;
    }

    protected override void End(IBoxLink link)
    {
        if (_taken) Switch(link, false);
    }

    protected override IEnumerable<(string Id, bool Down)> Read(BoxValue value, Func<string, bool> wasDown) => BlackWidow.Read(value);
}
