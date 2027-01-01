using DeviceMacro.Core;
using static DeviceMacro.App.WindowsText;

namespace DeviceMacro.App;

/// <summary>Reads text aloud with the voices that are a part of Windows. Its functions are called by their place in the interfaces of Windows.Media.SpeechSynthesis, like in <see cref="WindowsText"/>. Nothing is sent anywhere.</summary>
sealed unsafe class WindowsSpeaker : ISpeaker
{
    const string Name = "Windows.Media.SpeechSynthesis.SpeechSynthesizer";
    static readonly Guid Installed = new("7d526ecc-7533-4c3f-85be-888c2baeebdc"), Synthesizer = new("ce9f7c76-97f4-4ced-ad68-d51c458e45c6");

    static IEnumerable<nint> All(Things things) => Members(things.Keep(Get(things.Keep(Factory(Name, Installed)), 6)), things);

    public IReadOnlyList<SpeakerVoice> Voices()
    {
        if (!OperatingSystem.IsWindows()) return [];
        Ready();
        using var things = new Things();
        return [.. All(things).Select(v => new SpeakerVoice(Words(v, 6), Words(v, 8)))];
    }

    public Task Make(string text, string? voice, string file, CancellationToken stop) => Task.Run(() =>
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Text can be read aloud only on Windows.");
        Ready();
        using var things = new Things();
        var all = All(things).ToList();
        if (all.Count == 0) throw new InvalidOperationException("Windows has no voices. Add one in the settings of Windows, in Time & language > Speech.");
        nint speaker = WindowsText.Make(Name, in Synthesizer, things);
        if (voice != null)
        {
            nint wanted = all.FirstOrDefault(v => Words(v, 6) == voice);
            if (wanted == 0) throw new InvalidOperationException($"The voice {voice} is not in Windows. Add it in the settings of Windows, in Time & language > Speech, or choose another one.");
            Try(((delegate* unmanaged<nint, nint, int>)Function(speaker, 8))(speaker, wanted));
        }
        nint said = Text(text), work;
        try { Try(((delegate* unmanaged<nint, nint, nint*, int>)Function(speaker, 6))(speaker, said, &work)); }
        finally { Drop(said); }
        Finish(things.Keep(work), things, stop);
        File.WriteAllBytes(file, WindowsPdf.Bytes(As(things.Keep(Get(work, 8)), in WindowsPdf.RandomAccess, things), things));
    }, stop);
}
