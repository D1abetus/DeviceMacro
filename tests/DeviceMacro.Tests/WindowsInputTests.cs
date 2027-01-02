using System.Runtime.InteropServices;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class WindowsInputTests
{
    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int vk);

    static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>Does nothing off Windows, like the others here.</summary>
    [Fact]
    public void The_screen_of_Windows_is_saved_to_a_file()
    {
        if (!OperatingSystem.IsWindows()) return;
        var desk = new WindowsDesktop();
        var all = desk.Screens();
        string file = new Screenshots(Directory.CreateTempSubdirectory().FullName, PictureFile.Encode).Take(desk, new() { Kind = StepKind.Screenshot, Naming = ShotName.Number })!;
        using var b = SkiaSharp.SKBitmap.Decode(file);
        Assert.Equal((all.Width, all.Height), (b.Width, b.Height));
    }

    /// <summary>Does nothing off Windows. The GitHub build runs it on Windows.</summary>
    [Fact]
    public async Task Windows_sees_the_keys_that_macros_press()
    {
        if (!OperatingSystem.IsWindows()) return;
        var input = new WindowsInput();
        foreach (var (id, vk) in new[] { ("ShiftLeft", 0xA0), ("ControlRight", 0xA3), ("F13", 0x7C) })
        {
            var key = InputKeys.Find(id)!;
            input.Key(key, true);
            await Wait.Until(() => Down(vk), id + " down");
            input.Key(key, false);
            await Wait.Until(() => !Down(vk), id + " up");
        }
        foreach (var (button, vk) in new[] { (MouseButton.Middle, 4), (MouseButton.Back, 5), (MouseButton.Forward, 6) })
        {
            input.Mouse(button, true);
            await Wait.Until(() => Down(vk), button + " down");
            input.Mouse(button, false);
            await Wait.Until(() => !Down(vk), button + " up");
        }
        input.MoveMouse(123, 45);
        Assert.Equal((123, 45), WindowsInput.MousePosition());
        input.Text("a");
        Assert.Equal("a", WindowsInput.LocalLabel("KeyA")?.ToLowerInvariant());
    }

    [DllImport("user32.dll")]
    static extern nint GetForegroundWindow();

    /// <summary>Does nothing off Windows. The GitHub build runs it on Windows.</summary>
    [Fact]
    public async Task The_shortcut_of_VoiceMacro_tells_when_its_key_comes_up()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var keys = new App.HotKeys();
        bool pressed = false, released = false;
        keys.Pressed += use => pressed |= use == App.HotKeys.Use.Voice;
        keys.Released += use => released |= use == App.HotKeys.Use.Voice;
        keys.Set(App.HotKeys.Use.Voice, ["ControlLeft", "F9"]);
        Assert.True(keys.WaitForChanges());
        var input = new WindowsInput();
        foreach (string k in new[] { "ControlLeft", "F9" }) input.Key(InputKeys.Find(k)!, true);
        await Wait.Until(() => pressed, "pressed");
        input.Key(InputKeys.Find("ControlLeft")!, false);
        await Task.Delay(200);
        Assert.False(released);
        input.Key(InputKeys.Find("F9")!, false);
        await Wait.Until(() => released, "released");
    }

    /// <summary>Does nothing off Windows. The GitHub build runs it on Windows.</summary>
    [Fact]
    public async Task Shortcuts_of_macros_are_heard_and_can_change_places()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var keys = new App.HotKeys();
        var seen = new System.Collections.Concurrent.ConcurrentQueue<string>();
        keys.MacroPressed += seen.Enqueue;
        keys.MacroTaken += id => seen.Enqueue("taken " + id);
        keys.Pressed += use => seen.Enqueue(use.ToString());
        var input = new WindowsInput();
        async Task Expect(string key, string what)
        {
            Assert.True(keys.WaitForChanges());
            string[] all = ["ControlLeft", "AltLeft", key];
            foreach (string k in all) input.Key(InputKeys.Find(k)!, true);
            foreach (string k in all.Reverse()) input.Key(InputKeys.Find(k)!, false);
            await Wait.Until(() => !seen.IsEmpty, what);
            Assert.True(seen.TryDequeue(out var got));
            Assert.Equal(what, got);
        }
        List<string> Keys(string key) => ["ControlLeft", "AltLeft", key];
        keys.SetMacros(new Dictionary<string, List<string>> { ["one"] = Keys("F7"), ["two"] = Keys("F8") }, () => { });
        await Expect("F7", "one");
        await Expect("F8", "two");
        // Each takes the other's keys, and then one gives its own to the app.
        keys.SetMacros(new Dictionary<string, List<string>> { ["one"] = Keys("F8"), ["two"] = Keys("F7") }, () => { });
        await Expect("F7", "two");
        await Expect("F8", "one");
        keys.SetMacros(new Dictionary<string, List<string>> { ["two"] = Keys("F7") }, () => keys.Set(App.HotKeys.Use.Voice, Keys("F8")));
        await Expect("F8", "Voice");
        await Expect("F7", "two");
        Assert.Empty(seen);
    }

    /// <summary>Does nothing off Windows. The GitHub build runs it on Windows.</summary>
    [Fact]
    public async Task Shortcuts_that_Windows_has_itself_can_be_taken()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var hooks = new InputHooks();
        // The first one has the keys, as Windows has those of its own.
        using var windows = new App.HotKeys();
        using var keys = new App.HotKeys(hooks);
        var seen = new System.Collections.Concurrent.ConcurrentQueue<string>();
        windows.Pressed += _ => seen.Enqueue("Windows");
        keys.Pressed += use => seen.Enqueue(use.ToString());
        keys.Taken += use => seen.Enqueue("taken " + use);
        string[] all = ["MetaLeft", "ShiftLeft", "F8"];
        windows.Set(App.HotKeys.Use.Voice, all);
        Assert.True(windows.WaitForChanges());
        keys.Set(App.HotKeys.Use.ScreenPart, all);
        Assert.True(keys.WaitForChanges());
        await Task.Delay(300);
        var input = new WindowsInput();
        void Push()
        {
            foreach (string k in all) input.Key(InputKeys.Find(k)!, true);
            foreach (string k in all.Reverse()) input.Key(InputKeys.Find(k)!, false);
        }
        Push();
        await Wait.Until(() => !seen.IsEmpty, "the shortcut");
        await Task.Delay(300);
        Assert.Equal(["ScreenPart"], seen);
        // Let go, it is for the other one again.
        keys.Set(App.HotKeys.Use.ScreenPart, null);
        Assert.True(keys.WaitForChanges());
        await Task.Delay(300);
        seen.Clear();
        Push();
        await Wait.Until(() => !seen.IsEmpty, "the other one");
        Assert.Equal(["Windows"], seen);
    }

    /// <summary>Does nothing off Windows. The GitHub build runs it on Windows.</summary>
    [Fact]
    public async Task Windows_come_to_the_front_even_when_minimized()
    {
        if (!OperatingSystem.IsWindows()) return;
        string[] programs = ["notepad", "charmap"];
        var started = programs.Select(p => System.Diagnostics.Process.Start(p)!).ToList();
        try
        {
            OpenWindow? Find(string p) => App.Windows.Match(App.Windows.List(), p, "");
            // On a busy machine a program can take many seconds to open.
            foreach (string p in programs) await Wait.Until(() => Find(p) != null, p + " window", 30);
            ShowWindow(Find("notepad")!.Handle, 6); // minimize
            foreach (string p in new[] { "notepad", "charmap", "notepad" })
            {
                new WindowsInput().Focus(p, "");
                Assert.Equal(Find(p)!.Handle, GetForegroundWindow());
                Assert.Equal(p, App.Windows.FrontProgram()?.Program, true);
            }
            Assert.Throws<InvalidOperationException>(() => new WindowsInput().Focus("not-a-program", ""));
            Assert.True(App.Windows.LeaveFront());

            // What is asked for is what shows, without the invisible edges, also from a full or minimized window.
            foreach (int how in new[] { 1, 3, 6 })
            {
                ShowWindow(Find("notepad")!.Handle, how);
                App.Windows.Place("notepad", "", 40, 60, 500, 400);
                Assert.Equal(new Area(40, 60, 500, 400), App.Windows.AreaOf("notepad", ""));
            }
            App.Windows.Place("notepad", "", 90, 70, null, null);
            Assert.Equal(new Area(90, 70, 500, 400), App.Windows.AreaOf("notepad", ""));
            App.Windows.Place("notepad", "", null, null, 600, 450);
            Assert.Equal(new Area(90, 70, 600, 450), App.Windows.AreaOf("notepad", ""));
            Assert.Throws<InvalidOperationException>(() => App.Windows.Place("not-a-program", "", 0, 0, null, null));

            nint pad = Find("notepad")!.Handle;
            void Change(WindowChange change, Turn turn = Turn.Toggle, int percent = 30) => App.Windows.Change("notepad", "", change, turn, percent);
            Change(WindowChange.Maximize);
            Assert.True(IsZoomed(pad));
            Change(WindowChange.Minimize);
            Assert.True(IsIconic(pad));
            Change(WindowChange.Restore);
            Assert.Equal((false, true), (IsIconic(pad), IsZoomed(pad)));
            Change(WindowChange.Restore);
            Assert.False(IsZoomed(pad));
            Assert.Equal(new Area(90, 70, 600, 450), App.Windows.AreaOf("notepad", ""));
            foreach (bool on in new[] { true, false })
            {
                Change(WindowChange.OnTop);
                Assert.Equal(on, App.Windows.IsOnTop(pad));
                Change(WindowChange.OnTop, on ? Turn.On : Turn.Off);
                Assert.Equal(on, App.Windows.IsOnTop(pad));
            }
            Change(WindowChange.SeeThrough);
            Assert.Equal(178, App.Windows.Alpha(pad));
            Change(WindowChange.SeeThrough, Turn.On, 60);
            Assert.Equal(102, App.Windows.Alpha(pad));
            Change(WindowChange.SeeThrough);
            Assert.Equal(255, App.Windows.Alpha(pad));
            Change(WindowChange.SeeThrough, Turn.Off);
            Assert.Equal(255, App.Windows.Alpha(pad));
            Assert.Throws<InvalidOperationException>(() => App.Windows.Change("not-a-program", "", WindowChange.Minimize, Turn.Toggle, 0));
        }
        finally { foreach (var p in started) { if (!p.HasExited) p.Kill(); p.Dispose(); } }
    }

    [Fact]
    public void Opening_with_Windows_is_turned_on_and_off()
    {
        if (!OperatingSystem.IsWindows()) return;
        const string name = "DeviceMacro test", run = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run", approved = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        string program = Environment.ProcessPath!;
        var startup = new WindowsStartup(program, name);
        string? Entry() => Microsoft.Win32.Registry.GetValue(run, name, null) as string;
        try
        {
            Assert.False(startup.On);
            startup.Set(true);
            Assert.True(startup.On);
            Assert.Equal($"\"{program}\" --with-windows", Entry());
            // Turned off in the Task Manager, and on again here.
            Microsoft.Win32.Registry.SetValue(approved, name, new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
            Assert.False(startup.On);
            startup.Set(true);
            Assert.True(startup.On);
            // Another copy leaves it alone while that program is there, and takes over when it is gone.
            new WindowsStartup(@"C:\gone\DeviceMacro.exe", name).Repair();
            Assert.StartsWith($"\"{program}\"", Entry());
            new WindowsStartup(@"C:\gone\DeviceMacro.exe", name).Set(true);
            startup.Repair();
            Assert.StartsWith($"\"{program}\"", Entry());
            startup.Set(false);
            Assert.False(startup.On);
            // The entry of versions 0.1 to 0.4.
            Microsoft.Win32.Registry.SetValue(run, name, $"\"{program}\" --hidden");
            Assert.False(startup.On);
            startup.Repair();
            Assert.Null(Entry());
        }
        finally { startup.Set(false); }
    }

    [DllImport("user32.dll")]
    static extern bool IsIconic(nint window);
    [DllImport("user32.dll")]
    static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")]
    static extern bool ShowWindow(nint window, int how);

    [Theory]
    [InlineData("game.exe", "", 2)]
    [InlineData(@"C:\Games\GAME.EXE", "level", 3)]
    [InlineData("", "inbox", 1)]
    [InlineData("other", "", null)]
    [InlineData("", " ", null)]
    public void A_window_is_found_by_program_and_title(string program, string title, int? expected)
    {
        OpenWindow[] open = [new(1, "chrome", "Inbox"), new(2, "game", "Menu"), new(3, "game", "Level 1")];
        Assert.Equal(expected, (int?)App.Windows.Match(open, program, title)?.Handle);
    }
}
