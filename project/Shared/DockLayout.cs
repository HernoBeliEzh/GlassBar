namespace GlassBar.Shell;

internal static class DockLayout
{
    internal const double Height = 42,
        HandleWidth = 320,
        HandleHeight = 9,
        Bow = 17,
        BottomGap = 9,
        TopGap = 4;

    internal static TimeSpan NextMinute(DateTime now) =>
        TimeSpan.FromTicks(TimeSpan.TicksPerMinute - now.Ticks % TimeSpan.TicksPerMinute);

    internal static double WidthLimit(double screenWidth, int widthPercent) =>
        screenWidth >= 700 ? screenWidth * widthPercent / 100d : screenWidth - 32;

    internal const double CompactSearch = 32,
        ArrowWidth = 18;

    // The caller has already reserved the two ends of the dock. Give widgets
    // their natural size if possible, keeping at least one reachable app.
    internal static (double Apps, double Search, double Widgets) Allocate(
        double available,
        double apps,
        double search,
        double widgets
    )
    {
        available = Math.Max(0, available);
        if (apps + search + widgets > available)
            search = Math.Min(search, CompactSearch);
        search = Math.Min(available, search);
        available -= search;
        double minimum = Math.Min(apps, 38 + 2 * ArrowWidth);
        widgets = Math.Min(widgets, Math.Max(available / 2, available - minimum));
        apps = Math.Min(apps, available - widgets);
        return (apps, search, widgets);
    }

    internal static Rect Place(
        Rect reserved,
        double scale,
        double contentWidth,
        double height = Height,
        double gap = BottomGap,
        int widthPercent = 78
    )
    {
        double screenWidth = reserved.Width / scale;
        double limit = WidthLimit(screenWidth, widthPercent);
        int width = Math.Clamp(
            (int)Math.Ceiling(Math.Min(contentWidth, limit) * scale),
            1,
            reserved.Width
        );
        int left = reserved.Left + (reserved.Width - width) / 2;
        int bottom = reserved.Bottom - (int)Math.Round(gap * scale);
        return new Rect
        {
            Left = left,
            Right = left + width,
            Top = bottom - (int)Math.Round(height * scale),
            Bottom = bottom,
        };
    }

    internal static Rect Handle(
        Rect display,
        double scale,
        double lineWidth = HandleWidth,
        double lineHeight = HandleHeight
    )
    {
        int width = Math.Min(display.Width, (int)Math.Round(lineWidth * scale));
        int left = display.Left + (display.Width - width) / 2;
        return new Rect
        {
            Left = left,
            Right = left + width,
            Top = display.Bottom - (int)Math.Round(lineHeight * scale),
            Bottom = display.Bottom,
        };
    }

    internal static double Arch(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    internal static double Rise(ReadOnlySpan<double> bands, double t)
    {
        if (bands.Length < 2 || t <= 0 || t >= 1)
            return 0;
        var index = t * (bands.Length - 1);
        int i = Math.Min((int)index, bands.Length - 2);
        return bands[i] + (bands[i + 1] - bands[i]) * Arch(index - i);
    }

    internal static bool OverHandle(
        Rect bounds,
        int x,
        int y,
        ReadOnlySpan<double> bands = default,
        double scale = 1
    )
    {
        if (x < bounds.Left || x >= bounds.Right || y >= bounds.Bottom)
            return false;
        // The native hit region includes a little extra room for antialiasing.
        // Only expand if the cursor pixel's center is on the visible capsule.
        double radius = Math.Min(bounds.Height, bounds.Width) * .5;
        double dx = Math.Max(0, radius - .5 - Math.Min(x - bounds.Left, bounds.Right - 1 - x));
        double at = x + .5 - bounds.Left - radius;
        double rise = scale * Rise(bands, at / Math.Max(1, bounds.Width - 2 * radius));
        // The bottom edge and the two semicircles stay fixed.
        double dy = Math.Min(0, y + .5 - (bounds.Top + bounds.Height * .5) + rise);
        if (dx > 0)
            dy = y + .5 - (bounds.Top + bounds.Height * .5);
        return dx * dx + dy * dy <= radius * radius;
    }

    internal static nint Route(
        nint monitor,
        IReadOnlyList<Display> displays,
        Func<Display, PanelMode> mode
    )
    {
        var owner = displays.FirstOrDefault(x => x.Monitor == monitor);
        if (owner != null && mode(owner) != PanelMode.None)
            return owner.Monitor;
        var primary = displays.FirstOrDefault(x => x.Primary && mode(x) == PanelMode.Glass);
        return primary?.Monitor
            ?? displays.FirstOrDefault(x => mode(x) == PanelMode.Glass)?.Monitor
            ?? 0;
    }
}
