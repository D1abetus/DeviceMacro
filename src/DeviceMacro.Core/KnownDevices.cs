using System.Text.Json.Serialization;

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
    /// <summary>How bright its lights are in all profiles, or null as the first of its kind has them.</summary>
    public int? Brightness { get; set; }
}

public static partial class DeviceIds
{
    /// <summary>The first of a kind has the kind as its id, and the others a number after it.</summary>
    public static string KindOf(string id) => id.IndexOf('#') is > 0 and var cut ? id[..cut] : id;
    public static int NumberOf(string id) => id.IndexOf('#') is > 0 and var cut && int.TryParse(id[(cut + 1)..], out int n) ? n : 1;
}

public sealed partial class Profile
{
    /// <summary>The settings of the devices that are not the first of their kind. Each has them in the places where the first of the kind has its own.</summary>
    public Dictionary<string, Profile>? Own { get; set; }

    /// <summary>Where the settings of a device are. The first of a kind has them in the profile itself, as before there could be many.</summary>
    public Profile SettingsOf(string device)
    {
        if (DeviceIds.KindOf(device) == device) return this;
        Own ??= [];
        if (!Own.TryGetValue(device, out var own)) Own[device] = own = new() { Name = "" };
        return own;
    }

    /// <summary>The settings of the first device of each kind, and then those of the others.</summary>
    [JsonIgnore] public IEnumerable<Profile> WithOwn => (Own?.Values.AsEnumerable() ?? []).Prepend(this);

    /// <summary>The buttons of every device, by its id.</summary>
    [JsonIgnore] public IEnumerable<KeyValuePair<string, Dictionary<string, ButtonAction>>> AllButtons =>
        Buttons.Concat((Own ?? []).SelectMany(o => o.Value.Buttons.Select(b => KeyValuePair.Create(o.Key, b.Value))));

    /// <summary>What a button does, or null while nothing is set on it.</summary>
    public ButtonAction? ActionOf(string device, string button) =>
        (DeviceIds.KindOf(device) == device ? this : Own?.GetValueOrDefault(device))?.Buttons.GetValueOrDefault(DeviceIds.KindOf(device))?.GetValueOrDefault(button);

    void RepairOwn()
    {
        if (Own == null) return;
        Own = Own.Where(o => o.Value != null).ToDictionary();
        foreach (var o in Own.Values) o.Repair();
    }

    /// <summary>Gives a new device the buttons and settings that another one has.</summary>
    internal void Share(string from, string to)
    {
        (Own ??= [])[to] = Only(from);
    }

    /// <summary>A profile with copies of the buttons and settings of one device and nothing else. They are in the places of the first of its kind.</summary>
    internal Profile Only(string device)
    {
        var only = new Profile { Name = "" };
        only.Take(DeviceIds.KindOf(device), Copy(Name).SettingsOf(device));
        return only;
    }

    /// <summary>Puts the buttons and settings that a device of this kind has in the other profile in the place of those here.</summary>
    internal void Take(string kind, Profile c)
    {
        if (c.Buttons.GetValueOrDefault(kind) is { Count: > 0 } buttons) Buttons[kind] = buttons;
        else Buttons.Remove(kind);
        switch (kind)
        {
            case DeviceIds.G502X: Mouse = c.Mouse; break;
            case DeviceIds.MxMaster4: (MxDpi, MxTuning) = (c.MxDpi, c.MxTuning); break;
            case DeviceIds.K95 or DeviceIds.OldK95 or DeviceIds.Bragi: Lighting = c.Lighting; break;
            case DeviceIds.G27: (WheelTuning, PedalPoints) = (c.WheelTuning, c.PedalPoints); break;
            case DeviceIds.Naga: (NagaDpi, NagaLight) = (c.NagaDpi, c.NagaLight); break;
            case DeviceIds.Powerplay: MatLight = c.MatLight; break;
            case DeviceIds.Headset: Headset = c.Headset; break;
            case DeviceIds.Controller: StickMouse = c.StickMouse; break;
            case DeviceIds.Launchpad: PadPages = c.PadPages; break;
            case DeviceIds.StreamDeck:
                DeckPages = c.DeckPages;
                // Counters and timers of their own, but the same one when many keys share it.
                foreach (var tool in ButtonsOf(kind).Values.Where(a => a.Tool != null).GroupBy(a => a.Tool))
                {
                    string id = Macro.NewId();
                    foreach (var a in tool) a.Tool = id;
                }
                break;
        }
    }
}

public sealed partial class Config
{
    /// <summary>The devices that have been connected, of the kinds that can have many.</summary>
    public List<KnownDevice> Devices { get; set; } = [];

    /// <summary>How bright a Launchpad or Stream Deck is.</summary>
    public int BrightnessOf(string device) => KnownAs(device)?.Brightness is { } own && DeviceIds.KindOf(device) != device ? own
        : DeviceIds.KindOf(device) == DeviceIds.Launchpad ? PadBrightness : DeckBrightness;

    public void SetBrightness(string device, int percent)
    {
        if (DeviceIds.KindOf(device) != device && KnownAs(device) is { } other) other.Brightness = percent;
        else if (device == DeviceIds.Launchpad) PadBrightness = percent;
        else DeckBrightness = percent;
    }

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
        if (id != kind && kind is (DeviceIds.Launchpad or DeviceIds.StreamDeck)) made.Brightness = BrightnessOf(kind);
        Devices.Add(made);
        if (id == kind) return made;
        // A flight stick has no use for the buttons of a wheel, or a pedal for those of a keypad, so these copy only from the same model.
        string? from = kind is not (DeviceIds.Stick or DeviceIds.Panel) ? kind : kin.FirstOrDefault(d => d.Model == model)?.Id;
        foreach (var p in Profiles)
        {
            if (from != null) p.Share(from, id);
            foreach (var r in p.Programs) if (r.Parts?.Contains(kind) == true) r.Parts.Add(id);
        }
        if (OtherProgramsParts?.Contains(kind) == true) OtherProgramsParts.Add(id);
        if (ActiveIn.TryGetValue(kind, out int active)) ActiveIn[id] = active;
        return made;
    }

    void RepairDevices()
    {
        Devices = [.. (Devices ?? []).Where(d => d is { Id.Length: > 0, Key: not null, Model: not null, Name: not null }).DistinctBy(d => d.Id)];
        foreach (var d in Devices)
            if (d.Brightness is { } b) d.Brightness = Math.Clamp(b, DeviceIds.KindOf(d.Id) == DeviceIds.Launchpad ? LeastPadBrightness : 0, 100);
    }
}
