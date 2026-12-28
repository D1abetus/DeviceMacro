using System.Buffers.Binary;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class MemoryTests
{
    // The order and numbers that iCUE writes for all lights of the ISO keyboard, from corsair-protocol's lighting-cells.md.
    static readonly byte[] AllCells =
    [
        0, 8, 16, 24, 32, 40, 48, 56, 64, 72, 80, 88, 1, 9, 17, 25, 33, 41, 49, 57, 65, 73, 81, 89, 2, 10, 18, 26,
        34, 42, 50, 58, 66, 74, 82, 90, 3, 11, 19, 27, 35, 43, 51, 59, 67, 75, 83, 91, 4, 12, 20, 28, 36, 44, 52, 60,
        68, 76, 84, 92, 5, 13, 21, 37, 61, 69, 77, 6, 14, 22, 30, 38, 46, 54, 62, 78, 86, 7, 23, 31, 39, 47, 55, 63,
        71, 79, 87, 95, 104, 112, 120, 128, 136, 100, 108, 116, 124, 132, 140, 97, 105, 113, 129, 137, 101, 109, 117,
        125, 133, 141, 98, 106, 114, 122, 130, 138, 144, 145, 146, 158, 160, 147, 148, 149, 150, 151, 152, 153, 154,
        155, 159, 162, 161, 156, 157
    ];

    static readonly string[] Red = ["KeyW", "KeyA", "KeyS", "KeyD"];
    static byte[] File(List<MemoryFile> files, string name) => files.Single(f => f.Name == name).Data;
    static string TempFolder() => Directory.CreateTempSubdirectory().FullName;
    static KeyboardMemory Connect(FakeMemory m)
    {
        return new KeyboardMemory(p => m.Handle(p), m.Handle, _ => { });
    }
    static List<MemoryFile> TwoColors()
    {
        var l = new Lighting { BaseColor = "#0000FF" };
        foreach (var k in Red) l.Keys[k] = "#FF0000";
        return StoredLights.Build(l, true);
    }
    // Read from a real K95 Platinum that iCUE never changed.
    static readonly byte[] FactoryEntry = Convert.FromHexString("2D1B000001000000000000000000000001000000");
    static readonly byte[] FactoryInfo = [.. Convert.FromHexString("49002D1B0000010000000000000000000000020000004B0039003500500020004800570031"), .. new byte[216], .. Convert.FromHexString("FF0000FF0000FFFFFF000000")];
    static readonly (string Name, byte[] Data)[] Old =
        [("PROFILE.I", FactoryInfo), ("PROFILE.DAT", [0x50, 1, 1, 0, 0x78, .. "M000"u8, 3, 0, 0, 0, 1, 1, 0, 0, 0, 0, 0]), ("PROFILE.MAP", [0x41, 0, 0, 0]), ("PROFILE.ZIP", new byte[400]),
         ("M000", [1, 2, 3]), ("lghtcnt.cnt", [1, 0, 0, 0]), ("lght_00.d", [2, 1, 0, 5, 0, 0, 0, 0, 0, 0, 0, 0, 0])];
    static FakeMemory Factory()
    {
        var m = new FakeMemory();
        m.Fill(0, Old);
        FactoryEntry.CopyTo(m.Table, 0);
        return m;
    }

    [Fact]
    public void Lights_use_the_numbers_and_order_of_the_keyboards_memory() =>
        Assert.Equal(AllCells, StoredLights.Lights(true).Select(k => StoredLights.Cell(k.Led)));

    [Fact]
    public void One_layer_per_color_and_black_needs_none()
    {
        var l = new Lighting { BaseColor = "#0000FF", Brightness = 50, Keys = { ["KeyW"] = "#FF0000", ["Bar1"] = "#000000" } };
        var files = StoredLights.Build(l, true);
        Assert.Equal(2, StoredLights.LayerCount(files));
        var red = files.Single(f => f.Name.EndsWith(".k") && f.Data.Length == 5);
        Assert.Equal([1, 0, 0, 0, 18], red.Data);
        var colors = File(files, red.Name.Replace(".k", ".r"));
        Assert.Equal(1024, colors.Length);
        Assert.Equal([128, 0, 0, 255, 0, 0, 0, 0], colors[..8]);
        Assert.Equal("07" + new string('0', 34) + "01" + new string('0', 36), Convert.ToHexString(File(files, "lght_00.d")));
        Assert.Equal(134, files.Where(f => f.Name.EndsWith(".k")).Sum(f => f.Data.Length - 4));
    }

    [Fact]
    public void Effects_become_the_keyboards_own()
    {
        Assert.Equal("03020002000000000000000000", Convert.ToHexString(File(StoredLights.Build(new Lighting { Effect = LightEffect.Wave, Seconds = 4 }, true), "lght_00.d")));
        Assert.Empty(StoredLights.Build(new Lighting { Effect = LightEffect.Off }, true));
        var breathing = File(StoredLights.Build(new Lighting { Effect = LightEffect.Breathing, Seconds = 4, BaseColor = "#00FF00" }, true), "lght_00.d");
        Assert.Equal(553, breathing.Length);
        Assert.Equal((11, 1, 40, 128), (breathing[0], breathing[18], BinaryPrimitives.ReadUInt16LittleEndian(breathing.AsSpan(21)), breathing[37]));
        Assert.Equal([0, 0, 0, 255], breathing[41..45]);
        Assert.Equal([0, 255, 0, 255], breathing[(41 + 64 * 4)..(45 + 64 * 4)]);
    }

    [Fact]
    public void Too_many_colors_are_refused_before_anything_is_sent()
    {
        var l = new Lighting();
        for (int i = 1; i <= 5; i++) l.Keys[$"F{i}"] = $"#0{i}0000";
        Assert.Contains("use 6", Assert.Throws<KeyboardMemoryException>(() => StoredLights.Build(l, true)).Message);
    }

    [Fact]
    public void Saving_keeps_the_rest_of_the_profile_and_the_lights_can_be_put_back()
    {
        var m = Factory();
        string backups = TempFolder();
        var layers = TwoColors();
        Connect(m).SaveLights(0, layers, backups);
        foreach (var f in layers) Assert.Equal(f.Data, m.Slots[0][f.Name]);
        Assert.Equal([2, 0, 0, 0], m.Slots[0]["lghtcnt.cnt"]);
        foreach (var (name, data) in Old[1..5]) Assert.Equal(data, m.Slots[0][name]);
        // Same profile, next revision, marked as set by software.
        Assert.Equal("2D1B000001000000000000000000000003000001", Convert.ToHexString(m.Table[..20]));
        Assert.Equal(m.Table[..19], m.Slots[0]["PROFILE.I"][2..21]);
        Assert.Equal(FactoryInfo[22..], m.Slots[0]["PROFILE.I"][22..]);

        // A second save must not replace the copy of the original lights.
        Connect(m).SaveLights(0, StoredLights.Build(new Lighting(), true), backups);
        Connect(m).RestoreLights(0, backups);
        Assert.Equal(Old.Length, m.Slots[0].Count);
        Assert.Equal(Old[5].Data, m.Slots[0]["lghtcnt.cnt"]);
        Assert.Equal(Old[6].Data, m.Slots[0]["lght_00.d"]);
    }

    [Fact]
    public void Writing_takes_the_same_steps_as_iCUE()
    {
        var m = new FakeMemory();
        Connect(m).SaveLights(0, [], TempFolder());
        // From the capture of iCUE making an empty profile in corsair-protocol, without PROFILE.ZIP.
        string[] file = ["07170500", "0E170D00", "7F010400", "07170900", "0E170D00", "07170800"];
        string[] info = ["07170500", "0E170D00", "7F013C00", "7F023C00", "7F033C00", "7F043C00", "7F051C00", "07170900", "0E170D00", "07170800"];
        string[] steps = ["07170C00", "0E170300", "0E170B00", "07150000", "0E170D00", "07170E00", "07150000", "0E170D00", "07170C00", .. file, .. info, .. file, .. file, "07170E00", "0E170D00"];
        int start = m.Sent.IndexOf("0E170B00") - 2;
        Assert.Equal(steps, m.Sent.Skip(start).Take(steps.Length));
    }

    [Fact]
    public void An_empty_profile_is_set_up_first()
    {
        var m = new FakeMemory();
        Connect(m).SaveLights(2, TwoColors(), TempFolder());
        Assert.Equal(1, m.Table[59]);
        Assert.Equal(m.Table[40..59], m.Slots[2]["PROFILE.I"][2..21]);
        // The button colors of an empty profile, as in iCUE's own file.
        Assert.Equal("FF0000FFFFFF00FFFFFF0000000000", Convert.ToHexString(m.Slots[2]["PROFILE.I"][253..]));
        Assert.Equal([2, 0, 0, 0], m.Slots[2]["lghtcnt.cnt"]);
    }

    [Fact]
    public void Other_firmware_is_left_alone()
    {
        var m = Factory();
        m.Firmware = Convert.FromHexString("0E01000001010001080300031C1B2D1B01010001C0FF4001");
        Assert.Throws<KeyboardMemoryException>(() => Connect(m).SaveLights(0, TwoColors(), TempFolder()));
        Assert.Equal(["0E010000"], m.Sent);
    }

    [Fact]
    public void A_profile_with_an_unknown_file_is_left_alone()
    {
        var m = Factory();
        m.Slots[0]["OTHER.BIN"] = [1];
        var memory = Connect(m);
        Assert.Throws<KeyboardMemoryException>(() => memory.SaveLights(0, TwoColors(), TempFolder()));
        Assert.False(memory.Changing);
        Assert.Equal(Old.Length + 1, m.Slots[0].Count);
        Assert.DoesNotContain("07150000", m.Sent);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(8)]
    public void A_cut_off_save_can_be_done_again_without_losing_anything(int commits)
    {
        var m = Factory();
        string backups = TempFolder();
        m.FailAfterCommits = commits;
        m.FailOnlyOnceCleared = true;
        var memory = Connect(m);
        Assert.Throws<InvalidDataException>(() => memory.SaveLights(0, TwoColors(), backups));
        Assert.True(memory.Changing);
        m.FailAfterCommits = int.MaxValue;
        Connect(m).SaveLights(0, TwoColors(), backups);
        Assert.Equal([2, 0, 0, 0], m.Slots[0]["lghtcnt.cnt"]);
        foreach (var (name, data) in Old[1..5]) Assert.Equal(data, m.Slots[0][name]);
        Connect(m).RestoreLights(0, backups);
        Assert.Equal(Old[6].Data, m.Slots[0]["lght_00.d"]);
    }
}
