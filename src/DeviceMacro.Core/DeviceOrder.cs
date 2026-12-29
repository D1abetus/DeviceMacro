namespace DeviceMacro.Core;

public sealed partial class Config
{
    /// <summary>The devices in the order that the person dragged their tabs into, also those that are not connected. Empty is the app's own order.</summary>
    public List<string> DeviceOrder { get; set; } = [];

    /// <summary>Those in the person's order first, and then the rest as they come.</summary>
    public IEnumerable<T> InOrder<T>(IEnumerable<T> all, Func<T, string> device) =>
        all.OrderBy(d => DeviceOrder.IndexOf(device(d)) is var i && i >= 0 ? i : int.MaxValue);

    /// <summary>Moves a device right before another one, or right after the last of the shown ones. Those that are not shown keep their neighbours.</summary>
    public void MoveDevice(IEnumerable<string> all, IReadOnlyList<string> shown, string device, string? before)
    {
        if (device == before) return;
        var order = InOrder(all, d => d).ToList();
        order.Remove(device);
        int at = before != null ? order.IndexOf(before) : order.IndexOf(shown.Last(d => d != device)) + 1;
        order.Insert(at, device);
        DeviceOrder = order;
    }
}
