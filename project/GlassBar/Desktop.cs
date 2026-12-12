using System.Runtime.InteropServices;
using System.Text;
using GlassBar.Shell;
using Microsoft.UI.Windowing;

namespace GlassBar;

internal static class Desktop
{
    [DllImport("user32")]
    internal static extern bool EnumChildWindows(
        nint hwnd,
        ShellNative.EnumWindow callback,
        nint param
    );

    internal delegate nint Subclass(nint hwnd, uint msg, nuint wp, nint lp, nuint id, nuint data);
    internal delegate void WinEvent(
        nint hook,
        uint type,
        nint hwnd,
        int obj,
        int child,
        uint thread,
        uint time
    );

    [DllImport("comctl32")]
    internal static extern bool SetWindowSubclass(nint hwnd, Subclass fn, nuint id, nuint data);

    [DllImport("comctl32")]
    internal static extern bool RemoveWindowSubclass(nint hwnd, Subclass fn, nuint id);

    [DllImport("comctl32")]
    internal static extern nint DefSubclassProc(nint hwnd, uint message, nuint wp, nint lp);

    [DllImport("user32")]
    internal static extern nint SetWinEventHook(
        uint min,
        uint max,
        nint module,
        WinEvent callback,
        uint process,
        uint thread,
        uint flags
    );

    [DllImport("user32")]
    internal static extern bool UnhookWinEvent(nint hook);

    [DllImport("user32")]
    internal static extern nint GetForegroundWindow();

    [DllImport("user32")]
    internal static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32")]
    internal static extern bool IsIconic(nint hwnd);

    [DllImport("user32")]
    internal static extern bool IsZoomed(nint hwnd);

    [DllImport("dwmapi", EntryPoint = "DwmGetWindowAttribute")]
    internal static extern int FrameBounds(nint hwnd, uint attribute, out Rect rect, uint size);

    [DllImport("user32")]
    internal static extern bool GetWindowRect(nint hwnd, out Rect rect);

    [DllImport("user32")]
    internal static extern nint GetWindow(nint hwnd, uint cmd);

    [DllImport("user32")]
    internal static extern nint GetWindowLongPtrW(nint hwnd, int index);

    [DllImport("user32")]
    internal static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);

    [DllImport("user32")]
    internal static extern uint GetWindowThreadProcessId(nint hwnd, out int process);

    [DllImport("user32", CharSet = CharSet.Unicode)]
    internal static extern int GetWindowText(nint hwnd, StringBuilder text, int count);

    [DllImport("user32")]
    internal static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("shcore")]
    internal static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);

    [DllImport("user32")]
    internal static extern bool SetWindowPos(
        nint hwnd,
        nint after,
        int x,
        int y,
        int width,
        int height,
        uint flags
    );

    [DllImport("gdi32")]
    internal static extern nint CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);

    [DllImport("gdi32")]
    internal static extern bool DeleteObject(nint handle);

    [DllImport("user32")]
    internal static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);

    [DllImport("dwmapi")]
    private static extern int DwmSetWindowAttribute(
        nint hwnd,
        uint attribute,
        in int value,
        uint size
    );

    [StructLayout(LayoutKind.Sequential)]
    private struct BlurBehind
    {
        internal int Flags,
            Enable;
        internal nint Region;
        internal int Transition;
    }

    [DllImport("dwmapi")]
    private static extern int DwmEnableBlurBehindWindow(nint hwnd, in BlurBehind blur);

    internal static void PrepareOverlay(AppWindow app, nint hwnd)
    {
        var presenter = (OverlappedPresenter)app.Presenter;
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        // The borderless presenter can retain WS_DLGFRAME outside XAML.
        const long frameStyles = 0x00C00000L | 0x00040000L | 0x00080000L;
        long style = GetWindowLongPtrW(hwnd, -16);
        SetWindowLongPtrW(hwnd, -16, (nint)((style & ~frameStyles) | 0x80000000L));
        SetWindowLongPtrW(
            hwnd,
            -20,
            (nint)((GetWindowLongPtrW(hwnd, -20).ToInt64() & ~0x40000L) | 0x80)
        );
        // Explorer can be unavailable during a shell restart. WS_EX_TOOLWINDOW
        // below also excludes the dock from Alt+Tab.
        try
        {
            app.IsShownInSwitchers = false;
        }
        catch (Exception error) when (error is NotImplementedException or COMException) { }
        EnableHostBackdrop(hwnd);
    }

    internal static void EnableHostBackdrop(nint hwnd) =>
        DwmSetWindowAttribute(hwnd, 17, 1, sizeof(int)); // DWMWA_USE_HOSTBACKDROPBRUSH

    internal static void ConfigureGlassFrame(nint hwnd)
    {
        // The presenter can recreate the DWM frame on Show. Only the XAML
        // capsule should have an outline, including when the window is active.
        DwmSetWindowAttribute(hwnd, 2, 1, sizeof(int)); // DWMNCRP_DISABLED
        DwmSetWindowAttribute(hwnd, 33, 1, sizeof(int)); // DWMWCP_DONOTROUND
        DwmSetWindowAttribute(hwnd, 34, -2, sizeof(int)); // DWMWA_COLOR_NONE

        // Enable per-pixel alpha, with no rectangular DWM blur behind the
        // transparent corners. The masked acrylic supplies the actual blur.
        var blur = new BlurBehind
        {
            Flags = 3, // DWM_BB_ENABLE | DWM_BB_BLURREGION
            Enable = 1,
            Region = CreateRoundRectRgn(-2, -2, -1, -1, 0, 0),
        };
        DwmEnableBlurBehindWindow(hwnd, blur);
        DeleteObject(blur.Region);
    }

    [DllImport("dwmapi")]
    internal static extern int DwmGetWindowAttribute(
        nint hwnd,
        uint attribute,
        out int value,
        uint size
    );

    [DllImport("kernel32")]
    internal static extern nint OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32")]
    internal static extern bool CloseHandle(nint handle);

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    internal static extern bool QueryFullProcessImageName(
        nint process,
        uint flags,
        StringBuilder path,
        ref int length
    );

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    internal static extern int GetApplicationUserModelId(
        nint process,
        ref uint length,
        StringBuilder id
    );

    [DllImport("user32")]
    internal static extern bool LockWorkStation();

    [DllImport("powrprof", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool SetSuspendState(
        [MarshalAs(UnmanagedType.U1)] bool hibernate,
        [MarshalAs(UnmanagedType.U1)] bool force,
        [MarshalAs(UnmanagedType.U1)] bool disableWake
    );

    [DllImport("user32")]
    internal static extern bool GetCursorPos(out System.Drawing.Point point);

    internal static nint PresentationWindow(Display display)
    {
        bool IsShell(nint hwnd) =>
            ShellNative.Class(hwnd)
                is "WorkerW"
                    or "Progman"
                    or "Shell_TrayWnd"
                    or "Shell_SecondaryTrayWnd";
        var foreground = GetForegroundWindow();
        if (foreground == 0)
            return 0;
        if (ShellNative.MonitorFromWindow(foreground, 2) == display.Monitor)
            return IsShell(foreground) ? 0 : foreground;

        // A video can remain fullscreen while the user works on another display.
        nint top = 0;
        ShellNative.EnumWindows(
            (hwnd, param) =>
            {
                if (
                    !ShellNative.IsWindowVisible(hwnd)
                    || IsIconic(hwnd)
                    || ShellNative.MonitorFromWindow(hwnd, 2) != display.Monitor
                    || (GetWindowLongPtrW(hwnd, -20) & 0x80) != 0
                    || IsShell(hwnd)
                )
                    return true;
                DwmGetWindowAttribute(hwnd, 14, out var cloaked, 4);
                if (
                    cloaked != 0
                    || !GetWindowRect(hwnd, out var rect)
                    || rect.Width <= 0
                    || rect.Height <= 0
                    || rect.Right <= display.Bounds.Left
                    || rect.Left >= display.Bounds.Right
                    || rect.Bottom <= display.Bounds.Top
                    || rect.Top >= display.Bounds.Bottom
                )
                    return true;
                top = hwnd;
                return false;
            },
            0
        );
        return top;
    }
}
