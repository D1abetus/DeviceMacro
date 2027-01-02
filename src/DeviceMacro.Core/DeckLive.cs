using System.Security.Cryptography;

namespace DeviceMacro.Core;

/// <summary>How the keys of a Stream Deck are drawn.</summary>
public enum DeckStyle { Plain, Neon, Glass, Single }

/// <summary>What a key that follows something shows.</summary>
public enum DeckWatchKind { State, Variable, Song, Claude }

/// <summary>What a key tells about or answers to Claude Code.</summary>
public enum ClaudeKey { FiveHours, Week, Allow, Deny }

/// <summary>What a key follows. A record, so that two keys with the same one are alike.</summary>
public sealed record DeckWatch(DeckWatchKind Kind, string Name = "", ObsAction? Obs = null, string Scene = "", DiscordAction? Discord = null, ClaudeKey? Claude = null)
{
    /// <summary>What a step turns on or off that OBS or Discord can tell about, or null.</summary>
    public static DeckWatch? Of(MacroStep? s) => s switch
    {
        { Kind: StepKind.Obs, Obs: not ObsAction.SaveReplay } => new(DeckWatchKind.State, s.Target ?? "", s.Obs ?? ObsAction.Scene, s.Title ?? ""),
        { Kind: StepKind.Discord, Discord: not DiscordAction.Leave } => new(DeckWatchKind.State, Discord: s.Discord ?? DiscordAction.Microphone),
        _ => null
    };

    /// <summary>What it is when the key is lit, in words.</summary>
    public string LitWhen => this switch
    {
        { Discord: DiscordAction.Microphone } or { Obs: ObsAction.Sound } => "it is muted",
        { Discord: DiscordAction.Deafen } => "you are deafened",
        { Discord: DiscordAction.PushToTalk } => "push to talk is on",
        { Obs: ObsAction.Scene } => "the scene is open",
        { Obs: ObsAction.Source } => "the source is hidden",
        { Obs: ObsAction.Pause } => "the recording is paused",
        _ => "it is on"
    };
}

/// <summary>What is known of it now.</summary>
/// <param name="On">Null while it is not known.</param>
/// <param name="Image">A picture that came from elsewhere, see <see cref="LivePictures"/>.</param>
public sealed record DeckFact(string? Text = null, bool? On = null, string? Image = null);

/// <summary>Tells what the keys follow. Asked many times a second, so it only tells what is known already.</summary>
public interface IDeckFacts
{
    DeckFact Of(DeckWatch watch);
    /// <summary>The text with the values of the variables in it.</summary>
    string Fill(string text);
}

/// <summary>A song that a program plays.</summary>
public sealed record Song(string Title, string Artist, bool Playing, byte[]? Cover = null);

public interface ISongs
{
    /// <summary>The song now, or null when none is open. Waits for Windows.</summary>
    Song? Now(CancellationToken stop);
}

/// <summary>Pictures that are not files, such as the covers of songs. Only the latest are kept.</summary>
public static class LivePictures
{
    public const string Mark = "live:";
    const int Most = 8;
    static readonly Lock Lock = new();
    static readonly List<(string Name, byte[] Picture)> All = [];

    public static string Add(byte[] picture)
    {
        string name = Mark + Convert.ToHexString(SHA256.HashData(picture))[..24];
        lock (Lock)
        {
            All.RemoveAll(p => p.Name == name);
            All.Add((name, picture));
            if (All.Count > Most) All.RemoveAt(0);
        }
        return name;
    }

    public static byte[]? Find(string name)
    {
        lock (Lock) return All.FirstOrDefault(p => p.Name == name).Picture;
    }
}

/// <summary>Follows OBS, Discord, songs, variables and Claude Code for the keys, and only what some key has asked for lately.</summary>
public sealed class DeckFacts(MacroVariables variables, Func<DeckWatch, CancellationToken, Task<bool?>> state, ISongs? songs = null, Func<ClaudeKey, DeckFact>? claude = null) : IDeckFacts, IDisposable
{
    const int WantedMs = 3000, EveryMs = 700, AfterFailMs = 8000;
    readonly Lock _lock = new();
    readonly Dictionary<DeckWatch, (long Asked, DeckFact Now)> _all = [];
    readonly CancellationTokenSource _quit = new();
    Task? _work;

    public string Fill(string text) => variables.Fill(text);

    public DeckFact Of(DeckWatch watch)
    {
        if (watch.Kind == DeckWatchKind.Variable) return new(variables.Get(watch.Name) ?? "–");
        if (watch.Kind == DeckWatchKind.Claude) return claude?.Invoke(watch.Claude ?? ClaudeKey.FiveHours) ?? new("–");
        if (watch.Kind == DeckWatchKind.Song && songs == null) return new();
        lock (_lock)
        {
            var now = _all.GetValueOrDefault(watch).Now ?? new();
            _all[watch] = (Environment.TickCount64, now);
            if (_work is not { IsCompleted: false } && !_quit.IsCancellationRequested) _work = Task.Run(Follow);
            return now;
        }
    }

    /// <summary>Goes on for as long as a key shows something that it follows.</summary>
    async Task Follow()
    {
        var resting = new Dictionary<DeckWatch, long>();
        while (!_quit.IsCancellationRequested)
        {
            List<DeckWatch> wanted;
            lock (_lock)
            {
                long now = Environment.TickCount64;
                foreach (var old in _all.Where(a => now - a.Value.Asked > WantedMs).Select(a => a.Key).ToList()) _all.Remove(old);
                wanted = [.. _all.Keys];
                // Ends inside the lock, so that the next question starts it again.
                if (wanted.Count == 0)
                {
                    _work = null;
                    return;
                }
            }
            foreach (var w in wanted)
            {
                if (resting.TryGetValue(w, out long until) && Environment.TickCount64 < until) continue;
                DeckFact fact;
                try
                {
                    fact = w.Kind == DeckWatchKind.Song ? Of(songs!.Now(_quit.Token)) : new(On: await state(w, _quit.Token));
                    resting.Remove(w);
                }
                // The program is closed or not connected. That is usual, so the key only keeps its own look.
                catch (Exception)
                {
                    fact = new();
                    resting[w] = Environment.TickCount64 + AfterFailMs;
                }
                lock (_lock) if (_all.TryGetValue(w, out var old)) _all[w] = (old.Asked, fact);
            }
            try { await Task.Delay(EveryMs, _quit.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    static DeckFact Of(Song? s) => s == null ? new() : new(s.Title.Length > 0 ? s.Title : s.Artist, s.Playing, s.Cover == null ? null : LivePictures.Add(s.Cover));

    public void Dispose() => _quit.Cancel();
}
