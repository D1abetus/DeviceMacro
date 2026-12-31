using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class PadMemoryTests
{
    static readonly LaunchpadModel Mini = LaunchpadModel.MiniMk3;

    static ButtonAction Keys(params string[] keys) => new() { Kind = ActionKind.Shortcut, Shortcut = [.. keys] };
    static ButtonAction Midi(PadMidi m) => new() { Kind = ActionKind.Midi, Midi = m };

    static PadSave Build(params (string At, ButtonAction Action)[] pads)
    {
        var page = new PadPage { Id = "1", Name = "Työ" };
        foreach (var (at, _) in pads) page.Pads[at] = new() { Color = "#FF0000", Effect = PadEffect.Steady };
        return PadMode.Build(Mini, page, pads.ToDictionary(p => $"1/{p.At}", p => p.Action), "#FFFFFF");
    }

    /// <summary>The record of a pad or fader, in hex.</summary>
    static string Record(PadSave s, int id)
    {
        var m = s.Message;
        int at = 13 + m[12];
        at += 2 + m[at + 1];
        for (int i = 0; i < id; i++) at += 2 + m[at] - 0x40;
        Assert.Equal(id, m[at + 1]);
        return Convert.ToHexString(m[at..(at + 2 + m[at] - 0x40)]);
    }

    // The bytes follow the format notes of lpx64 and ncc.
    [Fact]
    public void Each_function_has_its_own_record()
    {
        var s = Build(("0,1", Keys("ControlLeft", "KeyC")), ("1,1", new() { Kind = ActionKind.Key, Key = "F13" }),
            ("2,1", Midi(new() { Kind = MidiKind.Note, Number = 60, Channel = 5, Way = MidiWay.Toggle })), ("3,1", Midi(new() { Kind = MidiKind.Note, Number = 61 })),
            ("4,1", Midi(new() { Kind = MidiKind.Control, Number = 7, Channel = 1, Way = MidiWay.Trigger, On = 64 })),
            ("5,1", Midi(new() { Kind = MidiKind.Control, Number = 30, Channel = 7, On = 20, Off = 90 })),
            ("7,8", Midi(new() { Kind = MidiKind.Program, Number = 15, Channel = 2 })),
            ("0,3", Midi(new() { Kind = MidiKind.Fader, Number = 100, Channel = 3, Upright = false, Centered = true })));
        Assert.Equal("F0002029020D200045407F20", Convert.ToHexString(s.Message[..12]));
        Assert.Equal("Tyo", System.Text.Encoding.ASCII.GetString(s.Message, 13, s.Message[12]));
        Assert.Equal("47000C050001000006", Record(s, 0));
        Assert.Equal("47010C050000000068", Record(s, 1));
        Assert.Equal("48020105003400" + "00003C", Record(s, 2));
        Assert.Equal("48030105001040" + "00003D", Record(s, 3));
        Assert.Equal("49040205002000" + "00074040", Record(s, 4));
        Assert.Equal("49050205000600" + "001E145A", Record(s, 5));
        Assert.Equal("4006", Record(s, 6));
        Assert.Equal("493F0305002100" + "00000F0F", Record(s, 63));
        Assert.Equal("48420205000209" + "00647F", Record(s, 66));
        Assert.EndsWith("00030103020006000700080005000440F7", Convert.ToHexString(s.Message));
        Assert.Equal((8, 0), (s.Saved.Count, s.Left.Count));
        Assert.All(s.Message[1..^1], b => Assert.True(b < 0x80));
    }

    [Fact]
    public void Only_what_the_memory_can_hold_is_saved()
    {
        var s = Build(("0,1", Keys("KeyA")), ("1,1", new() { Kind = ActionKind.Macro, MacroId = "x" }), ("2,1", Keys("MetaLeft", "KeyD")), ("3,1", Keys("KeyA", "KeyB")),
            ("4,1", Keys("ControlLeft")), ("0,0", Keys("KeyA")), ("8,3", Keys("KeyA")), ("5,1", new() { Kind = ActionKind.Disabled }),
            ("6,2", Midi(new() { Kind = MidiKind.Fader })), ("6,3", Keys("KeyB")), ("6,4", Midi(new() { Kind = MidiKind.Fader })), ("7,5", Midi(new() { Kind = MidiKind.Fader, Upright = false })));
        Assert.Equal(["0,1", "6,2"], s.Saved.Select(p => p.Key).Order());
        Assert.Equal(["0,0", "1,1", "2,1", "3,1", "4,1", "6,3", "6,4", "7,5", "8,3"], s.Left.Select(l => l.Pad.Key).Order());
        Assert.Empty(Build(("1,1", new() { Kind = ActionKind.Media })).Saved);
    }

    [Fact]
    public void Every_key_that_can_be_chosen_is_known()
    {
        var codes = InputKeys.All.Where(k => !InputKeys.IsModifier(k.Id)).Select(k => (k.Id, Code: PadMode.UsbCode(k.Id))).ToList();
        Assert.All(codes, c => Assert.True(c.Code is >= 4 and <= 0x73, c.Id));
        Assert.Equal(codes.Count, codes.DistinctBy(c => c.Code).Count());
        foreach (var (id, code) in new[] { ("KeyA", 0x04), ("KeyZ", 0x1D), ("Digit1", 0x1E), ("Digit0", 0x27), ("Backslash", 0x31), ("CapsLock", 0x39), ("F12", 0x45), ("Delete", 0x4C),
            ("ArrowUp", 0x52), ("NumPadEnter", 0x58), ("NumPad1", 0x59), ("NumPad0", 0x62), ("IntlBackslash", 0x64), ("F24", 0x73) })
            Assert.Equal((id, code), (id, PadMode.UsbCode(id)));
        Assert.Equal(0, PadMode.UsbCode(""));
    }

    [Theory]
    [InlineData("#FF0000", 5)]
    [InlineData("#FFFFFF", 3)]
    [InlineData("#000000", 0)]
    [InlineData("#0000FF", 45)]
    public void Colors_go_to_the_nearest(string color, int number)
    {
        Rgb.TryParse(color, out var c);
        Assert.Equal(number, PadMode.Nearest(c));
    }

    sealed class Rig : IDisposable
    {
        public readonly FakeLaunchpad Pad = new() { Model = Mini };
        public readonly string Folder = Directory.CreateTempSubdirectory().FullName;
        public readonly PadSave Old = Build(("0,1", Midi(new() { Kind = MidiKind.Control, Number = 0, Channel = 1, On = 5 }))), New = Build(("0,1", Keys("KeyA")));
        readonly MacroPlayer _player = new(new FakeInput());
        public readonly LaunchpadSession Session;

        public Rig()
        {
            Pad.Memory[6] = Old.Message;
            Session = new(Pad, _player, new Config().LaunchpadSetup());
            Session.Start();
        }
        public Task Connected() => Wait.Until(() => Session.Status.Connected && Pad.Lights.Count == 80, "connection");
        public string[] Copies => Directory.GetFiles(Folder, "custom-3 *.syx");
        public void Dispose()
        {
            _player.Dispose();
            Session.Dispose();
        }
    }

    [Fact]
    public async Task Saving_copies_the_old_content_first_and_it_can_be_put_back()
    {
        using var r = new Rig();
        await r.Connected();
        bool seen = false;
        await r.Session.UseMemory(m => seen = m.Save(2, r.New.Message, r.Folder));
        Assert.True(seen);
        Assert.Equal(r.New.Message, r.Pad.Memory[6]);
        Assert.Equal(r.Old.Message, File.ReadAllBytes(Assert.Single(r.Copies)));
        // The lights and pads come back.
        r.Pad.Lights.Clear();
        await Wait.Until(() => Convert.ToHexString(r.Pad.Sent.Last(m => m[6] is 0x0E)) == "F0002029020D0E01F7", "programmer mode");
        // What the app wrote itself needs no copy.
        await r.Session.UseMemory(m => m.Save(2, Build(("1,1", Keys("KeyB"))).Message, r.Folder));
        Assert.Single(r.Copies);
        await r.Session.UseMemory(m => seen = m.Restore(2, r.Folder));
        Assert.True(seen);
        Assert.Equal(r.Old.Message, r.Pad.Memory[6]);
        await r.Session.UseMemory(m => m.Save(2, r.New.Message, r.Folder));
        Assert.Single(r.Copies);
        Assert.True(r.Session.Status.Connected);
    }

    [Fact]
    public async Task Nothing_is_replaced_without_a_copy_unless_asked()
    {
        using var r = new Rig();
        r.Pad.Silent = true;
        await r.Connected();
        var e = await Assert.ThrowsAsync<PadMemoryException>(() => r.Session.UseMemory(m => m.Save(2, r.New.Message, r.Folder)));
        Assert.True(e.NoCopy);
        Assert.Equal(r.Old.Message, r.Pad.Memory[6]);
        bool seen = true;
        await r.Session.UseMemory(m => seen = m.Save(2, r.New.Message, r.Folder, withoutCopy: true));
        Assert.False(seen);
        Assert.Equal(r.New.Message, r.Pad.Memory[6]);
    }

    [Fact]
    public async Task It_is_told_when_the_Launchpad_did_not_keep_what_was_sent()
    {
        using var r = new Rig();
        r.Pad.Forgets = true;
        await r.Connected();
        var e = await Assert.ThrowsAsync<PadMemoryException>(() => r.Session.UseMemory(m => m.Save(2, r.New.Message, r.Folder)));
        Assert.True(e.Changed);
        Assert.Single(r.Copies);
    }

    [Fact]
    public void Settings_keep_the_MIDI_of_a_pad()
    {
        var c = new Config();
        var midi = new PadMidi { Kind = MidiKind.Fader, Number = 9, Channel = 4, Centered = true, Upright = false };
        c.Current.ButtonsOf(DeviceIds.Launchpad)["1/2,2"] = Midi(midi);
        var read = Config.Parse(c.ToJson());
        Assert.Equal(midi, read.Current.ButtonsOf(DeviceIds.Launchpad)["1/2,2"].Midi);
        Assert.Null(read.LaunchpadSetup().Buttons["1/2,2"]);
    }
}
