using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GlassBar;

// Windows 11 radio management service. This desktop COM interface is optional.
// Fall back to the Settings page rather than emulating flight mode with two radios.
internal static class FlightMode
{
    internal const string Settings = "ms-settings:network-airplanemode";

    [
        ComImport,
        Guid("DB3AFBFB-08E6-46C6-AA70-BF9A34C30AB7"),
        InterfaceType(ComInterfaceType.InterfaceIsIUnknown)
    ]
    private interface IRadioManager
    {
        void IsRMSupported(out uint state);
        void GetUIRadioInstances(out nint instances);
        void GetSystemRadioState(out int enabled, out int hardware, out uint reason);
        void SetSystemRadioState(int enabled);
    }

    private static bool Access(bool toggle)
    {
        var type = Type.GetTypeFromCLSID(new Guid("581333F6-28DB-41BE-BC7A-FF201F12F3F6"), true)!;
        var service = (IRadioManager)Activator.CreateInstance(type)!;
        try
        {
            service.GetSystemRadioState(out int enabled, out _, out _);
            if (toggle)
            {
                service.SetSystemRadioState(enabled == 0 ? 1 : 0);
                service.GetSystemRadioState(out enabled, out _, out _);
            }
            return enabled == 0;
        }
        finally
        {
            Marshal.ReleaseComObject(service);
        }
    }

    internal static bool? Read()
    {
        try
        {
            return Access(false);
        }
        catch (Exception)
        {
            try
            {
                return
                    Registry.GetValue(
                        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\RadioManagement\SystemRadioState",
                        "",
                        null
                    )
                        is int state
                    ? state != 0
                    : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    internal static bool Toggle() => Access(true);
}
