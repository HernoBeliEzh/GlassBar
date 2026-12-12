using System.Management;
using System.Runtime.InteropServices;
using GlassBar.Shell;

namespace GlassBar;

// All WMI and DDC/CI calls run off the UI thread, only while the flyout is in use.
internal static class Brightness
{
    internal static int? Level(Display display, int? requested = null)
    {
        try
        {
            using var query = new ManagementObjectSearcher(
                @"root\wmi",
                "SELECT * FROM WmiMonitorBrightness WHERE Active = TRUE"
            );
            using var results = query.Get();
            foreach (ManagementObject panel in results)
                using (panel)
                {
                    string instance = (string)panel["InstanceName"];
                    int suffix = instance.LastIndexOf('_');
                    string key = (suffix < 0 ? instance : instance[..suffix]).Replace('\\', '#');
                    if (!display.Id.Contains(key + "#", StringComparison.OrdinalIgnoreCase))
                        continue;
                    using var methods = new ManagementObjectSearcher(
                        @"root\wmi",
                        "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE"
                    );
                    using var setters = methods.Get();
                    foreach (ManagementObject device in setters)
                        using (device)
                        {
                            if (
                                !instance.Equals(
                                    device["InstanceName"] as string,
                                    StringComparison.OrdinalIgnoreCase
                                )
                            )
                                continue;
                            if (requested == null)
                                return (byte)panel["CurrentBrightness"];
                            byte value = (byte)Math.Clamp(requested.Value, 0, 100);
                            var status = device.InvokeMethod(
                                "WmiSetBrightness",
                                new object[] { 0u, value }
                            );
                            return Convert.ToUInt32(status) == 0 ? value : null;
                        }
                }
        }
        catch (Exception)
        { /* Many external monitors only support DDC/CI. */
        }
        return Physical(display.Monitor, requested);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Monitor
    {
        public nint Handle;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Name;
    }

    [DllImport("dxva2")]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint h, out uint count);

    [DllImport("dxva2")]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(
        nint h,
        uint count,
        [Out] Monitor[] monitors
    );

    [DllImport("dxva2")]
    private static extern bool DestroyPhysicalMonitors(uint count, Monitor[] monitors);

    [DllImport("dxva2")]
    private static extern bool GetMonitorBrightness(
        nint h,
        out uint min,
        out uint current,
        out uint max
    );

    [DllImport("dxva2")]
    private static extern bool SetMonitorBrightness(nint h, uint value);

    [DllImport("dxva2")]
    private static extern bool GetMonitorCapabilities(
        nint h,
        out uint features,
        out uint temperatures
    );

    private static int? Physical(nint h, int? requested)
    {
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(h, out uint count) || count != 1)
            return null;
        Monitor[] panels = new Monitor[1];
        if (!GetPhysicalMonitorsFromHMONITOR(h, 1, panels))
            return null;
        try
        {
            var handle = panels[0].Handle;
            if (
                !GetMonitorCapabilities(handle, out uint caps, out _)
                || (caps & 2) == 0
                || !GetMonitorBrightness(handle, out uint min, out uint current, out uint max)
                || min >= max
                || current < min
                || current > max
            )
                return null;
            if (requested == null)
                return (int)Math.Round((current - min) * 100d / (max - min));
            var level = Math.Clamp(requested.Value, 0, 100);
            return SetMonitorBrightness(
                handle,
                min + (uint)Math.Round((max - min) * (level / 100d))
            )
                ? level
                : null;
        }
        finally
        {
            DestroyPhysicalMonitors(1, panels);
        }
    }
}
