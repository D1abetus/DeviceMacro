using Avalonia.Controls;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>VoiceMacro: runs macros when it hears words.</summary>
public sealed class VoicePage : ListenPage
{
    readonly ContentControl _source = new();
    readonly Button _edit, _delete;
    readonly CardPlayer _player;
    IReadOnlyList<string> _inputs = [], _outputs = [];

    protected override IReadOnlyList<Trigger> Items => Profile.Voice.Words;
    protected override string EmptyText => "No words yet. Press Add word, and then choose what the word does.";

    public VoicePage(AppModel model, int window = 1) : base(model, model.VoiceOf(window), DeviceIds.Voice, "word", window)
    {
        _player = new(model);
        var add = new Button { Content = "Add word" };
        add.Classes.Add("accent");
        add.Click += (_, _) => AddWord(add);
        _edit = new Button { Content = "Rename" };
        _edit.Click += (_, _) => { if (Chosen is VoiceWord w) Ui.AskName(_edit, w.Text, text => { if (Fits(text, w)) { w.Text = text; model.Touch(); Reload(); } }); };
        _delete = new Button { Content = "Delete" };
        _delete.Click += (_, _) => DeleteChosen(_delete, t => Profile.Voice.Words.Remove((VoiceWord)t));
        AttachedToVisualTree += (_, _) => _ = FindDevices();
        model.SoundsChanged += from => { if (from != this) LoadSource(); };
        AttachedToVisualTree += (_, _) =>
        {
            model.MacrosRunningChanged += LookLater;
            model.Recorder.StateChanged += _player.Look;
            ShowRunning();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            model.MacrosRunningChanged -= LookLater;
            model.Recorder.StateChanged -= _player.Look;
            _player.Look();
        };
        Build(_source, "Words", Ui.Column(Ui.Wrap(add, _edit, _delete), Ui.Hint("Forms that mean the same go together with a comma, for example: jump, jumping")), null);
    }

    // --- the macros of the cards ---------------------------------------------------------

    Macro? MacroOf(Trigger t) => Profile.ButtonsOf(DeviceIds.Voice).GetValueOrDefault(t.Id) is { Kind: ActionKind.Macro } a ? Model.Config.FindMacro(a.MacroId) : null;
    private protected override TriggerLook LookOf(Trigger t)
    {
        bool can = MacroOf(t)?.AllSteps.Any() == true;
        return base.LookOf(t) with { CanPlay = can, PlayTip = can ? "Plays the macro of this word" : "This word has no macro to play yet" };
    }
    protected override bool Runs(Trigger t) => _player != null && MacroOf(t) is { } m && _player.Runs(m);
    protected override void Play(Trigger t) { if (MacroOf(t) is { } m) _player.Toggle(m, TopLevel.GetTopLevel(this) as Window); }

    void LookLater() => Dispatcher.UIThread.Post(() =>
    {
        ShowRunning();
        _player.Look();
    });

    async Task FindDevices()
    {
        try { (_inputs, _outputs) = await AudioSettings.Find(); }
        catch (Exception e) { AddNote(NoteKind.Warning, $"The sound devices could not be read: {e.Message}"); }
        LoadSource();
    }

    protected override void LoadSource()
    {
        var voice = Profile.Voice;
        var language = Ui.Choice<VoiceLanguage>([("English", VoiceLanguage.English), ("Finnish", VoiceLanguage.Finnish)], voice.Language, v => { voice.Language = v; Model.SoundsChosen(this); });
        var sentences = new CheckBox { Content = "Also react when a word is part of a longer sentence", IsChecked = voice.Sentences };
        sentences.IsCheckedChanged += (_, _) => { voice.Sentences = sentences.IsChecked == true; Model.SoundsChosen(this); };
        _source.Content = SourceRow("Your speech stays on this computer. The first start downloads the speech model, 490 MB, unless VoiceMacro has it already.", sentences,
            ("Microphone", AudioSettings.Microphone(Model, _inputs, this, Number), Ui.Button("Refresh", () => _ = FindDevices())), ("Play sounds on", AudioSettings.Output(Model, _outputs, this), null), ("Language", language, null));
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
