using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Speech to text from a recording, and saving what was heard just now.</summary>
public sealed partial class ClipPart
{
    VoiceLanguage? _spoken;

    void AskText()
    {
        if (_model.Speech == null || _busy || _recording) return;
        var fly = new Flyout();
        bool open = _doc is { Sound.Length: > 0 };
        var hint = Ui.Hint("Writes down what is said, with the times. It uses the speech model of VoiceMacro on this computer, so the sound is not sent anywhere. The first time, the model is downloaded if VoiceMacro has not done it yet (490 MB).");
        hint.MaxWidth = 420;
        var language = Ui.Choice<VoiceLanguage>([("English", VoiceLanguage.English), ("Finnish", VoiceLanguage.Finnish)], _spoken ??= _model.Config.CurrentOf(DeviceIds.Voice).Voice.Language, v => _spoken = v);
        AutomationProperties.SetName(language, "Language");
        var here = Ui.Button(_view.HasSelection && open ? "The selection" : "This sound", () => { fly.Hide(); _ = WriteOpen(); });
        here.IsVisible = open;
        var file = Ui.Button("Open a recording…", () => { fly.Hide(); _ = WriteFile(); }, "A sound or a video, also one that is too long to be edited");
        (open ? here : file).Classes.Add("accent");
        fly.Content = Ui.Column(Ui.Heading("Speech to text"), hint, Ui.Row(Ui.Hint("Language"), language), Ui.Row(here, file));
        ShowInMiddle(fly);
    }

    Task WriteOpen()
    {
        if (_doc is not { Sound: { Length: > 0 } s } d) return Task.CompletedTask;
        var (from, to) = _view.HasSelection ? (_view.From, _view.To) : (0, s.Length);
        return WriteText(d.Name, () => SoundFiles.ToOneChannel(SoundEdit.Keep(s, from, to), ParakeetEngine.Rate), (double)from / s.Rate, d);
    }

    async Task WriteFile()
    {
        if (await Pick("Open a recording", false) is [var file, ..]) await WriteText(Path.GetFileNameWithoutExtension(file), () => SoundFiles.ForSpeech(file), 0, null);
    }

    /// <param name="start">Where the part is in the sound, in seconds.</param>
    /// <param name="of">The open sound that it is of, so that the texts can be put there as labels.</param>
    internal async Task WriteText(string name, Func<float[]> audio, double start, Doc? of)
    {
        if (_model.Speech is not { } loader || _busy || _recording) return;
        var language = _spoken ?? VoiceLanguage.English;
        using var job = _job = new();
        string? end = null;
        int shown = -1;
        IReadOnlyList<SpokenPart>? parts = null;
        void Progress(string text, double part)
        {
            int percent = (int)(part * 100);
            if (Interlocked.Exchange(ref shown, percent) == percent) return;
            Dispatcher.UIThread.Post(() => { if (_job == job) Tell($"{text}: {percent} %. Stop ends it."); });
        }
        await Work("Writing the text", async () =>
        {
            try
            {
                parts = await Task.Run(() => Transcript.Make(audio(), loader, language, Progress, job.Token));
                if (start > 0) parts = [.. parts.Select(p => p with { From = p.From + start, To = p.To + start })];
                end = parts.Count == 0 ? "No speech was found." : "";
            }
            catch (OperationCanceledException) when (job.IsCancellationRequested) { end = "The writing was stopped."; }
            finally { _job = null; }
        });
        if (end != null && _tell.Text != TooLoud) Tell(end);
        ShowButtons();
        if (parts is { Count: > 0 }) ShowText(new(name, parts, of == null ? null : () => LabelsFrom(of, parts)));
    }

    /// <summary>Opens the window with the text. Used by tests.</summary>
    internal Action<TranscriptWindow>? TextShown { get; set; }

    void ShowText(TranscriptWindow window)
    {
        if (TextShown != null) TextShown(window);
        else _ = window.Open(this);
    }

    /// <summary>Each part of the text becomes a label. Those that are there already stay.</summary>
    bool LabelsFrom(Doc of, IReadOnlyList<SpokenPart> parts)
    {
        if (_busy || _recording || _doc is not { } d || d.Sound != of.Sound) return false;
        int At(double seconds) => (int)Math.Clamp(seconds * d.Sound.Rate, 0, d.Sound.Length);
        Set(d with { Labels = [.. d.Labels.Concat(parts.Select(p => new SoundLabel(At(p.From), At(p.To), p.Text))).OrderBy(l => l.From)], Saved = false });
        ShowDoc(false, _view.From, _view.To);
        return true;
    }

    // --- what was heard just now -------------------------------------------------------

    void TakeLast()
    {
        if (!_model.Config.KeepLast)
        {
            AskKeepLast();
            return;
        }
        if (!Free) return;
        if (_model.Clips?.Memory is not { } memory) return;
        if (memory.Take() is not { } sound)
        {
            Tell(memory.Problem ?? "Nothing has been heard yet. Try again in a moment.", true);
            return;
        }
        if (!_tab.Empty) NewTab();
        _ = Work("Working", async () =>
        {
            var peaks = await Task.Run(() => new SoundPeaks(sound));
            Set(new(sound, peaks, $"Last {Math.Max(1, Math.Round(sound.Seconds))} s at {DateTime.Now.ToString("HH.mm.ss", CultureInfo.InvariantCulture)}", null, false));
            ShowDoc(true);
        });
    }

    void AskKeepLast()
    {
        var fly = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        var hint = Ui.Hint("ClipMacro can keep the last 30 seconds of what this computer plays, so that you can save it after you heard it. The sound stays only in the memory, and only while this is on. Settings > Audio can choose a microphone or another device, and turns it off.");
        hint.MaxWidth = 380;
        var on = Ui.Button("Turn on", () =>
        {
            fly.Hide();
            _model.Config.KeepLast = true;
            _model.SoundsChosen(this);
            ShowButtons();
            Tell("From now on the last 30 seconds are kept. Press \"Last 30 s\" when you hear something worth saving.");
        });
        on.Classes.Add("accent");
        fly.Content = Ui.Column(Ui.Heading("Last 30 seconds"), hint, on);
        fly.ShowAt(_last);
    }
}

/// <summary>What was said in a recording, ready to be copied or saved.</summary>
public sealed class TranscriptWindow : Dialog
{
    readonly TextBox _text = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Width = 640, Height = 380, VerticalContentAlignment = VerticalAlignment.Top };
    readonly TextBlock _note = Ui.Hint("");
    readonly IReadOnlyList<SpokenPart> _parts;
    readonly string _name;
    bool _times = true;

    public string Shown => _text.Text ?? "";

    /// <param name="labels">Puts the texts on the open sound. Null when it is of another file.</param>
    public TranscriptWindow(string name, IReadOnlyList<SpokenPart> parts, Func<bool>? labels) : base($"Speech to text: {name}", false, "Close")
    {
        (_name, _parts) = (name, parts);
        AutomationProperties.SetName(_text, "Text");
        var times = new CheckBox { Content = "Times", IsChecked = true };
        times.IsCheckedChanged += (_, _) => { _times = times.IsChecked == true; Show(); };
        void Show() => _text.Text = Transcript.Lines(_parts, _times);
        Show();
        var copy = Ui.Button("Copy", async () =>
        {
            if (Clipboard is not { } board) return;
            await board.SetTextAsync(Shown);
            _note.Text = "Copied";
        });
        copy.Classes.Add("accent");
        var mark = Ui.Button("Add as labels", () => _note.Text = labels?.Invoke() == true ? "The texts are now labels on the sound" : "The sound has changed, so the texts were not added", "Each text shows below the curve at its own place");
        mark.IsVisible = labels != null;
        SetBody(Ui.Column(_text, Ui.Row(copy, Ui.Button("Save as…", () => _ = Save(), "A text file, or subtitles (SRT) for a video"), mark, times, _note)));
    }

    /// <summary>Takes the place of the window that asks where to save. Used by tests.</summary>
    internal Func<Task<string?>>? AskPlace { get; set; }

    internal async Task Save()
    {
        var options = new FilePickerSaveOptions { Title = "Save the text", SuggestedFileName = _name, DefaultExtension = "txt", FileTypeChoices = [new("Text") { Patterns = ["*.txt"] }, new("Subtitles") { Patterns = ["*.srt"] }] };
        string? path = AskPlace != null ? await AskPlace() : (await StorageProvider.SaveFilePickerAsync(options))?.TryGetLocalPath();
        if (path == null) return;
        try
        {
            await File.WriteAllTextAsync(path, path.EndsWith(".srt", StringComparison.OrdinalIgnoreCase) ? Transcript.Subtitles(_parts) : Shown);
            _note.Text = $"Saved: {Path.GetFileName(path)}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _note.Text = e.Message; }
    }
}
