using System.Collections.Concurrent;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

/// <summary>The older K95 RGB and the Scimitar mice.</summary>
public class CorsairTests
{
    static Macro Text(string t) => new() { Steps = [new() { Kind = StepKind.Text, Text = t }] };
    static DeviceSetup Setup(Lighting light, params string[] ids) => new(light, ids.ToDictionary(i => i, i => (Macro?)Text(i)));

    [Fact]
    public void Old_K95_gets_its_colors_in_three_bits_with_two_lights_in_a_byte()
    {
        var leds = new Rgb[Protocol.LedCount];
        leds[0] = new(255, 0, 0);
        leds[1] = new(0, 255, 0);
        leds[143] = new(0, 0, 64);
        var p = Protocol.OldColors(leds);
        Assert.Equal(["7F013C00", "7F023C00", "7F033C00", "7F042400", "07270000"], p.Select(x => Convert.ToHexString(x.AsSpan(0, 4))));
        Assert.Equal(0xD8, p[4][4]);
        Assert.All(p, x => Assert.Equal(64, x.Length));
        byte[] all = [.. p.Take(3).SelectMany(x => x.AsSpan(4, 60).ToArray()), .. p[3].AsSpan(4, 36)];
        Assert.Equal(216, all.Length);
        Assert.Equal((0x70, 0x07, 0x77), (all[0], all[72], all[144]));
        Assert.Equal(0x57, all[215]);
    }

    [Fact]
    public void Old_K95_has_18_G_keys_and_4_M_keys()
    {
        var names = Enumerable.Range(0, Protocol.KeyCount).Select(OldK95.Button).OfType<string>().ToList();
        Assert.Equal(22, names.Distinct().Count());
        Assert.Equal(OldK95.GKeys.Concat(OldK95.MKeys).Order(), names.Order());
    }

    [Fact]
    public async Task Old_K95_runs_macros_and_shows_lights()
    {
        var k = new FakeKeyboard();
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var s = new KeyboardSession(k, player, Setup(new() { BaseColor = "#FF0000" }, "G1", "G18", "MR"), KeyboardModel.Old);
        s.Start();
        await Wait.Until(() => k.Written.Any(p => p[0] == 7 && p[1] == 0x27), "lights");
        Assert.DoesNotContain(k.Written, p => p[0] == 7 && p[1] == 0x28);
        // Key 143 is G18, and it tells only the app.
        Assert.Contains(k.Written, p => p[1] == 0x40 && Enumerable.Range(0, 30).Any(i => p[4 + i * 2] == 143 && p[5 + i * 2] == 0x40));
        foreach (int key in new[] { 120, 143, 132 })
        {
            k.Hold(key);
            k.Hold();
        }
        await Wait.Until(() => input.Log.Count == 3, "macros");
        Assert.Equal(["text:G1", "text:G18", "text:MR"], input.Log.Order());
        s.Dispose();
        Assert.Equal([7, 4, 1], k.Written.Last().Take(3).Select(b => (int)b));
    }

    static byte[] Held(params int[] numbers)
    {
        var r = new byte[65];
        r[1] = 3;
        foreach (int n in numbers) r[2 + (n - 1) / 8] |= (byte)(1 << (n - 1) % 8);
        return r;
    }

    static byte Mode(byte[] packet, int number) => packet[4 + number * 2];

    [Fact]
    public async Task Scimitar_is_left_alone_until_a_button_is_set()
    {
        var m = new FakeScimitar { InUse = 0b011010, Stage = 3 };
        var input = new FakeInput();
        using var player = new MacroPlayer(input);
        var s = new ScimitarSession(m, player, DeviceSetup.Empty);
        s.Start();
        await Wait.Until(() => s.Status.Connected, "mouse");
        await Task.Delay(100);
        Assert.Empty(m.Written);

        s.SetUp(Setup(new(), "Side1", "Side12"));
        await Wait.Until(() => m.Written.Count == 4, "buttons taken");
        var written = m.Written.ToList();
        Assert.Equal("00070402", Convert.ToHexString(written[2].AsSpan(0, 4)));
        Assert.Equal((0x80, 0x80, 0x40, 0x40, 0x40, 0x80, 0x40), (Mode(written[3], 1), Mode(written[3], 5), Mode(written[3], 6), Mode(written[3], 7), Mode(written[3], 9), Mode(written[3], 10), Mode(written[3], 20)));

        m.Say(Held(9));
        m.Say(Held());
        await Wait.Until(() => input.Log.Contains("text:Side1"), "side 1");
        m.Say(Held(20));
        m.Say(Held());
        await Wait.Until(() => input.Log.Contains("text:Side12"), "side 12");

        // Speeds 1, 3 and 4 are in use, so up from 3 goes to 4 and then around to 1.
        foreach (int expect in new[] { 4, 1 })
        {
            m.Say(Held(6));
            m.Say(Held());
            await Wait.Until(() => m.Written.Last() is [0, 7, 0x13, 2, 0, var now, ..] && now == expect, $"speed {expect}");
        }
        s.Dispose();
        Assert.Equal("00070401", Convert.ToHexString(m.Written.Last().AsSpan(0, 4)));
        Assert.All(m.Written, p => Assert.Equal(65, p.Length));
    }

    [Theory, InlineData(1, 0b111110, 1, 2), InlineData(5, 0b111110, 1, 1), InlineData(1, 0b111110, -1, 5), InlineData(2, 0b000100, 1, 2), InlineData(0, 0b000010, 1, 1)]
    public void Speeds_go_around(int stage, int inUse, int step, int expect) => Assert.Equal(expect, Scimitar.Next(stage, inUse, step));
}

sealed class FakeScimitar : IBoxFinder, IBoxLink
{
    public byte InUse = 0b111110, Stage = 1;
    public readonly ConcurrentQueue<byte[]> Written = new();
    public int Product => Scimitar.Products[2];
    public event Action<IReadOnlyList<BoxValue>>? Report;
    public event Action? Lost { add { } remove { } }
    public IBoxLink? Open(out string problem)
    {
        problem = "";
        return this;
    }
    public void Start() { }
    public void Say(byte[] raw) => Report?.Invoke(Scimitar.Values(raw));
    public void Write(byte[] report)
    {
        Written.Enqueue(report);
        if (report is [0, 0x0E, 0x13, var what, ..]) Say([0, 0x0E, 0x13, what, 1, what == Scimitar.Stage ? Stage : InUse, 0]);
    }
    public void Dispose() { }
}
