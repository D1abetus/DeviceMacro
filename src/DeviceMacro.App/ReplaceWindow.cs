using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Finds a text, a key, an image or a color in all the steps of a macro and changes it everywhere at once.</summary>
public sealed class ReplaceWindow : Dialog
{
    enum What { Text, Key, Image, Color }

    readonly AppModel _model;
    readonly IReadOnlyList<(string List, List<MacroStep> Steps)> _lists;
    readonly TextBlock _count = Ui.Hint("");
    readonly StackPanel _found = new() { Spacing = 2 };
    What _what;
    string _from = "", _to = "";
    bool _exact;
    /// <summary>Waits for a key: true for the one to look for, and false for the new one.</summary>
    bool? _listening;

    /// <summary>What to do to each step, or null when nothing was found or given.</summary>
    public Func<MacroStep, MacroStep?>? Change { get; private set; }

    public ReplaceWindow(AppModel model, Macro macro) : base("Find and replace", ok: "Replace all")
    {
        (_model, _lists) = (model, [.. macro.Lists]);
        Draw();
    }

    IEnumerable<MacroStep> Steps => _lists.SelectMany(l => l.Steps);

    void Draw()
    {
        foreach (var c in new Control[] { _count, _found }) ((c.Parent as Panel)?.Children ?? []).Remove(c);
        if (_found.Parent is ScrollViewer old) old.Content = null;
        var what = Ui.Choice<What>([("Text", What.Text), ("Key", What.Key), ("Image", What.Image), ("Color", What.Color)], _what, v =>
        {
            (_what, _from, _to, _listening) = (v, "", "", null);
            Draw();
        });
        Control[] parts = _what switch
        {
            What.Text => [Ui.Field("Find", Named("Find", Box(_from, v => _from = v))), Ui.Field("Replace with", Named("Replace with", Box(_to, v => _to = v))), Exact(),
                Ui.Hint("Looks in what is typed, files, windows, questions and the names of variables and labels.")],
            What.Key => [Ui.Field("Key to change", KeyPick(true)), Ui.Field("New key", KeyPick(false))],
            What.Image => Images(),
            _ => Colors()
        };
        SetBody(new StackPanel
        {
            Spacing = 14, Width = 470,
            Children = { Ui.Field("What to change", what), Ui.Column(parts), _count, new ScrollViewer { MaxHeight = 170, Content = _found } }
        });
        Look();
    }

    static T Named<T>(string name, T c) where T : Control
    {
        Avalonia.Automation.AutomationProperties.SetName(c, name);
        return c;
    }

    TextBox Box(string now, Action<string> set)
    {
        var t = Ui.Input(now, "", v => { set(v); Look(); });
        t.Width = 440;
        return t;
    }

    CheckBox Exact()
    {
        var c = new CheckBox { Content = "Capital letters must match", IsChecked = _exact };
        c.IsCheckedChanged += (_, _) => { _exact = c.IsChecked == true; Look(); };
        return c;
    }

    Control KeyPick(bool from)
    {
        var used = StepReplace.Keys(Steps);
        if (from && used.Count == 0) return Ui.Hint("No step of this macro has a key.");
        if (from && !used.Contains(_from)) _from = used[0];
        if (!from && _to.Length == 0) _to = "KeyA";
        var keys = from ? used : [.. InputKeys.All.Select(k => k.Id)];
        var list = Named(from ? "Key to change" : "New key", Ui.Choice(keys.Select(k => (KeyLabels.InMacro(k), k)), from ? _from : _to, v => { if (from) _from = v; else _to = v; Look(); }));
        list.MinWidth = 180;
        if (from) return list;
        var capture = Ui.Button(_listening == null ? "Capture" : "Press the key now", () => { _listening = from; Draw(); }, "Then press the key");
        return Ui.Row(list, capture);
    }

    protected override void OnKey(Avalonia.Input.KeyEventArgs e, bool down)
    {
        if (_listening == null) return;
        e.Handled = true;
        if (!down || InputKeys.Find(MacroEditor.KeyId(e.PhysicalKey)) is not { } key) return;
        _to = key.Id;
        _listening = null;
        Draw();
    }

    Control[] Images()
    {
        var used = StepReplace.Images(Steps);
        if (used.Count == 0) return [Ui.Hint("No step of this macro has an image.")];
        if (!used.Contains(_from)) _from = used[0];
        var old = Ui.Wrap([.. used.Select(image =>
        {
            var b = new Button { Content = StepPicture.Of(image, null, 90, 60), Padding = new(6), MinWidth = 60, BorderThickness = new(2), BorderBrush = image == _from ? Ui.Accent : Ui.Line };
            b.Click += (_, _) => { _from = image; Draw(); };
            return Named("An image of this macro", b);
        })]);
        var capture = Ui.Button("Capture", async () => { if (await ScreenPick.Area(this, _model) is var (_, p)) Take(p); });
        var file = Ui.Button("Choose a file", async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "Choose an image", FileTypeFilter = [new("Images") { Patterns = DeckPainter.Types }] });
            if (files is not [var f, ..]) return;
            try { Take(ImageFile.Read(f.TryGetLocalPath() ?? f.Name)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { _count.Text = e.Message; }
        });
        Control now = _to.Length > 0 ? StepPicture.Of(_to, null, 120, 80)! : Ui.Hint("No image yet");
        return [Ui.Field("Image to change", old), Ui.Field("New image", Ui.Row(now, capture, file))];
    }

    internal void Take(Picture p)
    {
        if (Math.Max(p.Width, p.Height) > Picture.MostSide)
        {
            _count.Text = $"That area is too big. The image can be at most {Picture.MostSide} pixels wide and high.";
            return;
        }
        _to = p.ToText();
        Draw();
    }

    Control[] Colors()
    {
        var used = StepReplace.Colors(Steps);
        if (used.Count == 0) return [Ui.Hint("No step of this macro has a color.")];
        if (!used.Contains(_from)) _from = used[0];
        var list = Named("Color to change", Ui.Choice(used.Select(c => (c, c)), _from, v => { _from = v; Look(); }));
        var box = Named("New color", Box(_to, v => _to = v.Trim()));
        box.Width = 120;
        box.Watermark = "#RRGGBB";
        var pick = Ui.Button("Pick a color", async () =>
        {
            if (await ScreenPick.Color(this, _model) is not var (_, _, color)) return;
            _to = color.ToHex();
            Draw();
        }, "Shows the color under the mouse until you press F2");
        return [Ui.Field("Color to change", list), Ui.Field("New color", Ui.Row(box, pick))];
    }

    MacroStep? Try(MacroStep s, string to) => _from.Length == 0 ? null : _what switch
    {
        What.Text => StepReplace.Text(s, _from, to, _exact), What.Key => StepReplace.Key(s, _from, to), What.Image => StepReplace.Image(s, _from, to), _ => StepReplace.Color(s, _from, to)
    };

    /// <summary>Shows at once which steps have it.</summary>
    void Look()
    {
        _found.Children.Clear();
        int n = 0;
        foreach (var (list, steps) in _lists)
            foreach (var (i, s) in steps.Index())
            {
                if (Try(s, _to) == null) continue;
                if (++n <= 100) _found.Children.Add(new TextBlock { Text = $"{(_lists.Count > 1 ? $"{list}, line" : "Line")} {i + 1}: {MacroText.Describe(s)}", TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12, Foreground = Ui.Muted });
            }
        _count.Text = _from.Length == 0 ? "" : n == 0 ? "No step has it." : $"{n} {(n == 1 ? "step has" : "steps have")} it:";
        bool ready = _what switch { What.Text => true, What.Color => Rgb.TryParse(_to, out _), _ => _to.Length > 0 };
        OkButton.IsEnabled = n > 0 && ready && _from != _to;
    }

    protected override bool Accept()
    {
        var (what, from, to, exact) = (_what, _from, _what == What.Color ? _to.ToUpperInvariant() : _to, _exact);
        Change = s => what switch { What.Text => StepReplace.Text(s, from, to, exact), What.Key => StepReplace.Key(s, from, to), What.Image => StepReplace.Image(s, from, to), _ => StepReplace.Color(s, from, to) };
        return true;
    }
}

/// <summary>Asks how a recording is tidied, and tells at once how long it will be.</summary>
public sealed class TidyWindow : Dialog
{
    public List<MacroStep>? Tidied { get; private set; }

    public TidyWindow(List<MacroStep> steps) : base("Tidy up", ok: "Tidy up")
    {
        int most = 1000;
        var result = new TextBlock { FontWeight = FontWeight.SemiBold };
        var limit = new StackPanel();
        CheckBox texts = Box("Join key presses to texts"), moves = Box("Remove movements that lead nowhere"), waits = Box("Shorten long pauses");
        foreach (var c in new[] { texts, moves, waits }) c.IsCheckedChanged += (_, _) => Show();
        limit.Children.Add(Ui.Row(new TextBlock { Text = "to at most" }, Ui.Number(most, 0, 600_000, 100, v => { most = v; Show(); }), Ui.Hint("ms")));
        limit.Margin = new(28, 0, 0, 0);
        void Show()
        {
            limit.IsVisible = waits.IsChecked == true;
            Tidied = StepTidy.Clean(steps, texts.IsChecked == true ? KeyLabels.Written : null, waits.IsChecked == true ? most : null, moves.IsChecked == true);
            bool same = Tidied.SequenceEqual(steps);
            result.Text = same ? "There is nothing to tidy." : $"{AppModel.Count(steps.Count, "step")} → {AppModel.Count(Tidied.Count, "step")}";
            OkButton.IsEnabled = !same;
        }
        static CheckBox Box(string text) => new() { Content = text, IsChecked = true };
        var body = Ui.Column(texts, moves, waits, limit, result, Ui.Hint("Keys that are held for long, such as in games, stay as they are. Undo (Ctrl+Z) brings everything back."));
        body.Width = 400;
        SetBody(body);
        Show();
    }
}

/// <summary>Everything that is wrong with a macro, as a list. A click on a line shows the step.</summary>
public sealed class ProblemsWindow : Dialog
{
    /// <summary>The one that was clicked.</summary>
    public MacroProblem? Chosen { get; private set; }

    public ProblemsWindow(IReadOnlyList<MacroProblem> problems) : base("Check the macro", false, "Close")
    {
        var list = new StackPanel { Spacing = 4 };
        foreach (var p in problems)
        {
            var text = new TextBlock { Text = p.ToString(), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            var sign = new TextBlock { Text = p.Note ? "i" : "!", FontWeight = FontWeight.Bold, Width = 16, Foreground = p.Note ? Ui.Accent : Ui.Warning, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(sign, Dock.Left);
            var b = new Button { Content = new DockPanel { Children = { sign, text } }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            Avalonia.Automation.AutomationProperties.SetName(b, p.ToString());
            b.Click += (_, _) => { Chosen = p; Close(true); };
            list.Children.Add(b);
        }
        Control body = problems.Count == 0 ? new TextBlock { Text = "Nothing is wrong. The macro is ready to be played.", TextWrapping = TextWrapping.Wrap }
            : Ui.Column(Ui.Hint("Click a line to see the step. Lines with an i can be meant to be so."), new ScrollViewer { MaxHeight = 420, Content = list });
        body.Width = 520;
        SetBody(body);
    }
}
