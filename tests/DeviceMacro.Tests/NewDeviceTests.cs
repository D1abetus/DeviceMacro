using System.Collections.Concurrent;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using DeviceMacro.App;
using DeviceMacro.Core;
using static DeviceMacro.Tests.DeviceWishTests;
using static DeviceMacro.Tests.UiTests;

namespace DeviceMacro.Tests;

/// <summary>Telling about a device that is plugged in for the first time.</summary>
public sealed class NewDeviceTests
{
    /// <summary>A Logitech mouse that DeviceMacro does not know, on its cable or as the third one of a receiver. It notes everything that is not only a question.</summary>
    sealed class Unknown(bool receiver, string name = "Lift Pro", int model = 0xB0FF, int place = 3) : IHidppLink
    {
        static readonly Dictionary<int, byte> Features = new() { [0x0005] = 2, [0x1004] = 3, [0x1B04] = 4, [0x2201] = 5 };
        static readonly int[] Codes = [0x50, 0x51, 0x52, 0x53, 0xFD];
        public bool IsReceiver => receiver;
        public int Product => receiver ? 0xC52B : model;
        public event Action<byte[]>? Report;
        public event Action? Lost { add { } remove { } }
        public readonly ConcurrentQueue<string> Changes = new();
        readonly byte _at = receiver ? (byte)place : (byte)0xFF;
        public void Start() { }
        public void Dispose() { }

        static byte[] Long(byte[] r) => [.. r, .. new byte[20 - r.Length]];

        public void Write(byte[] q)
        {
            if (q[0] == 0x10)
            {
                Assert.Equal((0xFF, 0x83, 0xB5), (q[1], q[2], q[3])); // only reading
                Report?.Invoke(q[4] == 0x20 + place - 1 ? Long([0x11, 0xFF, 0x83, 0xB5, q[4], 0, 0, (byte)(model >> 8), (byte)model]) : [0x10, 0xFF, 0x8F, 0x83, 0xB5, 3, 0]);
                return;
            }
            if (q[1] != _at)
            {
                Report?.Invoke([0x10, q[1], 0x8F, q[2], q[3], 9, 0]);
                return;
            }
            var a = q[4..];
            byte[]? r = (q[2], q[3] >> 4) switch
            {
                (0, 0) => [Features.GetValueOrDefault(a[0] << 8 | a[1])],
                (2, 0) => [(byte)name.Length],
                (2, 1) => System.Text.Encoding.ASCII.GetBytes(name)[a[0]..],
                (4, 0) => [(byte)Codes.Length],
                (4, 1) => [(byte)(Codes[a[0]] >> 8), (byte)Codes[a[0]], 0, 0, 0x20],
                (4, 3) => Change($"{a[0] << 8 | a[1]:X} {a[2]}"),
                (5, 1) => [0, 0, 100, 0xE0, 50, 0x0F, 0xA0],
                _ => null
            };
            if (r == null) Changes.Enqueue($"refused {q[2]}/{q[3] >> 4}");
            Report?.Invoke(r == null ? Long([0x11, _at, 0xFF, q[2], q[3], 2]) : Long([0x11, _at, q[2], q[3], .. r]));
        }

        byte[] Change(string what)
        {
            Changes.Enqueue(what);
            return [];
        }

        public void Press(int code) => Report?.Invoke(Long([0x11, _at, 4, 0, (byte)(code >> 8), (byte)code]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Unknown_Logitech_device_tells_what_it_has_and_nothing_is_changed(bool receiver)
    {
        var mouse = new Unknown(receiver);
        var who = Assert.Single(LogiCheck.Ask(mouse, 200));
        Assert.Equal(("Lift Pro", 0xB0FF, false, receiver ? 3 : 0xFF), (who.Name, who.Product, who.Known, who.Place));
        // The left and the right button are not counted.
        Assert.Equal(["3 buttons", "speed up to 4000 DPI", "battery"], who.Can);
        Assert.True(who.CanTry);
        Assert.Empty(mouse.Changes);
        Assert.Contains("046D:B0FF", who.Report);
    }

    [Fact]
    public void Known_device_behind_a_receiver_is_left_alone()
    {
        var mouse = new Unknown(true, "G502 X PLUS", 0x4099, 1);
        Assert.True(Assert.Single(LogiCheck.Ask(mouse, 200)).Known);
        // One known only by its name.
        Assert.True(Assert.Single(LogiCheck.Ask(new Unknown(false, "MX Master 4"), 200)).Known);
    }

    [Fact]
    public async Task Buttons_are_tried_for_a_while_and_given_back()
    {
        var mouse = new Unknown(false);
        var who = LogiCheck.Ask(mouse, 200)[0];
        var pressed = new ConcurrentQueue<string>();
        using var stop = new CancellationTokenSource();
        var trying = Task.Run(() => LogiCheck.Try(mouse, who, pressed.Enqueue, stop.Token));
        await Wait.Until(() => mouse.Changes.Count == 3, "taken");
        Assert.Equal(["52 3", "53 3", "FD 3"], mouse.Changes);
        mouse.Press(0x53);
        Assert.Equal(["Button 83"], pressed);
        stop.Cancel();
        await trying;
        Assert.Equal(["52 2", "53 2", "FD 2"], mouse.Changes.Skip(3));
    }

    sealed class FakeCheck : IDeviceCheck
    {
        public List<ConnectedDevice> Here = [new("Corsair K95", "1B1C:1B2D", true)];
        public Unknown Mouse = new(false);
        public int Asked;
        public event Action? Changed;
        public void Plug(ConnectedDevice d)
        {
            Here = [.. Here, d];
            Changed?.Invoke();
        }
        public IReadOnlyList<ConnectedDevice> List() => Here;
        public IReadOnlyList<LogiAnswer> Ask(ConnectedDevice device)
        {
            Asked++;
            return LogiCheck.Ask(Mouse, 200);
        }
        public void Try(ConnectedDevice device, LogiAnswer who, Action<string> pressed, CancellationToken stop) => LogiCheck.Try(Mouse, who, pressed, stop);
    }

    [AvaloniaFact]
    public async Task New_device_is_told_about_once()
    {
        NewDeviceWindow.Settle = TimeSpan.FromMilliseconds(30);
        var check = new FakeCheck();
        File.Delete(Paths.Config);
        using var model = new AppModel(new FakeKeyboard(), new FakeInput()) { DeviceCheck = check };
        var shown = new List<NewDeviceWindow>();
        int opened = 0;
        NewDeviceWindow.Watch(model, check, () => opened++, shown.Add);
        async Task Until(Func<bool> done, string what) => await Wait.Until(() => { Dispatcher.UIThread.RunJobs(); return done(); }, what);
        // What was there from the start is no news.
        await Until(() => model.Config.SeenDevices != null, "first look");
        Assert.Empty(shown);

        check.Plug(new("Elgato Stream Deck XL", "0FD9:006C", true));
        await Until(() => shown.Count == 1, "ready");
        Assert.True(Sees(shown[0], "Elgato Stream Deck XL is ready"));
        Shot(shown[0], "wish-new-ready");
        Click(shown[0], "Open DeviceMacro");
        Assert.Equal(1, opened);

        check.Plug(new("Some Keyboard", "1234:5678", false));
        await Until(() => shown.Count == 2, "not supported");
        Assert.True(Sees(shown[1], "sends nothing to it"));
        Shot(shown[1], "wish-new-no");
        Assert.Equal(0, check.Asked);
        shown[1].Close();
        // A screen is not worth telling about.
        check.Plug(new("Some Screen", "1234:0001", false) { Input = false });
        await Until(() => model.Config.SeenDevices!.Count == 4, "screen");

        check.Plug(new("Logitech Lift Pro", "046D:B0FF", false));
        await Until(() => shown.Count == 3, "asked");
        var w = shown[2];
        Shot(w, "wish-new-logi");
        Assert.Empty(check.Mouse.Changes);
        Click(w, "Try its buttons");
        await Until(() => check.Mouse.Changes.Count == 3, "trying");
        check.Mouse.Press(0xFD);
        await Until(() => Sees(w, "These came: Button 253"), "press");
        Shot(w, "wish-new-try");
        Click(w, "Stop");
        await Until(() => Sees(w, "These buttons work: Button 253"), "result");
        Assert.Equal(6, check.Mouse.Changes.Count);
        w.Close();

        // The same again, and with the notices off.
        check.Plug(new("Logitech Lift Pro", "046D:B0FF", false));
        model.Config.NoNewDeviceNotices = true;
        check.Plug(new("Other", "1234:0009", false));
        await Until(() => model.Config.SeenDevices!.Contains("1234:0009"), "quiet");
        Assert.Equal(3, shown.Count);
    }
}
