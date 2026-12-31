using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>Asks where a backup is saved, or which one is opened.</summary>
static class BackupFiles
{
    static readonly FilePickerFileType Zip = new("DeviceMacro backup") { Patterns = ["*.zip"] }, Program = new("Program") { Patterns = ["*.exe"] };

    public static Task<string?> Save(Control from, string title, string name) => Save(from, title, name, Zip, "zip");
    public static Task<string?> SaveProgram(Control from, string title, string name) => Save(from, title, name, Program, "exe");

    static async Task<string?> Save(Control from, string title, string name, FilePickerFileType type, string ending)
    {
        if (TopLevel.GetTopLevel(from) is not { } top) return null;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = title, SuggestedFileName = name, DefaultExtension = ending, FileTypeChoices = [type] });
        return file?.TryGetLocalPath();
    }

    public static async Task<string?> Open(Control from, string title)
    {
        if (TopLevel.GetTopLevel(from) is not { } top) return null;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = [Zip] });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }
}

/// <summary>Shows what is in a backup, and asks before it replaces everything.</summary>
public sealed class RestoreWindow : Dialog
{
    public RestoreWindow(BackupContent backup) : base("Restore a backup", ok: "Restore")
    {
        var c = backup.Config;
        var what = new TextBlock
        {
            Text = $"Made on {backup.Note.Made:d MMMM yyyy 'at' HH:mm} with version {backup.Note.Version}\n{AppModel.Count(c.Profiles.Count, "profile")} and {AppModel.Count(c.Macros.Count, "macro")}",
            FontWeight = FontWeight.SemiBold, LineHeight = 24
        };
        var hint = Ui.Hint("This replaces all your macros, profiles and settings. What you have now is kept in a backup of its own first, so you can go back. DeviceMacro then starts again.");
        hint.MaxWidth = 460;
        SetBody(Ui.Column(what, hint));
    }
}
