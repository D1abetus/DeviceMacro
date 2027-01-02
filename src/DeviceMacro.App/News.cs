namespace DeviceMacro.App;

/// <summary>What a version brought, in a few short lines.</summary>
public sealed record News(Version Version, params string[] Lines)
{
    /// <summary>The newest first. Every release adds its own, and the home page shows it after the update.</summary>
    public static readonly IReadOnlyList<News> All =
    [
        new(new(0, 49, 0),
            "Steps that find something can save it to variables: a spot, the area of an object, or how many there are. Save variable is off until you turn it on.",
            "Many more steps can save what they see, such as the charge of the battery, the load of the computer, the answer of a server, a window, a key, or the path of a screenshot or recording.",
            "Variables can be used in more places: X and Y, a chosen area, file paths, colors, images, keys, macros, profiles and printers.",
            "Arrows choose where the mouse goes in what was found, with a Random spot button below them.",
            "A screenshot can open in ImageMacro and a recording in ClipMacro, in a new window or in a tab.",
            "The Wait menu of the Macro Recorder is right below Keyboard and text.",
            "ImageMacro has a Shapes tool with 29 shapes, and numbered steps have shapes of their own.",
            "ImageMacro lists what you have done above the layers. A click goes back to it.",
            "Many layers of ImageMacro can be chosen at once and moved, copied, hidden, joined or deleted together.",
            "Pan in ImageMacro also moves an image that fits in the view, and a new image takes the size of the copied one.",
            "The On-Screen Keyboard step opens the keyboard more surely, also right after it was closed."),
        new(new(0, 48, 0),
            "ClipMacro's tabs are on one row beside the menus, and + is right after the last one.",
            "The Rec and Play meters of ClipMacro are at the bottom, with the length and the other details of the sound beside them.",
            "The color of the open tab no longer covers its picture, name and buttons, also in ImageMacro.",
            "ClipMacro asks about unsaved sounds also at Quit, before an update and before a restored backup.",
            "A branch of a macro starts from its own line, Start branch. Add branch adds the line, and older macros get it by themselves.",
            "Steps can be dragged from one list to another, also in Block mode.",
            "Block mode has no edges, and its boxes open in the middle. The button beside Arrange, or Home, shows all boxes.",
            "The colors of the Apps and Macro menus are swapped.",
            "ImageMacro has Pan, Move selected pixels and Move selection, longer sliders, and favorite sizes for new images.",
            "Text in ImageMacro can be bold, italic, underlined or struck through.",
            "ImageMacro asks about unsaved images in the middle of the image, now also at Quit and before an update."),
        new(new(0, 47, 0),
            "The macro editor has a new look: steps are cards with their values in boxes, and lines show what is inside an IF or REPEAT.",
            "The step menus have their names beside the pictures. « above them leaves only the pictures.",
            "Steps get smaller by themselves when a macro does not fit in the window. Settings > Look has other sizes.",
            "The selected step has Play, Edit, Copy and Delete, and + between two steps adds a new one there.",
            "The step that is played glows, and you see which round it is.",
            "A macro that sounds or words play shows SoundMacro or VoiceMacro on its card.",
            "ClipMacro keeps many sounds open in tabs, and a cross removes the open sound.",
            "ImageMacro has tabs, barcodes, a code reader, ready sizes for new images, and text that is written straight on the image.",
            "Shortcuts in the home page's settings have a page for each part, now also for ImageMacro."),
        new(new(0, 46, 0),
            "The home page has a card for each connected device and for each part of the app. A click opens it.",
            "Recent takes you back to the macros, sounds and images that you opened or changed last.",
            "Running now shows how long each macro has been running, and stops them one by one.",
            "The big stop button has a new look and shows its shortcut, which is the same in every part of the app.",
            "Colors move slowly behind the home page. Turn them off in Settings > Theme.",
            "The pages of devices have a new look: buttons have a color and a picture for what they do, and a list under the picture shows every button that is set.",
            "Keep the mouse over a button to see its macro, and play it from there. A button that you press on the device flashes, and it glows green while its macro runs.",
            "New, Copy, Rename and Delete of a profile are behind the three dots beside it. Reconnect, Disable and Devices are behind the ones on the right.",
            "Macro folders show macros as cards or rows, with search, favourites, and folders with colors and icons of their own.",
            "A step can start a branch when its time runs out, and the settings of steps are in frames.",
            "ImageMacro copies QR codes, and asks the background color for JPG files."),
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
