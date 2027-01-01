using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Which programs bring which profile into use. Changes are kept as they are made.</summary>
public sealed class ProgramsWindow : Dialog
{
    /// <summary>Store apps all run inside this one, so only the title tells them apart.</summary>
    internal const string StoreApps = "ApplicationFrameHost";

    readonly AppModel _model;
    readonly StackPanel _rows = new() { Spacing = 8 };
    readonly ContentControl _others = new();
    readonly TextBlock _note = Ui.Hint("");
    /// <summary>In the order shown, which stays the same when a program goes to another profile.</summary>
    List<ProgramRule> _rules = [];

    /// <summary>What a new line starts with.</summary>
    readonly Profile _first;

    public ProgramsWindow(AppModel model, Profile first) : base("Automatic profiles", false, "Close")
    {
        (_model, _first) = (model, first);
        var on = new CheckBox { Content = "Change the profile by the program in front", IsChecked = model.Config.SwitchProfiles };
        on.IsCheckedChanged += (_, _) =>
        {
            model.Config.SwitchProfiles = on.IsChecked == true;
            model.ProgramsChanged();
        };
        var add = Ui.Row(StepDialog.PickWindow(w => Add(w.Program, w.Program == StoreApps ? w.Title : "")), Ui.Button("Choose a file", () => _ = AddFile()), Ui.Button("Write the name", () => Add("", "")));
        var hint = Ui.Hint("A profile that you change by hand stays until you go to another program. DeviceMacro's own window changes nothing.");
        var body = Ui.Column(on, new ScrollViewer { Content = _rows, MaxHeight = 380 }, _note, Ui.Field("Add a program", add), Ui.Field("In all other programs", _others), hint);
        (body.Width, body.Spacing) = (900, 14);
        SetBody(body);
        Load();
        // The profiles can change from a window of their own.
        model.Reloaded += Load;
        Closed += (_, _) => model.Reloaded -= Load;
    }

    List<Profile> Profiles => _model.Config.Profiles;
    Profile? ProfileOf(ProgramRule rule) => Profiles.Find(p => p.Programs.Contains(rule));

    void Load()
    {
        var all = Profiles.SelectMany(p => p.Programs).ToList();
        _rules = [.. _rules.Where(all.Contains), .. all.Except(_rules).OrderBy(r => ProgramRule.NameOf(r.Program), StringComparer.OrdinalIgnoreCase)];
        Fill();
    }

    void Fill()
    {
        _rows.Children.Clear();
        if (_rules.Count > 0) _rows.Children.Add(Line(Ui.Hint("Program"), Ui.Hint("Title contains (optional)"), Ui.Hint("Profile"), Ui.Hint("Changes it on"), new Control()));
        foreach (var rule in _rules) _rows.Children.Add(Row(rule));
        if (_rules.Count == 0) _rows.Children.Add(Ui.Hint("No programs yet, so the profile only changes when you change it. Add a program or game below, and choose its profile."));
        var others = Ui.Choice<Profile?>([("Keep the profile that is open", null), .. Profiles.Select(p => (p.Name, (Profile?)p))], Profiles.Find(p => p.OtherPrograms), chosen =>
        {
            foreach (var p in Profiles) p.OtherPrograms = p == chosen;
            _model.ProgramsChanged();
            Fill();
        });
        var where = PartsButton(() => _model.Config.OtherProgramsParts, v => _model.Config.OtherProgramsParts = v);
        (where.Width, where.IsVisible) = (240, Profiles.Exists(p => p.OtherPrograms));
        _others.Content = Ui.Row(others, where);
        Check();
    }

    static Grid Line(params Control[] cells)
    {
        var g = new Grid { ColumnDefinitions = new("190,190,180,240,*"), ColumnSpacing = 8 };
        for (int i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            g.Children.Add(cells[i]);
        }
        return g;
    }

    Grid Row(ProgramRule rule)
    {
        void Changed()
        {
            _model.ProgramsChanged();
            Check();
        }
        var profile = Ui.Choice(Profiles.Select(p => (p.Name, p)), ProfileOf(rule)!, p =>
        {
            ProfileOf(rule)?.Programs.Remove(rule);
            p.Programs.Add(rule);
            Changed();
        });
        profile.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        var remove = Ui.Button("✕", () =>
        {
            ProfileOf(rule)?.Programs.Remove(rule);
            _rules.Remove(rule);
            _model.ProgramsChanged();
            Fill();
        }, "Remove from the list");
        Avalonia.Automation.AutomationProperties.SetName(remove, $"Remove {rule.Program}");
        return Line(Ui.Input(rule.Program, "Such as chrome", v => { rule.Program = v; Changed(); }), Ui.Input(rule.Title, "", v => { rule.Title = v; Changed(); }), profile, PartsButton(() => rule.Parts, v => rule.Parts = v), remove);
    }

    /// <summary>Says what a line changes, and opens the list to choose from.</summary>
    Button PartsButton(Func<List<string>?> parts, Action<List<string>?> set)
    {
        var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        var button = new Button { Content = text, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        void Name()
        {
            text.Text = parts() is not { } some ? "Everything" : some.Count == 0 ? "Choose devices" : string.Join(", ", _model.ProfileParts.Where(p => some.Contains(p.Part)).Select(p => p.Name));
            ToolTip.SetTip(button, text.Text);
        }
        Name();
        button.Click += (_, _) =>
        {
            var list = Ui.Column();
            list.Spacing = 2;
            var all = new CheckBox { Content = "Everything", IsChecked = parts() == null };
            var each = _model.ProfileParts.Select(p => (p.Part, Box: new CheckBox { Content = new TextBlock { Text = p.Name }, IsChecked = parts()?.Contains(p.Part) == true, IsEnabled = parts() != null })).ToList();
            void Changed()
            {
                bool some = all.IsChecked != true;
                set(some ? [.. each.Where(e => e.Box.IsChecked == true).Select(e => e.Part)] : null);
                foreach (var (_, box) in each) box.IsEnabled = some;
                Name();
                _model.ProgramsChanged();
                Check();
            }
            list.Children.Add(all);
            foreach (var (_, box) in each) list.Children.Add(box);
            foreach (var box in each.Select(e => e.Box).Prepend(all)) box.IsCheckedChanged += (_, _) => Changed();
            new Flyout { Content = new ScrollViewer { Content = list, MaxHeight = 360 } }.ShowAt(button);
        };
        return button;
    }

    void Check()
    {
        var twice = _rules.FirstOrDefault(r => !r.IsEmpty && _rules.Any(o => o != r && o.Clashes(r)));
        var idle = _rules.FirstOrDefault(r => !r.IsEmpty && r.Parts is { Count: 0 });
        _note.Text = twice == null ? idle == null ? "" : $"The line of {ProgramRule.NameOf(idle.Program)} changes nothing yet. Choose its devices." : $"{ProgramRule.NameOf(twice.Program)} is on the list twice, so only one of the lines is used. Remove one, tell them apart by the title, or choose other devices for one.";
        _note.IsVisible = twice != null || idle != null;
    }

    void Add(string program, string title)
    {
        var rule = new ProgramRule { Program = program, Title = title };
        (Profiles.Contains(_first) ? _first : _model.Profile).Programs.Add(rule);
        _rules.Add(rule);
        _model.ProgramsChanged();
        Fill();
    }

    async Task AddFile()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "Choose a program", FileTypeFilter = [new("Programs") { Patterns = ["*.exe"] }] });
        if (files is [var f, ..] && f.TryGetLocalPath() is { } path) Add(ProgramRule.NameOf(path), "");
    }
}
