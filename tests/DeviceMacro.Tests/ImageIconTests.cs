using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using DeviceMacro.App;

namespace DeviceMacro.Tests;

public class ImageIconTests
{
    [AvaloniaFact]
    public void The_logo_goes_with_the_others()
    {
        var all = new StackPanel { Spacing = 24, Margin = new Thickness(28) };
        PartIcon[] Icons() => [new DevicesIcon(), new RecorderIcon(), new SoundIcon(), new VoiceIcon(), new ClipIcon(), new ImageIcon(), new VideoIcon()];
        all.Children.Add(new Viewbox { Width = 264, Height = 216, Child = new ImageIcon(), HorizontalAlignment = HorizontalAlignment.Center });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 22, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var i in Icons()) row.Children.Add(new Viewbox { Width = 88, Height = 72, Child = i });
        all.Children.Add(row);
        var w = new Window { Width = 720, Height = 400, Background = new SolidColorBrush(Color.Parse("#1D2024")), Content = all };
        w.Show();
        UiTests.Shot(w, "imagemacro-logo");
        w.Close();
    }
}
