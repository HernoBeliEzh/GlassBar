using GlassBar.WidgetSdk;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace GlassBar;

internal sealed class WidgetSlot : IDisposable
{
    internal Border Root { get; } =
        new() { CornerRadius = new CornerRadius(11), Padding = new Thickness(9, 2, 6, 2) };
    private readonly IGlassWidget widget;
    internal IGlassWidget Instance => widget;
    internal WidgetDefinition Item { get; }
    private bool borrowed;

    internal IGlassWidget? Yield()
    {
        if (disposed || borrowed)
            return null;
        SetVisible(false);
        borrowed = true;
        return widget;
    }

    internal void Adopt()
    {
        borrowed = false;
        Theme(palette);
        SetVisible(true);
    }

    private CancellationTokenSource? life;
    private readonly Microsoft.UI.Dispatching.DispatcherQueue queue;
    private Palette palette;
    private readonly Controller owner;
    private readonly bool floating;
    private readonly Grid card = new();
    private readonly StackPanel row = Visual.Row(4);
    private readonly TextBlock primary = Visual.Text("", 11),
        secondary = Visual.Text("", 10);
    private readonly StackPanel labels = Visual.Column(0),
        controls = Visual.Row(1);
    private readonly Border cover = new() { IsHitTestVisible = false };
    private readonly Border album = new()
    {
        Visibility = Visibility.Collapsed,
        CornerRadius = new CornerRadius(6),
        IsHitTestVisible = false,
    };
    private readonly FontIcon note = Visual.Icon("\uE8D6", 15);
    private readonly Border wash = new() { IsHitTestVisible = false };
    private readonly Border meter = new()
    {
        Height = 2,
        CornerRadius = new CornerRadius(1),
        HorizontalAlignment = HorizontalAlignment.Left,
    };
    private IReadOnlyList<WidgetAction> commands = [];
    private byte[]? artwork;
    private bool Music => widget.Id == "glassbar.music";
    private bool Metric => widget is MeterWidget or BatteryWidget;
    private bool disposed;
    internal event Action? VisibilityChanged;

    internal WidgetSlot(
        WidgetDefinition item,
        Controller owner,
        Microsoft.UI.Dispatching.DispatcherQueue queue,
        bool floating = false,
        IGlassWidget? reuse = null,
        bool borrowed = false
    )
    {
        Item = item;
        this.borrowed = borrowed;
        widget = reuse ?? item.Create();
        this.queue = queue;
        this.owner = owner;
        this.floating = floating;
        palette = owner.Config.Colors;
        Build();
        Theme(palette);
    }

    internal void SetVisible(bool visible)
    {
        if (visible == (life != null))
            return;
        if (visible)
        {
            life = new CancellationTokenSource();
            widget.Changed += Changed;
            _ = Start(life.Token);
        }
        else
        {
            var previous = life!;
            life = null;
            widget.Changed -= Changed;
            try
            {
                previous.Cancel();
                widget.Hide();
            }
            catch (Exception e)
            {
                Program.Log(e);
            }
            finally
            {
                previous.Dispose();
            }
        }
    }

    private WidgetTheme CurrentTheme =>
        palette.Widget with
        {
            Fast = owner.Config.Fast,
            Quality = owner.Config.Quality.ToString(),
        };

    private async Task Start(CancellationToken token)
    {
        try
        {
            await widget.ShowAsync(CurrentTheme, token);
            if (!token.IsCancellationRequested)
                Draw();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            Program.Log(e);
        }
    }

    internal void Theme(Palette p)
    {
        palette = p;
        if (borrowed)
        {
            Draw();
            return;
        }
        try
        {
            if (widget is IConfigurableWidget options)
                options.Configure(
                    options.Options.ToDictionary(x => x.Key, x => owner.Config.Option(widget.Id, x))
                );
            widget.ApplyTheme(CurrentTheme);
            Draw();
        }
        catch (Exception e)
        {
            Program.Log(e);
        }
    }

    private void Changed(object? sender, EventArgs e) =>
        queue.TryEnqueue(() =>
        {
            if (life != null)
                Draw();
        });

    private void Build()
    {
        Root.Padding = new Thickness(0);
        Root.Child = card;
        Root.VerticalAlignment = VerticalAlignment.Center;
        Root.Height = floating ? 52 : 32;
        Root.CornerRadius = new CornerRadius(floating ? 17 : 11);
        card.CornerRadius = Root.CornerRadius;
        card.Background = Visual.Brush("#01000000");
        row.Padding = new Thickness(8, 0, 6, 0);
        card.Children.Add(wash);
        card.Children.Add(row);
        Root.PointerPressed += Pressed;
        Root.PointerMoved += Moved;
        Root.PointerReleased += Released;
        Root.PointerCaptureLost += (_, _) => EndDrag(true);
        Root.PointerCanceled += (_, _) => EndDrag(true);
        AutomationProperties.SetName(Root, L.T(Item.Name));
        void AddReturn()
        {
            if (!floating)
                return;
            var back = Visual.Button(Visual.Icon("\uE74B", 14), L.T("Вернуть на панель"), () =>
                owner.DockWidget(widget.Id)
            );
            back.Foreground = Visual.Brush(
                Metric || widget is KeyboardWidget ? palette.Ink : "#FFFFFFFF"
            );
            row.Children.Add(back);
        }
        if (Metric || widget is KeyboardWidget)
        {
            row.Spacing = 0;
            row.Padding = new Thickness(6, 0, 6, 0);
            labels.Width =
                floating ? 70
                : widget is BatteryWidget ? 60
                : 35;
            if (widget is KeyboardWidget)
            {
                primary.HorizontalAlignment = HorizontalAlignment.Center;
                primary.FontSize = 13;
                Root.IsTabStop = true;

                Root.KeyDown += (_, e) =>
                {
                    if (
                        ReferenceEquals(e.OriginalSource, Root)
                        && e.Key
                            is Windows.System.VirtualKey.Enter
                                or Windows.System.VirtualKey.Space
                    )
                    {
                        ((KeyboardWidget)widget).Switch();
                        e.Handled = true;
                    }
                };
            }
            labels.Children.Add(secondary);
            labels.Children.Add(primary);
            secondary.FontSize = 9;
            primary.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            labels.Children.Add(meter);
            row.Children.Add(labels);
            ToolTipService.SetToolTip(Root, L.T(widget.Name));
            AddReturn();
            return;
        }
        note.Foreground = Visual.Brush("#FFEEE1D2");
        primary.Foreground = Visual.Brush("#FFFFFFFF");
        primary.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        secondary.Foreground = Visual.Brush("#FFEEEAE8");
        if (Music)
        {
            card.Children.Insert(0, cover);
            labels.Width = floating ? 172 : 145;
            album.Height = album.Width = floating ? 38 : 24;
            row.Children.Add(album);
            primary.FontSize = floating ? 13 : 11;
            secondary.FontSize = floating ? 11 : 10;
            row.Children.Add(note);
            AutomationProperties.SetName(Root, L.T("Музыкальный виджет"));
            ToolTipService.SetToolTip(
                labels,
                floating
                    ? L.T("Перетащите за название")
                    : L.T("Потяните за название, чтобы вынести на экран")
            );
        }
        else
        {
            if (floating)
                labels.Width = 150;
            else
                labels.MaxWidth = 150;
            card.Children.Insert(0, cover);
            album.Height = album.Width = floating ? 38 : 24;
            row.Children.Add(album);
            note.Glyph = "\uECAA";
            row.Children.Add(note);
        }
        labels.Children.Add(primary);
        labels.Children.Add(secondary);
        row.Children.Add(labels);
        row.Children.Add(controls);
        AddReturn();
    }

    private System.Drawing.Point? start;
    private uint pointer;
    private bool dragging;

    private void Pressed(object sender, PointerRoutedEventArgs e)
    {
        if (start != null || !e.GetCurrentPoint(Root).Properties.IsLeftButtonPressed)
            return;
        for (
            var v = e.OriginalSource as DependencyObject;
            v != null && v != Root;
            v = VisualTreeHelper.GetParent(v)
        )
            if (v is Button)
                return;
        if (!Desktop.GetCursorPos(out var p) || !Root.CapturePointer(e.Pointer))
            return;
        start = p;
        pointer = e.Pointer.PointerId;
        e.Handled = true;
    }

    private void Moved(object sender, PointerRoutedEventArgs e)
    {
        if (
            start is not { } origin
            || e.Pointer.PointerId != pointer
            || !Desktop.GetCursorPos(out var p)
        )
            return;
        if (
            !dragging
            && Math.Abs(p.X - origin.X) + Math.Abs(p.Y - origin.Y)
                < 7 * Root.XamlRoot.RasterizationScale
        )
            return;
        dragging = true;
        owner.MoveWidget(this, origin, p);
        e.Handled = true;
    }

    private void Released(object sender, PointerRoutedEventArgs e)
    {
        if (start == null || e.Pointer.PointerId != pointer)
            return;
        if (!dragging && widget is KeyboardWidget keys)
            queue.TryEnqueue(keys.Switch);
        EndDrag(false);
        Root.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void EndDrag(bool cancel)
    {
        start = null;
        if (!dragging)
            return;
        dragging = false;
        queue.TryEnqueue(() => owner.EndDrag(this, cancel));
    }

    private void Draw()
    {
        if (disposed)
            return;
        try
        {
            DrawView(widget.View);
        }
        catch (Exception e)
        {
            Program.Log(e);
        }
    }

    private void DrawView(WidgetView view)
    {
        primary.Text = Music && view.Title == "Музыка" ? L.T(view.Title) : view.Title;
        secondary.Text =
            Metric || (Music && view.Subtitle == "Нет воспроизведения")
                ? L.T(view.Subtitle)
                : view.Subtitle;
        secondary.Visibility = string.IsNullOrEmpty(view.Subtitle)
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (Metric || widget is KeyboardWidget)
        {
            Root.Background = floating ? Visual.Glass(palette) : Visual.Brush("#01000000");
            if (floating && row.Children.Last() is Button back)
                back.Foreground = Visual.Brush(palette.Ink);
            var ink = Visual.Brush(palette.Ink);
            primary.Foreground = secondary.Foreground = ink;
            secondary.Opacity = .82;
            meter.Background = Visual.Brush(palette.Accent);
            meter.Width = int.TryParse(view.Title.TrimEnd('%'), out int n)
                ? labels.Width * n / 100.0
                : 0;
            return;
        }
        var accent = Visual.Color(palette.Accent);
        Root.Background = new SolidColorBrush(
            Windows.UI.Color.FromArgb(
                230,
                (byte)(20 + accent.R * .27),
                (byte)(20 + accent.G * .27),
                (byte)(20 + accent.B * .27)
            )
        );
        if (widget is Music.MusicWidget player)
        {
            var visible =
                !owner.Config.WidgetSettings.GetValueOrDefault("glassbar.music/autoHide")
                || player.Playing;
            var next = visible ? Visibility.Visible : Visibility.Collapsed;
            if (Root.Visibility != next)
            {
                Root.Visibility = next;
                VisibilityChanged?.Invoke();
            }
            bool caption =
                view.Subtitle.Length == 0
                && owner.Config.WidgetSettings.GetValueOrDefault("glassbar.music/lyrics");
            primary.TextWrapping = caption ? TextWrapping.Wrap : TextWrapping.NoWrap;
            primary.MaxLines = caption ? 2 : 1;
            if (!floating)
                labels.Width = owner.Config.WidgetSettings.GetValueOrDefault(
                    "glassbar.music/lyrics"
                )
                    ? 190
                    : 145;
            var hint = (widget as Music.MusicWidget)?.LyricsStatus;
            ToolTipService.SetToolTip(
                labels,
                primary.Text
                    + (hint != null ? "\n" + L.T(hint) : "")
                    + "\n"
                    + L.T("Перетащите за название")
            );
        }
        if (!ReferenceEquals(artwork, view.Artwork))
        {
            artwork = view.Artwork;
            ShowCover(null);
            if (artwork != null)
                _ = Decode(artwork);
        }
        if (commands.SequenceEqual(view.Actions))
            return;
        commands = view.Actions.ToArray();
        controls.Children.Clear();
        foreach (var a in commands)
        {
            var b = Visual.Button(
                Visual.Icon(a.Glyph, floating ? 15 : 13),
                Music ? L.T(a.Label) : a.Label
            );
            b.Foreground = Visual.Brush("#FFFFFFFF");
            b.Padding = new Thickness(6, 6, 6, 6);
            b.Click += async (_, _) =>
            {
                try
                {
                    await widget.InvokeAsync(a.Id);
                }
                catch (Exception e)
                {
                    Program.Log(e);
                }
            };
            controls.Children.Add(b);
        }
    }

    private void ShowCover(BitmapImage? source)
    {
        cover.Background =
            source == null
                ? null
                : new ImageBrush { ImageSource = source, Stretch = Stretch.UniformToFill };
        album.Background = cover.Background;
        album.Visibility = source == null ? Visibility.Collapsed : Visibility.Visible;
        note.Visibility = source == null ? Visibility.Visible : Visibility.Collapsed;
        row.Padding = new Thickness(source == null ? 8 : 5, 0, 6, 0);
        if (source == null)
        {
            wash.Background = null;
            return;
        }
        var shade = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0) };
        shade.GradientStops.Add(new GradientStop { Color = Visual.Color("#BB0B0B12") });
        shade.GradientStops.Add(
            new GradientStop { Offset = .6, Color = Visual.Color("#A40B0B12") }
        );
        shade.GradientStops.Add(new GradientStop { Offset = 1, Color = Visual.Color("#B30B0B12") });
        wash.Background = shade;
    }

    private async Task Decode(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes).AsRandomAccessStream();
            var bitmap = new BitmapImage { DecodePixelWidth = floating ? 600 : 420 };
            await bitmap.SetSourceAsync(stream);
            if (!disposed && ReferenceEquals(bytes, artwork))
                ShowCover(bitmap);
        }
        catch (Exception)
        { /* Keep the tinted music fallback on invalid artwork. */
        }
    }

    public void Dispose()
    {
        disposed = true;
        SetVisible(false);
        try
        {
            if (!borrowed)
                widget.Dispose();
        }
        catch (Exception e)
        {
            Program.Log(e);
        }
    }
}
