using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Asks what starts a macro by itself. Nothing changes before OK.</summary>
public sealed class MacroEventsWindow : Dialog
{
    readonly AppModel _model;
    readonly Macro _macro;
    readonly List<MacroEvent> _events;
    readonly StackPanel _rows = new() { Spacing = 8 };
    readonly TextBlock _note = Ui.Hint("");
    /// <summary>What is in the USB ports now.</summary>
    IReadOnlyList<(string Model, string Name)> _plugged = [];

    public MacroEventsWindow(AppModel model, Macro macro) : base($"Start \"{macro.Name}\" by itself")
    {
        (_model, _macro) = (model, macro);
        _events = [.. macro.Events?.Select(e => e.Copy()) ?? []];
        var add = Ui.Row(
            Ui.Button("Program", () => Add(MacroEventKind.ProgramOpens), "When a program opens or closes"),
            Ui.Button("Device", () => Add(MacroEventKind.DeviceConnects), "When a device is connected or disconnected"),
            Ui.Button("File or folder", () => Add(MacroEventKind.FileChanges), "When a file or folder changes, appears or is gone"),
            Ui.Button("Lock", () => Add(MacroEventKind.Unlock), "When the computer is unlocked or locked"));
        _note.Foreground = Ui.Warning;
        var body = Ui.Column(new ScrollViewer { Content = _rows, MaxHeight = 380 }, _note, Ui.Field("Add an event", add),
            Ui.Hint("Any of the events plays the macro once. They work while DeviceMacro is running, also from the tray. What is so already when DeviceMacro starts, such as a program that is open, does not play it."),
            Ui.Hint("What happens while the macro plays, and for 2 seconds after it, does not start it again. Be careful with two macros that start each other: they go on until you turn off an event."));
        (body.Width, body.Spacing) = (820, 14);
        SetBody(body);
        Fill();
        _ = FindDevices();
        // Nothing starts in the middle of choosing.
        var aside = model.Recorder.StepAside();
        Closed += (_, _) => aside.Dispose();
    }

    async Task FindDevices()
    {
        try { _plugged = await Task.Run(() => _model.Events?.PluggedNames() ?? []); }
        catch (Exception e) { Log.Once($"USB devices not read: {e.Message}"); }
        Fill();
    }

    void Add(MacroEventKind kind)
    {
        _events.Add(new() { Kind = kind });
        Fill();
    }

    void Fill()
    {
        _rows.Children.Clear();
        foreach (var e in _events) _rows.Children.Add(Row(e));
        if (_events.Count == 0) _rows.Children.Add(Ui.Hint("Nothing starts this macro by itself yet. Add an event below."));
        Check();
    }

    Grid Row(MacroEvent e)
    {
        var on = new CheckBox { IsChecked = e.On, MinWidth = 0 };
        ToolTip.SetTip(on, "In use");
        AutomationProperties.SetName(on, $"Event {_events.IndexOf(e) + 1} in use");
        on.IsCheckedChanged += (_, _) => { e.On = on.IsChecked == true; Check(); };
        (string, MacroEventKind)[] kinds = e.IsProgram ? [("Program opens", MacroEventKind.ProgramOpens), ("Program closes", MacroEventKind.ProgramCloses)]
            : e.IsDevice ? [("Device connects", MacroEventKind.DeviceConnects), ("Device disconnects", MacroEventKind.DeviceLeaves)]
            : e.IsFile ? [("File changes", MacroEventKind.FileChanges), ("File appears", MacroEventKind.FileAppears), ("File is gone", MacroEventKind.FileGone)]
            : [("Computer is unlocked", MacroEventKind.Unlock), ("Computer is locked", MacroEventKind.Lock)];
        var kind = Ui.Choice(kinds, e.Kind, k => { e.Kind = k; Check(); });
        kind.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(kind, $"Event {_events.IndexOf(e) + 1}");
        var remove = Ui.Button("✕", () => { _events.Remove(e); Fill(); }, "Remove from the list");
        var g = new Grid { ColumnDefinitions = new("Auto,210,*,Auto"), ColumnSpacing = 8 };
        Control[] cells = [on, kind, e.IsProgram ? Program(e) : e.IsDevice ? Device(e) : e.IsFile ? File(e) : new Panel(), remove];
        for (int i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            g.Children.Add(cells[i]);
        }
        return g;
    }

    /// <summary>A control that takes the room that the buttons after it leave.</summary>
    static DockPanel Wide(Control main, params Button[] buttons)
    {
        var d = new DockPanel();
        foreach (var b in buttons.Reverse())
        {
            b.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(b, Dock.Right);
            d.Children.Add(b);
        }
        main.HorizontalAlignment = HorizontalAlignment.Stretch;
        d.Children.Add(main);
        return d;
    }

    Control Program(MacroEvent e)
    {
        var name = Ui.Input(e.Target, "Such as chrome", v => { e.Target = v; Check(); });
        return Wide(name, StepDialog.PickWindow(w => name.Text = w.Program));
    }

    Control Device(MacroEvent e)
    {
        var all = _model.KnownDevices.Select(d => (d.Name, Target: MacroEvent.OwnDevice + d.Device))
            .Concat(_plugged.Select(p => (Name: $"USB: {p.Name}", Target: MacroEvent.UsbDevice + p.Model))).ToList();
        // One that is away now keeps its place.
        if (e.Target.Length > 0 && !all.Exists(d => d.Target == e.Target)) all.Add((e.Name ?? e.Target, e.Target));
        var box = Ui.Choice(all, e.Target, v =>
        {
            (e.Target, e.Name) = (v, all.Find(d => d.Target == v).Name);
            Check();
        });
        box.PlaceholderText = "Choose a device";
        AutomationProperties.SetName(box, "Device");
        return Wide(box, Ui.Button("Refresh", () => _ = FindDevices(), "Reads again what is connected, after you have plugged something in"));
    }

    Control File(MacroEvent e)
    {
        var path = Ui.Input(e.Target, @"Such as C:\Downloads\list.txt", v => { e.Target = v; Check(); });
        return Wide(path,
            Ui.Button("File", async () => { if (await StorageProvider.OpenFilePickerAsync(new() { Title = "Choose a file" }) is [var f, ..] && f.TryGetLocalPath() is { } p) path.Text = p; }, "Choose a file"),
            Ui.Button("Folder", async () => { if (await StorageProvider.OpenFolderPickerAsync(new() { Title = "Choose a folder" }) is [var f, ..] && f.TryGetLocalPath() is { } p) path.Text = p; }, "Choose a folder. It changes when something right in it does."));
    }

    void Check()
    {
        var empty = _events.Find(e => e.IsEmpty);
        OkButton.IsEnabled = empty == null;
        _note.Text = empty != null ? empty.IsProgram ? "Choose the program, or remove its line." : empty.IsDevice ? "Choose the device, or remove its line." : "Choose the file or folder, or remove its line."
            : _events.Exists(e => e.IsProgram && ProgramRule.NameOf(e.Target).Equals(ProgramsWindow.StoreApps, StringComparison.OrdinalIgnoreCase)) ? "All apps from the Microsoft Store are in this program, so it is not the app itself. Write the name of the app's program, which the Details page of the Task Manager shows."
            : _macro.Steps.Count == 0 && _events.Count > 0 ? "The macro has no steps yet, so there is nothing to play."
            : "";
        _note.IsVisible = _note.Text.Length > 0;
    }

    protected override bool Accept()
    {
        _macro.Events = _events.Count == 0 ? null : _events;
        _model.Touch();
        return true;
    }
}
