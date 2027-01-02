using Avalonia.Automation;
using Avalonia.Controls;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>What the log tells, how big it gets, and the way to its folder.</summary>
sealed class LogPanel : ContentControl
{
    public LogPanel(AppModel model)
    {
        var size = Ui.Hint("");
        void ShowSize() => size.Text = $"It takes {Log.Size() / 1e6:0.0} MB now.";
        void Change(Func<LogSettings, LogSettings> change)
        {
            model.Config.Log = change(model.Config.Log);
            Log.Use(model.Config.Log);
            model.Touch();
            ShowSize();
        }
        CheckBox Choice(string text, bool on, Func<LogSettings, bool, LogSettings> change)
        {
            var box = new CheckBox { Content = text, IsChecked = on };
            box.IsCheckedChanged += (_, _) => Change(s => change(s, box.IsChecked == true));
            return box;
        }
        var now = model.Config.Log;
        var most = Ui.Choice(LogSettings.Sizes.Append(now.Megabytes).Distinct().Order().Select(m => ($"{m} MB", m)), now.Megabytes, m => Change(s => s with { Megabytes = m }));
        AutomationProperties.SetName(most, "Most space for the log");
        // The log grows while another tab is open.
        size.AttachedToVisualTree += (_, _) => ShowSize();
        var card = Ui.Card(Ui.Column(
            Ui.Heading("Log"),
            Ui.Hint("The log tells what DeviceMacro has done. It helps to find out why something did not work. It stays on this computer."),
            Choice("Write when macros start and end", now.Macros, (s, on) => s with { Macros = on }),
            Choice("Write details of devices", now.Devices, (s, on) => s with { Devices = on }),
            Ui.Hint("The details tell what was found in a device and some of what it sends. Keep them on when a device does not work as it should. Crashes, faults, messages, and devices that connect or disconnect are always written."),
            Ui.Field("Most space for the log", most),
            Ui.Hint("When it is full, the oldest lines are removed."),
            size,
            Ui.Row(Ui.Button("Open the log folder", model.OpenLogFolder, Paths.Folder)),
            Ui.Hint("The newest lines are at the end of log.txt, and older ones are in log.txt.old. Your settings are in the same folder, so don't remove the other files.")));
        Button make = null!;
        make = Ui.Button("Make a fault report", async () =>
        {
            make.IsEnabled = false;
            try { _ = new ReportWindow(model, await model.FaultReport()).Open(this); }
            finally { make.IsEnabled = true; }
        });
        var report = Ui.Card(Ui.Column(Ui.Heading("Fault report"),
            Ui.Hint("Collects the newest lines of the log, your devices, and the versions of DeviceMacro and Windows in one text file, for asking help. You see all of it before it is saved, and nothing is sent anywhere."), Ui.Row(make)));
        Content = SettingCards.Of(card, report);
    }
}
