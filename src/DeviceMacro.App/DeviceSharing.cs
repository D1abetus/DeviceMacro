using Avalonia.Controls;
using Avalonia.Media;
using DeviceMacro.Core;

namespace DeviceMacro.App;

public sealed partial class AppModel
{
    /// <summary>Saves the buttons and settings that the device has in its profile, with the macros they play, so that they can be given to somebody else.</summary>
    public Task ExportDevice(string file, string device, string title)
    {
        var profile = ProfileOf(device);
        return WriteBackup(DeviceFile.Prepare(file, Config, profile, device, title, Paths.Folder, Updater.CurrentVersion), $"The buttons and settings of {title} in the profile {profile.Name} were saved to {file}");
    }

    /// <summary>Brings in what another person's device of the same kind has.</summary>
    /// <param name="newProfile">A new profile gets it, and the one in use now stays as it is.</param>
    public async Task ImportDevice(BackupContent backup, string device, bool newProfile)
    {
        int without = 0, added;
        string? kept = null;
        try
        {
            await Task.Run(() => Backup.Unpack(backup, Paths.Folder));
            if (!newProfile)
            {
                Directory.CreateDirectory(Paths.Backups);
                kept = Path.Combine(Paths.Backups, $"before-import-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
                var keep = DeviceFile.Prepare(kept, Config, ProfileOf(device), device, backup.Note.DeviceName ?? "", Paths.Folder, Updater.CurrentVersion);
                await Task.Run(keep);
            }
        }
        catch (Exception e) when (IsFileProblem(e))
        {
            Say($"The file could not be brought in, and nothing was changed. {e.Message}");
            return;
        }
        var into = ProfileOf(device);
        if (newProfile) Config.Profiles.Add(into = into.Copy(FreeName(backup.Config.Profiles[0].Name is { Length: > 0 } name ? name : "New profile")));
        added = DeviceFile.Into(Config, into, device, backup.Config, keys =>
        {
            bool taken = Shortcuts.Problem(Config, keys, []).Length > 0;
            if (taken) without++;
            return taken;
        });
        Touch();
        // Everything goes to the new profile if everything has the same one now.
        if (newProfile) Select(Config.Profiles.IndexOf(into), CommonProfile == null ? device : null);
        foreach (var pads in All<LaunchpadSession>()) if (pads.Device == device) pads.StartOver();
        foreach (var deck in All<DeckSession>()) if (deck.Device == device) deck.StartOver();
        Reloaded?.Invoke();
        Say($"{backup.Note.DeviceName} was brought in{(newProfile ? $" as the profile {into.Name}" : "")}{(added > 0 ? $", with {Count(added, "new macro")}" : "")}."
            + (without > 0 ? $" {Count(without, "shortcut")} {(without == 1 ? "was" : "were")} left out, because the keys are in use here." : "")
            + (kept != null ? $" What was there before is kept in {kept}, and can be brought in the same way." : ""));
    }
}

/// <summary>Shows what a file from somebody else has, and asks where it goes.</summary>
sealed class DeviceImportWindow : Dialog
{
    public bool NewProfile { get; private set; } = true;

    public DeviceImportWindow(BackupContent backup, string title, string profile) : base("Import buttons and settings", ok: "Import")
    {
        var c = backup.Config;
        int buttons = c.Profiles[0].Buttons.Values.Sum(b => b.Count);
        var what = new TextBlock
        {
            Text = $"{backup.Note.DeviceName}, profile {c.Profiles[0].Name}\n{AppModel.Count(buttons, "button")} and {AppModel.Count(c.Macros.Count, "macro")}, made on {backup.Note.Made:d MMMM yyyy}",
            FontWeight = FontWeight.SemiBold, LineHeight = 24
        };
        var fresh = new RadioButton { Content = "As a new profile", IsChecked = true, GroupName = "into" };
        var here = new RadioButton { Content = $"In place of what {title} has now in the profile {profile}", GroupName = "into" };
        fresh.IsCheckedChanged += (_, _) => NewProfile = fresh.IsChecked == true;
        var hint = Ui.Hint("With a new profile nothing of yours changes. It is a copy of the one in use now, with these buttons and settings for this device. Only import files from people you trust, because macros can open programs and type.");
        hint.MaxWidth = 460;
        SetBody(Ui.Column(what, fresh, here, hint));
    }
}

/// <summary>Saving and opening the files, from the menu of a device.</summary>
static class DeviceSharing
{
    public static async Task Export(Control from, AppModel model, DevicePage page)
    {
        string name = string.Concat($"{page.Title} {model.ProfileOf(page.Session.Device).Name}".Split(Path.GetInvalidFileNameChars())).Trim();
        if (await BackupFiles.Save(from, $"Export {page.Title}", name) is { } file) await model.ExportDevice(file, page.Session.Device, page.Title);
    }

    public static async Task Import(Control from, AppModel model, DevicePage page)
    {
        if (await BackupFiles.Open(from, $"Import for {page.Title}") is { } file) await Import(from, model, page, file);
    }

    internal static async Task Import(Control from, AppModel model, DevicePage page, string file)
    {
        if (await model.OpenBackup(file) is not { } backup) return;
        string device = page.Session.Device;
        if (backup.Note.Device == null || backup.Config.Profiles.Count == 0)
            model.Say(backup.Note.MacrosOnly ? "This file has only macros. Bring them in with Import in the Macro Recorder." : "This file is a backup of all settings. Restore it in Settings on the home page.");
        else if (backup.Note.Device != DeviceIds.KindOf(device))
            model.Say($"This file is for {backup.Note.DeviceName}, and can't be used with {page.Title}. Open the page of that device first.");
        else
        {
            var window = new DeviceImportWindow(backup, page.Title, model.ProfileOf(device).Name);
            if (await window.Open(from)) await model.ImportDevice(backup, device, window.NewProfile);
        }
    }
}
