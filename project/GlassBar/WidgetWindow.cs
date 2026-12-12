using System.Drawing;
using GlassBar.Shell;
using Microsoft.UI.Xaml;

namespace GlassBar;

// Keep pointer capture on the original card until the drop. The preview
// doesn't activate or steal focus from the window below it.
internal sealed class WidgetWindow : Window
{
    private readonly nint hwnd;
    private readonly WidgetSlot slot;
    private readonly Controller owner;
    private Rect bounds;
    private Display? screen;
    private uint displayDpi;
    private bool suppressed;

    internal void CheckGame()
    {
        bool next = screen != null && owner.Suppress(screen);
        if (next == suppressed)
            return;
        suppressed = next;
        slot.SetVisible(!suppressed);
        UpdateVisibility();
    }

    private bool released,
        shown;

    internal WidgetWindow(
        Controller owner,
        WidgetDefinition item,
        GlassBar.WidgetSdk.IGlassWidget? preview = null
    )
    {
        this.owner = owner;
        Title = "GlassBar · " + L.T(item.Name);
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        Desktop.PrepareOverlay(AppWindow, hwnd);
        slot = new WidgetSlot(item, owner, DispatcherQueue, true, preview, preview != null);
        Content = slot.Root;
        slot.VisibilityChanged += UpdateVisibility;
        if (preview == null)
            slot.SetVisible(true);
        Apply();
        Closed += (_, _) =>
        {
            if (!released)
            {
                released = true;
                slot.Dispose();
                DispatcherQueue.TryEnqueue(() => owner.DockWidget(item.Id));
            }
        };
    }

    internal WidgetPosition Position => new(bounds.Left, bounds.Top);

    internal void Adopt() => slot.Adopt();

    internal GlassBar.WidgetSdk.IGlassWidget? Yield() => slot.Yield();

    internal void Apply()
    {
        Visual.Theme(slot.Root, owner.Config.Colors);
        slot.Theme(owner.Config.Colors);
    }

    internal bool OnScreen(IReadOnlyList<Display> displays)
    {
        var next = displays.FirstOrDefault(d =>
            bounds.Left >= d.Bounds.Left
            && bounds.Top >= d.Bounds.Top
            && bounds.Right <= d.Bounds.Right
            && bounds.Bottom <= d.Bounds.Bottom
        );
        if (next == null)
            return false;
        Desktop.GetDpiForMonitor(next.Monitor, 0, out uint dpi, out _);
        bool sameDpi = next.Monitor == screen?.Monitor && displayDpi == dpi;
        screen = next;
        return sameDpi;
    }

    internal Point Offset(Point p) => new(p.X - bounds.Left, p.Y - bounds.Top);

    internal void Move(Point cursor, Point offset)
    {
        screen = owner.Displays.FirstOrDefault(d =>
            cursor.X >= d.Bounds.Left
            && cursor.X < d.Bounds.Right
            && cursor.Y >= d.Bounds.Top
            && cursor.Y < d.Bounds.Bottom
        ) ?? owner.Displays.First(d => d.Primary);
        Desktop.GetDpiForMonitor(screen.Monitor, 0, out uint dpi, out _);
        displayDpi = dpi;
        double scale = Math.Max(96, dpi) / 96d;
        slot.Root.Measure(new Windows.Foundation.Size(double.PositiveInfinity, 52));
        double width =
            slot.Item.Id == "glassbar.music"
                ? 360
                : Math.Clamp(Math.Ceiling(slot.Root.DesiredSize.Width) + 6, 122, 460);
        int w = (int)Math.Round(width * scale),
            h = (int)Math.Round(52 * scale);
        var b = screen.Bounds;
        int x = Math.Clamp(
            cursor.X - (offset.X < 0 ? w / 3 : offset.X),
            b.Left,
            Math.Max(b.Left, b.Right - w)
        );
        int y = Math.Clamp(
            cursor.Y - (offset.Y < 0 ? h / 2 : offset.Y),
            b.Top,
            Math.Max(b.Top, b.Bottom - h)
        );
        bool resized = w != bounds.Width || h != bounds.Height;
        bounds = new Rect
        {
            Left = x,
            Top = y,
            Right = x + w,
            Bottom = y + h,
        };
        Desktop.SetWindowPos(hwnd, -1, x, y, w, h, 0x10 | (resized ? 0x20u : 0));
        if (resized)
        {
            var diameter = (int)Math.Round(34 * scale);
            var region = Desktop.CreateRoundRectRgn(
                -2,
                -2,
                w + 3,
                h + 3,
                diameter + 4,
                diameter + 4
            );
            if (Desktop.SetWindowRgn(hwnd, region, true) == 0)
                Desktop.DeleteObject(region);
        }
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        if (released || bounds.Width == 0)
            return;
        if (suppressed || slot.Root.Visibility == Visibility.Collapsed)
        {
            if (shown)
                AppWindow.Hide();
            shown = false;
            return;
        }
        if (!shown)
        {
            shown = true;
            AppWindow.Show(false);
            Desktop.ConfigureGlassFrame(hwnd);
        }
    }

    internal void Release()
    {
        if (released)
            return;
        released = true;
        slot.Dispose();
        Close();
    }
}
