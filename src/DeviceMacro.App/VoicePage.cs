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

    public VoicePage(AppModel model, int window = 1) : base(model, model.VoiceOf(window), DeviceIds.Voice, "word", window)
    {
        _listener = model.VoiceOf(window);
        var add = new Button { Content = "Add word" };
        add.Classes.Add("accent");
        add.Click += (_, _) => _ = OpenWord(add, null);
        _edit = new Button { Content = "Edit" };
        ToolTip.SetTip(_edit, "Change how the word is written, and try how well it is heard");
        _edit.Click += (_, _) => { if (Chosen is VoiceWord w) _ = OpenWord(_edit, w); };
        _delete = new Button { Content = "Delete" };
        _delete.Click += (_, _) => DeleteChosen(_delete, t => Profile.Voice.Words.Remove((VoiceWord)t));
        var bar = new Border { Width = 120, Height = 6, Background = Ui.Line, Child = _level, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(bar, "How loud the microphone is");
        SightTimer.For(this, 60, () => _level.Width = 120 * Math.Sqrt(Math.Clamp(_listener.Level, 0, 1)));
        AttachedToVisualTree += (_, _) => _ = FindDevices();
        model.SoundsChanged += from => { if (from != this) LoadSource(); };
        Build("Speech input", _source, "Words",
            Ui.Column(Ui.Wrap(add, _edit, _delete), Ui.Hint("Forms that mean the same go together with a comma, for example: jump, jumping")), bar, null);
    }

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
        _source.Content = Ui.Column(AudioSettings.Form(("Microphone", AudioSettings.Microphone(Model, _inputs, this, Number), Ui.Button("Refresh", () => _ = FindDevices())), ("Play sounds on", AudioSettings.Output(Model, _outputs, this), null), ("Language", language, null)), sentences,
            Ui.Hint("Your speech stays on this computer. The first start downloads the speech model, 490 MB, unless VoiceMacro has it already."));
        ShowOffer(File.Exists(Paths.OldVoice) && Model.Config.Profiles.All(p => p.Voice.Words.Count == 0),
            "Your words from VoiceMacro were found on this computer. Bringing them in leaves that app as it is.", () => Model.ImportVoice(Paths.OldVoice));
    }

    protected override void OnSelected() => _edit.IsEnabled = _delete.IsEnabled = Chosen != null;

    /// <summary>Asks for a new word, or changes one.</summary>
    async Task OpenWord(Button from, VoiceWord? word)
    {
        var ask = new WordWindow(Model, Profile.Voice, word, Number);
        if (!await ask.Open(from)) return;
        Model.Touch();
        // Nothing to choose when the profile was changed meanwhile.
        if (Items.Any(t => t.Id == ask.Word.Id)) Select(ask.Word.Id);
    }
}
