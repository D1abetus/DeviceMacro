using System.Runtime.InteropServices;
using DeviceMacro.Core;

namespace DeviceMacro.App;

/// <summary>
/// Reads the counters that the Task Manager shows, once a second and only while somebody looks at them.
/// The graphics card counts as busy as its busiest part, which is also how the Task Manager counts.
/// </summary>
public sealed partial class WindowsLoad : ILoadMeter, IDisposable
{
    /// <summary>The one that the whole app uses, so that everything is measured only once. It sleeps while nobody asks.</summary>
    public static WindowsLoad Shared { get; } = new();

    const int Doubles = 0x200, MoreData = unchecked((int)0x800007D2);
    /// <summary>Goes on this long after the last question.</summary>
    const int IdleMs = 5000, LongestMs = 5000;

    readonly AutoResetEvent _wake = new(false);
    readonly int[] _now = [-1, -1, -1, -1];
    long _asked;
    volatile bool _quit;
    Thread? _thread;

    public int? Value(Load what)
    {
        Interlocked.Exchange(ref _asked, Environment.TickCount64);
        if (_thread == null)
        {
            lock (_wake)
                if (_thread == null)
                {
                    _thread = new Thread(Measure) { IsBackground = true, Name = "Load" };
                    _thread.Start();
                }
        }
        _wake.Set();
        return Volatile.Read(ref _now[(int)what]) is >= 0 and var v ? v : null;
    }

    /// <summary>The same, but waits for the first measuring. What is still not known then, this computer does not tell.</summary>
    public async Task<int?> Ask(Load what, CancellationToken stop)
    {
        for (long end = Environment.TickCount64 + LongestMs; ; await Task.Delay(50, stop))
        {
            // The memory is always known, and it is written last.
            bool measured = Value(Load.Ram) != null;
            if (Value(what) is { } now) return now;
            if (measured || Environment.TickCount64 > end) return null;
        }
    }

    void Measure()
    {
        while (!_quit)
        {
            nint query = 0;
            try
            {
                if (PdhOpenQueryW(null, 0, out query) != 0) throw new InvalidOperationException("no counters");
                // The second name is for Windows versions that lack the first one.
                if (PdhAddEnglishCounterW(query, @"\Processor Information(_Total)\% Processor Utility", 0, out nint cpu) != 0
                    && PdhAddEnglishCounterW(query, @"\Processor(_Total)\% Processor Time", 0, out cpu) != 0) cpu = 0;
                if (PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", 0, out nint gpu) != 0) gpu = 0;
                PdhCollectQueryData(query);
                while (!_quit && Environment.TickCount64 - Interlocked.Read(ref _asked) < IdleMs)
                {
                    // Both counters tell what happened between two readings.
                    Thread.Sleep(1000);
                    PdhCollectQueryData(query);
                    Set(Load.Cpu, cpu == 0 ? null : Read(cpu).Select(c => (double?)c.Value).FirstOrDefault());
                    Set(Load.Gpu, gpu == 0 ? null : BusiestEngine(Read(gpu)));
                    var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
                    Set(Load.GpuTemperature, GraphicsTemperature());
                    // Last, because it tells that the others are ready.
                    Set(Load.Ram, GlobalMemoryStatusEx(ref memory) ? memory.Load : null);
                }
            }
            catch (Exception e)
            {
                Log.Write($"Load not measured: {e.Message}");
                Thread.Sleep(30_000);
            }
            finally
            {
                if (query != 0) PdhCloseQuery(query);
                // An old number would look like a new one.
                Array.Fill(_now, -1);
            }
            if (!_quit) _wake.WaitOne();
        }
    }

    void Set(Load what, double? percent) => Volatile.Write(ref _now[(int)what], percent is { } p && !double.IsNaN(p) ? (int)Math.Round(Math.Clamp(p, 0, what == Load.GpuTemperature ? 200 : 100)) : -1);

    /// <summary>Every program has its own line for each part of the card: "pid_4_luid_0x0_0x1_phys_0_eng_3_engtype_3D".</summary>
    internal static double? BusiestEngine(IEnumerable<(string Name, double Value)> lines) =>
        lines.GroupBy(l => l.Name.IndexOf("_luid_", StringComparison.Ordinal) is >= 0 and var at ? l.Name[at..] : l.Name).Select(g => (double?)g.Sum(l => l.Value)).Max();

    static unsafe List<(string Name, double Value)> Read(nint counter)
    {
        var all = new List<(string, double)>();
        uint size = 0;
        if (PdhGetFormattedCounterArrayW(counter, Doubles, ref size, out _, null) != MoreData) return all;
        // Programs come and go between the two calls.
        size += 4096;
        var room = new byte[size];
        fixed (byte* start = room)
        {
            if (PdhGetFormattedCounterArrayW(counter, Doubles, ref size, out uint count, start) != 0) return all;
            var items = (CounterItem*)start;
            for (int i = 0; i < count; i++)
                if (items[i].Status is 0 or 1) all.Add((new string(items[i].Name), items[i].Value));
        }
        return all;
    }

    /// <summary>
    /// Asks Windows, as the Task Manager does, so the graphics card needs no program of its maker. Null when no card tells it.
    /// With many cards the warmest one counts.
    /// </summary>
    static unsafe double? GraphicsTemperature()
    {
        const int PerformanceData = 62;
        double? warmest = null;
        var list = new Adapters();
        if (D3DKMTEnumAdapters2(ref list) != 0 || list.Count == 0) return null;
        // One may be plugged in between the two calls.
        var adapters = new Adapter[list.Count + 4];
        fixed (Adapter* start = adapters)
        {
            list = new Adapters { Count = (uint)adapters.Length, Items = start };
            if (D3DKMTEnumAdapters2(ref list) != 0) return null;
            for (int i = 0; i < list.Count; i++)
            {
                var data = new AdapterData();
                var ask = new AdapterQuestion { Adapter = start[i].Handle, Type = PerformanceData, Data = &data, Size = (uint)sizeof(AdapterData) };
                // Tenths of a degree. Cards without a sensor say zero.
                if (D3DKMTQueryAdapterInfo(ref ask) == 0 && data.Temperature > 0) warmest = Math.Max(warmest ?? 0, data.Temperature / 10.0);
                uint handle = start[i].Handle;
                D3DKMTCloseAdapter(ref handle);
            }
        }
        return warmest;
    }

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    unsafe struct CounterItem
    {
        [FieldOffset(0)] public char* Name;
        [FieldOffset(8)] public uint Status;
        [FieldOffset(16)] public double Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length, Load;
        public ulong Total, Free, PageTotal, PageFree, VirtualTotal, VirtualFree, ExtendedFree;
    }

    [StructLayout(LayoutKind.Sequential)]
    unsafe struct Adapters { public uint Count; public Adapter* Items; }

    [StructLayout(LayoutKind.Sequential)]
    struct Adapter { public uint Handle, LuidLow; public int LuidHigh; public uint Sources; public int Precise; }

    [StructLayout(LayoutKind.Sequential)]
    unsafe struct AdapterQuestion { public uint Adapter; public int Type; public AdapterData* Data; public uint Size; }

    [StructLayout(LayoutKind.Sequential)]
    struct AdapterData
    {
        public uint Index;
        public ulong MemoryHz, MaxMemoryHz, MaxMemoryHzOverclocked, MemoryBytes, PciBytes;
        public uint FanRpm, Power, Temperature;
        public byte PowerOverride;
    }

    [LibraryImport("gdi32.dll")]
    private static partial int D3DKMTEnumAdapters2(ref Adapters list);
    [LibraryImport("gdi32.dll")]
    private static partial int D3DKMTQueryAdapterInfo(ref AdapterQuestion question);
    [LibraryImport("gdi32.dll")]
    private static partial int D3DKMTCloseAdapter(ref uint adapter);
    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int PdhOpenQueryW(string? source, nint user, out nint query);
    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int PdhAddEnglishCounterW(nint query, string path, nint user, out nint counter);
    [LibraryImport("pdh.dll")]
    private static partial int PdhCollectQueryData(nint query);
    [LibraryImport("pdh.dll")]
    private static unsafe partial int PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint size, out uint count, byte* items);
    [LibraryImport("pdh.dll")]
    private static partial int PdhCloseQuery(nint query);
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
