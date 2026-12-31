using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public sealed class KeyMouseTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), $"keymouse-{Guid.NewGuid():N}");
    readonly FakeWatcher _keys = new();
    readonly FakeInput _input = new();
    readonly MacroPlayer _player;
    readonly List<string> _problems = [];

    public KeyMouseTests() => _player = new(_input);
    public void Dispose()
    {
        _player.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    static KeyMouseModel Model(string name) => KeyMouse.Models.First(m => m.Name == name);
    static string Id(KeyMouseModel m, string place) => m.Buttons.First(b => b.Place == place).Id;
    static Macro Text(string t) => new() { Steps = [new() { Kind = StepKind.Text, Text = t }] };
    static DeviceSetup Setup(params (string, Macro?)[] buttons) => new(new(), buttons.ToDictionary(b => b.Item1, b => b.Item2));

    async Task<KeyMouseSession> Open(FakeKeyMouse mouse, DeviceSetup setup, Func<string, string?>? usedBy = null)
    {
        var s = new KeyMouseSession(mouse, _player, _keys, setup, _folder) { UsedBy = usedBy };
        s.Problem += _problems.Add;
        s.Start();
        await Wait.Until(() => s.Status.Connected, "mouse");
        return s;
    }

    static string KeyOf(KeyMouseModel m, string place) => $"F{13 + m.Buttons.ToList().FindIndex(b => b.Place == place)}";

    public static TheoryData<string> OfWay(bool stored) => [.. KeyMouse.Models.Where(m => m.IsStored == stored).Select(m => m.Name)];
    public static TheoryData<string> Stored => OfWay(true);
    public static TheoryData<string> Working => OfWay(false);

    [Fact]
    public void Each_product_and_button_belongs_to_one_mouse()
    {
        Assert.All(KeyMouse.Models, m => Assert.InRange(m.Buttons.Count, 1, KeyMouse.MostKeys));
        Assert.All(KeyMouse.Models, m => Assert.All(m.Products, p => Assert.Same(m, KeyMouse.ByProduct(m.Vendor, p))));
        Assert.All(KeyMouse.Models, m => Assert.Equal(m.Buttons.Count, m.Buttons.Select(b => b.Code).Distinct().Count()));
        Assert.All(KeyMouse.Models.Where(m => m.Way == KeyMouseWay.Razer), m => Assert.All(m.Buttons, b => Assert.Equal(7, b.Own.Length)));
        Assert.Null(KeyMouse.ByProduct(Naga.Vendor, Naga.Cable));
        Assert.Null(KeyMouse.ByProduct(KeyMouse.SteelSeries, 0x1858)); // an Aerox 9, whose buttons are not known
    }

    [Theory, MemberData(nameof(Stored))]
    public async Task Razer_writes_only_when_asked_and_puts_back_what_was_there(string name)
    {
        var m = Model(name);
        var mouse = new FakeKeyMouse(m);
        var last = m.Buttons[^1];
        byte[] had = [1, last.Code, 0, 2, 2, 0, 0x04, 0, 0, 0]; // the person has A on it
        mouse.Records[last.Code] = had;
        using var s = await Open(mouse, Setup((last.Id, Text("hello"))));
        await Task.Delay(500);
        Assert.True(s.NeedsStoring);
        Assert.Equal((0, 0), (mouse.Writes, _keys.Count));
        Assert.Equal(m.Battery, s.Battery != null);
        s.Store();
        await Wait.Until(() => !s.NeedsStoring && !s.IsBusy, "stored");
        Assert.Equal(1, mouse.Writes);
        string key = KeyOf(m, last.Place);
        Assert.True(_keys.Key(key, true));
        Assert.True(_keys.Key(key, false));
        await Wait.Until(() => _input.Log.Contains("text:hello"), "macro");
        Assert.False(_keys.Key("A", true));
        s.SetUp(Setup());
        Assert.True(s.NeedsStoring);
        s.Store();
        await Wait.Until(() => !s.NeedsStoring && !s.IsBusy, "given back");
        Assert.Equal(had, mouse.Records[last.Code]);
        Assert.False(_keys.Key(key, true));
        Assert.Empty(_problems);
    }

    [Fact]
    public async Task A_stored_button_with_nothing_set_does_what_it_did()
    {
        var m = Model("DeathAdder V3");
        var mouse = new FakeKeyMouse(m);
        mouse.Records[4] = [1, 4, 0, 2, 2, 0, KeyMouse.UsageOf(1), 0, 0, 0];
        using var s = await Open(mouse, Setup());
        Assert.True(_keys.Key("F14", true));
        await Wait.Until(() => _input.Log.Count == 1, "back");
        Assert.True(_keys.Key("F14", false));
        await Wait.Until(() => _input.Log.Count == 2, "back up");
        Assert.Contains("Back", _input.Log.First());
        // Without a copy it gets what the maker gave it.
        s.Store();
        await Wait.Until(() => !s.NeedsStoring && !s.IsBusy, "given back");
        Assert.Equal([1, 4, 0, 1, 1, 4, 0, 0, 0, 0], mouse.Records[4]);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task Razer_without_the_command_is_left_alone(bool silent)
    {
        var m = Model("Viper V3 HyperSpeed");
        var mouse = new FakeKeyMouse(m) { HasButtons = false, IsSilent = silent };
        using var s = await Open(mouse, Setup((m.Buttons[0].Id, null)));
        Assert.False(s.CanSet);
        Assert.False(s.NeedsStoring);
        s.Store();
        await Wait.Until(() => !s.IsBusy, "nothing");
        Assert.Equal(0, mouse.Writes);
    }

    [Fact]
    public async Task A_button_that_the_mouse_does_not_keep_undoes_the_others()
    {
        var m = Model("Cobra Pro");
        var mouse = new FakeKeyMouse(m) { Stuck = 5 };
        var before = mouse.Records.ToDictionary(r => r.Key, r => r.Value.ToArray());
        using var s = await Open(mouse, Setup((Id(m, "Back"), null), (Id(m, "Forward"), null)));
        s.Store();
        await Wait.Until(() => _problems.Count == 1 && !s.IsBusy, "problem");
        Assert.Contains("were not changed", _problems[0]);
        Assert.All(before, b => Assert.Equal(b.Value, mouse.Records[b.Key]));
    }

    [Theory, MemberData(nameof(Working))]
    public async Task Others_take_the_buttons_by_themselves_and_give_them_back(string name)
    {
        var m = Model(name);
        foreach (int product in m.Products)
        {
            var mouse = new FakeKeyMouse(m, product);
            var s = await Open(mouse, Setup());
            await Task.Delay(400);
            Assert.Equal(0, mouse.Writes);
            Assert.False(s.NeedsStoring);
            foreach (var b in m.Buttons)
            {
                s.SetUp(Setup((b.Id, Text(b.Id))));
                string key = KeyOf(m, b.Place);
                await Wait.Until(() => _keys.Key(key, true), b.Place);
                Assert.True(_keys.Key(key, false));
                await Wait.Until(() => _input.Log.Contains($"text:{b.Id}"), "macro");
                Assert.Equal([b.Code], mouse.Far);
            }
            Assert.Equal(m.Battery, s.Battery != null);
            _input.Log.Clear();
            s.Dispose();
            Assert.Empty(mouse.Far);
            Assert.False(mouse.Saved);
        }
        Assert.Empty(_problems);
    }

    [Fact]
    public void SteelSeries_map_has_the_known_form()
    {
        var m = Model("Aerox 5");
        var p = SteelDriver.MapOf(m, [.. m.Buttons.Select(b => b.Place == "Extra1")]);
        Assert.Equal("2A" + "0100000000" + "0200000000" + "0300000000" + "0400000000" + "0500000000" + "3000000000" + "516C000000" + "0000000000" + "0000000000" + "3100000000" + "3200000000", Convert.ToHexString(p));
    }

    [Fact]
    public async Task Asus_that_does_not_take_the_keys_gets_back_what_it_had()
    {
        var m = Model("ROG Spatha X");
        var mouse = new FakeKeyMouse(m) { Stuck = 0xEB };
        using var s = await Open(mouse, Setup((Id(m, "SideA"), null), (Id(m, "SideB"), null)));
        await Wait.Until(() => _problems.Count == 1, "problem");
        await Task.Delay(500);
        Assert.Single(_problems);
        Assert.Empty(mouse.Far);
        Assert.False(_keys.Key(KeyOf(m, "SideA"), true));
    }

    [Theory, InlineData("Naga V2 HyperSpeed"), InlineData("Aerox 5 Wireless"), InlineData("ROG Spatha X")]
    public async Task A_sleeping_mouse_is_used_when_it_wakes_up(string name)
    {
        var m = Model(name);
        var mouse = new FakeKeyMouse(m, m.Wireless?[0] ?? m.Products[0]) { Asleep = true };
        using var s = new KeyMouseSession(mouse, _player, _keys, Setup(), _folder);
        s.Start();
        await Wait.Until(() => s.Status.Text.Contains("asleep"), "asleep");
        Assert.True(s.Status is { Present: true, Connected: false });
        mouse.Asleep = false;
        s.Reconnect();
        await Wait.Until(() => s.Status.Connected, "awake");
        mouse.Present = false;
        await Wait.Until(() => !s.Status.Present, "gone");
    }

    [Fact]
    public async Task A_key_that_a_keyboard_uses_is_not_put_on_a_mouse()
    {
        var m = Model("Rival 5");
        var mouse = new FakeKeyMouse(m);
        using var s = await Open(mouse, Setup((m.Buttons[0].Id, Text("first"))), key => key == "F13" ? "Keychron Q1" : null);
        await Wait.Until(() => _problems.Count == 1, "problem");
        Assert.Contains("Keychron Q1", _problems[0]);
        Assert.False(s.Sends("F13"));
        s.SetUp(Setup((m.Buttons[1].Id, Text("second"))));
        await Wait.Until(() => s.Sends("F14"), "the other button");
        Assert.False(s.Sends("F13"));
        Assert.Single(_problems);
    }

    [Fact]
    public async Task Two_mice_do_not_use_the_same_keys()
    {
        var a = Model("Rival 5");
        var b = Model("Aerox 5");
        FakeKeyMouse first = new(a), second = new(b);
        using var s = await Open(first, Setup((a.Buttons[0].Id, Text("first"))));
        await Wait.Until(() => first.Far.Count == 1, "first");
        using var t = await Open(second, Setup((b.Buttons[0].Id, Text("second"))));
        await Wait.Until(() => _problems.Count == 1, "problem");
        Assert.Contains("Another mouse", _problems[0]);
        Assert.Empty(second.Far);
        s.Off = true;
        await Wait.Until(() => first.Far.Count == 0 && _keys.Count == 0, "given back");
        t.Reconnect();
        await Wait.Until(() => second.Far.Count == 1, "second");
    }
}

/// <summary>A mouse that remembers which of its buttons send the keys F13 to F24.</summary>
public sealed class FakeKeyMouse(KeyMouseModel model, int product = 0) : IKeyMouseFinder, IRazerLink
{
    byte[] _answer = [];
    /// <summary>For Razer, what each button has by its number.</summary>
    public Dictionary<byte, byte[]> Records { get; } = model.Way == KeyMouseWay.Razer ? model.Buttons.ToDictionary(b => b.Code, b => (byte[])[1, b.Code, 0, .. b.Own]) : [];
    readonly byte[] _rog = [.. RogDriver.Order.SelectMany(c => new byte[] { c, 1 })];
    byte[] _map = [];
    public int Writes, Stuck = -1;
    public bool HasButtons = true, IsSilent, Asleep, Saved;
    public bool Present { get; set; } = true;
    public int Product { get; } = product == 0 ? model.Products[0] : product;

    static bool IsFar(int usage) => usage is >= 0x68 and <= 0x73;
    /// <summary>The numbers of the buttons that send a far key.</summary>
    public IReadOnlyList<byte> Far => model.Way switch
    {
        KeyMouseWay.Razer => [.. Records.Values.Where(r => r[3] == 2 && IsFar(r[6])).Select(r => r[1])],
        KeyMouseWay.SteelSeries => [.. Enumerable.Range(0, _map.Length / 5).Where(i => _map[i * 5] == 0x51 && IsFar(_map[i * 5 + 1])).Select(i => (byte)(i + 1))],
        _ => [.. RogDriver.Order.Where((_, i) => _rog[i * 2 + 1] == 0 && IsFar(_rog[i * 2]))]
    };

    public IRazerLink? Open(out KeyMouseModel? found, out string problem)
    {
        (found, problem) = (Present ? model : null, "");
        return Present ? this : null;
    }
    public void Dispose() { }
    public byte[] Receive()
    {
        var a = _answer;
        if (model.Way != KeyMouseWay.Razer) _answer = [];
        return [.. a];
    }

    public void Send(byte[] c)
    {
        if (model.Way == KeyMouseWay.Razer) Razer(c);
        else if (model.Way == KeyMouseWay.SteelSeries) Steel(c);
        else Rog(c);
    }

    void Razer(byte[] c)
    {
        Assert.Equal((90, 0x1F), (c.Length, c[1]));
        var a = c.ToArray();
        a[0] = 2;
        if (Asleep || c[6] == 2 && !HasButtons && IsSilent) a[0] = 0;
        else if (c[6] == 2 && (!HasButtons || c[8] != 1 || !Records.ContainsKey(c[9]))) a[0] = 5;
        else
            switch (c[6], c[7])
            {
                case (2, 0x8C): Records[c[9]].CopyTo(a, 8); break;
                case (2, 0x0C):
                    Writes++;
                    if (c[9] != Stuck) Records[c[9]] = c[8..18];
                    break;
                case (5, 0x84): a[8] = 1; break;
                case (7, 0x80): a[9] = 153; break;
                case (7, 0x84): a[0] = 5; break;
                case (0, 0x81): break;
                default: throw new InvalidOperationException($"Unknown command {c[6]:X2}/{c[7]:X2}");
            }
        _answer = a;
    }

    void Steel(byte[] c)
    {
        bool far = model.IsWireless(Product);
        Assert.Equal(far, (c[0] & 0x40) != 0);
        if (Asleep)
        {
            _answer = [c[0], 0];
            return;
        }
        switch (c[0] & ~0x40)
        {
            case 0x2A:
                Assert.Equal(56, c.Length);
                Writes++;
                _map = c[1..];
                break;
            case 0x92: _answer = [c[0], 0x80 | 13, 0]; return;
            case 0x11: Saved = true; break;
            default: throw new InvalidOperationException($"Unknown command {c[0]:X2}");
        }
        _answer = far ? [c[0], 0] : [];
    }

    void Rog(byte[] c)
    {
        var a = new byte[64];
        (a[0], a[1]) = (c[0], c[1]);
        if (Asleep) (a[0], a[1]) = (0xFF, 0xAA);
        else if ((c[0], c[1]) == (0x12, 0x05)) _rog.CopyTo(a, 4);
        else if ((c[0], c[1]) == (0x51, 0x21))
        {
            Assert.Equal(1, c[5]);
            Writes++;
            int at = Array.IndexOf(RogDriver.Order, c[4]) * 2;
            if (c[4] != Stuck) (_rog[at], _rog[at + 1]) = (c[6], c[7]);
        }
        else if (c[0] == 0x50) Saved = true;
        else throw new InvalidOperationException($"Unknown command {c[0]:X2}{c[1]:X2}");
        _answer = a;
    }
}
