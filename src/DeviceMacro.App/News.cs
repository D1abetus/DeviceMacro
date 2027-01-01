namespace DeviceMacro.App;

/// <summary>What a version brought, in a few short lines.</summary>
public sealed record News(Version Version, params string[] Lines)
{
    /// <summary>The newest first. Every release adds its own, and the home page shows it after the update.</summary>
    public static readonly IReadOnlyList<News> All =
    [
        new(new(0, 46, 0),
            "The home page has a card for each connected device and for each part of the app. A click opens it.",
            "Recent takes you back to the macros, sounds and images that you opened or changed last.",
            "Running now shows how long each macro has been running, and stops them one by one.",
            "The big stop button has a new look and shows its shortcut, which is the same in every part of the app.",
            "Colors move slowly behind the home page. Turn them off in Settings > Theme."),
        new(new(0, 45, 0),
            "ImageMacro is a new part: an image editor with layers, drawing tools and a QR code maker."),
        new(new(0, 44, 0),
            "A macro can have branches, which are lists of steps that play at the same time.",
            "In Block mode the wheel zooms, and the right mouse button moves the view and opens menus.")
    ];

    /// <summary>What to show after an update, the newest first. Empty when there is nothing that the person has not seen.</summary>
    /// <param name="seen">Null when a version without news was in use before. Then only the newest is shown.</param>
    public static IReadOnlyList<News> Since(string? seen, Version current)
    {
        var here = All.Where(n => n.Version <= current);
        return [.. Version.TryParse(seen, out var last) ? here.Where(n => n.Version > last) : here.Take(1)];
    }
}
