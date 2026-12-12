using System.Runtime.InteropServices;
using System.Windows.Forms;
using GlassBar.Shell;

internal static class WindowFixture
{
    [DllImport("user32")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out int process);

    [DllImport("user32")]
    private static extern bool GetWindowRect(nint hwnd, out Rect bounds);

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint hwnd, System.Text.StringBuilder text, int size);

    [DllImport("user32")]
    private static extern nint WindowFromPoint(System.Drawing.Point point);

    internal static bool HasFloatingDock(int process)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        var display = ShellNative.Displays().First(x => x.Primary);
        var screen = display.Bounds;
        bool found = false;
        ShellNative.EnumWindows(
            (hwnd, _) =>
            {
                GetWindowThreadProcessId(hwnd, out int pid);
                if (
                    pid != process
                    || !ShellNative.IsWindowVisible(hwnd)
                    || ShellNative.MonitorFromWindow(hwnd, 2) != display.Monitor
                )
                    return true;
                var title = new System.Text.StringBuilder(100);
                GetWindowText(hwnd, title, title.Capacity);
                if (title.ToString() != "GlassBar" || !GetWindowRect(hwnd, out var dock))
                    return true;
                int left = dock.Left - screen.Left,
                    right = screen.Right - dock.Right;
                bool Outside(int x, int y)
                {
                    var hit = WindowFromPoint(new System.Drawing.Point(x, y));
                    GetWindowThreadProcessId(hit, out var hitPid);
                    return hitPid != process;
                }
                found =
                    left > 0
                    && right > 0
                    && Math.Abs(left - right) <= 1
                    && dock.Bottom < screen.Bottom
                    && dock.Width > 0
                    && dock.Height > 0
                    && Outside(dock.Left - 1, (dock.Top + dock.Bottom) / 2)
                    && Outside(dock.Right, (dock.Top + dock.Bottom) / 2)
                    && Outside((dock.Left + dock.Right) / 2, dock.Bottom);
                return !found;
            },
            0
        );
        return found;
    }

    internal static void Run(string group)
    {
        var thread = new Thread(() =>
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            using var first = new Form
            {
                Text = "GlassBar test A",
                Width = 280,
                Height = 140,
            };
            using var second = new Form
            {
                Text = "GlassBar test B",
                Width = 280,
                Height = 140,
            };
            using var iconClicked = EventWaitHandle.OpenExisting(group + ".icon");
            using var tray = new NotifyIcon
            {
                Icon = System.Drawing.SystemIcons.Application,
                Text = "GlassBar tray fixture",
                Visible = true,
            };
            using var context = new EventWaitHandle(
                false,
                EventResetMode.AutoReset,
                group + ".context"
            );
            tray.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Right)
                    context.Set();
                if (e.Button == MouseButtons.Left)
                    iconClicked.Set();
            };
            using var fullscreen = EventWaitHandle.OpenExisting(group + ".fullscreen");
            using var finish = EventWaitHandle.OpenExisting(group + ".finish");
            using var timer = new System.Windows.Forms.Timer { Interval = 100 };
            timer.Tick += (_, _) =>
            {
                if (finish.WaitOne(0))
                    first.Close();
                else if (fullscreen.WaitOne(0))
                {
                    if (!second.IsDisposed)
                        second.Hide();
                    first.FormBorderStyle = FormBorderStyle.None;
                    first.Bounds = Screen.FromControl(first).Bounds;
                    first.TopMost = true;
                    first.Activate();
                }
            };
            first.Shown += (_, _) =>
            {
                second.Show();
                first.Hide();
                first.Show();
                timer.Start();
            };
            Application.Run(first);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }
}
