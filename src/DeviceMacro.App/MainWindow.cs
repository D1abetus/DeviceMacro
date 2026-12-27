using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeviceMacro.Core;

namespace DeviceMacro.App;

public sealed class MainWindow : Window
{
    readonly AppModel _model;
    readonly KeyboardView _view = new();
    readonly LightsPanel _lights;
    readonly MacroPanel _macros;
    readonly TabControl _tabs;
    readonly ComboBox _profiles = new() { MinWidth = 180 };
    readonly Button _delete;
    readonly Ellipse _dot = new() { Width = 10, Height = 10 };
    readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 330, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock _notice = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _noticeBar;
    bool _loading;

    Update? _update;

    public event Action? RestartRequested;

    public TabControl Tabs => _tabs;
    public MacroPanel Macros => _macros;
    public KeyboardView View => _view;

    public MainWindow(AppModel model)
    {
        _model = model;
        Title = "DeviceMacro";
        Width = 1180;
        Height = 880;
        MinWidth = 980;
        MinHeight = 640;

        _view.Lighting = () => _model.Profile.Lighting;
        _view.DescribeGKey = slot => MacroPanel.Describe(_model.Profile.GKeys[slot]);
        _lights = new LightsPanel(model, _view);
        _macros = new MacroPanel(model);
        _tabs = new TabControl { Padding = new Thickness(0, 10, 0, 0) };
        _tabs.Items.Add(new TabItem { Header = "Lights", FontSize = 18, Content = new ScrollViewer { Content = _lights, FontSize = 14 } });
        _tabs.Items.Add(new TabItem { Header = "Macro", FontSize = 18, Content = new ScrollViewer { Content = _macros, FontSize = 14 } });
        _tabs.SelectionChanged += (_, e) => { if (e.Source == _tabs) ShowTab(); };

        _delete = Ui.Button("Delete", _model.DeleteProfile);
        var rename = new Button { Content = "Rename" };
        rename.Click += (_, _) => Rename(rename);
        _profiles.SelectionChanged += (_, _) => { if (!_loading) _model.Select(_profiles.SelectedIndex); };

        var iso = new CheckBox { Content = "Nordic layout", IsChecked = model.Config.IsNordic };
        var startup = new CheckBox { Content = "Start with Windows", IsChecked = Startup.Enabled };
        startup.IsCheckedChanged += (_, _) =>
        {
            try { Startup.Enabled = startup.IsChecked == true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { _model.Say($"Could not change startup: {e.Message}"); }
        };
        iso.IsCheckedChanged += (_, _) =>
        {
            _model.Config.IsoLayout = iso.IsChecked == true;
            _model.Touch();
            ApplyLayout();
        };

        var header = new DockPanel { LastChildFill = false };
        var left = Ui.Row(new TextBlock { Text = "Profile" }, _profiles, Ui.Button("New", () => _model.AddProfile(false)),
            Ui.Button("Copy", () => _model.AddProfile(true)), rename, _delete);
        var right = Ui.Row(iso, startup);
        right.Spacing = 16;
        DockPanel.SetDock(right, Dock.Right);
        header.Children.Add(right);
        header.Children.Add(left);

        _noticeBar = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#4A3A12")), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 6), IsVisible = false,
            Child = new DockPanel()
        };
        var install = Ui.Button("Update now", () => _ = UpdateNow());
        install.IsVisible = false;
        install.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(install, Dock.Right);
        var close = Ui.Button("Dismiss", () => _noticeBar.IsVisible = false);
        DockPanel.SetDock(close, Dock.Right);
        ((DockPanel)_noticeBar.Child).Children.AddRange([close, install, _notice]);

        var check = Ui.Button("Check for updates", () => _ = _model.CheckForUpdate());
        var checkText = Ui.Hint("");
        void ShowUpdateState()
        {
            check.IsEnabled = _model.Updater != null && !_model.UpdateBusy;
            checkText.Text = _model.UpdateText;
        }
        ShowUpdateState();
        _model.UpdateStateChanged += ShowUpdateState;
        var about = Ui.Row(checkText, Ui.Hint($"Version {Updater.CurrentVersion}"), check);
        about.Spacing = 16;
        DockPanel.SetDock(about, Dock.Right);
        var status = new DockPanel { LastChildFill = false, Children =
        {
            about,
            Ui.Row(_dot, _status, Ui.Button("Reconnect", _model.Session.Reconnect, "Sets the keyboard up again"),
                Ui.Button("Stop all macros", _model.StopMacros, "Stops running macros and lets go of their keys"))
        } };
        var root = new Grid { RowDefinitions = new("Auto,Auto,Auto,Auto,*"), RowSpacing = 10, Margin = new Thickness(16) };
        Control[] rows = [header, status, _noticeBar, _view, _tabs];
        for (int i = 0; i < rows.Length; i++)
        {
            Grid.SetRow(rows[i], i);
            root.Children.Add(rows[i]);
        }
        Content = root;

        _view.SelectionChanged += () =>
        {
            if (!_view.GKeysOnly) _lights.ShowSelection();
            else if (_view.Selected.FirstOrDefault() is { } id) _macros.Pick(id[1] - '1');
        };
        _macros.SlotChanged += MarkSlot;
        _model.Changed += _view.InvalidateVisual;
        _model.Reloaded += Reload;
        _model.NoticeChanged += text => { install.IsVisible = false; ShowNotice(text); };
        _model.UpdateFound += update =>
        {
            _update = update;
            install.IsVisible = true;
            ShowNotice($"Version {update.Version} is available. Updating restarts DeviceMacro.");
        };
        _model.Session.StatusChanged += s => Dispatcher.UIThread.Post(() => ShowStatus(s));
        _model.Session.GKeyPressed += slot => Dispatcher.UIThread.Post(() =>
        {
            // Pressing a real G-key while editing jumps to it.
            if (IsActive && _view.GKeysOnly) _macros.Pick(slot);
        });

        AddHandler(KeyDownEvent, (_, e) => { _macros.OnKey(e, true); SelectAllKeys(e); }, RoutingStrategies.Tunnel, true);
        AddHandler(KeyUpEvent, (_, e) => _macros.OnKey(e, false), RoutingStrategies.Tunnel, true);
        Deactivated += (_, _) => { _macros.StopCapture(); _macros.Load(); };

        ShowStatus(_model.Session.Status);
        ApplyLayout();
        Reload();
        if (_model.Notice is { } n) ShowNotice(n);
    }

    void ApplyLayout()
    {
        KeyLabels.IsNordic = _model.Config.IsNordic;
        _view.SetLayout(_model.Config.IsNordic);
        _macros.Load();
    }

    /// <summary>Ctrl+A selects every light, unless the person is in a text box.</summary>
    void SelectAllKeys(KeyEventArgs e)
    {
        if (e.Handled || _view.GKeysOnly || e.Key != Key.A || e.KeyModifiers != KeyModifiers.Control || FocusManager?.GetFocusedElement() is TextBox) return;
        _view.SelectWhere(_ => true);
        e.Handled = true;
    }

    void ShowTab()
    {
        _macros.StopCapture();
        _view.GKeysOnly = _tabs.SelectedIndex == 1;
        if (_view.GKeysOnly) MarkSlot(_macros.Slot);
        else _view.Select([]);
    }

    void MarkSlot(int slot)
    {
        if (_view.GKeysOnly && !_view.Selected.Contains($"G{slot + 1}")) _view.Select([$"G{slot + 1}"]);
    }

    void ShowStatus(SessionStatus s)
    {
        _dot.Fill = new SolidColorBrush(Color.Parse(s.Connected ? "#3CCB7F" : "#E0A030"));
        ToolTip.SetTip(_status, s.Text);
        _status.Text = s.Connected ? $"Connected: {s.Text}" : s.Text;
    }

    void ShowNotice(string text)
    {
        _notice.Text = text;
        _noticeBar.IsVisible = true;
    }

    async Task UpdateNow()
    {
        if (_update == null || !await _model.Install(_update)) return;
        try { RestartRequested?.Invoke(); }
        catch (System.ComponentModel.Win32Exception e) { _model.Say($"The update is in place, but could not start: {e.Message}. Quit and open DeviceMacro again."); }
    }

    void Reload()
    {
        _loading = true;
        _profiles.ItemsSource = _model.Config.Profiles.Select(p => p.Name).ToArray();
        _profiles.SelectedIndex = _model.Config.Active;
        _delete.IsEnabled = _model.Config.Profiles.Count > 1;
        _loading = false;
        _macros.StopCapture();
        _lights.Load();
        _macros.Load();
        _view.InvalidateVisual();
    }

    void Rename(Button from)
    {
        var box = new TextBox { Text = _model.Profile.Name, Width = 200 };
        var fly = new Flyout();
        void Save()
        {
            string name = (box.Text ?? "").Trim();
            if (name.Length > 0) { _model.Profile.Name = name; _model.Touch(); Reload(); }
            fly.Hide();
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
        fly.Content = Ui.Row(box, Ui.Button("Save", Save));
        fly.ShowAt(from);
        box.SelectAll();
        box.Focus();
    }
}
