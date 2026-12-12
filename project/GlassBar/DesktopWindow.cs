using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace GlassBar;

internal sealed partial class SettingsWindow : Window
{
    private readonly Controller owner;
    private SettingsView? view;
    private Grid content = null!;
    private readonly List<Button> sections = [];
    private int selected = -1;
    private Action? update;
    private const string Ink = "#FFFAF9FF",
        Muted = "#FFB8BBD0",
        Lilac = "#FFCEBFFF";
    private static readonly string[] Glyphs =
    [
        "\uE80F",
        "\uE790",
        "\uE7F4",
        "\uE91B",
        "\uECAA",
        "\uE7FC",
        "\uE8A9",
    ];

    internal SettingsWindow(Controller controller)
    {
        owner = controller;
        Title = "GlassBar Desktop";
        if (AppWindow.Presenter is OverlappedPresenter presenter)
            presenter.IsAlwaysOnTop = true;
        var icon = Path.Combine(AppContext.BaseDirectory, "GlassBar.ico");
        if (File.Exists(icon))
            AppWindow.SetIcon(icon);
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        double scale =
            Math.Max(96, Desktop.GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)))
            / 96d;
        int width = Math.Min((int)Math.Round(926 * scale), area.Width);
        int height = Math.Min((int)Math.Round(670 * scale), area.Height);
        AppWindow.MoveAndResize(
            new Windows.Graphics.RectInt32(
                area.X + (area.Width - width) / 2,
                area.Y + (area.Height - height) / 2,
                width,
                height
            )
        );
        var title = AppWindow.TitleBar;
        title.BackgroundColor = title.ButtonBackgroundColor = Visual.Color("#FF141522");
        title.ForegroundColor = title.ButtonForegroundColor = Visual.Color(Muted);
        title.InactiveBackgroundColor = title.ButtonInactiveBackgroundColor = title.BackgroundColor;
        title.InactiveForegroundColor = title.ButtonInactiveForegroundColor = title.ForegroundColor;
        owner.Updates.Changed += RefreshStatus;
        owner.PreferencesChanged += RefreshStatus;
        Closed += (_, _) =>
        {
            closed = true;
            owner.Updates.Changed -= RefreshStatus;
            owner.PreferencesChanged -= RefreshStatus;
        };
        if (owner.Config.SetupCompleted || Program.Measure)
            Rebuild();
        else
            ShowWelcome();
    }

    private static TextBlock Label(string value, double size, string color = Ink, bool bold = false)
    {
        var t = Visual.Text(value, size);
        t.Foreground = Visual.Brush(color);
        if (bold)
            t.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        return t;
    }

    private static LinearGradientBrush Blend(params string[] colors)
    {
        var b = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, .8) };
        for (int i = 0; i < colors.Length; i++)
            b.GradientStops.Add(
                new GradientStop
                {
                    Color = Visual.Color(colors[i]),
                    Offset = (double)i / (colors.Length - 1),
                }
            );
        return b;
    }

    private static Grid Logo()
    {
        var mark = new Grid { Width = 30, Height = 30 };
        for (int i = 0; i < 3; i++)
        {
            mark.Children.Add(
                new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Height = 10,
                    Width = 23,
                    Background = Blend("#FFD0FCFF", i == 2 ? "#FFB08AFF" : "#FF89BBFF"),
                    BorderBrush = Visual.Brush("#87FFFFFF"),
                    BorderThickness = new Thickness(.7),
                    VerticalAlignment = VerticalAlignment.Top,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(6 - i * 3, i * 8, 0, 0),
                }
            );
        }
        return mark;
    }

    internal void Rebuild()
    {
        picking = false;
        view = null;
        sections.Clear();
        var frame = new Grid
        {
            RequestedTheme = ElementTheme.Dark,
            Padding = new Thickness(18, 13, 22, 22),
            ColumnSpacing = 18,
            Background = Blend("#FF141522", "#FF181929", "#FF161723"),
        };
        frame.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(187) });
        frame.ColumnDefinitions.Add(new ColumnDefinition());
        var nav = Visual.Column(4);
        var brand = Visual.Row(10);
        brand.Margin = new Thickness(11, 14, 0, 23);
        brand.Children.Add(Logo());
        brand.Children.Add(Label("GlassBar", 21, Ink, true));
        nav.Children.Add(brand);
        var names = new[] { L.T("Главная") }.Concat(SettingsView.Sections).ToArray();
        for (int i = 0; i < names.Length; i++)
        {
            int idx = i - 1;
            var row = Visual.Row(14);
            row.Children.Add(Visual.Icon(Glyphs[i], 16));
            row.Children.Add(Visual.Text(names[i], 14));
            var btn = Visual.Button(row, names[i], () => Navigate(idx));
            btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            btn.HorizontalContentAlignment = HorizontalAlignment.Left;
            btn.Padding = new Thickness(14, 10, 5, 10);
            btn.CornerRadius = new CornerRadius(11);
            sections.Add(btn);
            nav.Children.Add(btn);
        }
        nav.Children.Add(
            new Border
            {
                Height = 1,
                Background = Visual.Brush("#1FFFFFFF"),
                Margin = new Thickness(12, 17, 12, 10),
            }
        );
        var exit = Visual.Button(L.T("Выйти из GlassBar"), L.T("Выйти из GlassBar"), owner.Stop);
        exit.Foreground = Visual.Brush(Muted);
        exit.Margin = new Thickness(6, 0, 0, 0);
        nav.Children.Add(exit);
        var side = new ScrollViewer
        {
            Content = nav,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        frame.SizeChanged += (_, _) =>
        {
            bool narrow = frame.ActualWidth < 735;
            frame.ColumnDefinitions[0].Width = new GridLength(narrow ? 54 : 187);
            brand.Children[1].Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            foreach (var btn in sections)
                ((StackPanel)btn.Content).Children[1].Visibility = narrow
                    ? Visibility.Collapsed
                    : Visibility.Visible;
            exit.Content = narrow ? Visual.Icon("\uE8BB", 16) : L.T("Выйти из GlassBar");
        };
        frame.Children.Add(side);
        content = new Grid();
        Grid.SetColumn(content, 1);
        frame.Children.Add(content);
        Content = frame;
        Navigate(selected);
    }

    private void Navigate(int index)
    {
        update = null;
        selected = index;
        for (int i = 0; i < sections.Count; i++)
        {
            bool active = i == index + 1;
            sections[i].Foreground = Visual.Brush(active ? Ink : Muted);
            sections[i].Background = active
                ? Blend("#554F66B0", "#403E3674")
                : Visual.Brush("#00000000");
        }
        content.Children.Clear();
        if (index < 0)
            content.Children.Add(Home());
        else
        {
            view ??= new SettingsView(owner);
            view.ApplyColors();
            view.Select(index);
            content.Children.Add(view.Root);
        }
    }

    private FrameworkElement Home()
    {
        var page = Visual.Column(10);
        page.Children.Add(Hero());
        var on = Switch(owner.Config.Enabled, "GlassBar", owner.SetEnabled);
        var status = Card("\uE7E8", "GlassBar", "", on);
        void State() =>
            status.Text = owner.Config.Enabled
                ? L.T("Панель включена")
                : L.T("Используется панель Windows");
        State();
        var quality = Visual.Button("", L.T("Качество эффектов"), () => ShowQuality(false));
        quality.Background = Visual.Brush("#29BFB6FF");
        quality.Foreground = Visual.Brush(Lilac);
        quality.Padding = new Thickness(15, 8, 15, 8);
        var hint = Card("\uEC4A", L.T("Качество эффектов"), "", quality);
        var languages = new ComboBox
        {
            ItemsSource = L.Names,
            SelectedIndex = Array.IndexOf(L.Codes, L.Code),
            Width = 152,
            CornerRadius = new CornerRadius(9),
        };
        languages.SelectionChanged += (_, _) =>
        {
            if (languages.SelectedIndex < 0)
                return;
            var code = L.Codes[languages.SelectedIndex];
            if (code != L.Code)
                DispatcherQueue.TryEnqueue(() => owner.ChangeLanguage(code));
        };
        AutomationProperties.SetName(languages, L.T("Язык интерфейса"));
        Card("\uE774", L.T("Язык интерфейса"), "", languages);
        var service = owner.Updates;
        var check = Visual.Button("", "", () => _ = service.Run(true));
        check.Background = Visual.Brush("#29BFB6FF");
        check.Foreground = Visual.Brush(Lilac);
        check.Padding = new Thickness(16, 8, 16, 8);
        check.Visibility = service.Connected ? Visibility.Visible : Visibility.Collapsed;
        var version = Card(
            "\uE72C",
            L.T("Обновления") + "   ·   " + UpdateService.Installed,
            "",
            check
        );
        var auto = Switch(owner.Config.AutoUpdate, L.T("Автообновление"), b =>
        {
            owner.Config.AutoUpdate = b;
            owner.Config.Save();
            if (b)
                _ = service.Run(false);
        });
        auto.IsEnabled = service.Connected;
        Card(
            "\uE896",
            L.T("Автообновление"),
            L.T("Скачивать обновления и перезапускать GlassBar"),
            auto
        );
        update = () =>
        {
            State();
            on.IsOn = owner.Config.Enabled;
            var mode = owner.Config.Quality;
            quality.Content = mode + "   ›";
            hint.Text = L.T(Description(mode));
            version.Text = L.T(service.Status) + " " + service.Version;
            var label = service.Available ? L.T("Обновить") : L.T("Проверить");
            check.Content = label;
            ToolTipService.SetToolTip(check, label);
            AutomationProperties.SetName(check, label);
            check.IsEnabled = !service.Busy;
        };
        update();
        return new ScrollViewer
        {
            Content = page,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        ToggleSwitch Switch(bool value, string label, Action<bool> apply)
        {
            var toggle = new ToggleSwitch
            {
                OnContent = "",
                OffContent = "",
                MinWidth = 0,
                Width = 50,
                IsOn = value,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            toggle.Resources["ToggleSwitchFillOn"] = Visual.Brush(Lilac);
            AutomationProperties.SetName(toggle, label);
            toggle.Toggled += (_, _) => apply(toggle.IsOn);
            return toggle;
        }
        TextBlock Card(string glyph, string title, string hint, FrameworkElement action)
        {
            var card = new Grid
            {
                ColumnSpacing = 14,
                MinHeight = 71,
                Padding = new Thickness(18, 9, 16, 9),
                CornerRadius = new CornerRadius(15),
                Background = Blend("#FF27293C", "#FF222437"),
                BorderThickness = new Thickness(1),
                BorderBrush = Visual.Brush("#16FFFFFF"),
            };
            card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            card.ColumnDefinitions.Add(new ColumnDefinition());
            card.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = Visual.Icon(glyph, 18);
            icon.Foreground = Visual.Brush(Lilac);
            card.Children.Add(
                new Border
                {
                    Background = Visual.Brush("#18BEB8FF"),
                    Width = 37,
                    Height = 37,
                    CornerRadius = new CornerRadius(11),
                    Child = icon,
                }
            );
            var labels = Visual.Column(2);
            labels.VerticalAlignment = VerticalAlignment.Center;
            labels.Children.Add(Label(title, 15, Ink, true));
            var description = Label(hint, 12, Muted);
            description.TextWrapping = TextWrapping.Wrap;
            labels.Children.Add(description);
            if (action is ComboBox)
                description.Visibility = Visibility.Collapsed;
            action.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(labels, 1);
            Grid.SetColumn(action, 2);
            card.Children.Add(labels);
            card.Children.Add(action);
            page.Children.Add(card);
            return description;
        }
    }

    private Grid Hero()
    {
        var box = new Grid
        {
            Height = 175,
            CornerRadius = new CornerRadius(20),
            Background = Blend("#FF272445", "#FF3F356C", "#FF426A91"),
            BorderThickness = new Thickness(1),
            BorderBrush = Visual.Brush("#36D4E1FF"),
        };
        var art = new Canvas { Width = 670, Height = 175 };
        for (int i = 0; i < 17; i++)
        {
            double t = i / 16d;
            var shape = new PathFigure { StartPoint = new Point(140, 224), IsClosed = true };
            shape.Segments.Add(
                new BezierSegment
                {
                    Point1 = new(368, 217 - t * 130),
                    Point2 = new(362, 3 + t * 195),
                    Point3 = new(499, 32 + t * 133),
                }
            );
            shape.Segments.Add(
                new BezierSegment
                {
                    Point1 = new(615, 60 + t * 70),
                    Point2 = new(638, 27 - t * 94),
                    Point3 = new(707, -80 + t * 104),
                }
            );
            shape.Segments.Add(new LineSegment { Point = new(710, 230) });
            art.Children.Add(
                new Microsoft.UI.Xaml.Shapes.Path
                {
                    Data = new PathGeometry { Figures = { shape } },
                    Fill =
                        i % 5 == 0
                            ? Blend("#0029235B", "#704F49A2", "#AB7DDDEB")
                            : Blend("#011E3059", "#0FBE8CFA", "#09CCECFF"),
                    Stroke = Blend(
                        "#00CCCCFF",
                        i % 5 == 0 ? "#D6E4D9FF" : "#43C9C0FF",
                        "#ABE6F9FF"
                    ),
                    StrokeThickness = i % 5 == 0 ? 1.4 : .6,
                }
            );
        }
        box.Children.Add(
            new Viewbox
            {
                Child = art,
                Stretch = Stretch.Fill,
                IsHitTestVisible = false,
            }
        );
        var greeting = Visual.Column(7);
        greeting.VerticalAlignment = VerticalAlignment.Center;
        greeting.Margin = new Thickness(27, 0, 10, 0);
        var title = Label(L.T("Добро пожаловать"), 29, Ink, true);
        title.TextWrapping = TextWrapping.Wrap;
        greeting.Children.Add(title);
        greeting.Children.Add(Label("GlassBar  /  Desktop", 15, "#FFE3DCFF"));
        box.Children.Add(greeting);
        if (!Visual.Fast)
            Reveal(greeting);
        return box;
    }

    private void RefreshStatus() => update?.Invoke();

    internal void ApplyColors() => view?.ApplyColors();

    internal void RefreshApps() => view?.RefreshApps();

    internal void RefreshDisplays() => view?.RefreshDisplays();

    internal void ShowMonitors()
    {
        if (picking)
            Rebuild();
        Navigate(1);
    }
}
