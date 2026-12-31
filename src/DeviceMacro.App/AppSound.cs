using System.Diagnostics;
using System.Runtime.InteropServices;
using DeviceMacro.Core;
using NAudio.CoreAudioApi;

// Everything here returns before it reaches Windows functions on other systems, where only the tests run.
#pragma warning disable CA1416

namespace DeviceMacro.App;

/// <summary>The volumes of single programs, the same ones as in the volume mixer of Windows.</summary>
static class AppSound
{
    /// <summary>Goes through what every program plays, on every output. One program can have many.</summary>
    static void Each(Action<string, SimpleAudioVolume> found)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var all = new MMDeviceEnumerator();
        foreach (var device in all.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            using (device)
                try
                {
                    var sessions = device.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        using var one = sessions[i];
                        // The sounds of Windows itself belong to no program.
                        if (one.GetProcessID is var id && id != 0 && NameOf(id) is { } name) found(name, one.SimpleAudioVolume);
                    }
                }
                catch (COMException e) { Log.Write($"The volumes of an output could not be read: {e.Message}"); } // It was unplugged just now.
    }

    static string? NameOf(uint process)
    {
        try
        {
            using var p = Process.GetProcessById((int)process);
            return p.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; } // Windows keeps the volume a while after the program has closed.
    }

    public static List<string> Programs()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        Each((name, _) => names.Add(name));
        return [.. names];
    }

    public static void Change(string program, int? volume, Turn turn)
    {
        string wanted = ProgramRule.NameOf(program);
        if (wanted.Length == 0) throw new InvalidOperationException("No app is chosen.");
        int count = 0;
        bool heard = false;
        void Its(Action<SimpleAudioVolume> change) => Each((name, v) => { if (name.Equals(wanted, StringComparison.OrdinalIgnoreCase)) change(v); });
        Its(v => (count, heard) = (count + 1, heard || !v.Mute));
        if (count == 0) throw new InvalidOperationException($"{wanted} has no volume in Windows now. It must be open and have played something.");
        // All of them go the same way, also when only some were muted.
        bool mute = volume == null && (turn == Turn.Toggle ? heard : turn == Turn.Off);
        Its(v =>
        {
            if (volume is { } percent) v.Volume = Math.Clamp(percent, 0, 100) / 100f;
            v.Mute = mute;
        });
    }
}
