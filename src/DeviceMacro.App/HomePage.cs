using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace DeviceMacro.App;

/// <summary>The first page: the logo, and the version with its update check.</summary>
public sealed class HomePage : Page
{
    public HomePage(AppModel model)
    {
        var check = Ui.Button("Check for updates", () => _ = model.CheckForUpdate());
        var text = Ui.Hint("");
        void Show()
        {
            check.IsEnabled = model.Updater != null && !model.UpdateBusy;
            text.Text = model.UpdateText;
        }
        Show();
        model.UpdateStateChanged += Show;
        var corner = Ui.Row(text, Ui.Hint($"Version {Updater.CurrentVersion}"), check);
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
        Content = new Panel { Children = { middle, corner } };
    }

    public override void Reload() { }
    public override void Refresh() { }
    public override void OnKey(KeyEventArgs e, bool down) { }
    public override void StopCapture() { }
}
