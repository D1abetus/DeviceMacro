namespace DeviceMacro.Core;

/// <summary>The processor has no temperature here, because Windows only gives it to a driver.</summary>
public enum Load { Cpu, Gpu, Ram, GpuTemperature }

public static class Loads
{
    public static string Name(this Load l) => l == Load.GpuTemperature ? "GPU" : l.ToString().ToUpperInvariant();
    /// <summary>The name where the unit is not beside it.</summary>
    public static string Title(this Load l) => l == Load.GpuTemperature ? "GPU temperature" : $"{l.Name()} %";
    /// <summary>The name in a sentence, such as "CPU usage".</summary>
    public static string What(this Load l) => l == Load.GpuTemperature ? "GPU temperature" : $"{l.Name()} usage";
    /// <summary>The variable that it is saved to at first.</summary>
    public static string Variable(this Load l) => l == Load.GpuTemperature ? "gpu_temp" : l.ToString().ToLowerInvariant();
    public static string Unit(this Load l) => l == Load.GpuTemperature ? "°" : "%";
}

/// <summary>How busy and how warm the computer is.</summary>
public interface ILoadMeter
{
    /// <summary>Percent or degrees Celsius, or null while it is not known. Never waits for the measuring.</summary>
    int? Value(Load what);
}
