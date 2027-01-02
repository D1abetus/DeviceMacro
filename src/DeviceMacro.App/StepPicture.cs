using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>The image that a step looks for, small.</summary>
static class StepPicture
{
    /// <summary>Opening a packed image takes a while, and the lines are made again all the time. A step is replaced when it is edited, so its image stays the same.</summary>
    static readonly ConditionalWeakTable<MacroStep, Bitmap> Made = [];

    public static Bitmap? Of(MacroStep step)
    {
        var s = step.If ?? step;
        if (string.IsNullOrEmpty(s.Image) || StepWords.Of(s, StepWords.Image) != null) return null;
        if (Made.TryGetValue(s, out var made)) return made;
        if (Cut(s.Image, s.Frame) is not { } p) return null;
        return Made.GetValue(s, _ => ScreenPick.ToBitmap(p));
    }

    static Picture? Cut(string image, List<int>? frame) => Picture.Parse(image) is not { } p ? null : frame is { Count: 4 } ? p.Cut(p.FrameOf(frame)) : p;

    /// <param name="width">At most this wide. A small image stays as it is.</param>
    public static Control? Of(string image, List<int>? frame, double width, double height) => Cut(image, frame) is { } p ? Shown(ScreenPick.ToBitmap(p), width, height) : null;

    public static Image Shown(Bitmap bitmap, double width, double height)
    {
        var view = new Image { Source = bitmap, MaxWidth = width, MaxHeight = height, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        RenderOptions.SetBitmapInterpolationMode(view, BitmapInterpolationMode.HighQuality);
        return view;
    }
}
