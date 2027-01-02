using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>A column of cards as all tabs of the home page's settings have them.</summary>
static class SettingCards
{
    public const double Wide = 760;
    public static StackPanel Of(params Control[] cards)
    {
        var all = Ui.Column(cards);
        (all.Spacing, all.Width, all.HorizontalAlignment, all.VerticalAlignment) = (14, Wide, HorizontalAlignment.Left, VerticalAlignment.Top);
        return all;
    }

    public static CheckBox Check(string text, bool on, Action<bool> changed)
    {
        var box = new CheckBox { Content = text, IsChecked = on };
        box.IsCheckedChanged += (_, _) => changed(box.IsChecked == true);
        return box;
    }

    public static ComboBox Choice<T>(string name, IEnumerable<(string, T)> options, T now, Action<T> changed)
    {
        var box = Ui.Choice(options, now, changed);
        AutomationProperties.SetName(box, name);
        return box;
    }
}

/// <summary>What is about the whole app: when newer versions are looked for, the statistics and the start guide.</summary>
sealed class GeneralSettings : ContentControl
{
    public GeneralSettings(AppModel model, Action guide)
    {
        var when = SettingCards.Choice("Look for updates", [("Always when the window opens", UpdateCheck.Always), ("Once a week", UpdateCheck.Weekly), ("Only with the button", UpdateCheck.Button)], model.Config.UpdateCheck, c =>
        {
            model.Config.UpdateCheck = c;
            model.Touch();
        });
        var check = Ui.Button("Check for updates", () => _ = model.CheckForUpdate());
        var state = Ui.Hint("");
        void Show() => (check.IsEnabled, state.Text) = (model.Updater != null && !model.UpdateBusy, model.UpdateText);
        model.UpdateStateChanged += Show;
        Show();
        var updates = Ui.Card(Ui.Column(Ui.Heading("Updates"), Ui.Field("Look for updates", when), Ui.Row(check, state),
            Ui.Hint("Looking for updates asks GitHub for the number of the newest version. Nothing is downloaded or installed before you press Update now.")));

        var sum = Ui.Hint("");
        void ShowSum() => sum.Text = StatisticsText.Sum(model.Config.Statistics);
        var clear = new Button { Content = "Start from zero" };
        clear.Click += (_, _) => Ui.Confirm(clear, "Forget how many times macros have been played and the time that they saved?", "Start from zero", () => model.ChangeStatistics(s => s.Clear()));
        var statistics = Ui.Card(Ui.Column(Ui.Heading("Statistics"),
            SettingCards.Check("Count how many times macros are played and the time that they save", !model.Config.Statistics.Off, on => model.ChangeStatistics(s => s.Off = !on)),
            sum, Ui.Row(clear), Ui.Hint("The home page shows them. They stay on this computer. " + StatisticsText.About)));
        model.StatisticsChanged += ShowSum;
        ShowSum();

        var start = Ui.Card(Ui.Column(Ui.Heading("Start guide"), Ui.Hint("Shows the devices that were found, makes a first macro with you, and sets the shortcut that stops all macros."), Ui.Row(Ui.Button("Show the start guide", guide))));
        Content = SettingCards.Of(updates, statistics, start);
    }
}

static class StatisticsText
{
    public const string About = "The saved time is an estimate: how long the same clicks, keys and typing would take by hand, less the time that the macros took.";

    /// <summary>Like "3 h 12 min".</summary>
    public static string Time(double ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Clamp(ms, 0, 1e15));
        return t.TotalMinutes < 1 ? $"{(int)t.TotalSeconds} s" : t.TotalHours < 1 ? $"{(int)t.TotalMinutes} min" : t.TotalHours < 100 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{(long)t.TotalHours} h";
    }

    public static string Times(long n) => n == 1 ? "1 time" : $"{n} times";

    public static string Sum(PlayStatistics s) => s.Times == 0 ? "No macro has been counted yet."
        : $"Played {Times(s.Times)}, about {Time(s.SavedMs)} saved{(s.Since is { } since ? $" since {since.ToLocalTime():d MMMM yyyy}" : "")}.";
}

/// <summary>Backups that are made without asking: how often, for how long, and where.</summary>
sealed class BackupPlanCard : ContentControl
{
    public BackupPlanCard(AppModel model)
    {
        var plan = model.Config.AutoBackup;
        static IEnumerable<(string, int)> With(IEnumerable<(string Name, int Days)> usual, int now) => usual.Any(u => u.Days == now) ? usual : usual.Append(($"{now} days", now)).OrderBy(u => u.Item2);
        var state = Ui.Hint("");
        void Show()
        {
            state.Text = plan.Last is { } last ? $"The last one was made on {last.ToLocalTime():d MMMM yyyy 'at' HH:mm}." : "None has been made yet.";
        }
        void Change(Action change)
        {
            change();
            model.SaveSoon();
            Show();
        }
        var every = SettingCards.Choice("How often", With([("Never", 0), ("Every day", 1), ("Once a week", 7), ("Every two weeks", 14), ("Once a month", 30)], plan.EveryDays), plan.EveryDays, d => Change(() => plan.EveryDays = d));
        var keep = SettingCards.Choice("How long they are kept", With([("A week", 7), ("A month", 30), ("Three months", 90), ("Half a year", 180), ("A year", 365), ("Always", 0)], plan.KeepDays), plan.KeepDays, d => Change(() => plan.KeepDays = d));
        var update = SettingCards.Check("Also right before an update", plan.BeforeUpdate, on => Change(() => plan.BeforeUpdate = on));
        var folder = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        var usual = Ui.Button("Use the app's own folder", () => Change(() => (plan.Folder, plan.Last) = (null, null)));
        void ShowFolder() => (folder.Text, usual.IsVisible) = (model.BackupFolder, plan.Folder != null);
        usual.Click += (_, _) => ShowFolder();
        var choose = Ui.Button("Choose a folder", async () =>
        {
            if (TopLevel.GetTopLevel(this) is not { } top) return;
            if (await top.StorageProvider.OpenFolderPickerAsync(new() { Title = "Choose a folder for the automatic backups" }) is not [var f, ..] || f.TryGetLocalPath() is not { } path) return;
            // The new folder has no backup yet, so one is made there soon.
            Change(() => (plan.Folder, plan.Last) = (path, null));
            ShowFolder();
        });
        var open = Ui.Button("Open the folder", () =>
        {
            try { Directory.CreateDirectory(model.BackupFolder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            model.OpenInWindows(model.BackupFolder);
        });
        Button now = null!;
        now = Ui.Button("Make one now", async () =>
        {
            now.IsEnabled = false;
            if (await model.BackupByItself(model.BackupFolder) is { } problem) model.Say($"The backup could not be made: {problem}");
            now.IsEnabled = true;
        });
        model.BackupMade += Show;
        ShowFolder();
        Show();
        Content = Ui.Card(Ui.Column(Ui.Heading("Automatic backups"), Ui.Row(Ui.Field("How often", every), Ui.Field("How long they are kept", keep)), update,
            Ui.Hint($"The {BackupPlan.Always} newest are always kept. Only backups that DeviceMacro made by itself are removed."),
            Ui.Field("Folder", folder), Ui.Row(choose, usual, open, now), state,
            Ui.Hint("A folder on another drive, or one that goes to a cloud service, is safe also when this computer breaks. The files have the texts that your macros type, passwords too.")));
    }
}

/// <summary>Shows the whole report, so that the person can take out what they want before it is saved.</summary>
sealed class ReportWindow : Dialog
{
    static readonly FilePickerFileType Text = new("Text") { Patterns = ["*.txt"] };
    readonly TextBox _text;
    readonly AppModel _model;
    bool _saved;

    public ReportWindow(AppModel model, string report) : base("Fault report", ok: "Save")
    {
        _model = model;
        OkButton.IsDefault = false;
        _text = new TextBox { Text = report, AcceptsReturn = true, Width = 820, Height = 440, FontFamily = new("Consolas,DejaVu Sans Mono,monospace"), FontSize = 12, TextWrapping = TextWrapping.NoWrap };
        AutomationProperties.SetName(_text, "The report");
        var hint = Ui.Hint("This is all that the file will have. Nothing is sent anywhere: you save the file and give it to whom you want. The name of your Windows account and of this computer were taken out. The log can still have names of macros, files and windows, so look it through, and remove here what you don't want to give.");
        hint.MaxWidth = 820;
        SetBody(Ui.Column(hint, _text));
    }

    protected override bool Accept()
    {
        if (_saved) return true;
        _ = Save();
        return false;
    }

    async Task Save()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new() { Title = "Save the fault report", SuggestedFileName = $"DeviceMacro-report-{DateTime.Now:yyyy-MM-dd}", DefaultExtension = "txt", FileTypeChoices = [Text] });
        if (file?.TryGetLocalPath() is not { } path) return;
        try { await File.WriteAllTextAsync(path, _text.Text ?? ""); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _model.Say($"The report could not be saved: {e.Message}");
            return;
        }
        _saved = true;
        _model.Say($"The fault report was saved to {path}");
        Close(true);
    }
}
