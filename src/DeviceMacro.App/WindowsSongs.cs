using DeviceMacro.Core;
using static DeviceMacro.App.WindowsText;

namespace DeviceMacro.App;

/// <summary>Asks Windows which song a program plays, as the volume window of Windows shows it. Its functions are called by their place in the interfaces of Windows.Media.Control, like in <see cref="WindowsText"/>. Nothing is asked from the internet.</summary>
sealed unsafe class WindowsSongs : ISongs
{
    static readonly Guid Statics = new("2050c4ee-11a0-57de-aed7-c97c70338245");
    string _last = "";
    byte[]? _cover;
    int _coverTries;

    public Song? Now(CancellationToken stop)
    {
        if (!OperatingSystem.IsWindows()) return null;
        Ready();
        using var things = new Things();
        nint manager = Wait(Get(things.Keep(Factory("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager", Statics)), 6));
        nint session = Get(manager, 6);
        if (session == 0) return null;
        things.Keep(session);
        nint song = Wait(Get(session, 7));
        string title = Words(song, 6), artist = Words(song, 9);
        if (title.Length == 0 && artist.Length == 0) return null;
        bool playing = Number(things.Keep(Get(session, 9)), 7) == 4;
        if (_last != $"{title}\n{artist}") (_last, _cover, _coverTries) = ($"{title}\n{artist}", null, 0);
        // The picture often comes a moment after the name.
        if (_cover == null && _coverTries++ < 5)
            try
            {
                nint picture = Get(song, 15);
                if (picture != 0) _cover = WindowsPdf.Bytes(As(Wait(Get(things.Keep(picture), 6)), in WindowsPdf.RandomAccess, things), things);
                if (_cover is { Length: 0 }) _cover = null;
            }
            catch (Exception e) when (e is not OperationCanceledException) { Log.Device($"The cover of a song could not be read: {e.Message}"); }
        return new(title, artist, playing, _cover);

        nint Wait(nint work)
        {
            Finish(things.Keep(work), things, stop);
            return things.Keep(Get(work, 8));
        }
    }
}
