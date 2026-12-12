using System.Diagnostics;
using GlassBar.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;

namespace GlassBar;

internal sealed class BarWindow : Window
{
    internal Display Display;
    private readonly Controller owner;
    private readonly Border surface = new()
    {
        Height = DockLayout.Height,
        VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(0, DockLayout.TopGap, 0, 0),
        Background = Visual.Brush("#00000000"),
        BorderThickness = new Thickness(1),
        BackgroundSizing = BackgroundSizing.OuterBorderEdge,
        CornerRadius = new CornerRadius(DockLayout.Height / 2),
        Padding = new Thickness(11, 1, 11, 1),
    };
    private readonly Grid layout = new() { ColumnSpacing = 5 };
    private readonly StackPanel apps = Visual.Row(2),
        widgets = Visual.Row(5),
        status = Visual.Row(3);
    private readonly Button super,
        search,
        tray = Visual.Button(Visual.Icon("\uE70E", 13), L.T("Системный трей")),
        network = Visual.Button(Visual.Icon("\uE701"), L.T("Подключения"));
    private readonly TextBlock time = Visual.Text("", 12);
    private readonly DockStrip appStrip,
        widgetStrip;
    private readonly StackPanel searchRow = Visual.Row(8);
    private readonly FontIcon searchGlyph = Visual.Icon("\uE721", 15);
    private readonly Dictionary<string, Button> icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, WidgetSlot> slots = [];
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer minute;
    private readonly nint hwnd;
    private readonly Desktop.Subclass nativeEvents;
    private readonly Grid root = new();
    private readonly DockBackdrop backdrop = new();
    private readonly FluidGlass glass = new();
    private readonly Border handle = new()
    {
        Background = Visual.Brush("#00000000"),
        Visibility = Visibility.Collapsed,
    };
    private double scale = 1,
        hover,
        targetHover,
        hoverX,
        targetX,
        reveal = 1,
        startReveal = 1;
    private readonly double[] bands = new double[Spectrum.Bands + 2],
        targets = new double[Spectrum.Bands + 2];
    private long transitionStart,
        lastFrame;
    private long lastNavigation;
    private bool animating,
        transitioning;
    private bool LineOnly => compact && !transitioning;
    private Rect host,
        painted;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer idle,
        hoverCheck,
        limitedFrames;
    private MusicLine? musicLine;
    private bool released,
        compact,
        obscured,
        positionQueued,
        positioning,
        empty;
    private Rect dockBounds;
    private readonly VolumeControl volume;
    private bool Motion => !Config.Fast && ui.AnimationsEnabled;
    private bool PointerEffects => Config.LiveBlur && Motion;
    private readonly UISettings ui = new();

    internal BarWindow(Controller owner, Display display)
    {
        this.owner = owner;
        Display = display;
        volume = new VolumeControl(() => Display);
        Title = "GlassBar";
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        nativeEvents = NativeEvents;
        Desktop.SetWindowSubclass(hwnd, nativeEvents, 4, 0);
        Desktop.PrepareOverlay(AppWindow, hwnd);

        surface.Child = layout;
        void TrackHighlight()
        {
            if (
                released
                || obscured
                || compact
                || transitioning
                || !PointerEffects
                || !Desktop.GetCursorPos(out var p)
                || !OverDock(p)
                || p.Y >= dockBounds.Bottom
            )
            {
                if (targetHover != 0)
                {
                    targetHover = 0;
                    Animate();
                }
                return;
            }
            double x = (p.X - dockBounds.Left) / scale;
            if (targetHover > 0 && Math.Abs(targetX - x) < .25)
                return;
            targetX = x;
            if (hover == 0)
                hoverX = x;
            targetHover = 3.2;
            Animate();
        }
        surface.AddHandler(
            UIElement.PointerMovedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => TrackHighlight()),
            true
        );
        surface.PointerExited += (_, _) => TrackHighlight();
        root.Children.Add(glass.Layer);
        root.Children.Add(surface);
        root.Children.Add(handle);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(handle, L.T("Линия GlassBar"));
        Content = root;
        // A window under a stationary pointer may miss WM_SETCURSOR after a
        // resize, and some desktop hosts only send input to the XAML child.
        limitedFrames = DispatcherQueue.CreateTimer();
        limitedFrames.Tick += (_, _) => Frame(null, EventArgs.Empty);
        hoverCheck = DispatcherQueue.CreateTimer();
        hoverCheck.Interval = TimeSpan.FromMilliseconds(70);
        hoverCheck.Tick += (_, _) =>
        {
            if (compact)
                ExpandOnHover();
            else
                TrackHighlight();
        };
        idle = DispatcherQueue.CreateTimer();
        idle.IsRepeating = false;
        idle.Interval = TimeSpan.FromSeconds(2);
        idle.Tick += (_, _) => CheckIdle();
        root.PointerEntered += (_, _) =>
        {
            ExpandOnHover();
            ArmIdle();
        };
        root.PointerExited += (_, _) => ArmIdle();
        handle.PointerMoved += (_, _) => ExpandOnHover();
        root.AddHandler(
            UIElement.KeyDownEvent,
            new Microsoft.UI.Xaml.Input.KeyEventHandler(
                (_, _) =>
                {
                    lastNavigation = Stopwatch.GetTimestamp();
                    ArmIdle();
                }
            ),
            true
        );
        ui.AnimationsEnabledChanged += MotionChanged;
        for (int i = 0; i < 5; i++)
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.SizeChanged += (_, _) => QueuePosition();
        super = Visual.Button(Visual.Icon("\uE8A9", 20), "Super");
        super.Click += (_, _) => Menus.Super(owner, surface);
        search = Visual.Button(searchGlyph, L.T("Поиск приложений"));
        search.Click += (_, _) => Menus.Search(owner, search);
        searchRow.Children.Add(Visual.Icon("\uE721", 14));
        searchRow.Children.Add(Visual.Text(L.T("Поиск"), 12));
        search.Content = searchRow;
        search.HorizontalContentAlignment = HorizontalAlignment.Left;
        appStrip = new DockStrip(apps, true, ui, QueuePosition);
        widgetStrip = new DockStrip(widgets, false, ui, QueuePosition);
        status.SizeChanged += (_, _) => QueuePosition();
        time.MinWidth = 36;
        tray.Click += (_, _) => Tray.Open(tray, Theme);
        network.Click += (_, _) => Menus.Connections(owner, network);
        status.Children.Add(tray);
        status.Children.Add(volume.Button);
        status.Children.Add(network);
        status.Children.Add(time);
        time.TextAlignment = TextAlignment.Center;
        Place(super, 0);
        Place(appStrip.Root, 1);
        Place(search, 2);
        Place(widgetStrip.Root, 3);
        Place(status, 4);
        minute = DispatcherQueue.CreateTimer();
        minute.IsRepeating = false;
        minute.Tick += (_, _) => UpdateTime();
        Closed += (_, _) =>
        {
            if (!released)
                owner.Stop();
        };
        surface.Loaded += (_, _) =>
            DispatcherQueue.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                owner.Ready
            );
        Apply();
        Position();
        ShowBar();
    }

    private void ShowBar()
    {
        AppWindow.Show(false);
        Desktop.ConfigureGlassFrame(hwnd);
        ArmIdle();
    }

    private double LogicalWidth()
    {
        Desktop.GetDpiForMonitor(Display.Monitor, 0, out uint dpi, out _);
        return Display.Bounds.Width * 96.0 / Math.Max(dpi, 96);
    }

    private void Place(FrameworkElement item, int col)
    {
        Grid.SetColumn(item, col);
        layout.Children.Add(item);
    }

    private Palette Theme => owner.Config.Colors;

    private Preferences Config => owner.Config;

    private int anchoredMenus;

    // A native resize dismisses WinUI flyouts. Keep Super anchored while the user
    // edits sizes or hides widgets, then commit the final dimensions once.
    internal Action? HoldForMenu(FrameworkElement source)
    {
        if (source.XamlRoot != surface.XamlRoot)
            return null;
        anchoredMenus++;
        return () =>
        {
            if (--anchoredMenus == 0 && !released)
                ApplyGeometry();
        };
    }

    internal void ApplyGeometry()
    {
        if (anchoredMenus == 0)
        {
            surface.Height = Config.DockHeight;
            surface.CornerRadius = new CornerRadius(Config.DockHeight / 2d);
        }
        idle.Interval = TimeSpan.FromSeconds(Config.IdleSeconds);
        backdrop.SetPalette(Theme, Config.ClearGlass);
        glass.Theme(Theme, LineOnly, Config);
        Position();
        RenderGlass();
    }

    internal void Apply()
    {
        if (!PointerEffects)
            hover = targetHover = 0;
        if (Config.LiveBlur != (SystemBackdrop != null))
            SystemBackdrop = Config.LiveBlur ? backdrop : null;
        if (Config.Fast && transitioning)
            FinishTransition();
        if (
            animating
            && (Config.Fast || limitedFrames.IsRunning != (Config.Quality == QualityLevel.Balance))
        )
        {
            StopFrames();
            if (Motion)
                Animate();
        }
        Visual.Theme(surface, Theme);
        ApplyGeometry();
        super.Foreground = search.Foreground = time.Foreground = Visual.Brush(Theme.Ink);
        if (!owner.Config.AutoCollapse && compact)
            SetCompact(false);
        UpdateMusicLine();
        ArmIdle();
        super.Visibility = Program.EmptyBenchmark ? Visibility.Collapsed : Visibility.Visible;
        search.Visibility = owner.Config.Visible("search")
            ? Visibility.Visible
            : Visibility.Collapsed;
        appStrip.Root.Visibility = owner.Config.Visible("apps")
            ? Visibility.Visible
            : Visibility.Collapsed;
        search.Background = Visual.Brush(
            Visual.Mode(Theme) == ElementTheme.Light ? "#448C8277" : "#445C5968"
        );
        int nextSlot = 0;
        foreach (var item in owner.Widgets.Items)
        {
            if (!owner.Config.Visible(item.Id) || owner.Detached(item.Id))
            {
                if (slots.Remove(item.Id, out var old))
                {
                    widgets.Children.Remove(old.Root);
                    old.Dispose();
                }
                continue;
            }
            if (!slots.TryGetValue(item.Id, out var slot))
            {
                try
                {
                    slot = new WidgetSlot(
                        item,
                        owner,
                        DispatcherQueue,
                        reuse: owner.TakeWidget(item.Id)
                    );
                    slot.VisibilityChanged += QueuePosition;
                    slots[item.Id] = slot;
                    widgets.Children.Insert(nextSlot, slot.Root);
                    slot.SetVisible(!obscured && !compact);
                }
                catch (Exception e)
                {
                    Program.Log(e);
                }
            }
            else
                slot.Theme(Theme);
            if (slot != null)
                nextSlot++;
        }
        // Keep the speaker in the same visual tree. Reparenting on each Save
        // can deliver a late Unloaded after the new volume listener is attached.
        Visibility Visible(string id) =>
            Config.Visible(id) ? Visibility.Visible : Visibility.Collapsed;
        tray.Visibility = Visible("tray");
        network.Visibility = Visible("connections");
        volume.Button.Visibility = Visible("volume");
        volume.Apply(Theme);
        time.Visibility = Visible("clock");
        UpdateTime();
        QueuePosition();
    }

    private void UpdateTime()
    {
        minute.Stop();
        if (released || compact || obscured || time.Visibility != Visibility.Visible)
            return;
        var now = DateTime.Now;
        time.Text = now.ToString("HH:mm");
        ToolTipService.SetToolTip(time, now.ToString("D"));
        minute.Interval = DockLayout.NextMinute(now);
        minute.Start();
    }

    internal void UpdateWindows(IReadOnlyList<OpenWindow> windows)
    {
        var running = windows
            .DistinctBy(x => x.App.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.App.Id, x => x.App, StringComparer.OrdinalIgnoreCase);
        var previousOrder = apps
            .Children.OfType<Button>()
            .Select(b => (string)b.Tag)
            .Where(running.ContainsKey);
        var desired = !owner.Config.Visible("apps")
            ? Array.Empty<AppEntry>()
            : owner
                .Config.Pinned.Concat(previousOrder)
                .Concat(running.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(id => owner.Config.Visible("app:" + id))
                .Select(id => running.GetValueOrDefault(id) ?? owner.Apps.Find(id))
                .OfType<AppEntry>()
                .ToArray();
        foreach (
            var id in icons
                .Keys.Except(desired.Select(x => x.Id), StringComparer.OrdinalIgnoreCase)
                .ToArray()
        )
        {
            var gone = icons[id];
            icons.Remove(id);
            if (!Motion)
                apps.Children.Remove(gone);
            else
            {
                gone.IsHitTestVisible = false;
                Fade(gone, 1, 0, () => apps.Children.Remove(gone));
            }
        }
        for (var i = 0; i < desired.Length; i++)
        {
            var app = desired[i];
            if (!icons.TryGetValue(app.Id, out var button))
            {
                var grid = new Grid { Width = 30, Height = 32 };
                grid.Children.Add(Visual.AppIcon(app, 23));
                grid.Children.Add(
                    new Border
                    {
                        Width = 8,
                        Height = 2,
                        CornerRadius = new CornerRadius(1),
                        VerticalAlignment = VerticalAlignment.Bottom,
                    }
                );
                button = Visual.Button(grid, app.Name);
                button.Width = 38;
                button.Tag = app.Id;
                button.Padding = new Thickness(4, 0, 4, 0);
                button.Click += (_, _) => ClickApp(app, button);
                icons[app.Id] = button;
                button.ContextRequested += (_, e) =>
                {
                    e.Handled = true;
                    ApplicationMenu.Open(owner, button, app, Matches(app));
                };
                apps.Children.Insert(Math.Min(i, apps.Children.Count), button);
                if (Motion)
                    Fade(button, 0, 1, null);
            }
            if (apps.Children.IndexOf(button) != i)
            {
                apps.Children.Remove(button);
                apps.Children.Insert(i, button);
            }
            var indicator = (Border)((Grid)button.Content).Children[1];
            indicator.Background = Visual.Brush(Theme.Accent);
            indicator.Opacity = running.ContainsKey(app.Id) ? 1 : 0;
        }
    }

    private static void Fade(UIElement item, double from, double to, Action? finished)
    {
        var story = new Storyboard();
        var fade = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromMilliseconds(140),
        };
        Storyboard.SetTarget(fade, item);
        Storyboard.SetTargetProperty(fade, "Opacity");
        story.Children.Add(fade);
        story.Completed += (_, _) => finished?.Invoke();
        story.Begin();
    }

    private OpenWindow[] Matches(AppEntry app) =>
        owner
            .Apps.Windows()
            .Where(x =>
                DockLayout.Route(x.Monitor, owner.Displays, owner.Config.Mode) == Display.Monitor
            )
            .Where(x => x.App.Id.Equals(app.Id, StringComparison.OrdinalIgnoreCase))
            .ToArray();

    private void ClickApp(AppEntry app, Button source)
    {
        var matches = Matches(app);
        if (matches.Length == 0)
        {
            Menus.Try(source, app.Launch);
            return;
        }
        if (matches.Length == 1)
        {
            Applications.Activate(matches[0]);
            return;
        }
        var choices = Visual.Column(3);
        var scroll = new ScrollViewer
        {
            Content = choices,
            MaxHeight = 380,
            MaxWidth = 360,
        };
        var menu = Visual.Flyout(scroll, Theme);
        foreach (var w in matches)
        {
            var item = Visual.Button(Visual.Text(w.Title), w.Title, () =>
            {
                menu.Hide();
                Applications.Activate(w);
            });
            item.HorizontalContentAlignment = HorizontalAlignment.Left;
            item.HorizontalAlignment = HorizontalAlignment.Stretch;
            choices.Children.Add(item);
        }
        menu.ShowAt(source);
    }

    private double FitContent(double screenWidth, double limit)
    {
        var space = new Windows.Foundation.Size(double.PositiveInfinity, Config.DockHeight);
        double Natural(FrameworkElement element)
        {
            if (element.Visibility == Visibility.Collapsed)
                return 0;
            element.Measure(space);
            return element.DesiredSize.Width;
        }
        double padding = surface.Padding.Left + surface.Padding.Right + 2;
        double fixedWidth = padding + 4 * layout.ColumnSpacing + Natural(super) + Natural(status);
        // Leave room for independent physical-pixel rounding of the grid columns.
        var fit = DockLayout.Allocate(
            Math.Floor(limit - fixedWidth - 5),
            Config.Visible("apps") ? Natural(apps) : 0,
            Config.Visible("search") ? Math.Clamp(screenWidth * .125, 90, 184) : 0,
            Natural(widgets)
        );
        bool small = fit.Search <= DockLayout.CompactSearch;
        search.Width = fit.Search;
        search.Content = small ? searchGlyph : searchRow;
        search.HorizontalContentAlignment = small
            ? HorizontalAlignment.Center
            : HorizontalAlignment.Left;
        appStrip.Fit(fit.Apps);
        widgetStrip.Fit(fit.Widgets);
        layout.Measure(space);
        return layout.DesiredSize.Width + padding;
    }

    internal void Position()
    {
        if (released || positioning)
            return;
        positioning = true;
        try
        {
            var logicalWidth = LogicalWidth();
            scale = Display.Bounds.Width / logicalWidth;
            double width = FitContent(
                logicalWidth,
                anchoredMenus > 0
                    ? host.Width / scale + 5
                    : DockLayout.WidthLimit(logicalWidth, Config.DockWidthPercent)
            );
            if (anchoredMenus > 0)
                return;
            var desired = LineOnly
                ? DockLayout.Handle(Display.Bounds, scale, Config.LineWidth, Config.LineHeight)
                : DockLayout.Place(
                    Display.Bounds,
                    scale,
                    width,
                    Config.DockHeight,
                    Config.DockGap,
                    Config.DockWidthPercent
                );
            dockBounds = desired;
            desired.Top -= (int)
                Math.Round((LineOnly ? Config.SpectrumHeight + 1 : DockLayout.TopGap) * scale);
            if (transitioning)
            {
                var line = DockLayout.Handle(
                    Display.Bounds,
                    scale,
                    Config.LineWidth,
                    Config.LineHeight
                );
                desired.Left = Math.Min(desired.Left, line.Left);
                desired.Right = Math.Max(desired.Right, line.Right);
                desired.Bottom = Display.Bounds.Bottom;
            }
            surface.Width = transitioning ? dockBounds.Width / scale : double.NaN;
            if (host.Equals(desired))
                return;
            host = desired;
            int w = desired.Width,
                height = desired.Height;
            Desktop.SetWindowPos(hwnd, -1, desired.Left, desired.Top, w, height, 0x10 | 0x20);
            RenderGlass();
            int diameter = transitioning ? 0 : dockBounds.Height;
            var region = Desktop.CreateRoundRectRgn(
                -2,
                -2,
                w + 3,
                height + 3,
                diameter + 4,
                diameter + 4
            );
            if (Desktop.SetWindowRgn(hwnd, region, true) == 0)
                Desktop.DeleteObject(region);
        }
        finally
        {
            positioning = false;
        }
    }

    private void QueuePosition()
    {
        if (released || positionQueued || positioning)
            return;
        positionQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            positionQueued = false;
            Position();
        });
    }

    internal void Fullscreen(bool hide)
    {
        bool noContent =
            super.Visibility == Visibility.Collapsed
            && search.Visibility == Visibility.Collapsed
            && icons.Count == 0
            && slots.Count == 0
            && status.Children.All(element => element.Visibility == Visibility.Collapsed);
        empty = noContent;
        hide |= empty;
        if (obscured == hide)
            return;
        obscured = hide;
        foreach (var slot in slots.Values)
            slot.SetVisible(!hide && !compact);
        UpdateMusicLine();
        if (hide)
        {
            idle.Stop();
            minute.Stop();
            StopFrames();
            targetHover = hover = 0;
            AppWindow.Hide();
            if (transitioning)
                FinishTransition();
            else
                RenderGlass();
        }
        else
        {
            UpdateTime();
            ShowBar();
        }
    }

    internal bool Empty => empty;

    internal bool OverDock(System.Drawing.Point p) =>
        !obscured
        && p.X >= dockBounds.Left
        && p.X < dockBounds.Right
        && p.Y >= dockBounds.Top
        && p.Y < Display.Bounds.Bottom;

    private nint NativeEvents(nint window, uint message, nuint wp, nint lp, nuint id, nuint data)
    {
        // WM_TIMECHANGE and WM_POWERBROADCAST (resume automatic / user resume).
        if (message == 0x001E || (message == 0x0218 && wp is 7 or 18))
            DispatcherQueue.TryEnqueue(UpdateTime);
        // The XAML child forwards WM_SETCURSOR even when a resize keeps the
        // pointer inside the same visual tree and no PointerEntered is raised.
        if (message == 0x20 && compact && !obscured)
            DispatcherQueue.TryEnqueue(ExpandOnHover);
        if (message == 0x84) // WM_NCHITTEST also handles accessibility queries away from the mouse
        {
            var pt = new System.Drawing.Point(unchecked((short)lp), unchecked((short)(lp >> 16)));
            if (transitioning)
                return DockLayout.OverHandle(painted, pt.X, pt.Y) ? 1 : -1;
            if (compact && !DockLayout.OverHandle(dockBounds, pt.X, pt.Y, bands, scale))
                return -1;
            if (!compact && pt.Y < dockBounds.Top - hover * scale)
                return -1;
        }
        if (message == 0x031E && !released) // WM_DWMCOMPOSITIONCHANGED
        {
            Desktop.EnableHostBackdrop(window);
            Desktop.ConfigureGlassFrame(window);
        }
        return Desktop.DefSubclassProc(window, message, wp, lp);
    }

    private void ExpandOnHover()
    {
        if (!compact || obscured || released || !Desktop.GetCursorPos(out var p))
            return;
        var over = transitioning
            ? DockLayout.OverHandle(painted, p.X, p.Y)
            : DockLayout.OverHandle(dockBounds, p.X, p.Y, bands, scale);
        if (over && !owner.Suppress(Display))
            SetCompact(false);
    }

    private void MotionChanged(UISettings sender, object args) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (released)
                return;
            if (!Motion)
            {
                StopFrames();
                hover = targetHover = 0;
                if (transitioning)
                    FinishTransition();
                RenderGlass();
            }
            UpdateMusicLine();
        });

    private void ArmIdle()
    {
        idle.Stop();
        if (!released && !compact && !obscured && owner.Config.AutoCollapse)
            idle.Start();
    }

    private void CheckIdle()
    {
        if (released || obscured || compact || !owner.Config.AutoCollapse)
            return;
        var over =
            Desktop.GetCursorPos(out var point)
            && point.X >= dockBounds.Left
            && point.X < dockBounds.Right
            && point.Y >= dockBounds.Top
            && point.Y < Display.Bounds.Bottom;
        if (
            over
            || owner.MovingWidget
            || (
                surface.XamlRoot != null
                && lastNavigation != 0
                && Stopwatch.GetElapsedTime(lastNavigation).TotalSeconds < 10
                && Desktop.GetForegroundWindow() == hwnd
                && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(surface.XamlRoot)
                    is UIElement { FocusState: FocusState.Keyboard }
            )
            || (
                surface.XamlRoot != null
                && VisualTreeHelper
                    .GetOpenPopupsForXamlRoot(surface.XamlRoot)
                    .Any(p => p.IsOpen && p.Child is not ToolTip)
            )
        )
            ArmIdle();
        else
            SetCompact(true);
    }

    private void SetCompact(bool value)
    {
        if (compact == value)
            return;
        compact = value;
        hover = targetHover = 0;
        idle.Stop();
        if (!Motion || obscured)
        {
            FinishTransition();
            return;
        }
        // Reverse from the current frame if the cursor returns during collapse.
        StopFrames();
        transitioning = true;
        startReveal = reveal;
        transitionStart = Stopwatch.GetTimestamp();
        surface.IsHitTestVisible = false;
        surface.Visibility = Visibility.Visible;
        handle.Visibility = Visibility.Collapsed;
        glass.Theme(Theme, false, Config);
        foreach (var slot in slots.Values)
            slot.SetVisible(true);
        UpdateTime();
        UpdateMusicLine();
        Position();
        RenderGlass();
        Animate();
    }

    private void FinishTransition()
    {
        transitioning = false;
        hoverX = targetX;
        reveal = surface.Opacity = compact ? 0 : 1;
        surface.IsHitTestVisible = !compact;
        surface.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        handle.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        glass.Theme(Theme, compact, Config);
        foreach (var slot in slots.Values)
            slot.SetVisible(!obscured && !compact);
        UpdateTime();
        UpdateMusicLine();
        Position();
        RenderGlass();
        ArmIdle();
    }

    private void UpdateMusicLine()
    {
        if (!obscured && !released && (compact || PointerEffects))
            hoverCheck.Start();
        else
            hoverCheck.Stop();
        void Paint(double[] levels)
        {
            if (!LineOnly || released || obscured)
                return;
            bool changed = false;
            for (int i = 1; i < targets.Length - 1; i++)
            {
                double mixed = levels[i] * .72 + (levels[i - 1] + levels[i + 1]) * .14;
                targets[i] = Config.SpectrumHeight * mixed;
                changed |= Math.Abs(bands[i] - targets[i]) > .015;
            }
            if (changed)
                Animate();
        }
        if (LineOnly && !obscured && owner.Config.MusicPulse && Motion)
        {
            if (musicLine == null)
            {
                musicLine = new MusicLine(DispatcherQueue, Paint);
            }
        }
        else
        {
            musicLine?.Dispose();
            musicLine = null;
            Array.Clear(targets);
            Array.Clear(bands);
            if (compact && !released)
                RenderGlass();
        }
    }

    private void Animate()
    {
        if (animating || released || obscured || !Motion)
            return;
        animating = true;
        lastFrame = Stopwatch.GetTimestamp();
        // Balance never creates a full-rate rendering subscription. Its
        // clock runs only while the dock or the spectrum is actually moving.
        if (Config.Quality == QualityLevel.Balance)
        {
            limitedFrames.Interval = TimeSpan.FromMilliseconds(LineOnly ? 34 : 17);
            limitedFrames.Start();
        }
        else
            CompositionTarget.Rendering += Frame;
    }

    private void StopFrames()
    {
        if (!animating)
            return;
        if (limitedFrames.IsRunning)
            limitedFrames.Stop();
        else
            CompositionTarget.Rendering -= Frame;
        animating = false;
    }

    private void Frame(object? sender, object args)
    {
        if (!animating || released || obscured)
            return;
        var now = Stopwatch.GetTimestamp();
        double ms = Stopwatch.GetElapsedTime(lastFrame, now).TotalMilliseconds;
        lastFrame = now;
        double Approach(double value, double target, double speed)
        {
            if (Math.Abs(target - value) < .02 || !Motion)
                return target;
            return target + (value - target) * Math.Exp(-ms / speed);
        }
        bool moving = false;
        for (int i = 1; i < bands.Length - 1; i++)
        {
            bands[i] = Approach(bands[i], targets[i], bands[i] < targets[i] ? 32 : 115);
            moving |= bands[i] != targets[i];
        }
        hover = Approach(hover, targetHover, 65);
        hoverX = Approach(hoverX, targetX, 42);
        if (transitioning)
        {
            double elapsed = Stopwatch.GetElapsedTime(transitionStart, now).TotalMilliseconds;
            reveal = Math.Clamp(
                startReveal + (compact ? -elapsed : elapsed) / Config.OpenDuration,
                0,
                1
            );
            surface.Opacity = DockLayout.Arch((reveal - .72) / .28);
            if (!Motion || reveal == (compact ? 0 : 1))
                FinishTransition();
        }
        RenderGlass();
        if (!transitioning && !moving && hover == targetHover && hoverX == targetX)
            StopFrames();
    }

    private void RenderGlass()
    {
        if (host.Width <= 0 || host.Height <= 0)
            return;
        double h = dockBounds.Height,
            w = dockBounds.Width;
        double y = dockBounds.Top - host.Top;
        double open = DockLayout.Arch((reveal - .12) / .65);
        double acrylic = 1;
        if (transitioning)
        {
            acrylic = 1 - DockLayout.Arch(reveal / .12) + DockLayout.Arch((reveal - .77) / .23);
            glass.Transition(open, acrylic);
            var line = DockLayout.Handle(
                Display.Bounds,
                scale,
                Config.LineWidth,
                Config.LineHeight
            );
            w = line.Width + (w - line.Width) * open;
            h = line.Height + (h - line.Height) * open;
            y = host.Height - h - (host.Bottom - dockBounds.Bottom) * open;
        }
        double x = (host.Width - w) * .5;
        if (transitioning)
            painted = new Rect
            {
                Left = host.Left + (int)Math.Round(x),
                Right = host.Right - (int)Math.Round(x),
                Top = host.Top + (int)Math.Round(y),
                Bottom = host.Top + (int)Math.Round(y + h),
            };
        var spectrum = LineOnly ? bands : null;
        glass.Draw(
            x / scale,
            y / scale,
            w / scale,
            h / scale,
            hoverX,
            compact ? 0 : hover * open,
            spectrum
        );
        if (Config.LiveBlur)
            backdrop.Resize(
                new(host.Width, host.Height),
                new((float)x, (float)y),
                new((float)w, (float)h),
                spectrum,
                (float)scale,
                (float)(
                    acrylic
                    * (
                        (1 - open) * Config.LineOpacity / 100d * .87
                        + open * (Config.ClearGlass ? .78 : .98) * (.8 + .2 * Config.Tint / 100d)
                    )
                )
            );
    }

    internal void Release()
    {
        released = true;
        hoverCheck.Stop();
        StopFrames();
        Desktop.RemoveWindowSubclass(hwnd, nativeEvents, 4);
        ui.AnimationsEnabledChanged -= MotionChanged;
        idle.Stop();
        musicLine?.Dispose();
        minute.Stop();
        volume.Dispose();
        foreach (var slot in slots.Values)
            slot.Dispose();
        Close();
    }
}
