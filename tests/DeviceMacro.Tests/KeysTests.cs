using System.Collections.Concurrent;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public sealed class KeysTests : IDisposable
{
    readonly FakeWatcher _keys = new();
    readonly FakeInput _input = new();
    readonly MacroPlayer _player;
    readonly string _folder = Path.Combine(Path.GetTempPath(), $"via-{Guid.NewGuid():N}");
    readonly List<string> _problems = [];

    public KeysTests() => _player = new(_input);
    public void Dispose()
    {
        _player.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    static Macro Text(string t) => new() { Steps = [new() { Kind = StepKind.Text, Text = t }] };
    static DeviceSetup Setup(Lighting? light = null, params (string, Macro?)[] buttons) => new(light ?? new(), buttons.ToDictionary(b => b.Item1, b => b.Item2));

    // --- Corsair -----------------------------------------------------------------------

    [Fact]
    public void Corsair_commands_have_the_known_form()
    {
        var k100 = Bragi.Take(Bragi.K100, true).Single();
        Assert.Equal(1025, k100.Length);
        Assert.Equal([0, 8, 1, 3, 0, 2, 0], k100[..7]);
        var vanguard = Bragi.Take(Bragi.Vanguard, true).ToList();
        Assert.Equal(2, vanguard.Count);
        Assert.Equal([0, 0, 1, 1, 0x1B, 1], vanguard[0][..6]);
        Assert.Equal([0, 0, 1, 1, 1, 3, 0, 2], vanguard[1][..8]);
        Assert.Equal([0, 0, 1, 1, 1, 3, 0, 1], Bragi.Take(Bragi.Vanguard, false).Single()[..8]);

        var keys = Bragi.Keys(Bragi.K100, id => id == "G2").ToList();
        Assert.Equal(3, keys.Count);
        Assert.Equal([0, 8, 0x0D, 2, 2], keys[0][..5]);
        Assert.Equal([0, 8, 6, 2, 138, 0, 0, 0], keys[1][..8]);
        Assert.Equal([132], Enumerable.Range(0, 138).Where(i => keys[1][8 + i] == 0));
        Assert.Equal([0, 8, 5, 1, 2], keys[2][..5]);

        // The small packets of the K55 need three pieces for 141 bytes.
        var small = Bragi.Keys(Bragi.K55, id => id == "G6").ToList();
        Assert.All(small, p => Assert.Equal(65, p.Length));
        Assert.Equal([0x0D, 6, 7, 7, 5], small.Select(p => (int)p[2]));
        byte[] all = [.. small[1..4].SelectMany(p => p[4..])];
        Assert.Equal([137, 0, 0, 0], all[..4]);
        Assert.Equal([136], Enumerable.Range(0, 137).Where(i => all[4 + i] == 0));

        var table = Bragi.Table(Bragi.Vanguard, id => id is "S1" or "Deck");
        Assert.Equal((141, 56, 57, 56, 57, 59, 63, 0), (table.Length, table[131], table[132], table[138], table[4], table[58], table[106], table[0]));
        Assert.Equal(107 + 2, table.Count(b => b != 0)); // all keys of the keyboard, and two of European ones

        var red = new Rgb(255, 0, 1);
        Assert.Equal([0, 8, 6, 0, 18, 0, 0, 0, 0, 255, 255, 255, 255, 255, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 0], Bragi.Color(Bragi.K55, red)[..27]);
        Assert.Equal([0, 8, 6, 1, 0x45, 2, 0, 0, 0x12, 0, 255, 0, 1, 255, 0, 1], Bragi.Color(Bragi.K100, red)[..16]);
        Assert.Equal([0, 0, 1, 1, 6, 1, 0xB2, 1, 0, 0, 0x12, 0, 255, 0, 1], Bragi.Color(Bragi.Vanguard, red)[..15]);
    }

    public static TheoryData<int, string, string> Corsairs => new() { { 0x1B7C, "G1", "G6" }, { 0x1BA4, "G1", "G6" }, { 0x2B21, "S1", "S6" } };

    [Theory, MemberData(nameof(Corsairs))]
    public async Task Corsair_keys_run_macros_and_the_keyboard_is_given_back(int product, string first, string last)
    {
        BragiSession.LightsMs = 1;
        var keyboard = new FakeBragi(product);
        using (var s = new BragiSession(keyboard, _player, Setup(new() { BaseColor = "#FF0000" })))
        {
            s.Start();
            await Wait.Until(() => s.Status.Connected && keyboard.Color == new Rgb(255, 0, 0), "color");
            Assert.True(keyboard.Taken);
            Assert.Equal(keyboard.Model.Name, s.Status.Text);
            Assert.Null(keyboard.Table); // no key was set
            s.SetUp(Setup(new() { Effect = LightEffect.Off }, (first, Text("one")), (last, null)));
            await Wait.Until(() => keyboard.Table != null && keyboard.Color == Rgb.Black, "setup");
            Assert.True(keyboard.IsOurs(131) && keyboard.IsOurs(136) && !keyboard.IsOurs(132) && !keyboard.IsOurs(4));
            keyboard.Hold(131);
            keyboard.Hold(131, 4); // another key beside it
            keyboard.Hold();
            keyboard.Hold(136);
            keyboard.Hold();
            await Wait.Until(() => _input.Log.Count == 1, "macro");
            s.SetUp(Setup(new() { Effect = LightEffect.Cycle, Seconds = 1 }));
            await Wait.Until(() => !keyboard.IsOurs(131) && keyboard.Colors > 6, "moving lights");
        }
        Assert.Equal(["text:one"], _input.Log);
        Assert.False(keyboard.Taken);
    }

    [Fact]
    public async Task Dial_of_the_Vanguard_is_the_volume_until_something_is_set()
    {
        BragiSession.LightsMs = 1;
        var keyboard = new FakeBragi(0x2B21);
        using var s = new BragiSession(keyboard, _player, Setup(null, (Bragi.DialLeft, Text("left"))));
        s.Start();
        await Wait.Until(() => s.Status.Connected, "keyboard");
        keyboard.Turn(1);
        await Wait.Until(() => _input.Log.Count == 1, "volume");
        keyboard.Turn(-1);
        await Wait.Until(() => _input.Log.Count == 2, "macro");
        keyboard.Hold(129);
        keyboard.Hold();
        await Wait.Until(() => _input.Log.Count == 3, "mute");
        Assert.Contains("VolumeUp", _input.Log.ElementAt(0));
        Assert.Equal("text:left", _input.Log.ElementAt(1));
        Assert.Contains("Mute", _input.Log.ElementAt(2));
    }

    // --- Razer -------------------------------------------------------------------------

    [Fact]
    public async Task BlackWidow_is_left_alone_until_a_key_is_set()
    {
        Assert.Equal([0, 0x1F, 0, 0, 0, 2, 0, 4, 3, 0], BlackWidow.Take(true)[..10]);
        var keyboard = new FakeBlackWidow();
        using (var s = new BlackWidowSession(keyboard, _player, Setup()))
        {
            s.Start();
            await Wait.Until(() => s.Status.Connected, "keyboard");
            await Task.Delay(100);
            Assert.Equal((0, 0), (keyboard.Mode, keyboard.Writes));
            s.SetUp(Setup(null, ("M1", Text("one")), ("Side3", Text("side"))));
            await Wait.Until(() => keyboard.Mode == 3, "driver mode");
            keyboard.Say(4, 0x20);
            keyboard.Say(4, 0x20, 0x65);
            keyboard.Say(4, 0x20);
            keyboard.Say(4);
            keyboard.Say(1, 0x20); // the ordinary keys
            await Wait.Until(() => _input.Log.Count == 2, "macros");
            Assert.Equal(["text:one", "text:side"], _input.Log.Order());
            s.SetUp(Setup());
            await Wait.Until(() => keyboard.Mode == 0, "own mode");
            s.SetUp(Setup(null, ("M5", null)));
            await Wait.Until(() => keyboard.Mode == 3, "driver mode");
        }
        Assert.Equal(0, keyboard.Mode);
    }

    // --- Logitech ----------------------------------------------------------------------

    [Theory, InlineData("G915 X LIGHTSPEED", 0x40B5), InlineData("G915 X", 0), InlineData("G913 X LIGHTSPEED", 0), InlineData("G815 X", 0)]
    public async Task G915_X_types_its_own_keys_until_something_is_set(string name, int model)
    {
        var k = new FakeLogi(name, model, receiver: model != 0, product: model == 0 ? 0xC359 : 0).With(0x0005, (_, _) => null);
        using var s = new LogiKeysSession(k, _player, DeviceSetup.Empty, watcher: _keys);
        s.Start();
        await Wait.Until(() => s.Status.Connected, "keyboard");
        Assert.True(s.Model.TypesOwn);
        Assert.Contains(s.Model.Name, name);
        Assert.Equal(0, _keys.Count);
        Assert.False(_keys.Key("F13", true));
        s.SetUp(Setup(null, ("G1", Text("one")), ("G9", null)));
        await Wait.Until(() => _keys.Count == 1, "listening");
        Assert.True(_keys.Key("F13", true) && _keys.Key("F13", false) && _keys.Key("F21", true) && _keys.Key("F21", false));
        Assert.False(_keys.Key("F14", true) || _keys.Key("F14", false) || _keys.Key("F22", true) || _keys.Key("F12", true));
        await Wait.Until(() => _input.Log.Count == 1, "macro");
        Assert.DoesNotContain(k.Calls, c => !c.StartsWith("refused"));
        k.Unplug();
        await Wait.Until(() => _keys.Count == 0, "not listening");
    }

    // --- VIA ---------------------------------------------------------------------------

    async Task<ViaSession> Open(FakeVia keyboard, DeviceSetup? setup = null, Func<string, string?>? usedBy = null)
    {
        var s = new ViaSession(keyboard, _player, _keys, setup ?? Setup(), _folder) { UsedBy = usedBy };
        s.Problem += _problems.Add;
        s.Start();
        await Wait.Until(() => s.Status.Connected, "keyboard");
        return s;
    }

    async Task Pick(ViaSession s, int slot, string key)
    {
        s.Pick(slot);
        Assert.Equal(slot, s.Picking);
        Assert.True(_keys.Key(key, true));
        Assert.True(_keys.Key(key, false));
        await Wait.Until(() => !s.Busy && s.Picking == null, "picked");
    }

    [Fact]
    public void Via_knows_the_keys_by_their_USB_numbers()
    {
        Assert.Equal((0x04, 0x27, 0x3A, 0x28, 0x53, 0x62, 0xE7), (Via.CodesOf("KeyA")[0], Via.CodesOf("Digit0")[0], Via.CodesOf("F1")[0], Via.CodesOf("Enter")[0], Via.CodesOf("NumLock")[0], Via.CodesOf("NumPad0")[0], Via.CodesOf("MetaRight")[0]));
        Assert.Equal((0x46, 0x4F, 0x52, 0x58, 0x63, 0x64, 0x65), (Via.CodesOf("PrintScreen")[0], Via.CodesOf("ArrowRight")[0], Via.CodesOf("ArrowUp")[0], Via.CodesOf("NumPadEnter")[0], Via.CodesOf("NumPadDecimal")[0], Via.CodesOf("IntlBackslash")[0], Via.CodesOf("ContextMenu")[0]));
        Assert.Equal((0x35, 0x39), (Via.CodesOf("Backquote")[0], Via.CodesOf("CapsLock")[0]));
        // Every key that can be pressed is known, except the hidden ones.
        Assert.Empty(InputKeys.All.Where(k => Via.CodesOf(k.Id).Count == 0 && Naga.ButtonOf(k.Id) < 0).Select(k => k.Id));
        Assert.Equal((0x68, 0x73), (Via.CodeOf(0), Via.CodeOf(11)));
    }

    [Fact]
    public async Task Picked_keys_run_macros_and_are_given_back()
    {
        var keyboard = new FakeVia();
        byte[] before = [.. keyboard.Memory];
        using var s = await Open(keyboard, Setup(null, ("Key1", Text("hello")), ("Key3", null)));
        Assert.Equal((0, 0, "Keychron Q0 Plus"), (keyboard.Writes, _keys.Count, s.Status.Text));
        await Pick(s, 0, "NumPad7");
        await Pick(s, 1, "Tab"); // on two layers
        await Pick(s, 2, "Backslash"); // stored with the number of European keyboards
        Assert.Empty(_problems);
        Assert.Equal((0x68, 0x69, 0x69, 0x6A), (keyboard[0, 5], keyboard[0, 1], keyboard[1, 1], keyboard[0, 8]));
        Assert.True(_keys.Key("F13", true) && _keys.Key("F13", true) && _keys.Key("F13", false));
        await Wait.Until(() => _input.Log.Count == 1, "macro");
        Assert.True(_keys.Key("F14", true) && _keys.Key("F14", true));
        await Wait.Until(() => _input.Log.Count == 2, "own key");
        Assert.True(_keys.Key("F14", false));
        await Wait.Until(() => _input.Log.Count == 3, "own key up");
        Assert.True(_keys.Key("F15", true) && _keys.Key("F15", false)); // disabled
        Assert.False(_keys.Key("F16", true) || _keys.Key("Tab", true));
        Assert.Equal(["text:hello", "+Tab", "-Tab"], _input.Log);
        foreach (int slot in new[] { 0, 1, 2 }) s.GiveBack(slot);
        await Wait.Until(() => s.Keys.Count == 0 && !s.Busy, "given back");
        Assert.Equal(before, keyboard.Memory);
        Assert.Equal(0, _keys.Count);
    }

    [Fact]
    public async Task Picked_keys_are_known_after_a_restart_unless_they_were_changed()
    {
        var keyboard = new FakeVia();
        using (var s = await Open(keyboard))
        {
            await Pick(s, 0, "KeyA");
            await Pick(s, 4, "Escape");
        }
        keyboard[0, 0] = 0x29; // put back with VIA
        int writes = keyboard.Writes;
        using var again = await Open(keyboard);
        Assert.Equal([0], again.Keys.Keys);
        Assert.Equal(("KeyA", writes), (again.Keys[0].Key, keyboard.Writes));
        again.GiveBack(0);
        await Wait.Until(() => again.Keys.Count == 0 && !again.Busy, "given back");
        Assert.Equal(0x04, keyboard[0, 2]);
    }

    [Fact]
    public async Task Keys_that_can_not_be_used_are_told()
    {
        var keyboard = new FakeVia();
        keyboard[1, 7] = 0x69; // F14
        using var s = await Open(keyboard, null, key => key == "F15" ? "Naga" : null);
        s.Pick(2);
        Assert.Null(s.Picking);
        await Pick(s, 1, "KeyA");
        await Pick(s, 0, "KeyZ"); // from another keyboard
        Assert.Equal(3, _problems.Count);
        Assert.Contains("Naga", _problems[0]);
        Assert.Contains("F14", _problems[1]);
        Assert.Contains("not found", _problems[2]);
        Assert.Equal(0, keyboard.Writes);
        // The second write does not stay, so the first is undone.
        keyboard.Stuck = (1, 1);
        byte[] before = [.. keyboard.Memory];
        await Pick(s, 0, "Tab");
        Assert.Contains("was not changed", _problems[3]);
        Assert.Equal(before, keyboard.Memory);
        Assert.Empty(s.Keys);
        Assert.Empty(ViaBackup.Load(Directory.GetFiles(_folder).Single()).Keys);
        s.Pick(3);
        s.StopPicking();
        Assert.False(_keys.Key("KeyA", true));
    }

    [Fact]
    public async Task Keyboard_that_does_not_speak_VIA_is_not_written()
    {
        var keyboard = new FakeVia { Silent = true };
        using var s = new ViaSession(keyboard, _player, _keys, Setup(), _folder);
        s.Start();
        await Wait.Until(() => s.Status.Text.Contains("did not answer"), "silence");
        Assert.Equal(0, keyboard.Writes);
    }
}

/// <summary>One of Corsair's newer keyboards, which remembers what it was told.</summary>
sealed class FakeBragi(int product) : IBoxFinder, IAskLink
{
    readonly List<byte> _coming = [];
    int _open = -1;
    public BragiModel Model { get; } = Bragi.Find(product)!;
    public int Product => product;
    public string Name => Model.Name;
    public bool Taken, LoggedIn;
    public byte[]? Table;
    public Rgb? Color;
    public int Colors;
    public event Action<IReadOnlyList<BoxValue>>? Report;
    public event Action? Lost { add { } remove { } }

    public IBoxLink? Open(out string problem)
    {
        problem = "";
        return this;
    }
    public void Start() { }
    public void Dispose() { }
    public void Write(byte[] report) => Ask(report);

    public byte[]? Ask(byte[] p)
    {
        Assert.Equal(Model.Packet, p.Length);
        Assert.Equal(Model.Head, p[1..(1 + Model.Head.Length)]);
        var c = p[(1 + Model.Head.Length)..];
        bool vanguard = Model == Bragi.Vanguard, small = Model == Bragi.K55;
        int keysAt = small ? 1 : 2, lightsAt = small ? 0 : 1;
        switch (c[0])
        {
            case 0x1B: LoggedIn = true; break;
            case 0x01:
                Assert.True(LoggedIn || !vanguard);
                Taken = c[3] == 2;
                break;
            case 0x0D when c[1] == keysAt && c[2] == 2: _open = keysAt; _coming.Clear(); break;
            case 0x0D: Assert.Equal(lightsAt, c[1]); break;
            case 0x06 or 0x07 when c[1] == keysAt:
                Assert.Equal(_open, c[1]);
                Assert.Equal(c[0] == 6, _coming.Count == 0);
                _coming.AddRange(c[2..]);
                break;
            case 0x06:
                Assert.True(Taken);
                Color = small ? new(c[7], c[13], c[19]) : new(c[8], c[9], c[10]);
                Colors++;
                break;
            case 0x05:
                Table = [.. _coming.Skip(4).Take(_coming[0] | _coming[1] << 8)];
                _open = -1;
                break;
        }
        return new byte[64];
    }

    public bool IsOurs(int key) => Table![key] is 0 or 56 or 58 or 62;

    void Tell(params byte[] start)
    {
        Array.Resize(ref start, 64);
        Report?.Invoke(Bragi.Values(Model, start));
    }

    byte[] Before => new byte[Model.EventAt];

    public void Hold(params int[] keys)
    {
        var bits = new byte[20];
        foreach (int k in keys) bits[k / 8] |= (byte)(1 << k % 8);
        Tell([.. Before, 2, .. bits]);
    }

    public void Turn(int step) => Tell([.. Before, 5, 0, 0, (byte)step]);
}

sealed class FakeBlackWidow : IBoxFinder, IBoxLink, IRazerLink
{
    byte[] _answer = new byte[90];
    public int Mode, Writes;
    public int Product => BlackWidow.Product;
    public bool Present => true;
    public event Action<IReadOnlyList<BoxValue>>? Report;
    public event Action? Lost { add { } remove { } }

    public IBoxLink? Open(out string problem)
    {
        problem = "";
        return this;
    }
    public void Start() { }
    public void Dispose() { }
    public void Write(byte[] report) => Send(report);
    public byte[] Receive() => [.. _answer];
    public void Say(params byte[] start)
    {
        Array.Resize(ref start, 16);
        Report?.Invoke(BlackWidow.Values(start));
    }

    public void Send(byte[] c)
    {
        Assert.Equal(0x1F, c[1]);
        _answer = [.. c];
        _answer[0] = 2;
        if ((c[6], c[7]) == (0, 4)) (Mode, Writes) = (c[8], Writes + 1);
        else if ((c[6], c[7]) == (0, 0x84)) _answer[8] = (byte)Mode;
    }
}

/// <summary>A keyboard with VIA, two layers and ten keys.</summary>
sealed class FakeVia : IBoxFinder, IAskLink
{
    const int KeyCount = 10;
    public byte[] Memory { get; } = new byte[2 * KeyCount * 2];
    public int Writes;
    public bool Silent;
    public (int Layer, int Key)? Stuck;
    public int Product => 0x0201;
    public string Name => "Keychron Q0 Plus";
    public event Action<IReadOnlyList<BoxValue>>? Report { add { } remove { } }
    public event Action? Lost { add { } remove { } }

    public FakeVia()
    {
        int[] first = [0x29, 0x2B, 0x04, 0x05, 0x06, 0x5F, 0x28, 0x5220, 0x32, 0xE1], second = [0x01, 0x2B, 0x01, 0x01, 0x01, 0x4A, 0x01, 0x01, 0x01, 0x01];
        for (int i = 0; i < KeyCount; i++) (this[0, i], this[1, i]) = (first[i], second[i]);
    }

    public int this[int layer, int key]
    {
        get => Memory[(layer * KeyCount + key) * 2] << 8 | Memory[(layer * KeyCount + key) * 2 + 1];
        set => (Memory[(layer * KeyCount + key) * 2], Memory[(layer * KeyCount + key) * 2 + 1]) = ((byte)(value >> 8), (byte)value);
    }

    public IBoxLink? Open(out string problem)
    {
        problem = "";
        return this;
    }
    public void Start() { }
    public void Dispose() { }
    public void Write(byte[] report) => Ask(report);

    public byte[]? Ask(byte[] report)
    {
        Assert.Equal(33, report.Length);
        if (Silent) return null;
        byte[] a = report[1..];
        int at = a[1] << 8 | a[2], count = a[3];
        switch (a[0])
        {
            case 0x01: (a[1], a[2]) = (0, 12); break;
            case 0x11: a[1] = 2; break;
            case 0x12:
                Assert.InRange(count, 1, 28);
                for (int i = 0; i < count; i++) a[4 + i] = at + i < Memory.Length ? Memory[at + i] : (byte)0;
                break;
            case 0x13:
                Writes++;
                if (Stuck is var (layer, key) && at == (layer * KeyCount + key) * 2) break;
                a.AsSpan(4, count).CopyTo(Memory.AsSpan(at));
                break;
            default: a[0] = 0xFF; break;
        }
        return a;
    }
}

public partial class UiTests
{
    [AvaloniaFact]
    public async Task New_keyboards_have_their_own_tabs()
    {
        BragiSession.LightsMs = 1;
        File.Delete(Paths.Config);
        if (Directory.Exists(Paths.ViaBackups)) Directory.Delete(Paths.ViaBackups, true);
        var watcher = new FakeWatcher();
        var via = new FakeVia();
        var corsair = new FakeBragi(0x2B21);
        using var model = new AppModel(new FakeKeyboard { Present = false }, new FakeInput(), watcher: watcher, bragi: corsair, blackWidow: new FakeBlackWidow(), via: via,
            deck: new FakeDeck(0x2B18), logiKeys: new FakeLogi("G915 X LIGHTSPEED", 0x40B5).With(0x0005, (_, _) => null));
        var w = new MainWindow(model);
        w.Show();
        model.Start();
        OpenPart(w, "DeviceMacro");
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return Tabs(w, "Vanguard Air 99", "BlackWidow V4 Pro", "Keychron Q0 Plus", "G915 X LIGHTSPEED") && model.StreamDeck!.Status.Connected; }, "tabs");
        void Tab(string name)
        {
            Press(w.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == name && b.IsEffectivelyVisible));
            Dispatcher.UIThread.RunJobs();
        }
        Tab("Vanguard Air 99");
        ClickAll(w, w.Bragi!.View, w.Bragi.Buttons, Bragi.Vanguard.Controls.Select(c => c.Id));
        w.Bragi.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemsSource is string[] { Length: 5 } l && l[4] == "Lights off").SelectedIndex = 4;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(LightEffect.Off, model.Profile.Lighting.Effect);
        await Wait.Until(() => corsair.Color == Rgb.Black, "dark");
        w.Bragi.Buttons.Pick("S2");
        Choose(w.Bragi.Buttons, "Media buttons", "Play or pause");
        await Wait.Until(() => corsair.Table != null && corsair.IsOurs(132), "key");
        w.Bragi.Buttons.CloseMenu();
        // An ordinary key is taken from Windows and does not reach the keyboard's own table.
        Assert.NotNull(w.Bragi.Keys);
        model.Profile.ButtonsOf(DeviceIds.Bragi)["KeyB"] = new() { Kind = ActionKind.Disabled };
        model.Touch();
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return watcher.Key("KeyB", true); }, "an ordinary key");
        Assert.True(watcher.Key("KeyB", false));
        Assert.False(corsair.IsOurs(5));
        model.Profile.ButtonsOf(DeviceIds.Bragi).Remove("KeyB");
        model.Touch();
        Shot(w, "130-vanguard");
        Tab("BlackWidow V4 Pro");
        ClickAll(w, w.BlackWidow!.View, w.BlackWidow.Buttons, BlackWidow.Controls.Select(c => c.Id));
        Shot(w, "131-blackwidow");
        Tab("G915 X LIGHTSPEED");
        ClickAll(w, w.LogiKeys!.View, w.LogiKeys.Buttons, LogiKeys.NineKeys);
        Shot(w, "132-g915x");
        Tab("Keychron Q0 Plus");
        var page = w.Via!;
        ClickAll(w, page.View, page.Buttons, Via.Controls.Select(c => c.Id));
        ClickAll(w, page.View, page.Buttons, ["Key10"]);
        Press(page.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Choose the key for Key 10"));
        Shot(w, "133-keychron-ask");
        Press(w.GetVisualDescendants().OfType<Button>().Last(b => b.Content as string == "Choose the key"));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(9, model.Via!.Picking);
        watcher.Key("KeyA", true);
        watcher.Key("KeyA", false);
        await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return model.Via.Keys.ContainsKey(9) && !model.Via.Busy; }, "picked");
        Shot(w, "133-keychron");
        Assert.Contains(page.GetVisualDescendants().OfType<Button>(), b => b.Content as string == "Give A back");
        // The G-keys of the G915 X type the same hidden key.
        model.Via.Pick(0);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(model.Via.Picking);
        foreach (string id in new[] { "1/t1", "1/t2" }) model.Profile.ButtonsOf(DeviceIds.StreamDeck)[id] = new() { Kind = ActionKind.Clock };
        model.Touch();
        Tab("Stream Deck");
        Shot(w, "134-galleon");
        Assert.Same(DeckModel.Galleon, w.StreamDeck!.View.Model);
        w.Close();
    }
}
