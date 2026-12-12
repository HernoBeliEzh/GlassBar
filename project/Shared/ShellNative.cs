using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace GlassBar.Shell;

internal enum PanelMode
{
    None,
    Glass,
    Windows,
}

[StructLayout(LayoutKind.Sequential)]
internal struct Rect
{
    public int Left,
        Top,
        Right,
        Bottom;
    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
}

internal sealed record Display(string Id, string Name, nint Monitor, Rect Bounds, bool Primary);

internal sealed record ShellSnapshot(
    string Token,
    int State,
    int? Multi,
    Dictionary<string, bool> Visibility
);

internal static class ShellNative
{
    internal static readonly string Folder = Environment.GetEnvironmentVariable("GLASSBAR_DATA")
        ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GlassBar"
        );
    internal static readonly string Journal = Path.Combine(Folder, "shell-session.json");
    private const string ExplorerAdvanced =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Bounds,
            Work;
        public int Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Name;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Name;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public int State;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Id;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BarData
    {
        public uint Size;
        public nint Window;
        public uint Callback,
            Edge;
        public Rect Rect;
        public nint Param;

        public static BarData For(nint hwnd) =>
            new() { Size = (uint)Marshal.SizeOf<BarData>(), Window = hwnd };
    }

    internal delegate bool EnumWindow(nint hwnd, nint param);
    private delegate bool EnumMonitor(nint monitor, nint dc, nint rect, nint param);

    [DllImport("user32")]
    internal static extern bool EnumWindows(EnumWindow callback, nint param);

    [DllImport("user32")]
    private static extern bool EnumDisplayMonitors(
        nint dc,
        nint rect,
        EnumMonitor callback,
        nint param
    );

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(
        string name,
        uint index,
        ref DisplayDevice device,
        uint flags
    );

    [DllImport("user32", CharSet = CharSet.Unicode)]
    internal static extern int GetClassName(nint hwnd, System.Text.StringBuilder text, int length);

    [DllImport("user32")]
    internal static extern nint MonitorFromWindow(nint hwnd, uint flags);

    [DllImport("user32")]
    internal static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32")]
    internal static extern bool ShowWindow(nint hwnd, int command);

    [DllImport("shell32")]
    internal static extern nuint SHAppBarMessage(uint message, ref BarData data);

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(
        nint hwnd,
        uint message,
        nuint wp,
        string lp,
        uint flags,
        uint timeout,
        out nuint result
    );

    [DllImport("user32", CharSet = CharSet.Unicode)]
    internal static extern uint RegisterWindowMessage(string name);

    internal static string Class(nint hwnd)
    {
        var buffer = new System.Text.StringBuilder(128);
        GetClassName(hwnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    internal static IReadOnlyList<Display> Displays()
    {
        var result = new List<Display>();
        EnumDisplayMonitors(
            0,
            0,
            (monitor, _, _, _) =>
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (!GetMonitorInfo(monitor, ref info))
                    return true;
                var device = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
                EnumDisplayDevices(info.Name, 0, ref device, 1);
                result.Add(
                    new(
                        string.IsNullOrEmpty(device.Id) ? info.Name : device.Id,
                        info.Name,
                        monitor,
                        info.Bounds,
                        (info.Flags & 1) != 0
                    )
                );
                return true;
            },
            0
        );
        return result.OrderByDescending(x => x.Primary).ToArray();
    }

    internal static Dictionary<nint, nint> NativeBars()
    {
        var result = new Dictionary<nint, nint>();
        EnumWindows(
            (hwnd, _) =>
            {
                if (Class(hwnd) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
                    result[MonitorFromWindow(hwnd, 2)] = hwnd;
                return true;
            },
            0
        );
        return result;
    }

    internal static T? Read<T>(string file) =>
        File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file)) : default;

    internal static void Save<T>(string file, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(
            temp,
            JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true })
        );
        File.Move(temp, file, true);
    }

    internal static ShellSnapshot Capture()
    {
        var data = BarData.For(0);
        var bars = NativeBars();
        using var key = Registry.CurrentUser.OpenSubKey(ExplorerAdvanced);
        return new(
            Guid.NewGuid().ToString("N"),
            (int)SHAppBarMessage(4, ref data),
            key?.GetValue("MMTaskbarEnabled") as int?,
            Displays()
                .Where(x => bars.ContainsKey(x.Monitor))
                .ToDictionary(x => x.Id, x => IsWindowVisible(bars[x.Monitor]))
        );
    }

    internal static void SetState(int state)
    {
        var data = BarData.For(0);
        if ((int)SHAppBarMessage(4, ref data) == state)
            return;
        data.Param = state;
        SHAppBarMessage(10, ref data);
    }

    internal static void SetMulti(int? value)
    {
        using var key = Registry.CurrentUser.OpenSubKey(ExplorerAdvanced, true);
        if (key == null || Equals(key.GetValue("MMTaskbarEnabled"), value))
            return;
        if (value.HasValue)
            key.SetValue("MMTaskbarEnabled", value.Value, RegistryValueKind.DWord);
        else
            key.DeleteValue("MMTaskbarEnabled", false);
        SendMessageTimeout((nint)0xffff, 0x1a, 0, "TraySettings", 2, 150, out _);
    }

    internal static void Restore(string? expected = null)
    {
        using var mutex = new Mutex(false, @"Local\GlassBar.ShellRestore");
        try
        {
            mutex.WaitOne();
        }
        catch (AbandonedMutexException) { }
        try
        {
            var snapshot = Read<ShellSnapshot>(Journal);
            if (snapshot == null || (expected != null && snapshot.Token != expected))
                return;
            SetMulti(snapshot.Multi);
            SetState(snapshot.State);
            var bars = NativeBars();
            foreach (var display in Displays())
                if (bars.TryGetValue(display.Monitor, out var bar))
                    ShowWindow(
                        bar,
                        snapshot.Visibility.GetValueOrDefault(
                            display.Id,
                            display.Primary || snapshot.Multi != 0
                        )
                            ? 8
                            : 0
                    );
            File.Delete(Journal);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }
}
