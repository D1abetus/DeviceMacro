using System.Runtime.InteropServices;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public class WindowsInputTests
{
    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int vk);

    static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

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
    public async Task Windows_come_to_the_front_even_when_minimized()
    {
        if (!OperatingSystem.IsWindows()) return;
        string[] programs = ["notepad", "charmap"];
        var started = programs.Select(p => System.Diagnostics.Process.Start(p)!).ToList();
        try
        {
            OpenWindow? Find(string p) => App.Windows.Match(App.Windows.List(), p, "");
            foreach (string p in programs) await Wait.Until(() => Find(p) != null, p + " window");
            ShowWindow(Find("notepad")!.Handle, 6); // minimize
            foreach (string p in new[] { "notepad", "charmap", "notepad" })
            {
                new WindowsInput().Focus(p, "");
                Assert.Equal(Find(p)!.Handle, GetForegroundWindow());
                Assert.Equal(p, App.Windows.FrontProgram()?.Program, true);
            }
            Assert.Throws<InvalidOperationException>(() => new WindowsInput().Focus("not-a-program", ""));
        }
        finally { foreach (var p in started) { if (!p.HasExited) p.Kill(); p.Dispose(); } }
    }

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
