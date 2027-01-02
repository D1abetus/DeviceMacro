using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Asks for a word of VoiceMacro. The word can be tried at once: say it, and the window shows what was heard and how well it matched.</summary>
public sealed class WordWindow : Dialog
{
    const double Wide = 470;
    const int MostTries = 4;
    const string TrialId = "trial";

    readonly AppModel _model;
    readonly VoiceSettings _voice;
    readonly bool _new;
    readonly int _window;
    readonly TextBox _text = new() { Width = Wide, Watermark = "jump, jumping" };
    readonly Slider _threshold = new() { Minimum = VoiceCommands.LeastThreshold, Maximum = 1, Width = 290, SmallChange = 0.01, LargeChange = 0.05 };
    readonly TextBlock _value = new() { Width = 34, VerticalAlignment = VerticalAlignment.Center }, _state = Ui.Hint("");
    readonly Button _test = new() { MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
    readonly Border _level = new() { Width = 0, Height = 6, Background = new SolidColorBrush(Color.Parse("#3CCB7F")), HorizontalAlignment = HorizontalAlignment.Left };
    readonly StackPanel _rows = new() { Spacing = 6 };
    readonly List<Spoken> _tries = [];
    readonly VoiceListener? _trial;
    bool _trying;
    /// <summary>Why the last try ended, or what is wrong with the word.</summary>
    string? _problem;

    /// <summary>The word that was added or changed, after OK.</summary>
    public VoiceWord Word { get; }

    /// <param name="word">Null for a new one.</param>
    /// <param name="window">Which window of VoiceMacro asks. Its microphone is used.</param>
    public WordWindow(AppModel model, VoiceSettings voice, VoiceWord? word, int window) : base(word == null ? "Add word" : "Edit word", ok: word == null ? "Add" : "Save")
    {
        (_model, _voice, _new, _window, Word) = (model, voice, word == null, window, word ?? new() { Id = Macro.NewId() });
        _trial = model.VoiceTrial(Setup());
        (_text.Text, _threshold.Value, _value.Text) = (Word.Text, Word.Threshold, VoiceListener.Score(Word.Threshold));
        AutomationProperties.SetName(_text, "Word");
        AutomationProperties.SetName(_threshold, "Threshold Level");
        ToolTip.SetTip(_threshold, "Higher needs a more exact match. Lower reacts more easily.");
        _text.TextChanged += (_, _) =>
        {
            // The scores were those of the word as it was written then.
            _tries.Clear();
            _problem = null;
            Follow();
        };
        _threshold.ValueChanged += (_, _) =>
        {
            _value.Text = VoiceListener.Score(Level);
            Follow();
        };
        _test.Click += (_, _) => Toggle();
        var bar = new Border { Width = 120, Height = 6, Background = Ui.Line, Child = _level, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(bar, "How loud the microphone is");
        _state.Width = Wide;
        var results = new Border { Background = Ui.Well, CornerRadius = new(6), Padding = new(10, 8), Width = Wide, Height = 122, Child = _rows };
        SetBody(Ui.Column(Ui.Field("Word", _text), Ui.Hint("Forms that mean the same go together with a comma."),
            Ui.Row(new TextBlock { Text = "Threshold Level", VerticalAlignment = VerticalAlignment.Center }, _threshold, _value), Ui.Row(_test, bar), _state, results));
        if (_trial != null)
        {
            _trial.StateChanged += () => Dispatcher.UIThread.Post(Refresh);
            _trial.Noted += (kind, text) => Dispatcher.UIThread.Post(() =>
            {
                if (kind != NoteKind.Warning) return;
                _problem = text;
                Refresh();
            });
            _trial.Said += said => Dispatcher.UIThread.Post(() =>
            {
                // Said before the word was written in another way.
                if (said.Words.FirstOrDefault(w => w.Id == TrialId)?.Name != Written) return;
                _tries.Insert(0, said);
                if (_tries.Count > MostTries) _tries.RemoveAt(MostTries);
                Refresh();
            });
            SightTimer.For(this, 60, () => _level.Width = 120 * Math.Sqrt(Math.Clamp(_trial.Level, 0, 1)));
        }
        Follow();
        Opened += (_, _) => { _text.Focus(); _text.SelectAll(); };
        Closed += (_, _) =>
        {
            Quiet(false);
            // Ending waits for the microphone, so not on the window's thread.
            if (_trial != null) Task.Run(_trial.Dispose);
        };
    }

    string Written => (_text.Text ?? "").Trim();
    double Level => Math.Round(_threshold.Value, 2);

    /// <summary>The word as it is now, with the others, because the best match of all wins.</summary>
    VoiceSetup Setup()
    {
        var now = _model.Config.VoiceSetup(_window);
        List<TriggerSetup> words = [.. _voice.Words.Where(w => w != Word && w.Active).Select(w => new TriggerSetup(w.Id, w.Text, true, w.Threshold, 0, null))];
        if (Words.Spellings(Written).Count > 0) words.Insert(0, new(TrialId, Written, true, Level, 0, null));
        return now with { Test = true, Language = _voice.Language, Sentences = _voice.Sentences, Words = words };
    }

    void Follow()
    {
        _trial?.SetUp(Setup());
        Refresh();
    }

    void Toggle()
    {
        if (_trial == null) return;
        _problem = null;
        if (_trial.State == ListenState.Off) Quiet(true);
        _trial.Toggle();
    }

    /// <summary>VoiceMacro may be listening too, and the tried word must not run its macro.</summary>
    void Quiet(bool on)
    {
        if (_trying == on) return;
        _trying = on;
        _model.TryWords(on);
    }

    void Refresh()
    {
        var state = _trial?.State ?? ListenState.Off;
        bool written = Words.Spellings(Written).Count > 0;
        if (state == ListenState.Off) Quiet(false);
        _test.Content = state == ListenState.Off ? "Test" : "Stop test";
        _test.IsEnabled = _trial != null && state != ListenState.Stopping && (written || state != ListenState.Off);
        _state.Foreground = _problem != null ? Ui.Warning : Ui.Muted;
        _state.Text = _problem ?? state switch
        {
            _ when _trial == null => "Sound can't be heard here.",
            ListenState.Starting => _trial.Detail.Length > 0 ? _trial.Detail : "Getting ready to listen",
            ListenState.On => written ? $"Say \"{Words.Spellings(Written)[0]}\" now, a few times." : "Write the word first.",
            _ => written ? "Press Test and say the word, to see how well it is heard. No macro is run." : "Write the word, and then you can test it."
        };
        _rows.Children.Clear();
        foreach (var t in _tries) _rows.Children.Add(Row(t));
        if (_tries.Count == 0) _rows.Children.Add(Ui.Hint("What was heard and its points from 0 to 1 show here."));
    }

    Control Row(Spoken said)
    {
        // The threshold may have been moved after this was said.
        List<TriggerSetup> words = [.. said.Words.Select(w => w.Id == TrialId ? w with { Threshold = Level } : w)];
        int mine = words.FindIndex(w => w.Id == TrialId);
        var found = VoiceListener.Decide(said.Text, said.Scores, words, _voice.Sentences);
        bool runs = found.Any(f => f.Word.Id == TrialId);
        string why = runs ? found.Any(f => f.Score == null) ? "✓ Runs, as a part of a sentence" : "✓ Runs"
            : found.Count > 0 && found[0].Score is { } other ? $"✗ \"{found[0].Word.Name}\" matched better ({VoiceListener.Score(other)})"
            : "✗ Under the threshold";
        var points = new TextBlock { Text = VoiceListener.Score(said.Scores[mine]), FontWeight = FontWeight.SemiBold, Width = 40, Foreground = runs ? Ui.Good : Ui.Warning };
        var end = new TextBlock { Text = why, Foreground = runs ? Ui.Good : Ui.Warning, Margin = new Thickness(10, 0, 0, 0) };
        var heard = new TextBlock { Text = Words.Normalize(said.Text).Length > 0 ? $"Heard \"{said.Text.Trim()}\"" : "A sound without words", TextTrimming = TextTrimming.CharacterEllipsis };
        DockPanel.SetDock(points, Dock.Left);
        DockPanel.SetDock(end, Dock.Right);
        return new DockPanel { Children = { points, end, heard } };
    }

    protected override bool Accept()
    {
        var forms = Words.Spellings(Written);
        var taken = _voice.Words.Where(w => w != Word).SelectMany(w => Words.Spellings(w.Text)).ToHashSet();
        _problem = forms.Count == 0 ? "Write at least one word." : forms.FirstOrDefault(taken.Contains) is { } same ? $"\"{same}\" is already in the list." : null;
        if (_problem != null)
        {
            Refresh();
            return false;
        }
        (Word.Text, Word.Threshold) = (Written, Level);
        if (_new) _voice.Words.Add(Word);
        return true;
    }
}
