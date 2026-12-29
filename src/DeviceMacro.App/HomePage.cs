using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace DeviceMacro.App;

/// <summary>The first page: the logo, the version with its update check, and the settings of all parts.</summary>
public sealed class HomePage : Page
{
    readonly AppModel _model;
    readonly Panel _front = new();
    readonly ContentControl _settings = new() { IsVisible = false }, _sounds = new();
    (List<string>? Inputs, List<string>? Outputs) _found;

    public HomePage(AppModel model)
    {
        _model = model;
        var check = Ui.Button("Check for updates", () => _ = model.CheckForUpdate());
        var text = Ui.Hint("");
        void Show()
        {
            check.IsEnabled = model.Updater != null && !model.UpdateBusy;
            text.Text = model.UpdateText;
        }
        Show();
        model.UpdateStateChanged += Show;
        var corner = Ui.Row(text, Ui.Hint($"Version {Updater.CurrentVersion}"), check, Ui.Button("Settings", OpenSettings, "The sound settings and shortcuts of every part, and the connections to OBS and Discord"));
        (corner.Spacing, corner.HorizontalAlignment, corner.VerticalAlignment) = (16, HorizontalAlignment.Right, VerticalAlignment.Top);
        var middle = new StackPanel
        {
            Spacing = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new AppLogo(300) { HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = "DeviceMacro", FontSize = 34, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center }
            }
        };
        Avalonia.Automation.AutomationProperties.SetAutomationId(middle, "HomeLogo");
        _front.Children.AddRange([middle, corner]);
        Content = new Panel { Children = { _front, _settings } };
        model.SoundsChanged += from => { if (from != this) Reload(); };
        // The middle of the whole window, not of the space that the left edge and a notice leave.
        var move = new TranslateTransform();
        middle.RenderTransform = move;
        LayoutUpdated += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not { } window || this.TranslatePoint(new Point(Bounds.Width / 2, Bounds.Height / 2), window) is not { } now) return;
            (move.X, move.Y) = (window.Bounds.Width / 2 - now.X, window.Bounds.Height / 2 - now.Y);
        };
    }

    // --- settings ----------------------------------------------------------------------

    void OpenSettings()
    {
        (_front.IsVisible, _settings.IsVisible) = (false, true);
        ShowSettings();
        _ = FindDevices();
    }

    async Task FindDevices()
    {
        try
        {
            _found = await AudioSettings.Find();
            Reload();
        }
        catch (Exception e)
        {
            Log.Write($"Sound devices not read: {e}");
            _model.Say($"The sound devices could not be read: {e.Message}");
        }
    }

    /// <summary>The frame stays, so that the same tab is open after a change.</summary>
    Control SettingsFrame()
    {
        TabItem Tab(string name, Control body) => new() { Header = name, FontSize = 18, Content = new ScrollViewer { Content = body, FontSize = 14 } };
        var back = Ui.Row(Ui.Button("← Back", () => (_front.IsVisible, _settings.IsVisible) = (true, false)), Ui.Heading("Settings"));
        var tabs = new TabControl { Padding = new Thickness(0, 12, 0, 0), Items = { Tab("Sounds", _sounds) } };
        var shortcuts = Ui.Column(Ui.Heading("Start and stop listening"));
        if (_model.Voice != null) shortcuts.Children.Add(Ui.Field("VoiceMacro", new ListenShortcut(_model, true)));
        if (_model.Sound != null) shortcuts.Children.Add(Ui.Field("SoundMacro", new ListenShortcut(_model, false)));
        if (shortcuts.Children.Count > 1)
        {
            var card = Ui.Card(shortcuts);
            (card.Width, card.HorizontalAlignment, card.VerticalAlignment) = (760, HorizontalAlignment.Left, VerticalAlignment.Top);
            tabs.Items.Add(Tab("Shortcuts", card));
        }
        tabs.Items.Add(Tab("Connections", new ConnectionPanel(_model)));
        DockPanel.SetDock(back, Dock.Top);
        return new DockPanel { Children = { back, tabs } };
    }

    void ShowSettings()
    {
        _settings.Content ??= SettingsFrame();
        var (inputs, outputs) = _found;
        var cards = Ui.Column(Ui.Card(Ui.Column([Ui.Heading("Macros and Launchpad"), .. AudioSettings.Playing(_model, inputs, outputs, this)])));
        if (_model.Clips != null)
            cards.Children.Add(Ui.Card(Ui.Column([Ui.Heading("Recording clips"), .. AudioSettings.Clips(_model, inputs ?? [], outputs ?? [], this, ShowSettings)])));
        if (_model.Voice != null)
            cards.Children.Add(Ui.Card(Ui.Column(Ui.Heading("VoiceMacro"), AudioSettings.Form(("Microphone", AudioSettings.Microphone(_model, inputs ?? [], this), null)))));
        if (_model.Sound != null)
        {
            var (lines, hint) = AudioSettings.Source(_model, inputs ?? [], outputs ?? [], this, ShowSettings, null);
            cards.Children.Add(Ui.Card(Ui.Column(Ui.Heading($"SoundMacro in the profile \"{_model.Profile.Name}\""), AudioSettings.Form(lines), Ui.Hint(hint))));
        }
        cards.Children.Add(Ui.Row(Ui.Button("Refresh", () => _ = FindDevices(), "Reads the sound devices again")));
        (cards.Spacing, cards.Width, cards.HorizontalAlignment) = (14, 760, HorizontalAlignment.Left);
        _sounds.Content = cards;
    }

    public override void Reload()
    {
        if (_settings.IsVisible) ShowSettings();
    }

    public override void Refresh() => Reload();
    public override void OnKey(KeyEventArgs e, bool down) { }
    public override void StopCapture() { }
}
