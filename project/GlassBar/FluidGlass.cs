using GlassBar.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using ShapePath = Microsoft.UI.Xaml.Shapes.Path;

namespace GlassBar;

// Keep the outline and specular highlight on the same curve as the acrylic.
internal sealed class FluidGlass
{
    internal readonly Canvas Layer = new() { IsHitTestVisible = false, UseLayoutRounding = false };
    private readonly ShapePath pane = new() { StrokeThickness = .9, UseLayoutRounding = false };
    private readonly RadialGradientBrush shimmer = new()
    {
        MappingMode = BrushMappingMode.RelativeToBoundingBox,
    };
    private readonly ShapePath illumination = new() { UseLayoutRounding = false };
    private readonly PathFigure lightArea = new() { IsClosed = true, IsFilled = true };
    private readonly ArcSegment lightLeft = new() { SweepDirection = SweepDirection.Clockwise },
        lightRight = new() { SweepDirection = SweepDirection.Clockwise };
    private readonly LineSegment baseline = new();
    private readonly Edge lightTop = new();
    private double shine;
    private LinearGradientBrush dockFill = null!,
        lineFill = null!;
    private readonly LinearGradientBrush movingFill = new()
    {
        StartPoint = new(0, 0),
        EndPoint = new(0, 1),
    };
    private double lineAlpha;
    private readonly ShapePath glint = new() { StrokeThickness = .85, UseLayoutRounding = false };
    private readonly ShapePath lower = new() { StrokeThickness = .95, UseLayoutRounding = false };
    private readonly PathFigure lowerHighlight = new() { IsFilled = false };
    private readonly Edge reflectionBelow = new();
    private readonly PathFigure outline = new() { IsClosed = true, IsFilled = true };
    private readonly Edge top = new(),
        bottom = new(),
        reflection = new();
    private readonly ArcSegment right = new() { SweepDirection = SweepDirection.Clockwise };
    private readonly ArcSegment left = new() { SweepDirection = SweepDirection.Clockwise };

    internal FluidGlass()
    {
        for (int i = 0; i < 4; i++)
            movingFill.GradientStops.Add(new GradientStop());
        pane.Data = new PathGeometry { Figures = { outline } };
        top.AddTo(outline);
        outline.Segments.Add(right);
        bottom.AddTo(outline);
        outline.Segments.Add(left);
        reflection.AddTo(highlight);
        glint.Data = new PathGeometry { Figures = { highlight } };
        Layer.Children.Add(pane);
        illumination.Data = new PathGeometry { Figures = { lightArea } };
        lightTop.AddTo(lightArea);
        lightArea.Segments.Add(lightRight);
        lightArea.Segments.Add(baseline);
        lightArea.Segments.Add(lightLeft);
        illumination.Fill = shimmer;
        Layer.Children.Add(illumination);
        Layer.Children.Add(glint);
        reflectionBelow.AddTo(lowerHighlight);
        lower.Data = new PathGeometry { Figures = { lowerHighlight } };
        Layer.Children.Add(lower);
    }

    private readonly PathFigure highlight = new() { IsFilled = false };

    private sealed class Edge
    {
        private readonly LineSegment start = new(),
            end = new();
        private readonly BezierSegment up = new(),
            down = new();

        private readonly List<BezierSegment> peaks = [];
        private PathFigure parent = null!;
        private bool showingPeaks;

        internal void AddTo(PathFigure figure)
        {
            parent = figure;
            figure.Segments.Add(start);
            figure.Segments.Add(up);
            figure.Segments.Add(down);
            figure.Segments.Add(end);
        }

        internal void Draw(
            double a,
            double b,
            double x,
            double spread,
            double y,
            double lift,
            double[]? spectrum = null
        )
        {
            if (spectrum != null)
            {
                if (peaks.Count == 0)
                    for (int i = 1; i < spectrum.Length; i++)
                        peaks.Add(new BezierSegment());
                if (!showingPeaks)
                {
                    showingPeaks = true;
                    for (int i = 0; i < 4; i++)
                        parent.Segments.RemoveAt(0);
                    for (int i = 0; i < peaks.Count; i++)
                        parent.Segments.Insert(i, peaks[i]);
                }
                double step = (b - a) / peaks.Count;
                for (int i = 0; i < peaks.Count; i++)
                {
                    var path = peaks[i];
                    path.Point1 = new(a + step * (i + 1.0 / 3), y - spectrum[i]);
                    path.Point2 = new(a + step * (i + 2.0 / 3), y - spectrum[i + 1]);
                    path.Point3 = new(a + step * (i + 1), y - spectrum[i + 1]);
                }
                return;
            }
            if (showingPeaks)
            {
                showingPeaks = false;
                for (int i = 0; i < peaks.Count; i++)
                    parent.Segments.RemoveAt(0);
                parent.Segments.Insert(0, start);
                parent.Segments.Insert(1, up);
                parent.Segments.Insert(2, down);
                parent.Segments.Insert(3, end);
            }
            var from = x - Math.CopySign(Math.Min(spread, Math.Abs(x - a)), b - a);
            var to = x + Math.CopySign(Math.Min(spread, Math.Abs(x - b)), b - a);
            start.Point = new(from, y);
            up.Point1 = new((2 * from + x) / 3, y);
            up.Point2 = new((from + 2 * x) / 3, y - lift);
            up.Point3 = new(x, y - lift);
            down.Point1 = new((2 * x + to) / 3, y - lift);
            down.Point2 = new((x + 2 * to) / 3, y);
            down.Point3 = new(to, y);
            end.Point = new(b, y);
        }
    }

    internal void Theme(Palette theme, bool compact, Preferences config)
    {
        shine = config.Fast ? 0 : config.Shine / 100d;
        bool dark = Visual.Mode(theme) == ElementTheme.Dark;
        shimmer.GradientStops.Clear();
        void Glow(double offset, string hex) =>
            shimmer.GradientStops.Add(
                new GradientStop { Offset = offset, Color = Visual.Color(hex) }
            );
        Glow(0, dark ? "#43FFFFFF" : "#ABFFFFFF");
        Glow(.32, dark ? "#25E1EEFF" : "#57FFFFFF");
        Glow(.68, dark ? "#0CC3D5FF" : "#1AE5F7FF");
        Glow(1, "#00FFFFFF");
        var rim = Visual.Color(theme.Rim);
        if (Visual.Mode(theme) == ElementTheme.Dark)
            rim.A = config.ClearGlass ? (byte)92 : (byte)48;
        glint.Visibility = lower.Visibility = config.Fast
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (config.Fast)
        {
            pane.Fill = Visual.Brush(theme.Glass);
            pane.Stroke = new SolidColorBrush(rim);
            pane.Opacity = compact ? config.LineOpacity / 100d : 1;
            return;
        }
        lineAlpha = Math.Min(1, config.LineOpacity / 75d);
        pane.Opacity = compact ? lineAlpha : 1;
        pane.Stroke = compact ? Visual.LineRim(theme) : new SolidColorBrush(rim);
        var color = Visual.Color(theme.Glass);
        var tint = Visual.Color(theme.Accent);
        lineFill = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
        color.A = (byte)(config.LineOpacity * (config.ClearGlass ? 1 : 1.5));
        tint.A = (byte)(config.LineOpacity * (config.ClearGlass ? .25 : .9));
        lineFill.GradientStops.Add(new GradientStop { Color = Visual.Color("#70FFFFFF") });
        lineFill.GradientStops.Add(new GradientStop { Color = color, Offset = .35 });
        lineFill.GradientStops.Add(new GradientStop { Color = tint, Offset = .7 });
        lineFill.GradientStops.Add(
            new GradientStop { Color = Visual.Color("#58FFFFFF"), Offset = 1 }
        );
        dockFill = Visual.Glass(theme, true);
        // Without live blur, retain enough tint to read text over a busy desktop.
        dockFill.Opacity = config.LiveBlur
            ? config.Tint / 100d * (config.ClearGlass ? .76 : 1)
            : .79 + .21 * config.Tint / 100d;
        pane.Fill = compact ? lineFill : dockFill;
        glint.Stroke = lower.Stroke = Visual.LineGlow();
        lower.Opacity = compact
            ? (.24 + .52 * shine) * pane.Opacity
            : (config.ClearGlass ? .62 : .28) * shine;
        glint.Opacity = compact
            ? (.45 + .54 * shine) * pane.Opacity
            : (config.ClearGlass ? .94 : .62) * shine;
    }

    // The acrylic mask and XAML can be composed one frame apart. Use one XAML
    // silhouette while its edges move, cross-fading the backdrop at rest.
    internal void Transition(double open, double acrylic)
    {
        byte Blend(double a, double b) => (byte)Math.Round(a + (b - a) * open);
        pane.Opacity = lineAlpha + (1 - lineAlpha) * open;
        var tint = dockFill.GradientStops[1].Color;
        for (int i = 0; i < movingFill.GradientStops.Count; i++)
        {
            var start = lineFill.GradientStops[i];
            var end = dockFill.GradientStops[i];
            var stop = movingFill.GradientStops[i];
            stop.Offset = start.Offset + (end.Offset - start.Offset) * open;
            var a = start.Color;
            var b = end.Color;
            double alpha = Blend(a.A, b.A * dockFill.Opacity);
            double under = (255 - alpha) * .55 * (1 - acrylic);
            byte Channel(byte from, byte to, byte background) =>
                (byte)
                    Math.Round(
                        (alpha * Blend(from, to) + under * background) / Math.Max(1, alpha + under)
                    );
            stop.Color = Windows.UI.Color.FromArgb(
                (byte)(alpha + under),
                Channel(a.R, b.R, tint.R),
                Channel(a.G, b.G, tint.G),
                Channel(a.B, b.B, tint.B)
            );
        }
        pane.Fill = movingFill;
    }

    internal void Draw(
        double x,
        double y,
        double width,
        double height,
        double peak,
        double hover,
        double[]? spectrum
    )
    {
        double radius = (height - pane.StrokeThickness) / 2;
        double a = x + height / 2,
            b = x + width - height / 2;
        double topY = y + pane.StrokeThickness / 2,
            bottomY = topY + 2 * radius;
        if (radius <= 0 || b <= a)
            return;
        var center = (a + b) / 2;
        var pad = Math.Min(28, (b - a) / 3);
        double crest = hover > 0 ? Math.Clamp(peak, a + pad, b - pad) : center;
        double span = hover > 0 ? 135 : width;
        illumination.Opacity = spectrum == null ? Math.Clamp(hover / 3.2, 0, 1) * shine : 0;
        if (illumination.Opacity > 0)
        {
            lightArea.StartPoint = new(a, topY);
            lightTop.Draw(a, b, crest, span, topY, hover);
            lightLeft.Size = lightRight.Size = new Size(radius, radius);
            lightRight.Point = new(b, bottomY);
            baseline.Point = new(a, bottomY);
            lightLeft.Point = lightArea.StartPoint;
            shimmer.RadiusX = 180 / width;
            shimmer.RadiusY = 1.65;
            shimmer.Center = shimmer.GradientOrigin = new Point(
                Math.Clamp((peak - x) / width, 0, 1),
                .18
            );
        }
        outline.StartPoint = new(a, topY);
        top.Draw(a, b, crest, span, topY, hover, spectrum);
        right.Size = left.Size = new Size(radius, radius);
        right.Point = new(b, bottomY);
        bottom.Draw(b, a, center, width, bottomY, 0);
        left.Point = outline.StartPoint;
        if (glint.Visibility == Visibility.Collapsed)
            return;
        highlight.StartPoint = new(a, topY + 1);
        reflection.Draw(a, b, crest, span, topY + 1, hover, spectrum);
        if (lower.Visibility == Visibility.Visible)
        {
            lowerHighlight.StartPoint = new(a, bottomY - .82);
            reflectionBelow.Draw(a, b, center, width, bottomY - .82, 0);
        }
    }
}
