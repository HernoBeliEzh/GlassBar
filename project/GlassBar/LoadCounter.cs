using System.Runtime.InteropServices;

namespace GlassBar;

internal sealed class LoadCounter : IDisposable
{
    private readonly bool gpu;
    private nint query,
        counter;
    private long idle,
        total;

    internal LoadCounter(bool gpu)
    {
        this.gpu = gpu;
        if (gpu && PdhOpenQueryW(null, 0, out query) == 0)
            PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", 0, out counter);
    }

    internal int? Read()
    {
        if (gpu)
            return ReadGraphics();
        if (!GetSystemTimes(out long nextIdle, out long kernel, out long user))
            return null;
        long elapsed = kernel + user - total;
        long quiet = nextIdle - idle;
        bool first = total == 0;
        idle = nextIdle;
        total = kernel + user;
        return first || elapsed <= 0 ? null : Percent(100.0 * (elapsed - quiet) / elapsed);
    }

    private static int Percent(double n) => (int)Math.Round(Math.Clamp(n, 0, 100));

    [StructLayout(LayoutKind.Sequential)]
    private struct Sample
    {
        public nint Name;
        public uint Status;
        public double Load;
    }

    // One instance per process per GPU engine. Sum clients of the same
    // physical engine, then report the busiest engine across all adapters.
    internal static int? Busiest(IEnumerable<(string Name, double Load)> samples)
    {
        var engines = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in samples)
        {
            int start = name.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
            if (start < 0 || !double.IsFinite(value))
                continue;
            var id = name[start..];
            engines[id] = engines.GetValueOrDefault(id) + Math.Max(0, value);
        }
        return engines.Count == 0 ? null : Percent(engines.Values.Max());
    }

    private int? ReadGraphics()
    {
        const uint formatDouble = 0x200;
        if (counter == 0 || PdhCollectQueryData(query) != 0)
            return null;
        uint bytes = 0;
        PdhGetFormattedCounterArrayW(counter, formatDouble, ref bytes, out _, 0);
        if (bytes is 0 or > 16777216)
            return null;
        var buffer = Marshal.AllocHGlobal((int)bytes);
        try
        {
            if (
                PdhGetFormattedCounterArrayW(
                    counter,
                    formatDouble,
                    ref bytes,
                    out uint count,
                    buffer
                ) != 0
            )
                return null;
            IEnumerable<(string, double)> Values()
            {
                int stride = Marshal.SizeOf<Sample>();
                for (int i = 0; i < count; i++)
                {
                    var sample = Marshal.PtrToStructure<Sample>(buffer + stride * i);
                    if (sample.Status <= 1 && sample.Name != 0)
                        yield return (Marshal.PtrToStringUni(sample.Name)!, sample.Load);
                }
            }
            return Busiest(Values());
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        if (query != 0)
            PdhCloseQuery(query);
        query = counter = 0;
    }

    [DllImport("kernel32")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("pdh", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? path, nint data, out nint query);

    [DllImport("pdh", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(
        nint query,
        string path,
        nint data,
        out nint counter
    );

    [DllImport("pdh")]
    private static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh")]
    private static extern uint PdhGetFormattedCounterArrayW(
        nint counter,
        uint format,
        ref uint size,
        out uint count,
        nint items
    );

    [DllImport("pdh")]
    private static extern uint PdhCloseQuery(nint query);
}
