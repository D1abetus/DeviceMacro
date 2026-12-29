namespace DeviceMacro.Core;

/// <summary>The processor has no temperature here, because Windows only gives it to a driver.</summary>
public enum Load { Cpu, Gpu, Ram, GpuTemperature }

public static class Loads
{
    public static string Name(this Load l) => l == Load.GpuTemperature ? "GPU" : l.ToString().ToUpperInvariant();
    public static string Unit(this Load l) => l == Load.GpuTemperature ? "°" : "%";
}

/// <summary>How busy and how warm the computer is.</summary>
public interface ILoadMeter
{
    /// <summary>Percent or degrees Celsius, or null while it is not known. Never waits for the measuring.</summary>
    int? Value(Load what);
}
