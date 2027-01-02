using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App.Videos;

public enum CaptionFrom { All, Videos, Chosen }

/// <summary>How captions are made of speech.</summary>
public sealed class CaptionsWindow : Dialog
{
    static VoiceLanguage? _language;
    static CaptionFrom _from;
    static int _look = 1;

    public VoiceLanguage Language => _language ?? VoiceLanguage.English;
    public CaptionFrom From { get; private set; }
    /// <summary>A caption without a text in the chosen look.</summary>
    public TimeClip Look { get; private set; }

    public CaptionsWindow(VideoDoc d, bool chosen, VoiceLanguage usual) : base("Captions from speech", true, "Make captions")
    {
        _language ??= usual;
        From = _from == CaptionFrom.Chosen && !chosen ? CaptionFrom.All : _from;
        Look = VideoPart.TextLooks[_look].Make(Captions.Plain(d));
        var language = Ui.Choice([("Finnish", VoiceLanguage.Finnish), ("English or another European language", VoiceLanguage.English)], Language, v => _language = v);
        List<(string, CaptionFrom)> ways = [("Everything that is heard", CaptionFrom.All), ("Only the videos, not music and other sounds", CaptionFrom.Videos)];
        if (chosen) ways.Add(("Only the chosen pieces", CaptionFrom.Chosen));
        var from = Ui.Choice(ways, From, v => From = _from = v);
        (language.Width, from.Width) = (360, 360);
        AutomationProperties.SetName(language, "Language");
        AutomationProperties.SetName(from, "Listen to");
        var looks = new WrapPanel { Width = 470, ItemSpacing = 5 };
        foreach (var (i, l) in VideoPart.TextLooks.Index())
            looks.Children.Add(new VideoSample(l.Name, VideoSample.For(l.Make), i == _look, () =>
            {
                (_look, Look) = (i, l.Make(Captions.Plain(d)));
                foreach (var (k, s) in looks.Children.OfType<VideoSample>().Index()) s.Chosen = k == i;
            }));
        var hint = Ui.Hint("The speech is turned into text on this computer and is not sent anywhere. It uses the speech model of VoiceMacro. If the model is not here yet, it is downloaded once from GitHub, 490 MB. Captions that were made before at the same place are replaced.");
        hint.MaxWidth = 470;
        SetBody(Ui.Column(Ui.Field("Language", language), Ui.Field("Listen to", from), Ui.Field("Look", looks), hint));
    }
}

/// <summary>All the captions of a project under each other, for correcting what was heard wrong.</summary>
public sealed class CaptionListWindow : Dialog
{
    public sealed class Row(string id, string time, string text)
    {
        public string Id => id;
        public string Time => time;
        public string Text { get; set; } = text;
        public bool Gone { get; set; }
    }

    public IReadOnlyList<Row> Rows { get; }

    public CaptionListWindow(VideoDoc d) : base("Captions")
    {
        // Enter begins a new row in a text.
        OkButton.IsDefault = false;
        Rows = [.. Captions.Of(d).Select(c => new Row(c.Id, TimelineView.TimeText(c.Start), c.Text))];
        var list = new ItemsControl
        {
            ItemsSource = Rows, ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<Row>((r, _) => r == null ? null : Line(r))
        };
        SetBody(new ScrollViewer { Width = 560, Height = 460, Content = list });
    }

    static Control Line(Row r)
    {
        var box = Ui.Input(r.Text, "", v => r.Text = v);
        (box.AcceptsReturn, box.Width, box.TextWrapping, box.IsEnabled) = (true, 400, TextWrapping.Wrap, !r.Gone);
        AutomationProperties.SetName(box, $"Caption at {r.Time}");
        var time = Ui.Hint(r.Time);
        time.Width = 62;
        var gone = new Button { Content = r.Gone ? "Keep" : "Delete", Width = 70, HorizontalContentAlignment = HorizontalAlignment.Center };
        gone.Click += (_, _) => (r.Gone, gone.Content, box.IsEnabled) = (!r.Gone, r.Gone ? "Delete" : "Keep", r.Gone);
        var row = Ui.Row(time, box, gone);
        row.Margin = new Thickness(0, 0, 14, 8);
        return row;
    }

    /// <summary>The project with what was written here.</summary>
    public VideoDoc Made(VideoDoc d)
    {
        var all = Rows.ToDictionary(r => r.Id);
        return d with
        {
            Layers = [.. d.Layers.Where(c => !(all.TryGetValue(c.Id, out var r) && (r.Gone || r.Text.Trim().Length == 0))).Select(c => all.TryGetValue(c.Id, out var r) && r.Text != c.Text ? c with { Text = r.Text, Name = r.Text.ReplaceLineEndings(" ") } : c)]
        };
    }
}

public sealed partial class VideoPart
{
    async Task AskCaptions()
    {
        if (_busy || Doc is not { } d) return;
        Stop();
        if (_model.Speech == null)
        {
            Tell("Speech can't be recognized here.", true);
            return;
        }
        var ask = new CaptionsWindow(d, Picked.Any(c => c.IsHeard), _model.Config.VoiceSetup(1).Language);
        if (await Ask(ask)) await MakeCaptions(ask.Language, ask.From, ask.Look);
    }

    public Task MakeCaptions(VoiceLanguage language, CaptionFrom what, TimeClip look) => WithBar("Making the captions", "Listening to the speech", async (progress, stop) =>
    {
        if (Doc is not { } d || _model.Speech is not { } speech) return;
        long from = 0, to = d.Length;
        var heard = d;
        if (what == CaptionFrom.Videos) heard = d with { Sounds = [] };
        else if (what == CaptionFrom.Chosen)
        {
            var chosen = Picked.Where(c => c.IsHeard).Select(c => d.PlaceOf(c.Id)!.Value).ToList();
            if (chosen.Count == 0) throw new InvalidOperationException("Choose a piece that has sound first.");
            (from, to) = (chosen.Min(p => p.Start), chosen.Max(p => p.End));
            var ids = d.All.Select(c => c.Id).Except(chosen.Select(p => p.Clip.Id)).ToList();
            heard = d.Change(ids, c => c with { Muted = true });
        }
        if (!heard.All.Any(c => c.IsHeard)) throw new InvalidOperationException("There is no sound to listen to.");
        var words = await Task.Run(() =>
        {
            using var engine = speech.Load((text, part) => progress(part, text), stop);
            return Captions.Listen(heard, from, to, _shelf, engine, language, p => progress(p, "Listening to the speech"), stop);
        });
        if (words.Count == 0) throw new InvalidOperationException("No speech was found.");
        var lines = Captions.Lines(words, Captions.Wide(d, look));
        var made = Captions.Add(d, lines, look, from, to);
        Push(made, "Captions", false, []);
        Tell($"{(lines.Count == 1 ? "1 caption was" : $"{lines.Count} captions were")} made. Check them: Edit, All captions.");
    });

    async Task ShowCaptions()
    {
        if (_busy || Doc is not { } d || !Captions.Of(d).Any()) return;
        Stop();
        var ask = new CaptionListWindow(d);
        if (await Ask(ask) && Doc is { } now) Push(ask.Made(now).Tidy(), "Edit the captions", false, _line.Chosen_.Where(id => ask.Made(now).Find(id) != null));
    }

    async Task SaveCaptions()
    {
        if (_busy || Doc is not { } d) return;
        Stop();
        if (await PickPlace("Save the captions", PlainTitle, [("SubRip captions", ".srt")], Environment.SpecialFolder.MyVideos) is not { } path) return;
        await Work("Saving the captions", async () =>
        {
            await File.WriteAllTextAsync(path, Captions.ToSrt(d), new System.Text.UTF8Encoding(true));
            Tell($"Saved: {path}");
        });
    }

    /// <summary>Long work with a bar over the picture, and a button that cancels it.</summary>
    Task WithBar(string what, string first, Func<Action<double, string>, CancellationToken, Task> act) => Work(what, async () =>
    {
        var bar = new ProgressBar { Width = 360, Maximum = 1, Height = 8 };
        AutomationProperties.SetName(bar, "Progress");
        var left = Ui.Hint(first);
        using var job = _job = new CancellationTokenSource();
        _cover.Child = new StackPanel { Spacing = 14, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Children = { Ui.Heading(what), bar, left, Ui.Button("Cancel", job.Cancel) } };
        _cover.IsVisible = true;
        long told = 0;
        try
        {
            await act((part, text) =>
            {
                // Some tell many times in a second.
                if (Environment.TickCount64 - told < 60 && part < 1) return;
                told = Environment.TickCount64;
                Dispatcher.UIThread.Post(() => (bar.Value, left.Text) = (part, text));
            }, job.Token);
        }
        finally { (_job, _cover.IsVisible, _cover.Child) = (null, false, null); }
    });
}
