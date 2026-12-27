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
        input.Text("a");
        Assert.Equal("a", WindowsInput.LocalLabel("KeyA")?.ToLowerInvariant());
    }
}
