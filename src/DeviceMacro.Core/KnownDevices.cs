namespace DeviceMacro.Core;

/// <summary>One device that has been connected, and the number by which it is known again.</summary>
public sealed class KnownDevice
{
    /// <summary>One of <see cref="DeviceIds"/> for the first of its kind. The others have a number after it, such as "g502x#2".</summary>
    public string Id { get; set; } = "";
    /// <summary>What no other device has: its own number, or its model or place when it does not tell one.</summary>
    public string Key { get; set; } = "";
    public string Model { get; set; } = "";
    /// <summary>What the window calls it. Two of the same model have different names.</summary>
    public string Name { get; set; } = "";
}

public static partial class DeviceIds
{
    /// <summary>The first of a kind has the kind as its id, and the others a number after it.</summary>
    public static string KindOf(string id) => id.IndexOf('#') is > 0 and var cut ? id[..cut] : id;
    public static int NumberOf(string id) => id.IndexOf('#') is > 0 and var cut && int.TryParse(id[(cut + 1)..], out int n) ? n : 1;
}

public sealed partial class Profile
{
    /// <summary>The settings, other than buttons, of the devices that are not the first of their kind.</summary>
    public Dictionary<string, Profile>? Own { get; set; }

    /// <summary>Where the settings of a device are. The first of a kind has them in the profile itself, as before there could be many.</summary>
    public Profile SettingsOf(string device)
    {
        if (DeviceIds.KindOf(device) == device) return this;
        Own ??= [];
        if (!Own.TryGetValue(device, out var own)) Own[device] = own = new() { Name = "" };
        return own;
    }

    void RepairOwn()
    {
        if (Own == null) return;
        Own = Own.Where(o => o.Value != null).ToDictionary();
        foreach (var o in Own.Values) o.Repair();
    }

    /// <summary>Gives a new device the buttons and settings that another one has.</summary>
    internal void Share(string from, string to)
    {
        var copy = Copy(Name);
        if (copy.Buttons.GetValueOrDefault(from) is { Count: > 0 } buttons) Buttons[to] = buttons;
        SettingsOf(to).Mouse = copy.SettingsOf(from).Mouse;
    }
}

public sealed partial class Config
{
    /// <summary>The devices that have been connected, of the kinds that can have many.</summary>
    public List<KnownDevice> Devices { get; set; } = [];

    public KnownDevice? KnownAs(string id) => Devices.FirstOrDefault(d => d.Id == id);

    /// <summary>
    /// The device of this kind that has this number of its own. A new one is added: the first of its kind gets the settings from the time when a kind had only one,
    /// and the next ones start with a copy of them, so nothing has to be set again.
    /// </summary>
    public KnownDevice Know(string kind, string key, string model)
    {
        var kin = Devices.Where(d => DeviceIds.KindOf(d.Id) == kind).ToList();
        if (kin.FirstOrDefault(d => d.Key == key) is { } known) return known;
        string id = kin.Count == 0 ? kind : $"{kind}#{kin.Max(d => DeviceIds.NumberOf(d.Id)) + 1}", name = model;
        for (int i = 2; Devices.Any(d => d.Name == name); i++) name = $"{model} {i}";
        var made = new KnownDevice { Id = id, Key = key, Model = model, Name = name };
        Devices.Add(made);
        if (id == kind) return made;
        foreach (var p in Profiles)
        {
            p.Share(kind, id);
            foreach (var r in p.Programs) if (r.Parts?.Contains(kind) == true) r.Parts.Add(id);
        }
        if (OtherProgramsParts?.Contains(kind) == true) OtherProgramsParts.Add(id);
        if (ActiveIn.TryGetValue(kind, out int active)) ActiveIn[id] = active;
        return made;
    }

    void RepairDevices() => Devices = [.. (Devices ?? []).Where(d => d is { Id.Length: > 0, Key: not null, Model: not null, Name: not null }).DistinctBy(d => d.Id)];
}
