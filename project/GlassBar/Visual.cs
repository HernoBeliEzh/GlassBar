using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace GlassBar;

internal static class Visual
{
    internal static QualityLevel Quality { get; set; } = QualityLevel.Perfect;
    internal static bool Fast => Quality == QualityLevel.Fast;

    internal static Color Color(string hex) =>
        Windows.UI.Color.FromArgb(
            Convert.ToByte(hex.Substring(1, 2), 16),
            Convert.ToByte(hex.Substring(3, 2), 16),
            Convert.ToByte(hex.Substring(5, 2), 16),
            Convert.ToByte(hex.Substring(7, 2), 16)
        );

    internal static SolidColorBrush Brush(string hex) => new(Color(hex));

    internal static ElementTheme Mode(Palette p) =>
        Color(p.Ink).R > 160 ? ElementTheme.Dark : ElementTheme.Light;

    internal static LinearGradientBrush Glass(Palette p, bool dock = false)
    {
        var c = Color(p.Glass);
        byte Light(byte value) => (byte)(value + (255 - value) * (dock ? .115 : .17));
        var g = new LinearGradientBrush
        {
            StartPoint = new(0, 0),
            EndPoint = new(dock ? 0 : .28, 1),
        };
        g.GradientStops.Add(
            new GradientStop
            {
                Offset = 0,
                Color = Windows.UI.Color.FromArgb(c.A, Light(c.R), Light(c.G), Light(c.B)),
            }
        );
        g.GradientStops.Add(new GradientStop { Offset = .47, Color = c });
        g.GradientStops.Add(
            new GradientStop
            {
                Offset = 1,
                Color = Windows.UI.Color.FromArgb((byte)(c.A * .9), c.R, c.G, c.B),
            }
        );
        if (dock)
        {
            // Keep the reflection continuous from cap to cap on wide monitors.
            g.GradientStops[1].Offset = .32;
            g.GradientStops[2].Offset = .86;
            g.GradientStops.Add(
                new GradientStop
                {
                    Offset = 1,
                    Color = Windows.UI.Color.FromArgb(c.A, Light(c.R), Light(c.G), Light(c.B)),
                }
            );
        }
        return g;
    }

    internal static LinearGradientBrush GlassInset(Palette p)
    {
        bool dark = Mode(p) == ElementTheme.Dark;
        var brush = new LinearGradientBrush { StartPoint = new(.03, 0), EndPoint = new(.97, 1) };
        var tint = Color(p.Accent);
        tint.A = dark ? (byte)37 : (byte)50;
        brush.GradientStops.Add(
            new GradientStop { Color = Color(dark ? "#32FFFFFF" : "#6AFFFFFF") }
        );
        brush.GradientStops.Add(new GradientStop { Color = tint, Offset = .78 });
        brush.GradientStops.Add(
            new GradientStop { Color = Color(dark ? "#1AFFFFFF" : "#35FFFFFF"), Offset = 1 }
        );
        return brush;
    }

    internal static void SliderTheme(Slider slider, Palette theme)
    {
        foreach (
            var key in new[]
            {
                "SliderTrackValueFill",
                "SliderTrackValueFillPointerOver",
                "SliderTrackValueFillPressed",
                "SliderThumbBackground",
                "SliderThumbBackgroundPointerOver",
                "SliderThumbBackgroundPressed",
            }
        )
            slider.Resources[key] = Brush(theme.Accent);
    }

    internal static StackPanel Row(double gap = 4) =>
        new()
        {
            Orientation = Orientation.Horizontal,
            Spacing = gap,
            VerticalAlignment = VerticalAlignment.Center,
        };

    internal static LinearGradientBrush LineRim(Palette theme)
    {
        var rim = Color(theme.Rim);
        var brush = new LinearGradientBrush { StartPoint = new(.5, 0), EndPoint = new(.5, 1) };
        void Stop(double at, double strength)
        {
            var tint = rim;
            tint.A = (byte)(rim.A * strength);
            brush.GradientStops.Add(new GradientStop { Offset = at, Color = tint });
        }
        Stop(0, .66);
        Stop(.38, .40);
        Stop(.78, .28);
        Stop(1, .40);
        return brush;
    }

    internal static LinearGradientBrush LineGlow()
    {
        var brush = new LinearGradientBrush { StartPoint = new(0, .5), EndPoint = new(1, .5) };
        void Light(double t, string hex) =>
            brush.GradientStops.Add(new GradientStop { Offset = t, Color = Color(hex) });
        Light(0, "#00FFFFFF");
        Light(.09, "#BCFFFFFF");
        Light(.38, "#41FFFFFF");
        Light(.62, "#18FFFFFF");
        Light(.89, "#9EFFFFFF");
        Light(1, "#00FFFFFF");
        return brush;
    }

    internal static StackPanel Column(double gap = 8) => new() { Spacing = gap };

    internal static TextBlock Text(string value, double size = 14) =>
        new()
        {
            Text = value,
            FontSize = size,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };

    internal static FontIcon Icon(string glyph, double size = 16) =>
        new()
        {
            Glyph = glyph,
            FontSize = size,
            FontFamily = new FontFamily("Segoe Fluent Icons"),
        };

    internal static Button Button(object content, string label, Action? clicked = null)
    {
        var b = new Button
        {
            Template = (ControlTemplate)Application.Current.Resources["GlassButton"],
            Content = content,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(7, 4, 7, 4),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent),
        };
        // WinUI's stock Button caches the old foreground after a live theme switch.
        // Share one mutable brush per themed subtree, except for explicit widget colours.
        b.Loaded += (_, _) =>
        {
            if (b.ReadLocalValue(Control.ForegroundProperty) != DependencyProperty.UnsetValue)
                return;
            for (DependencyObject? v = b; v != null; v = VisualTreeHelper.GetParent(v))
            {
                if (v is FrameworkElement f && f.Resources.ContainsKey("GlassBarInk"))
                {
                    b.Foreground = (Brush)f.Resources["GlassBarInk"];
                    break;
                }
            }
        };
        AutomationProperties.SetName(b, label);
        if (content is not string text || text != label)
            ToolTipService.SetToolTip(b, label);
        if (clicked != null)
            b.Click += (_, _) => clicked();
        return b;
    }

    internal static void Theme(FrameworkElement element, Palette p)
    {
        element.RequestedTheme = Mode(p);
        void Update(string key, string hex)
        {
            if (
                element.Resources.ContainsKey(key)
                && element.Resources[key] is SolidColorBrush current
            )
                current.Color = Color(hex);
            else
                element.Resources[key] = Brush(hex);
        }
        Update("AccentFillColorDefaultBrush", p.Accent);
        Update("SystemControlHighlightAccentBrush", p.Accent);
        Update("TextControlBorderBrushFocused", p.Accent);
        Update("GlassBarInk", p.Ink);
        Update("TextFillColorPrimaryBrush", p.Ink);
    }

    internal static void RecolorPopup(FrameworkElement content, Palette palette)
    {
        for (
            DependencyObject? node = content;
            node != null;
            node = VisualTreeHelper.GetParent(node)
        )
        {
            if (node is FlyoutPresenter presenter)
            {
                presenter.Background = Glass(palette);
                presenter.BorderBrush = Brush(palette.Rim);
                presenter.Foreground = Brush(palette.Ink);
                presenter.RequestedTheme = Mode(palette);
                break;
            }
        }
    }

    internal static Style FlyoutStyle(Palette p)
    {
        var style = new Style(typeof(FlyoutPresenter));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Glass(p)));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Brush(p.Ink)));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Brush(p.Rim)));
        style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(16)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(16)));
        // Each page owns its scroll viewer. The default presenter adds another
        // vertical bar over the rightmost controls on systems with always-on scrollbars.
        style.Setters.Add(
            new Setter(
                Control.TemplateProperty,
                (ControlTemplate)Application.Current.Resources["GlassMenuPresenter"]
            )
        );
        style.Setters.Add(new Setter(FrameworkElement.RequestedThemeProperty, Mode(p)));
        return style;
    }

    internal static Flyout Flyout(FrameworkElement content, Palette p)
    {
        Theme(content, p);
        return new Flyout
        {
            Content = content,
            FlyoutPresenterStyle = FlyoutStyle(p),
            SystemBackdrop = Quality == QualityLevel.Perfect ? new DesktopAcrylicBackdrop() : null,
            Placement = Microsoft
                .UI
                .Xaml
                .Controls
                .Primitives
                .FlyoutPlacementMode
                .TopEdgeAlignedLeft,
            ShouldConstrainToRootBounds = false,
        };
    }

    internal static async Task AppIcon(AppEntry entry, Grid root)
    {
        var image = await Icons.Load(entry);
        if (image != null)
        {
            root.Children.Clear();
            root.Children.Add(new Image { Source = image, Stretch = Stretch.Uniform });
        }
    }

    internal static Grid AppIcon(AppEntry entry, double size)
    {
        var icon = new Grid { Width = size, Height = size };
        icon.Children.Add(Icon(entry.Id == Preferences.Explorer ? "\uE8B7" : "\uECAA", size * .78));
        _ = AppIcon(entry, icon);
        return icon;
    }

    internal static void OpenUri(string uri) =>
        System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true }
        );
}
