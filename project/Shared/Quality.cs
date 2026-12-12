using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace GlassBar;

[JsonConverter(typeof(JsonStringEnumConverter<QualityLevel>))]
internal enum QualityLevel
{
    Fast,
    Balance,
    Perfect,
}

internal sealed record GraphicsAdapter(
    string Name,
    long VideoMiB,
    bool Software,
    bool Primary = false
);

internal sealed record DeviceProfile(int Threads, long MemoryMiB, GraphicsAdapter? Graphics)
{
    // Dedicated memory is a coarse indication. UMA adapters reserve very
    // little dedicated memory, so a small reservation alone is not a failure.
    internal QualityLevel Recommended =>
        Graphics switch
        {
            { Software: true } => QualityLevel.Fast,
            { VideoMiB: < 1024 } when MemoryMiB is > 0 and < 7168 || Threads <= 4 =>
                QualityLevel.Fast,
            { VideoMiB: >= 3072 } when MemoryMiB >= 7168 && Threads >= 4 => QualityLevel.Perfect,
            _ when MemoryMiB is > 0 and < 5120 || Threads <= 2 => QualityLevel.Fast,
            _ => QualityLevel.Balance,
        };

    internal static GraphicsAdapter? Best(IEnumerable<GraphicsAdapter> adapters) =>
        adapters
            .OrderBy(g => g.Software)
            .ThenByDescending(g => g.Primary)
            .ThenByDescending(g => g.VideoMiB)
            .FirstOrDefault();

    // Run once, off the UI thread, only when opening the profile picker.
    internal static DeviceProfile Detect()
    {
        var ram = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        var memory = GlobalMemoryStatusEx(ref ram) ? (long)(ram.TotalPhysical >> 20) : 0;
        GraphicsAdapter? graphics = null;
        try
        {
            graphics = Best(Adapters());
        }
        catch (Exception ex)
            when (ex
                    is InvalidCastException
                        or ExternalException
                        or DllNotFoundException
                        or EntryPointNotFoundException
            )
        {
            // Missing or unavailable driver. The user can still select any preset.
        }
        return new(Environment.ProcessorCount, memory, graphics);
    }

    private static IEnumerable<GraphicsAdapter> Adapters()
    {
        var iid = typeof(IFactory).GUID;
        if (CreateDXGIFactory1(ref iid, out var factory) < 0)
            yield break;
        try
        {
            for (uint index = 0; factory.EnumAdapters1(index, out var adapter) == 0; index++)
            {
                GraphicsAdapter? info = null;
                try
                {
                    if (adapter.GetDesc1(out var desc) == 0)
                        info = new(
                            desc.Description.Trim(),
                            (long)(desc.DedicatedVideo >> 20),
                            (desc.Flags & 2) != 0,
                            DrivesPrimary(adapter)
                        );
                }
                finally
                {
                    Marshal.ReleaseComObject(adapter);
                }
                if (info != null)
                    yield return info;
            }
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    private static bool DrivesPrimary(IAdapter adapter)
    {
        for (uint index = 0; adapter.EnumOutputs(index, out var output) == 0; index++)
        {
            try
            {
                if (
                    output.GetDesc(out var data) == 0
                    && data.Attached != 0
                    && data.Left == 0
                    && data.Top == 0
                )
                    return true;
            }
            finally
            {
                Marshal.ReleaseComObject(output);
            }
        }
        return false;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OutputDescription
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Name;
        public int Left,
            Top,
            Right,
            Bottom,
            Attached,
            Rotation;
        public nint Monitor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length,
            Load;
        public ulong TotalPhysical,
            AvailablePhysical,
            TotalPageFile,
            AvailablePageFile,
            TotalVirtual,
            AvailableVirtual,
            ExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    // DXGI reports dedicated memory as SIZE_T, including cards with more than 4 GiB.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDescription
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint Vendor,
            Device,
            Subsystem,
            Revision;
        public nuint DedicatedVideo,
            DedicatedSystem,
            SharedSystem;
        public long Luid;
        public uint Flags;
    }

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid id, out IFactory factory);

    [
        ComImport,
        Guid("770aae78-f26f-4dba-a829-253c83d1b387"),
        InterfaceType(ComInterfaceType.InterfaceIsIUnknown)
    ]
    private interface IFactory
    {
        void _VtblGap1_9(); // IDXGIObject and IDXGIFactory

        [PreserveSig]
        int EnumAdapters1(uint index, out IAdapter adapter);
    }

    [
        ComImport,
        Guid("29038f61-3839-4626-91fd-086879011a05"),
        InterfaceType(ComInterfaceType.InterfaceIsIUnknown)
    ]
    private interface IAdapter
    {
        void _VtblGap1_4(); // IDXGIObject

        [PreserveSig]
        int EnumOutputs(uint index, out IOutput output);
        void _VtblGap2_2(); // IDXGIAdapter::GetDesc, CheckInterfaceSupport

        [PreserveSig]
        int GetDesc1(out AdapterDescription description);
    }

    [
        ComImport,
        Guid("ae02eedb-c735-4690-8d52-5a8dc20213aa"),
        InterfaceType(ComInterfaceType.InterfaceIsIUnknown)
    ]
    private interface IOutput
    {
        void _VtblGap1_4(); // IDXGIObject

        [PreserveSig]
        int GetDesc(out OutputDescription description);
    }
}
