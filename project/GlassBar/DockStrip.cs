using GlassBar.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.UI.ViewManagement;

namespace GlassBar;

// Each strip owns its scroll offset. Super and the system buttons never move.
internal sealed class DockStrip
{
    internal Grid Root { get; } = new();
    private readonly ScrollViewer viewport;
    private readonly Button previous,
        next;
    private readonly StackPanel items;
    private readonly UISettings ui;
    private readonly bool icons;

    internal DockStrip(StackPanel items, bool icons, UISettings ui, Action changed)
    {
        this.items = items;
        this.icons = icons;
        this.ui = ui;
        items.SizeChanged += (_, _) => changed();
        viewport = new ScrollViewer
        {
            Content = items,
            HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            ZoomMode = ZoomMode.Disabled,
        };
        Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Root.ColumnDefinitions.Add(new ColumnDefinition());
        Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Button Arrow(int direction, string glyph, string label)
        {
            var button = Visual.Button(Visual.Icon(glyph, 10), label, () => Scroll(direction));
            button.Height = 30;
            button.Width = DockLayout.ArrowWidth;
            button.Padding = new Thickness(0);
            return button;
        }
        previous = Arrow(
            -1,
            "\uE76B",
            icons ? L.T("Предыдущие приложения") : L.T("Предыдущие виджеты")
        );
        next = Arrow(1, "\uE76C", icons ? L.T("Следующие приложения") : L.T("Следующие виджеты"));
        Grid.SetColumn(viewport, 1);
        Grid.SetColumn(next, 2);
        Root.Children.Add(previous);
        Root.Children.Add(viewport);
        Root.Children.Add(next);
        viewport.ViewChanged += (_, _) => Arrows();
        viewport.SizeChanged += (_, _) => Arrows();
        items.SizeChanged += (_, _) => Arrows();
        Root.PointerWheelChanged += (_, e) =>
        {
            var wheel = e.GetCurrentPoint(Root).Properties;
            if (wheel.IsHorizontalMouseWheel || viewport.ScrollableWidth <= 0)
                return;
            Scroll(-Math.Sign(wheel.MouseWheelDelta));
            e.Handled = true;
        };
    }

    private void Scroll(int direction)
    {
        double step = viewport.ViewportWidth;
        if (icons)
            step = Math.Max(1, Math.Round(step / 40)) * 40;
        viewport.ChangeView(
            Math.Clamp(viewport.HorizontalOffset + direction * step, 0, viewport.ScrollableWidth),
            null,
            null,
            Visual.Fast || !ui.AnimationsEnabled
        );
    }

    private void Arrows()
    {
        previous.IsEnabled = viewport.HorizontalOffset > .5;
        next.IsEnabled = viewport.HorizontalOffset + .5 < viewport.ScrollableWidth;
    }

    internal void Fit(double width)
    {
        bool overflow = width + .5 < items.DesiredSize.Width;
        previous.Visibility = next.Visibility = overflow
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (overflow && icons && width >= 38 + 2 * DockLayout.ArrowWidth)
        {
            // End on an icon boundary, including the 2 DIP spacing between icons.
            double count = Math.Floor((width - 2 * DockLayout.ArrowWidth + 2) / 40);
            width = count * 40 - 2 + 2 * DockLayout.ArrowWidth;
        }
        Root.Width = width;
        if (!overflow && viewport.HorizontalOffset > 0)
            viewport.ChangeView(0, null, null, true);
    }
}
