using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;

namespace GlassBar;

internal sealed record Network(
    Guid Adapter,
    string Name,
    string Hex,
    string Profile,
    int Signal,
    bool Secure,
    bool Connected,
    int Auth,
    int Cipher,
    bool Connectable
)
{
    internal (Guid, string, int) Key => (Adapter, Hex, Auth);

    internal bool IsConnectedOn(IEnumerable<Network> snapshot) =>
        snapshot.Any(x => x.Key == Key && x.Connected);

    internal string Status =>
        (Connected ? L.T("Подключено") + " · " : "")
        + (Secure ? L.T("Защищено") : L.T("Открытая сеть"))
        + " · "
        + Signal
        + "%";
    internal bool Supported =>
        Profile.Length > 0 || !Secure || (Auth is 4 or 7 or 9 && Cipher == 4);
}

internal sealed class Wifi : IDisposable
{
    internal static string SettingsFor(Exception error) =>
        error is Win32Exception { NativeErrorCode: 5 }
            ? "ms-settings:privacy-location"
            : "ms-settings:network-wifi";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Adapter
    {
        public Guid Id;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Name;
        public int State;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Available
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Profile;
        public uint Size;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] Ssid;
        public int Bss,
            Count,
            Connectable,
            Reason,
            NumberOfPhys;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public int[] Phys;
        public int More,
            Signal,
            Secure,
            Auth,
            Cipher,
            Flags,
            Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Connection
    {
        public int Mode;
        public string Profile;
        public nint Ssid,
            Bssids;
        public int Bss,
            Flags;
    }

    [DllImport("wlanapi")]
    private static extern int WlanOpenHandle(
        int version,
        nint reserved,
        out int negotiated,
        out nint client
    );

    [DllImport("wlanapi")]
    private static extern int WlanCloseHandle(nint client, nint reserved);

    [DllImport("wlanapi")]
    private static extern int WlanEnumInterfaces(nint client, nint reserved, out nint list);

    [DllImport("wlanapi")]
    private static extern int WlanGetAvailableNetworkList(
        nint client,
        ref Guid adapter,
        int flags,
        nint reserved,
        out nint list
    );

    [DllImport("wlanapi")]
    private static extern void WlanFreeMemory(nint address);

    [DllImport("wlanapi")]
    private static extern int WlanConnect(
        nint client,
        ref Guid adapter,
        ref Connection connection,
        nint reserved
    );

    [DllImport("wlanapi")]
    private static extern int WlanDisconnect(nint client, ref Guid adapter, nint reserved);

    [DllImport("wlanapi")]
    private static extern int WlanScan(
        nint client,
        ref Guid adapter,
        nint ssid,
        nint ies,
        nint reserved
    );

    private nint client;

    internal Wifi() => Check(WlanOpenHandle(2, 0, out _, out client));

    private static void Check(int result)
    {
        if (result != 0)
            throw new Win32Exception(result);
    }

    private static T[] ReadList<T>(nint address)
        where T : struct
    {
        try
        {
            var count = Marshal.ReadInt32(address);
            return Enumerable
                .Range(0, count)
                .Select(i => Marshal.PtrToStructure<T>(address + 8 + i * Marshal.SizeOf<T>()))
                .ToArray();
        }
        finally
        {
            WlanFreeMemory(address);
        }
    }

    internal Network[] List(bool scan)
    {
        Check(WlanEnumInterfaces(client, 0, out var raw));
        var result = new List<Network>();
        foreach (var adapter in ReadList<Adapter>(raw))
        {
            Guid id = adapter.Id;
            if (scan)
                Check(WlanScan(client, ref id, 0, 0, 0));
            Check(WlanGetAvailableNetworkList(client, ref id, 0, 0, out var data));
            foreach (var n in ReadList<Available>(data))
            {
                if (n.Size == 0 || n.Size > 32)
                    continue;
                result.Add(
                    new(
                        id,
                        Encoding.UTF8.GetString(n.Ssid, 0, (int)n.Size),
                        Convert.ToHexString(n.Ssid, 0, (int)n.Size),
                        n.Profile,
                        n.Signal,
                        n.Secure != 0,
                        (n.Flags & 1) != 0,
                        n.Auth,
                        n.Cipher,
                        n.Connectable != 0
                    )
                );
            }
        }
        return result
            .OrderByDescending(x => x.Connected)
            .ThenByDescending(x => x.Signal)
            .DistinctBy(x => (x.Adapter, x.Hex, x.Auth))
            .ToArray();
    }

    internal void Change(Network n, string password)
    {
        var id = n.Adapter;
        if (n.Connected)
        {
            Check(WlanDisconnect(client, ref id, 0));
            return;
        }
        string profile = n.Profile;
        if (profile.Length == 0)
        {
            XNamespace ns = "http://www.microsoft.com/networking/WLAN/profile/v1";
            XElement E(string key, params object[] values) => new(ns + key, values);
            var auth = n.Secure
                ? n.Auth switch
                {
                    4 => "WPAPSK",
                    7 => "WPA2PSK",
                    9 => "WPA3SAE",
                    _ => throw new NotSupportedException(),
                }
                : "open";
            var security = E(
                "security",
                E(
                    "authEncryption",
                    E("authentication", auth),
                    E("encryption", n.Secure ? "AES" : "none"),
                    E("useOneX", "false")
                )
            );
            if (n.Secure)
                security.Add(
                    E(
                        "sharedKey",
                        E(
                            "keyType",
                            password.Length == 64 && password.All(Uri.IsHexDigit)
                                ? "networkKey"
                                : "passPhrase"
                        ),
                        E("protected", "false"),
                        E("keyMaterial", password)
                    )
                );
            profile = E(
                    "WLANProfile",
                    E("name", n.Name),
                    E("SSIDConfig", E("SSID", E("hex", n.Hex))),
                    E("connectionType", "ESS"),
                    E("connectionMode", "manual"),
                    E("MSM", security)
                )
                .ToString(SaveOptions.DisableFormatting);
        }
        var config = new Connection
        {
            Mode = n.Profile.Length == 0 ? 1 : 0,
            Profile = profile,
            Bss = 1,
        };
        Check(WlanConnect(client, ref id, ref config, 0));
    }

    public void Dispose()
    {
        if (client != 0)
        {
            WlanCloseHandle(client, 0);
            client = 0;
        }
    }
}
