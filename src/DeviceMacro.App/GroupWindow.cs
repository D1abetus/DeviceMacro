using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The colors that a group of steps can have, as round buttons. One of them is always chosen.</summary>
sealed class ColorDots : WrapPanel
{
    public ColorDots(string now, Action<string> chosen)
    {
        (ItemSpacing, LineSpacing) = (6, 6);
        void Show(string hex)
        {
            foreach (var b in Children.OfType<Button>()) b.BorderBrush = (string?)b.Tag == hex ? Ui.Ink : Brushes.Transparent;
        }
        foreach (var (name, hex) in FolderLooks.Colors)
        {
            var b = new Button { Tag = hex, Width = 30, Height = 30, MinWidth = 0, MinHeight = 0, Padding = new(0), CornerRadius = new(15), BorderThickness = new(2) };
            MacroCard.Fill(b, FolderLooks.Tone(hex), FolderLooks.Tone(hex));
            Avalonia.Automation.AutomationProperties.SetName(b, name);
            ToolTip.SetTip(b, name);
            b.Click += (_, _) => { Show(hex); chosen(hex); };
            Children.Add(b);
        }
        Show(now);
    }
}
