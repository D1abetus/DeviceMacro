using System.Text;

namespace DeviceMacro.Core;

/// <summary>
/// A macro as a program of its own: a copy of DeviceMacro.exe with the macro behind it. Windows does not look at what
/// comes after a program, and the program finds the macro there when it starts.
/// </summary>
public static class MacroExe
{
    /// <summary>The last bytes of the file. The length of the macro's part is before them.</summary>
    static readonly byte[] Mark = Encoding.ASCII.GetBytes("DeviceMacro.exe/macro/1");
    static int Tail => sizeof(long) + Mark.Length;

    /// <summary>The steps, also of the macros that it runs, that need a device, a connection or another part of DeviceMacro.</summary>
    public static List<MacroStep> Unfit(Config config, Macro macro) =>
        [.. Backup.WithRun(config, [macro]).SelectMany(m => m.AllSteps).Where(s => (s.If ?? s).Kind is StepKind.WheelMenu or StepKind.TypeSecret or StepKind.DiscordMessage or StepKind.MouseDpi or StepKind.SteamMouse or StepKind.PadColor or StepKind.PadPage or StepKind.PadStealth or StepKind.PadShow or StepKind.KeyLight or StepKind.StickMouse
            or StepKind.DeckPage or StepKind.DeckStealth or StepKind.Headset or StepKind.Obs or StepKind.Discord or StepKind.Record or StepKind.RecordScreen or StepKind.PlayClip or StepKind.SaveLast or StepKind.ChangeProfile or StepKind.IfProfile or StepKind.IfDevice
            // Nobody knows before which macro it will be, so it could not be taken along.
            || StepWords.Of(s, StepWords.Macro) != null || s is { Kind: StepKind.Email, InMailProgram: not true }
            || (s.If ?? s) is { Kind: StepKind.IfBattery or StepKind.IfCharging, Part: not DeviceIds.Computer } or { Kind: StepKind.Screenshot, Shot: ShotAfter.Open or ShotAfter.SaveAndOpen })];

    /// <summary>Takes a copy of the macro at once, and returns the work that makes the file. That can run on any thread.</summary>
    /// <param name="program">The finished DeviceMacro.exe.</param>
    /// <param name="home">The app's own folder.</param>
    public static Action Prepare(string file, string program, Config config, Macro macro, string home, Version version)
    {
        var macros = Backup.WithRun(config, [macro]).Select(m => m.Copy()).ToList();
        foreach (var m in macros) (m.Folder, m.HotKey, m.Events) = (null, null, null);
        string settings = new Config { Macros = macros, StartMacro = macro.Id, Recorder = config.Recorder, GamepadLook = config.GamepadLook }.ToJson();
        return () =>
        {
            string temp = file + ".tmp", zip = file + ".macro.tmp";
            try
            {
                Backup.Write(zip, settings, true, home, version);
                File.Copy(program, temp, true);
                File.SetAttributes(temp, FileAttributes.Normal);
                using (var to = new FileStream(temp, FileMode.Append))
                using (var from = File.OpenRead(zip))
                {
                    from.CopyTo(to);
                    to.Write(BitConverter.GetBytes(from.Length));
                    to.Write(Mark);
                }
                File.Move(temp, file, true);
            }
            finally
            {
                File.Delete(zip);
                File.Delete(temp);
            }
        };
    }

    /// <summary>Whether a program has a macro behind it.</summary>
    public static bool Has(string program)
    {
        using var from = Open(program);
        return LengthOf(from) > 0;
    }

    /// <summary>Reads the macro of a program, and puts its sounds in a folder. The macro is the <see cref="Config.StartMacro"/>.</summary>
    /// <exception cref="InvalidDataException">There is no macro, or it is damaged.</exception>
    public static Config Read(string program, string folder, Version version)
    {
        Directory.CreateDirectory(folder);
        string zip = Path.Combine(folder, "macro.zip");
        using (var from = Open(program))
        {
            long left = LengthOf(from);
            if (left == 0) throw new InvalidDataException("The program has no macro.");
            from.Position = from.Length - Tail - left;
            using var to = File.Create(zip);
            from.CopyTo(to);
            to.SetLength(left);
        }
        var content = Backup.Read(zip, version);
        Backup.Unpack(content, folder);
        if (content.Config.FindMacro(content.Config.StartMacro) == null) throw new InvalidDataException("The program has no macro.");
        return content.Config;
    }

    static FileStream Open(string program) => new(program, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>How long the macro's part is, or 0 when there is none.</summary>
    static long LengthOf(FileStream file)
    {
        if (file.Length <= Tail) return 0;
        var tail = new byte[Tail];
        file.Position = file.Length - Tail;
        file.ReadExactly(tail);
        long length = BitConverter.ToInt64(tail);
        return tail.AsSpan(sizeof(long)).SequenceEqual(Mark) && length > 0 && length < file.Length - Tail ? length : 0;
    }
}
