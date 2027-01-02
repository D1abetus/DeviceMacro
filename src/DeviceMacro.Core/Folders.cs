namespace DeviceMacro.Core;

/// <summary>A folder of macros. Macros point to it by the id, so it can be renamed.</summary>
public sealed class MacroFolder
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Such as "#3D9BE9". Null until the person chooses one, and then it has the color that fits its device.</summary>
    public string? Color { get; set; }
    /// <summary>The name of its picture. Null as with the color.</summary>
    public string? Icon { get; set; }
}

public sealed partial class Config
{
    /// <summary>The folder that is always there. It takes the macros of a deleted folder.</summary>
    public const string General = "general";

    public List<MacroFolder> Folders { get; set; } = [];
    /// <summary>Devices and parts of the app that have had their folder made, so that a deleted one stays away.</summary>
    public List<string> FoldersMade { get; set; } = [];

    string? FolderName(string device) => DeviceIds.KindOf(device) != device ? KnownAs(device)?.Name : device switch
    {
        DeviceIds.K95 => "Keyboard", DeviceIds.OldK95 => "K95 RGB", DeviceIds.Scimitar => "Scimitar", DeviceIds.G502X => "Mouse", DeviceIds.MxMaster4 => "MX Master", DeviceIds.Marathon => "M705", DeviceIds.Naga => "Naga", DeviceIds.KeyMouse => "Other mice", DeviceIds.G27 => "G27", DeviceIds.Stick => "Wheels and flight sticks", DeviceIds.Panel => "Keypads, dials and pedals", DeviceIds.SideWinder => "SideWinder X4", DeviceIds.Controller => "Game controller", DeviceIds.LogiKeys => "G915", DeviceIds.Bragi => "Corsair keyboard", DeviceIds.BlackWidow => "BlackWidow", DeviceIds.Via => "Keychron", DeviceIds.Launchpad => "Launchpad", DeviceIds.StreamDeck => "Stream Deck", DeviceIds.MacroPad => "MacroPad", DeviceIds.Voice => "VoiceMacro", DeviceIds.Sound => "SoundMacro", _ => null
    };

    /// <summary>Makes the folder of a device when it is seen for the first time. True when one was made.</summary>
    public bool MakeFolder(string device)
    {
        if (FoldersMade.Contains(device) || FolderName(device) is not { } name) return false;
        FoldersMade.Add(device);
        if (Folders.All(f => f.Id != device)) Folders.Add(new() { Id = device, Name = FreeFolderName(name) });
        return true;
    }

    /// <summary>Where a new macro for this device goes: its own folder, or General when that one is deleted.</summary>
    public string FolderFor(string device)
    {
        MakeFolder(device);
        return Folders.Any(f => f.Id == device) ? device : General;
    }

    public string FreeFolderName(string wanted)
    {
        string name = wanted;
        for (int i = 2; Folders.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); i++) name = $"{wanted} {i}";
        return name;
    }

    public MacroFolder AddFolder(string name)
    {
        var f = new MacroFolder { Id = Macro.NewId(), Name = FreeFolderName(name) };
        Folders.Add(f);
        return f;
    }

    /// <summary>The folder here that matches one from other settings. It is made when there is none.</summary>
    internal string SameFolder(MacroFolder other)
    {
        if (Folders.Any(f => f.Id == other.Id)) return other.Id;
        if (Folders.FirstOrDefault(f => f.Name.Equals(other.Name, StringComparison.OrdinalIgnoreCase)) is { } named) return named.Id;
        Folders.Add(new() { Id = other.Id, Name = FreeFolderName(other.Name), Color = other.Color, Icon = other.Icon });
        if (FolderName(other.Id) != null && !FoldersMade.Contains(other.Id)) FoldersMade.Add(other.Id);
        return other.Id;
    }

    /// <summary>The macros in it move to General.</summary>
    public void DeleteFolder(MacroFolder folder)
    {
        if (folder.Id == General || !Folders.Remove(folder)) return;
        foreach (var m in Macros.Where(m => m.Folder == folder.Id)) m.Folder = General;
    }

    /// <summary>Macros without a folder go to that of the first device that uses them, and the rest to General.</summary>
    public void SettleMacros()
    {
        foreach (var m in Macros)
        {
            if (m.Folder != null) continue;
            string? user = Profiles.SelectMany(p => p.AllButtons).FirstOrDefault(d => FolderName(d.Key) != null && d.Value.Values.Any(a => a.Kind == ActionKind.Macro && a.MacroId == m.Id)).Key;
            m.Folder = user == null ? General : FolderFor(user);
        }
    }

    void RepairFolders()
    {
        Folders = Folders?.Where(f => f != null && !string.IsNullOrEmpty(f.Id)).DistinctBy(f => f.Id).ToList() ?? [];
        FoldersMade ??= [];
        foreach (var f in Folders) f.Name ??= "";
        MacroOrder = MacroOrder?.Where(id => FindMacro(id) != null).Distinct().ToList() ?? [];
        if (Folders.All(f => f.Id != General)) Folders.Insert(0, new() { Id = General, Name = "General" });
        MakeFolder(DeviceIds.Voice);
        MakeFolder(DeviceIds.Sound);
        foreach (var m in Macros) if (m.Folder != null && Folders.All(f => f.Id != m.Folder)) m.Folder = General;
        SettleMacros();
    }
}
