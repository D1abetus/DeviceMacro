using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>VoiceMacro: runs macros when it hears words.</summary>
public sealed class VoicePage : ListenPage
{
    readonly VoiceListener _listener;
    readonly ContentControl _source = new();
    readonly Border _level = new() { Width = 0, Height = 6, Background = new SolidColorBrush(Color.Parse("#3CCB7F")), HorizontalAlignment = HorizontalAlignment.Left };
    readonly Button _edit, _delete;
    IReadOnlyList<string> _inputs = [], _outputs = [];

    protected override IReadOnlyList<Trigger> Items => Profile.Voice.Words;
    protected override string EmptyText => "No words yet. Press Add word, and then choose what the word does.";

    public VoicePage(AppModel model, VoiceListener listener) : base(model, listener, DeviceIds.Voice, "word", "F7")
    {
        _listener = listener;
        var add = new Button { Content = "Add word" };
        add.Classes.Add("accent");
        add.Click += (_, _) => AddWord(add);
        _edit = new Button { Content = "Rename" };
        _edit.Click += (_, _) => { if (Chosen is VoiceWord w) Ui.AskName(_edit, w.Text, text => { if (Fits(text, w)) { w.Text = text; model.Touch(); Reload(); } }); };
        _delete = new Button { Content = "Delete" };
        _delete.Click += (_, _) => DeleteChosen(_delete, t => Profile.Voice.Words.Remove((VoiceWord)t));
        var bar = new Border { Width = 120, Height = 6, Background = Ui.Line, Child = _level, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(bar, "How loud the microphone is");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        timer.Tick += (_, _) => _level.Width = 120 * Math.Sqrt(Math.Clamp(_listener.Level, 0, 1));
        AttachedToVisualTree += (_, _) => { timer.Start(); _ = FindDevices(); };
        DetachedFromVisualTree += (_, _) => timer.Stop();
        Build("Speech input", _source, "Words",
            Ui.Column(Ui.Wrap(add, _edit, _delete), Ui.Hint("Forms that mean the same go together with a comma, for example: jump, jumping")), bar, null);
    }

    async Task FindDevices()
    {
        try { (_inputs, _outputs) = await Task.Run(() => (Sounds.Inputs(), Sounds.Outputs())); }
        catch (Exception e) { AddNote(NoteKind.Warning, $"The sound devices could not be read: {e.Message}"); }
        LoadSource();
    }

    protected override void LoadSource()
    {
        var voice = Profile.Voice;
        var input = Devices([("Windows default", ""), .. _inputs.Distinct().Select(n => (n, n))], Model.Config.VoiceInput, v => { Model.Config.VoiceInput = v; Model.Touch(); });
        var language = Ui.Choice<VoiceLanguage>([("English", VoiceLanguage.English), ("Finnish", VoiceLanguage.Finnish)], voice.Language, v => { voice.Language = v; Model.Touch(); });
        var sentences = new CheckBox { Content = "Also react when a word is part of a longer sentence", IsChecked = voice.Sentences };
        sentences.IsCheckedChanged += (_, _) => { voice.Sentences = sentences.IsChecked == true; Model.Touch(); };
        _source.Content = Ui.Column(Form(("Microphone", input, Ui.Button("Refresh", () => _ = FindDevices())), ("Play sounds on", Output(_outputs), null), ("Language", language, null)), sentences,
            Ui.Hint("Your speech stays on this computer. The first start downloads the speech model, 490 MB, unless VoiceMacro has it already."));
        ShowOffer(File.Exists(Paths.OldVoice) && Model.Config.Profiles.All(p => p.Voice.Words.Count == 0),
            "Your words from VoiceMacro were found on this computer. Bringing them in leaves that app as it is.", () => Model.ImportVoice(Paths.OldVoice));
    }

    protected override void OnSelected() => _edit.IsEnabled = _delete.IsEnabled = Chosen != null;

    bool Fits(string text, VoiceWord? editing)
    {
        var forms = Words.Spellings(text);
        var taken = Profile.Voice.Words.Where(w => w != editing).SelectMany(w => Words.Spellings(w.Text)).ToHashSet();
        string? problem = forms.Count == 0 ? "Write at least one word." : forms.FirstOrDefault(taken.Contains) is { } same ? $"\"{same}\" is already in the list." : null;
        if (problem != null) Model.Say(problem);
        return problem == null;
    }

    void AddWord(Button from) => Ui.AskName(from, "", text =>
    {
        if (!Fits(text, null)) return;
        var w = new VoiceWord { Id = Macro.NewId(), Text = text };
        Profile.Voice.Words.Add(w);
        Model.Touch();
        Select(w.Id);
    });
}
