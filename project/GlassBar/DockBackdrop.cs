using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using SystemComposition = Windows.UI.Composition;

namespace GlassBar;

// Acrylic normally fills the entire HWND. Route its live brush through a
// capsule mask so the corners behind the XAML rim stay truly transparent.
internal sealed partial class DockBackdrop : SystemBackdrop, ICompositionSupportsSystemBackdrop
{
    private DesktopAcrylicController? acrylic;
    private ICompositionSupportsSystemBackdrop? window;
    private SystemComposition.CompositionRoundedRectangleGeometry? geometry;
    private SystemComposition.CompositionVisualSurface? surface;
    private Vector2 bounds,
        offset,
        box;
    private double[]? spectrum;
    private float factor,
        density;
    private readonly List<SystemComposition.CompositionLineGeometry> segments = [];
    private readonly List<SystemComposition.CompositionSpriteShape> strokes = [];
    private const int Pieces = 84;
    private SystemComposition.CompositionMaskBrush? mask;

    private Palette? palette;
    private bool clear;

    internal void SetPalette(Palette theme, bool transparent)
    {
        if (palette == theme && clear == transparent)
            return;
        palette = theme;
        clear = transparent;
        ApplyTint();
    }

    private void ApplyTint()
    {
        if (acrylic == null || palette == null)
            return;
        var tint = Visual.Color(palette.Glass);
        tint.A = 255;
        acrylic.TintColor = tint;
        acrylic.FallbackColor = tint;
        acrylic.TintOpacity = clear ? .14f : .38f;
        acrylic.LuminosityOpacity = clear ? .45f : .72f;
    }

    protected override void OnTargetConnected(
        ICompositionSupportsSystemBackdrop target,
        XamlRoot root
    )
    {
        base.OnTargetConnected(target, root);
        window = target;
        if (DesktopAcrylicController.IsSupported())
        {
            acrylic = new DesktopAcrylicController();
            acrylic.SetSystemBackdropConfiguration(
                GetDefaultSystemBackdropConfiguration(target, root)
            );
            ApplyTint();
            acrylic.AddSystemBackdropTarget(this);
        }
    }

    SystemComposition.CompositionBrush? ICompositionSupportsSystemBackdrop.SystemBackdrop
    {
        get => mask?.Source;
        set
        {
            if (window == null)
                return;
            if (value == null)
            {
                window.SystemBackdrop = null;
                if (mask != null)
                    mask.Source = null;
                return;
            }
            if (mask == null)
            {
                var compositor = value.Compositor;
                geometry = compositor.CreateRoundedRectangleGeometry();
                var fill = compositor.CreateSpriteShape(geometry);
                fill.FillBrush = compositor.CreateColorBrush(Microsoft.UI.Colors.White);
                var visual = compositor.CreateShapeVisual();
                visual.Shapes.Add(fill);
                surface = compositor.CreateVisualSurface();
                surface.SourceVisual = visual;
                mask = compositor.CreateMaskBrush();
                mask.Mask = compositor.CreateSurfaceBrush(surface);
                Draw();
            }
            mask.Source = value;
            window.SystemBackdrop = mask;
        }
    }

    internal void Resize(
        Vector2 size,
        Vector2 position,
        Vector2 extent,
        double[]? bands,
        float scale,
        float opacity
    )
    {
        if (
            bounds == size
            && offset == position
            && box == extent
            && spectrum == null
            && bands == null
            && density == opacity
        )
            return;
        bounds = size;
        offset = position;
        box = extent;
        spectrum = bands;
        factor = scale;
        density = opacity;
        Draw();
    }

    private void Draw()
    {
        if (
            surface?.SourceVisual is not SystemComposition.ShapeVisual visual
            || geometry == null
            || bounds.X <= 2
            || box.Y <= 2
        )
            return;
        surface.SourceSize = visual.Size = bounds;
        // Let the desktop tint the thin edge, including when Windows provides
        // a solid color as the inactive acrylic fallback.
        visual.Opacity = density;
        if (density <= .001f)
        {
            geometry.Size = Vector2.Zero;
            foreach (var stroke in strokes)
                stroke.StrokeThickness = 0;
            return;
        }
        geometry.Offset = offset + Vector2.One;
        geometry.Size = box - new Vector2(2);
        geometry.CornerRadius = new Vector2(box.Y / 2 - 1);
        // Keep the entire static capsule. Extend only the upper acrylic mask.
        if (spectrum == null || spectrum.Max() < .05)
        {
            foreach (var stroke in strokes)
                stroke.StrokeThickness = 0;
            return;
        }
        if (segments.Count == 0)
        {
            var c = visual.Compositor;
            var fill = c.CreateColorBrush(Microsoft.UI.Colors.White);
            for (int i = 0; i < Pieces; i++)
            {
                var line = c.CreateLineGeometry();
                var stroke = c.CreateSpriteShape(line);
                stroke.StrokeBrush = fill;

                visual.Shapes.Add(stroke);
                segments.Add(line);
                strokes.Add(stroke);
            }
        }
        // Shear each short strip along its tangent so the blur has no staircase
        // at the rim. Overlap the base, never extend under the bottom edge.
        float step = (box.X - box.Y) / Pieces;
        if (step <= 0)
            return;
        float left = 0;
        for (int i = 0; i < segments.Count; i++)
        {
            float x = offset.X + box.Y / 2 + step * i;
            float right = (float)Shell.DockLayout.Rise(spectrum, (i + 1.0) / Pieces) * factor;
            float depth = (left + right) * .5f + box.Y * .45f - 1;
            segments[i].Start = new Vector2(-.5f, 0);
            segments[i].End = new Vector2(step + .5f, 0);
            strokes[i].StrokeThickness = depth;
            strokes[i].TransformMatrix = new Matrix3x2(
                1,
                (left - right) / step,
                0,
                1,
                x,
                offset.Y + 1.25f - left + depth / 2
            );
            left = right;
        }
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        acrylic?.RemoveSystemBackdropTarget(this);
        acrylic?.Dispose();
        acrylic = null;
        target.SystemBackdrop = null;
        window = null;
        mask?.Dispose();
        mask = null;
        surface?.Dispose();
        surface = null;
        segments.Clear();
        strokes.Clear();
        geometry?.Dispose();
        geometry = null;
        base.OnTargetDisconnected(target);
    }
}
