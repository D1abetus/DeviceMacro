using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Finds the threshold of a sound: the person plays it a few times, and the panel suggests a level that separates it from everything else. Macros are not run meanwhile.</summary>
sealed class LevelPanel : Border
{
    const int MostShown = 12;

    readonly SoundListener _own;
    readonly SoundListener? _ear;
    readonly TextBlock _say = new() { TextWrapping = TextWrapping.Wrap }, _peaks = new() { TextWrapping = TextWrapping.Wrap, Inlines = [] };
    readonly Button _use;
    readonly string _name;
    LevelFinder? _finder;
    (string? Name, double Score) _closest;
    LevelFinder.Found _found = new(0, 0, null, 0);
    string? _problem;
    bool _closed;

    /// <param name="source">What the page listens to.</param>
    /// <param name="own">The listener of the page, which runs no macros while this is open.</param>
    /// <param name="use">Takes the level into use.</param>
    /// <param name="close">Takes this panel away.</param>
    public LevelPanel(AppModel model, SoundListener own, SoundSettings source, SoundClip clip, IReadOnlyList<SoundClip> all, Action<double> use, Action close)
    {
        (_own, _name) = (own, clip.Name);
        var only = source.Copy();
        only.Clips = [clip.Copy()];
        _ear = model.MonitorOf(only);
        (Background, CornerRadius, Padding) = (Ui.Banner, new(8), new(12, 10));
        _use = Ui.Button("Use this level", () =>
        {
            if (_found.Level is { } level) use(level);
            close();
        });
        _use.Classes.Add("accent");
        Child = Ui.Column(_say, _peaks, Ui.Wrap(_use, Ui.Button("Start over", Restart, "Forgets what was heard so far"), Ui.Button("Close", close)));
        ((StackPanel)Child).Spacing = 8;
        Show();
        if (_ear == null) return;
        _ear.Scored += scores => { if (_finder is { } f && scores.Length > 0) lock (f) if (f.Push(scores[0])) Dispatcher.UIThread.Post(() => Look(f)); };
        _ear.Noted += (kind, text) => { if (kind == NoteKind.Warning) Dispatcher.UIThread.Post(() => { _problem = text; Show(); }); };
        AttachedToVisualTree += async (_, _) =>
        {
            _own.OnlyShow = true;
            var (mine, others) = (clip.Copy(), all.Where(c => c.Id != clip.Id).Select(c => c.Copy()).ToList());
            try { _closest = await Task.Run(() => ScoreView.Closest(mine, others, () => !_closed)); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { _problem = e.Message; }
            if (_closed) return;
            Restart();
            _ear.Start();
        };
        // Also when another sound, page or profile is opened.
        DetachedFromVisualTree += (_, _) =>
        {
            _closed = true;
            _own.OnlyShow = false;
            // Ending waits for the device, so not on the window's thread.
            Task.Run(_ear.Dispose);
            // The page can come back to sight, and this one is used up.
            Dispatcher.UIThread.Post(close);
        };
    }

    void Restart()
    {
        _finder = new(_closest.Score);
        _found = new(0, 0, null, 0);
        _peaks.Inlines!.Clear();
        Show();
    }

    void Look(LevelFinder from)
    {
        if (from != _finder || _closed) return;
        double[] peaks;
        lock (from) (peaks, _found) = ([.. from.Peaks], from.Look());
        var lines = _peaks.Inlines!;
        lines.Clear();
        lines.Add(new Run("Heard: ") { Foreground = Ui.Muted });
        foreach (double p in peaks.TakeLast(MostShown))
        {
            bool mine = p >= _found.Least;
            lines.Add(new Run(VoiceListener.Score(p) + "  ") { Foreground = mine ? Ui.Good : Ui.Muted, FontWeight = mine ? FontWeight.SemiBold : FontWeight.Normal });
        }
        Show();
    }

    void Show()
    {
        _peaks.IsVisible = _peaks.Inlines!.Count > 0;
        _use.IsVisible = _found.Level != null;
        int left = LevelFinder.Wanted - _found.Times;
        _say.Text = _ear == null ? "Sound can't be heard here."
            : _problem != null && _found.Times == 0 ? _problem
            : _found.Times == 0 ? $"Play \"{_name}\" {LevelFinder.Wanted} times, with a short pause between them. Other sounds can play too. No macros run while this is open."
            : left > 0 ? $"Play it {left} more {(left == 1 ? "time" : "times")}."
            : _found.Level is { } level ? $"{VoiceListener.Score(level)} separates it from the others. It matched at least {VoiceListener.Score(_found.Least)}{(_found.Next > 0 ? $", and anything else at most {VoiceListener.Score(_found.Next)}" : "")}. You can play it more to make this surer."
            : $"No level separates it: it matched {VoiceListener.Score(_found.Least)}, and {(_closest.Name is { } other && _closest.Score >= _found.Next ? $"\"{other}\"" : "something else")} {VoiceListener.Score(_found.Next)}. Make Match length longer, or add a sample of how it sounds here.";
    }
}
