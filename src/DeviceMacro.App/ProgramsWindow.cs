using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Which programs bring which profile into use. Changes are kept as they are made.</summary>
public sealed class ProgramsWindow : Dialog
{
    /// <summary>Store apps all run inside this one, so only the title tells them apart.</summary>
    const string StoreApps = "ApplicationFrameHost";

    readonly AppModel _model;
    readonly StackPanel _rows = new() { Spacing = 8 };
    readonly ContentControl _others = new();
    readonly TextBlock _note = Ui.Hint("");
    /// <summary>In the order shown, which stays the same when a program goes to another profile.</summary>
    List<ProgramRule> _rules = [];

    public ProgramsWindow(AppModel model) : base("Automatic profiles", false, "Close")
    {
        _model = model;
        var on = new CheckBox { Content = "Change the profile by the program in front", IsChecked = model.Config.SwitchProfiles };
        on.IsCheckedChanged += (_, _) =>
        {
            model.Config.SwitchProfiles = on.IsChecked == true;
            model.ProgramsChanged();
        };
        var add = Ui.Row(StepDialog.PickWindow(w => Add(w.Program, w.Program == StoreApps ? w.Title : "")), Ui.Button("Choose a file", () => _ = AddFile()), Ui.Button("Write the name", () => Add("", "")));
        var hint = Ui.Hint("A profile that you change by hand stays until you go to another program. DeviceMacro's own window changes nothing.");
        var body = Ui.Column(on, new ScrollViewer { Content = _rows, MaxHeight = 380 }, _note, Ui.Field("Add a program", add), Ui.Field("In all other programs", _others), hint);
        (body.Width, body.Spacing) = (760, 14);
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
        if (_rules.Count > 0) _rows.Children.Add(Line(Ui.Hint("Program"), Ui.Hint("Title contains (optional)"), Ui.Hint("Profile"), new Control()));
        foreach (var rule in _rules) _rows.Children.Add(Row(rule));
        if (_rules.Count == 0) _rows.Children.Add(Ui.Hint("No programs yet, so the profile only changes when you change it. Add a program or game below, and choose its profile."));
        _others.Content = Ui.Choice<Profile?>([("Keep the profile that is open", null), .. Profiles.Select(p => (p.Name, (Profile?)p))], Profiles.Find(p => p.OtherPrograms), chosen =>
        {
            foreach (var p in Profiles) p.OtherPrograms = p == chosen;
            _model.ProgramsChanged();
        });
        Check();
    }

    static Grid Line(params Control[] cells)
    {
        var g = new Grid { ColumnDefinitions = new("210,230,210,*"), ColumnSpacing = 8 };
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
        return Line(Ui.Input(rule.Program, "Such as chrome", v => { rule.Program = v; Changed(); }), Ui.Input(rule.Title, "", v => { rule.Title = v; Changed(); }), profile, remove);
    }

    void Check()
    {
        var twice = _rules.FirstOrDefault(r => !r.IsEmpty && _rules.Any(o => o != r && o.SameAs(r)));
        _note.Text = twice == null ? "" : $"{ProgramRule.NameOf(twice.Program)} is on the list twice, so only one of the lines is used. Remove one, or tell them apart by the title.";
        _note.IsVisible = twice != null;
    }

    void Add(string program, string title)
    {
        var rule = new ProgramRule { Program = program, Title = title };
        _model.Profile.Programs.Add(rule);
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
