using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public sealed class NagaTests : IDisposable
{
    readonly string _file = Path.Combine(Path.GetTempPath(), $"naga-{Guid.NewGuid():N}.txt");
    readonly FakeNaga _mouse = new();
    readonly FakeWatcher _keys = new();
    readonly FakeInput _input = new();
    readonly MacroPlayer _player;
    readonly List<string> _problems = [];

    public NagaTests() => _player = new(_input);
    public void Dispose()
    {
        _player.Dispose();
        File.Delete(_file);
    }

    static DeviceSetup Setup(int? dpi = null, MouseLight? light = null, params (string, Macro?)[] buttons) => new(new(), buttons.ToDictionary(b => b.Item1, b => b.Item2), Dpi: dpi, Light: light);
    static Macro Text(string t) => new() { Steps = [new() { Kind = StepKind.Text, Text = t }] };

    async Task<NagaSession> Open(DeviceSetup? setup = null)
    {
        var s = new NagaSession(_mouse, _player, _keys, setup ?? Setup(), _file);
        s.Problem += _problems.Add;
        s.Start();
        await Wait.Until(() => s.Status.Connected, "mouse");
        return s;
    }

    [Fact]
    public void Commands_have_the_known_form()
    {
        var p = Naga.SetDpi(1800);
        Assert.Equal(90, p.Length);
        Assert.Equal([0, 0xFF, 0, 0, 0, 7, 4, 5, 1, 7, 8, 7, 8, 0], p[..14]);
        Assert.Equal(7 ^ 4 ^ 5 ^ 1, p[88]);
        Assert.Equal([1, 0x4B, 0, 2, 2, 0, 0x73, 0, 0, 0], Naga.Taken(11)); // F24
        Assert.Equal([1, 0x40, 0, 2, 2, 0, 0x1E, 0, 0, 0], Naga.Factory(0)); // 1
        Assert.Equal((0, 11, -1, -1, -1), (Naga.ButtonOf("F13"), Naga.ButtonOf("F24"), Naga.ButtonOf("F12"), Naga.ButtonOf("F1"), Naga.ButtonOf(null)));
    }

    [Fact]
    public async Task Nothing_is_written_until_something_is_chosen()
    {
        using var s = await Open();
        Assert.Equal((NagaButtons.Ready, 1800, new BatteryLevel(60, false)), (s.Buttons, s.DpiNow, s.Battery));
        await Task.Delay(700);
        Assert.Equal(0, _mouse.Writes);
        Assert.Equal(0, _keys.Count);
        Assert.False(File.Exists(_file));
    }

    [Fact]
    public async Task Side_buttons_are_taken_run_macros_and_are_given_back()
    {
        _mouse.Buttons[4] = [1, 0x44, 0, 1, 1, 4, 0, 0, 0, 0]; // the person has Back on it
        using var s = await Open(Setup(null, null, ("Side1", Text("hello")), ("Side2", null)));
        s.Take(true);
        await Wait.Until(() => s is { Buttons: NagaButtons.Taken, Busy: false }, "taken");
        Assert.True(_keys.Key("F13", true));
        Assert.True(_keys.Key("F13", true)); // Windows repeats a key that is down
        Assert.True(_keys.Key("F13", false));
        await Wait.Until(() => _input.Log.Count == 1, "macro");
        Assert.True(_keys.Key("F14", true)); // disabled
        Assert.True(_keys.Key("F14", false));
        Assert.True(_keys.Key("F15", true)); // nothing set
        await Wait.Until(() => _input.Log.Count == 2, "own key");
        Assert.True(_keys.Key("F15", false));
        await Wait.Until(() => _input.Log.Count == 3, "own key up");
        Assert.Equal(["text:hello", "+Digit3", "-Digit3"], _input.Log);
        Assert.False(_keys.Key("Digit1", true));
        Assert.False(_keys.Key("F12", true));
        s.Take(false);
        await Wait.Until(() => s is { Buttons: NagaButtons.Ready, Busy: false }, "given back");
        Assert.Equal([1, 0x44, 0, 1, 1, 4, 0, 0, 0, 0], _mouse.Buttons[4]);
        Assert.Equal(Naga.Factory(0), _mouse.Buttons[0]);
        Assert.False(_keys.Key("F13", true));
        Assert.Empty(_problems);
    }

    [Fact]
    public async Task Taken_buttons_are_known_again_and_go_back_to_numbers_without_a_copy()
    {
        for (int i = 0; i < 12; i++) _mouse.Buttons[i] = Naga.Taken(i);
        using var s = await Open();
        Assert.Equal((NagaButtons.Taken, 0), (s.Buttons, _mouse.Writes));
        s.Take(false);
        await Wait.Until(() => s.Buttons == NagaButtons.Ready, "given back");
        Assert.Equal(Naga.Factory(11), _mouse.Buttons[11]);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task A_mouse_without_the_command_is_left_alone(bool silent)
    {
        (_mouse.HasButtons, _mouse.IsSilent) = (false, silent);
        using var s = await Open(Setup(2400));
        Assert.Equal(NagaButtons.Refused, s.Buttons);
        await Wait.Until(() => _mouse.Dpi == 2400, "speed still works");
    }

    [Fact]
    public async Task A_write_that_does_not_stay_is_undone()
    {
        _mouse.Stuck = 5;
        using var s = await Open();
        s.Take(true);
        await Wait.Until(() => _problems.Count == 1 && !s.Busy, "problem", 15);
        Assert.Contains("were not changed", _problems[0]);
        Assert.Equal(NagaButtons.Ready, s.Buttons);
        for (int i = 0; i < 12; i++) Assert.Equal(Naga.Factory(i), _mouse.Buttons[i]);
    }

    [Fact]
    public async Task A_mouse_that_falls_asleep_before_a_write_keeps_the_connection_and_its_buttons()
    {
        using var s = await Open();
        _mouse.NoButtonReads = true;
        s.Take(true);
        await Wait.Until(() => _problems.Count == 1 && !s.Busy, "problem", 15);
        Assert.Contains("were not changed", _problems[0]);
        Assert.Equal(NagaButtons.Ready, s.Buttons);
        _mouse.NoButtonReads = false;
        s.Take(true);
        await Wait.Until(() => s is { Buttons: NagaButtons.Taken, Busy: false }, "taken");
        _mouse.NoButtonReads = true;
        s.Take(false);
        await Wait.Until(() => _problems.Count == 2 && !s.Busy, "second problem");
        Assert.Equal(NagaButtons.Taken, s.Buttons);
        Assert.True(s.Status.Connected);
    }

    [Fact]
    public async Task Speed_and_lights_are_written_once_and_the_own_speed_comes_back()
    {
        using var s = await Open(Setup(3000, new() { Color = "#102030", Brightness = 100 }));
        await Wait.Until(() => _mouse.Dpi == 3000 && _mouse.Lights.Count == 8, "settings");
        Assert.Equal([0x10, 0x20, 0x30], _mouse.Lights[(1, 1)]);
        Assert.Equal([0xFF], _mouse.Lights[(3, 5)]);
        int writes = _mouse.Writes;
        s.SetUp(Setup(3000, new() { Color = "#102030", Brightness = 50 }));
        await Wait.Until(() => _mouse.Lights[(3, 5)][0] is 127 or 128, "brightness");
        Assert.Equal(writes + 2, _mouse.Writes);
        s.SetUp(Setup());
        await Wait.Until(() => _mouse.Dpi == 1800, "own speed");
        s.SetUp(Setup(null, new() { Effect = MouseLightEffect.Off }));
        await Wait.Until(() => _mouse.Lights[(0, 5)][0] == 0, "off");
    }

    [Fact]
    public async Task Sleeping_mouse_is_present_and_an_unplugged_one_is_not()
    {
        _mouse.Asleep = true;
        using var s = new NagaSession(_mouse, _player, _keys, Setup(), _file);
        s.Start();
        await Wait.Until(() => s.Status.Text.Contains("asleep"), "asleep");
        Assert.True(s.Status is { Present: true, Connected: false });
        _mouse.Asleep = false;
        s.Reconnect();
        await Wait.Until(() => s.Status.Connected, "awake");
        _mouse.Present = false;
        await Wait.Until(() => !s.Status.Present, "gone");
    }
}

/// <summary>A Naga that remembers what is written to it.</summary>
public sealed class FakeNaga : IRazerFinder, IRazerLink
{
    byte[] _answer = new byte[90];
    public byte[][] Buttons { get; } = [.. Enumerable.Range(0, 12).Select(Naga.Factory)];
    /// <summary>By command and light.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<(int, int), byte[]> Lights { get; } = new();
    public int Dpi = 1800, Writes, Stuck = -1;
    public bool HasButtons = true, IsSilent, Asleep, NoButtonReads;

    public int Product => Naga.Wireless;
    public bool Present { get; set; } = true;
    public IRazerLink? Open(out string problem)
    {
        problem = "";
        return Present ? this : null;
    }
    public void Dispose() { }
    public byte[] Receive() => [.. _answer];

    public void Send(byte[] c)
    {
        var a = c.ToArray();
        a[0] = 2;
        if (Asleep || NoButtonReads && (c[6], c[7]) == (2, 0x8C) || c[6] == 2 && !HasButtons && IsSilent) { a[0] = 0; _answer = a; return; }
        if ((c[7] & 0x80) == 0) Interlocked.Increment(ref Writes);
        int side = c[9] - 0x40;
        switch (c[6], c[7])
        {
            case (2, _) when !HasButtons: a[0] = 5; break;
            case (2, 0x8C): Buttons[side].CopyTo(a, 8); break;
            case (2, 0x0C): if (side != Stuck) Buttons[side] = c[8..18]; break;
            case (4, 0x85): (a[9], a[10]) = ((byte)(Dpi >> 8), (byte)Dpi); break;
            case (4, 0x05): Dpi = c[9] << 8 | c[10]; break;
            case (7, 0x80): a[9] = 153; break;
            case (3, >= 0x80): if (Lights.TryGetValue((c[7] & 0x7F, c[9]), out var l)) l.CopyTo(a, 10); else a[0] = 3; break;
            case (3, _): Lights[(c[7], c[9])] = c[10..(8 + c[5])]; break;
        }
        _answer = a;
    }
}
