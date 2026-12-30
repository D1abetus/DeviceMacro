namespace DeviceMacro.Core;

/// <summary>
/// The Corsair Scimitar mice with a cable: twelve side buttons and two behind the wheel. Facts are from ckb-next and
/// https://github.com/VoidFyre/OpenRGBScimitarButtonsPlugin.
/// </summary>
public static class Scimitar
{
    /// <summary>Scimitar RGB, Scimitar PRO RGB and Scimitar RGB Elite.</summary>
    public static readonly int[] Products = [0x1B1E, 0x1B3E, 0x1B8B];
    public const string DpiUp = "DpiUp", DpiDown = "DpiDown";
    const int Buttons = 20, FirstSide = 9, SpeedUp = 6, SpeedDown = 7;
    const uint AnswerPage = 0xFFFF_0000;
    const byte Set = 0x07, Get = 0x0E, FieldSpecial = 0x04, FieldKeyInput = 0x40, FieldMouse = 0x13;
    public const byte Stage = 0x02, Stages = 0x05;

    public static readonly IReadOnlyList<BoxControl> Controls =
        [.. Enumerable.Range(1, 12).Select(i => new BoxControl($"Side{i}", $"Side button {i}", "Normal")), new(DpiUp, "Front button behind the wheel", "Speed up"), new(DpiDown, "Rear button behind the wheel", "Speed down")];

    static int Number(string id) => id switch { DpiUp => SpeedUp, DpiDown => SpeedDown, _ => int.Parse(id["Side".Length..]) + FirstSide - 1 };
    static string? Id(int number) => number switch { SpeedUp => DpiUp, SpeedDown => DpiDown, >= FirstSide and < FirstSide + 12 => $"Side{number - FirstSide + 1}", _ => null };

    // The first byte of each is the empty report number.
    static byte[] Packet(params byte[] head) => [0, .. Protocol.Packet(head)];
    public static byte[] Ask(byte what) => Packet(Get, FieldMouse, what, 1);
    public static byte[] GoTo(int stage) => Packet(Set, FieldMouse, Stage, 0, (byte)stage);
    /// <summary>With this on, the buttons behind the wheel do nothing by themselves.</summary>
    public static byte[] Take(bool on) => Packet(Set, FieldSpecial, (byte)(on ? 2 : 1));

    /// <summary>The buttons that have a macro tell only this app. The others stay as they are for Windows.</summary>
    public static byte[] Modes(Func<string, bool> isOurs)
    {
        var p = Packet(Set, FieldKeyInput, Buttons);
        for (int n = 1; n <= Buttons; n++)
        {
            p[3 + n * 2] = (byte)n;
            p[4 + n * 2] = (byte)(n is SpeedUp or SpeedDown || Id(n) is { } id && isOurs(id) ? 0x40 : 0x80);
        }
        return p;
    }
    public static byte[] AllNormal() => Modes(_ => false);

    /// <summary>Turns the mouse's own report into values: one for each button, or the answer to a question.</summary>
    public static IReadOnlyList<BoxValue> Values(ReadOnlySpan<byte> report)
    {
        var b = Protocol.Body(report);
        if (b.Length > 4 && b[0] == Get && b[1] == FieldMouse) return [new(AnswerPage | b[2], b[4], 0, 255)];
        if (b.Length < 4 || b[0] != 0x03) return [];
        var values = new List<BoxValue>();
        for (int n = SpeedUp; n <= Buttons; n++) values.Add(new((uint)n, b[1 + (n - 1) / 8] >> (n - 1) % 8 & 1, 0, 1));
        return values;
    }

    public static string? Button(BoxValue v) => v.Usage <= Buttons ? Id((int)v.Usage) : null;
    public static byte? Answer(BoxValue v, byte what) => v.Usage == (AnswerPage | what) ? (byte)v.Value : null;

    /// <summary>The next speed that is in use, from 1 to 5. Place 0 is the sniper's speed.</summary>
    public static int Next(int stage, int inUse, int step)
    {
        for (int i = 0, s = stage; i < 5; i++)
        {
            s = (s - 1 + step + 5) % 5 + 1;
            if ((inUse >> s & 1) != 0) return s;
        }
        return stage;
    }
}

/// <summary>Keeps a Scimitar connected. It is left alone until one of its buttons has something set.</summary>
public sealed class ScimitarSession(IBoxFinder finder, MacroPlayer player, DeviceSetup setup, string device = DeviceIds.Scimitar)
    : BoxSession(finder, player, setup, device, "Scimitar", "Scimitar not found. Check its cable.")
{
    string _taken = "";
    int _stage, _inUse, _steps;

    protected override void Begin(IBoxLink link) => (_taken, _stage, _inUse, _steps) = ("", 0, 0, 0);

    protected override void Work(IBoxLink link)
    {
        var ours = Setup.Buttons.Where(b => b.Value != null).Select(b => b.Key).Order().ToList();
        string now = string.Join(",", ours);
        if (now != _taken)
        {
            if (now == "") GiveBack(link);
            else
            {
                if (_taken == "")
                {
                    link.Write(Scimitar.Ask(Scimitar.Stages));
                    link.Write(Scimitar.Ask(Scimitar.Stage));
                    link.Write(Scimitar.Take(true));
                    Thread.Sleep(30);
                }
                link.Write(Scimitar.Modes(ours.Contains));
            }
            _taken = now;
        }
        // The buttons behind the wheel stop changing the speed while the app has the mouse, so it is done from here.
        int steps = Interlocked.Exchange(ref _steps, 0);
        if (steps == 0 || _inUse == 0 || _taken == "") return;
        for (; steps != 0; steps -= Math.Sign(steps)) _stage = Scimitar.Next(_stage, _inUse, Math.Sign(steps));
        link.Write(Scimitar.GoTo(_stage));
    }

    protected override void End(IBoxLink link)
    {
        if (_taken != "") GiveBack(link);
    }

    static void GiveBack(IBoxLink link)
    {
        link.Write(Scimitar.AllNormal());
        link.Write(Scimitar.Take(false));
    }

    protected override IEnumerable<(string Id, bool Down)> Read(BoxValue value, Func<string, bool> wasDown)
    {
        if (Scimitar.Answer(value, Scimitar.Stage) is { } stage) _stage = stage;
        if (Scimitar.Answer(value, Scimitar.Stages) is { } inUse) _inUse = inUse;
        if (Scimitar.Button(value) is not { } id) yield break;
        bool down = value.Value != 0;
        if (down && !wasDown(id) && (id is Scimitar.DpiUp or Scimitar.DpiDown) && Setup.Buttons.GetValueOrDefault(id) == null)
        {
            Interlocked.Add(ref _steps, id == Scimitar.DpiUp ? 1 : -1);
            Wake();
        }
        yield return (id, down);
    }
}
