using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace GlassBar;

internal sealed partial class SettingsWindow
{
    private bool closed,
        picking;
    private string chosenLanguage = "en";
    private QualityLevel? chosenQuality;
    private readonly Lazy<Task<DeviceProfile>> Hardware = new(() => Task.Run(DeviceProfile.Detect));

    private static string Description(QualityLevel mode) =>
        mode switch
        {
            QualityLevel.Fast => "Без размытия, анимаций и спектра",
            QualityLevel.Balance => "Стекло без размытия, переходы и спектр до 30 кадров/с",
            _ => "Жидкое стекло, блики за курсором и плавный спектр",
        };

    private static void Reveal(FrameworkElement element, int delay = 0)
    {
        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
            return;
        var motion = new TranslateTransform { Y = 12 };
        element.RenderTransform = motion;
        element.Opacity = 0;
        element.Loaded += (_, _) =>
        {
            var sequence = new Storyboard();
            void Animate(DependencyObject target, string property, double from, double to)
            {
                var animation = new DoubleAnimation
                {
                    BeginTime = TimeSpan.FromMilliseconds(delay),
                    From = from,
                    To = to,
                    Duration = TimeSpan.FromMilliseconds(660),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                };
                Storyboard.SetTarget(animation, target);
                Storyboard.SetTargetProperty(animation, property);
                sequence.Children.Add(animation);
            }
            Animate(element, "Opacity", 0, 1);
            Animate(motion, "Y", 12, 0);
            sequence.Begin();
        };
    }

    private static TextBlock Centered(
        string text,
        double size,
        string color = Ink,
        bool bold = false
    )
    {
        var label = Label(text, size, color, bold);
        label.TextAlignment = TextAlignment.Center;
        label.TextWrapping = TextWrapping.Wrap;
        return label;
    }

    private static Button Primary(string text, Action run)
    {
        var row = Visual.Row(18);
        row.Children.Add(Label(text, 15, "#FF171936", true));
        var arrow = Visual.Icon("\uE72A", 15);
        arrow.Foreground = Visual.Brush("#FF171936");
        row.Children.Add(arrow);
        var button = Visual.Button(row, text, run);
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.Padding = new Thickness(28, 12, 28, 12);
        button.CornerRadius = new CornerRadius(24);
        button.Background = Blend("#FFD6C7FF", "#FFAECFFF");
        button.Foreground = Visual.Brush(Ink);
        ToolTipService.SetToolTip(button, null);
        return button;
    }

    private static void PlaceCards(Grid grid, int wideColumns)
    {
        void Arrange(int count)
        {
            if (grid.ColumnDefinitions.Count == count)
                return;
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (var c = 0; c < count; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (var i = 0; i < grid.Children.Count; i++)
            {
                if (i % count == 0)
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetColumn((FrameworkElement)grid.Children[i], i % count);
                Grid.SetRow((FrameworkElement)grid.Children[i], i / count);
            }
        }
        Arrange(wideColumns);
        grid.SizeChanged += (_, e) =>
            Arrange(e.NewSize.Width < 210 * wideColumns ? 1 : wideColumns);
    }

    private sealed class Choices<T>(T initial, Action<T> select)
        where T : notnull
    {
        private readonly Dictionary<T, (Button Button, Border Mark)> cards = [];
        internal Grid Root { get; } = new() { RowSpacing = 10, ColumnSpacing = 13 };
        internal T Current { get; private set; } = initial;

        internal void Add(T value, string name, FrameworkElement body, bool tall = false)
        {
            var card = new Grid();
            card.Children.Add(body);
            var mark = new Border
            {
                Width = 19,
                Height = 19,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = tall ? VerticalAlignment.Top : VerticalAlignment.Center,
                Child = Visual.Icon("\uE73E", 11),
            };
            card.Children.Add(mark);
            var button = Visual.Button(card, name, () =>
            {
                Current = value;
                select(value);
                foreach (var key in cards.Keys)
                    Paint(key);
            });
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.VerticalAlignment = VerticalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.BorderThickness = new Thickness(1.5);
            button.CornerRadius = new CornerRadius(tall ? 19 : 14);
            button.Padding = tall ? new Thickness(15, 15, 15, 21) : new Thickness(17, 11, 17, 11);
            button.Foreground = Visual.Brush(Ink);
            ToolTipService.SetToolTip(button, null);
            Root.Children.Add(button);
            cards[value] = (button, mark);
            Paint(value);
        }

        private void Paint(T value)
        {
            var (button, mark) = cards[value];
            bool active = value.Equals(Current);
            button.BorderBrush = Visual.Brush(active ? Lilac : "#21FFFFFF");
            button.Background = active
                ? Blend("#FF413A67", "#FF2A304F")
                : Blend("#EB282A40", "#ED202236");
            mark.BorderBrush = Visual.Brush(active ? Lilac : "#659FA5C7");
            mark.Background = Visual.Brush(active ? Lilac : "#00000000");
            mark.BorderThickness = new Thickness(active ? 0 : 1);
            var glyph = (FontIcon)mark.Child;
            glyph.Foreground = Visual.Brush("#FF201B37");
            glyph.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(button, active ? "✓" : "");
        }
    }

    private void Present(StackPanel page, int step, bool welcome)
    {
        update = null;
        picking = true;
        var canvas = new Grid
        {
            RequestedTheme = ElementTheme.Dark,
            Background = Blend("#FF1A1B31", "#FF151626", "#FF10111F"),
        };
        var halo = new RadialGradientBrush
        {
            Center = new(.5, .15),
            GradientOrigin = new(.5, .15),
            RadiusX = .58,
            RadiusY = .70,
            GradientStops =
            {
                new GradientStop { Color = Visual.Color("#834A4393") },
                new GradientStop { Color = Visual.Color("#0044428B"), Offset = 1 },
            },
        };
        canvas.Children.Add(new Border { Background = halo, IsHitTestVisible = false });
        var ribbons = Ribbons();
        canvas.SizeChanged += (_, e) => ribbons.Opacity = e.NewSize.Width < 760 ? .26 : 1;
        canvas.Children.Add(ribbons);
        var column = Visual.Column(0);
        column.Margin = new Thickness(23, 24, 23, 22);
        column.Children.Add(page);
        if (step > 0)
        {
            var steps = Visual.Row(6);
            steps.HorizontalAlignment = HorizontalAlignment.Center;
            steps.Margin = new Thickness(0, 24, 0, 0);
            for (int i = 1; i <= 2; i++)
                steps.Children.Add(
                    new Border
                    {
                        Width = step == i ? 22 : 6,
                        Height = 5,
                        CornerRadius = new CornerRadius(3),
                        Background = Visual.Brush(step == i ? Lilac : "#FF515475"),
                    }
                );
            column.Children.Add(steps);
        }
        canvas.Children.Add(
            new ScrollViewer
            {
                Content = column,
                MaxWidth = welcome ? 666 : 830,
                VerticalAlignment = VerticalAlignment.Center,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            }
        );
        Content = canvas;
    }

    private void ShowWelcome()
    {
        _ = Hardware.Value;
        var page = Visual.Column(0);
        var hero = Visual.Column(6);
        hero.Children.Add(
            new Viewbox
            {
                Width = 58,
                Height = 58,
                Child = Logo(),
                Margin = new Thickness(0, 0, 0, 7),
            }
        );
        hero.Children.Add(Centered("Welcome to GlassBar", 36, Ink, true));
        hero.Children.Add(Centered("Choose your language", 17, "#FFD8D5EE"));
        var choices = new Choices<string>(chosenLanguage, language => chosenLanguage = language);
        foreach (
            var index in Enumerable
                .Range(0, L.Codes.Length)
                .OrderByDescending(i => L.Codes[i] == "en")
        )
        {
            var row = Visual.Row(14);
            row.Children.Add(
                new Border
                {
                    Width = 35,
                    Height = 28,
                    CornerRadius = new CornerRadius(8),
                    Background = Visual.Brush("#17D1D1FF"),
                    Child = Centered(L.Codes[index].ToUpperInvariant(), 12, "#FFD8D1FF", true),
                }
            );
            row.Children.Add(Label(L.Names[index], 16, Ink, true));
            choices.Add(L.Codes[index], L.Names[index], row);
        }
        PlaceCards(choices.Root, 2);
        choices.Root.Margin = new Thickness(0, 26, 0, 26);
        var next = Primary("Continue", () => ShowQuality(true));
        page.Children.Add(hero);
        page.Children.Add(choices.Root);
        page.Children.Add(next);
        Reveal(hero);
        Reveal(choices.Root, 130);
        Reveal(next, 230);
        Present(page, 1, true);
    }

    private async void ShowQuality(bool setup)
    {
        if (closed)
            return;
        var source = Content;
        DeviceProfile profile;
        try
        {
            profile = await Hardware.Value.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            Program.Log(ex);
            profile = new(Environment.ProcessorCount, 0, null);
        }
        if (closed || Content != source)
            return;
        var language = setup ? chosenLanguage : L.Code;
        var t = L.Preview(language);
        var page = Visual.Column(0);
        var heading = Visual.Column(8);
        heading.Children.Add(Centered(t("Выберите качество эффектов"), 32, Ink, true));
        heading.Children.Add(
            Centered(t("Чем больше эффектов, тем выше нагрузка на видеокарту."), 15, "#FFD8D5EE")
        );
        page.Children.Add(heading);
        var initial = setup
            ? chosenQuality ?? (owner.Config.Fast ? QualityLevel.Fast : profile.Recommended)
            : owner.Config.Quality;
        var choices = new Choices<QualityLevel>(initial, value => chosenQuality = value);
        foreach (var level in Enum.GetValues<QualityLevel>())
        {
            var body = Visual.Column(9);
            var badge = Label(t("Рекомендуем"), 12, "#FFAFF3DC", true);
            var chip = new Border
            {
                Padding = new Thickness(9, 3, 9, 3),
                CornerRadius = new CornerRadius(10),
                Background = Visual.Brush("#2134D8A5"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 22, 0),
                Child = badge,
                Opacity = level == profile.Recommended ? 1 : 0,
            };
            if (level != profile.Recommended)
                AutomationProperties.SetAccessibilityView(
                    badge,
                    Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw
                );
            body.Children.Add(chip);
            var sample = Sample(level);
            body.Children.Add(sample);
            var title = Centered(level.ToString(), 22, Ink, true);
            body.Children.Add(title);
            var description = Centered(t(Description(level)), 14, "#FFD7D7E9");
            description.MinHeight = 60;
            body.Children.Add(description);
            choices.Add(level, level.ToString(), body, true);
            var card = (Button)choices.Root.Children[^1];
            choices.Root.SizeChanged += (_, e) =>
            {
                bool narrow = e.NewSize.Width < 630;
                chip.Visibility = sample.Visibility = narrow
                    ? Visibility.Collapsed
                    : Visibility.Visible;
                title.Text =
                    narrow && level == profile.Recommended
                        ? level + "   ·   " + badge.Text
                        : level.ToString();
                title.Margin = narrow ? new Thickness(22, 0, 22, 0) : new Thickness(0);
                title.FontSize = narrow ? 17 : 22;
                description.MinHeight = narrow ? 0 : 60;
                body.Spacing = narrow ? 3 : 9;
                card.Padding = narrow
                    ? new Thickness(12, 10, 12, 10)
                    : new Thickness(15, 15, 15, 21);
            };
            AutomationProperties.SetHelpText(
                card,
                (level == profile.Recommended ? t("Рекомендуем") + ". " : "") + description.Text
            );
        }
        PlaceCards(choices.Root, 3);
        choices.Root.Margin = new Thickness(0, 27, 0, 0);
        page.Children.Add(choices.Root);
        var hardware = new List<string>();
        var graphics = profile.Graphics;
        string GB(long mib) => Math.Round(mib / 1024d) + " " + t("ГБ");
        hardware.Add(
            graphics == null
                ? t("Видеокарта не определена")
                : graphics.Name
                    + (
                        graphics.VideoMiB >= 1024 && !graphics.Software
                            ? "  " + GB(graphics.VideoMiB)
                            : ""
                    )
        );
        if (profile.MemoryMiB > 0)
            hardware.Add(t("ОЗУ") + "  " + GB(profile.MemoryMiB));
        hardware.Add(t("Потоки ЦП") + "  " + profile.Threads);
        var detected = Centered(string.Join("    ·    ", hardware), 13, Muted);
        detected.Margin = new Thickness(6, 19, 6, 28);
        page.Children.Add(detected);
        var controls = Visual.Row(16);
        controls.HorizontalAlignment = HorizontalAlignment.Center;
        var back = Visual.Button(t("Назад"), t("Назад"), () =>
        {
            if (setup)
                ShowWelcome();
            else
                Rebuild();
        });
        back.CornerRadius = new CornerRadius(22);
        back.Padding = new Thickness(19, 12, 19, 12);
        back.Foreground = Visual.Brush(Ink);
        back.Background = Visual.Brush("#14DBD7FF");
        controls.Children.Add(back);
        controls.Children.Add(Primary(t(setup ? "Запустить GlassBar" : "Применить"), () =>
            {
                if (setup)
                    owner.CompleteSetup(language, choices.Current);
                else
                {
                    owner.Config.Quality = choices.Current;
                    owner.Save();
                    Rebuild();
                }
            }));
        page.Children.Add(controls);
        if (setup || !Visual.Fast)
        {
            Reveal(heading);
            Reveal(choices.Root, 70);
            Reveal(controls, 140);
        }
        Present(page, setup ? 2 : 0, false);
    }

    private static Grid Sample(QualityLevel level)
    {
        var scene = new Grid
        {
            Height = 78,
            MaxWidth = 183,
            IsHitTestVisible = false,
        };
        var color = level switch
        {
            QualityLevel.Fast => "#FF6CEAD4",
            QualityLevel.Balance => "#FF84BFFF",
            _ => "#FFE5A6FF",
        };
        var halo = new RadialGradientBrush();
        halo.GradientStops.Add(new GradientStop { Color = Visual.Color("#46" + color[3..]) });
        halo.GradientStops.Add(
            new GradientStop { Color = Visual.Color("#00" + color[3..]), Offset = 1 }
        );
        scene.Background = halo;
        if (level != QualityLevel.Fast)
        {
            for (var i = 0; i < (level == QualityLevel.Balance ? 1 : 2); i++)
            {
                scene.Children.Add(
                    new Border
                    {
                        Width = 108,
                        Height = 31,
                        CornerRadius = new CornerRadius(18),
                        Background = Blend("#20FFFFFF", i == 0 ? color : "#FF7892FC", "#20FFFFFF"),
                        RenderTransformOrigin = new(.5, .5),
                        RenderTransform = new RotateTransform { Angle = i == 0 ? -23 : 21 },
                        Opacity = .75,
                    }
                );
            }
        }
        var dock = new Grid
        {
            Height = 36,
            Width = 147,
            CornerRadius = new CornerRadius(18),
            Background =
                level == QualityLevel.Fast
                    ? Visual.Brush("#FF3A485D")
                    : Blend("#94F1FBFF", "#71455282", "#89A0CEFF"),
            BorderThickness = new Thickness(1),
            BorderBrush = Blend("#EFF6FFFF", "#50FFFFFF", "#DCDEFFFF"),
        };
        var icons = Visual.Row(8);
        icons.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (var glyph in new[] { "\uE80F", "\uE8B7", "\uE93C", "\uE721" })
        {
            bool accent = glyph == "\uE93C";
            var icon = Visual.Icon(glyph, accent ? 14 : 13);
            icon.Foreground = Visual.Brush(accent ? "#FF182038" : Ink);
            icons.Children.Add(
                new Border
                {
                    Width = 23,
                    Height = 23,
                    CornerRadius = new CornerRadius(8),
                    Child = icon,
                    Background = Visual.Brush(accent ? color : "#12FFFFFF"),
                }
            );
        }
        dock.Children.Add(icons);
        scene.Children.Add(dock);
        return scene;
    }

    // Fine translucent contours frame the logo, leaving the central text clear.
    private static Viewbox Ribbons()
    {
        var art = new Canvas { Width = 920, Height = 265 };
        for (int i = 0; i < 21; i++)
        {
            double t = i / 20d;
            var curve = new PathFigure { StartPoint = new(-5, 65 + t * 155) };
            curve.Segments.Add(
                new BezierSegment
                {
                    Point1 = new(167, 234 - t * 158),
                    Point2 = new(161, -28 + t * 93),
                    Point3 = new(379, 73 + t * 30),
                }
            );
            curve.Segments.Add(
                new BezierSegment
                {
                    Point1 = new(627, 211 + t * 65),
                    Point2 = new(691, -69 + t * 294),
                    Point3 = new(930, 93 - t * 78),
                }
            );
            var stroke = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0) };
            void Color(double position, string value) =>
                stroke.GradientStops.Add(
                    new GradientStop { Color = Visual.Color(value), Offset = position }
                );
            Color(0, "#B3968EFF");
            Color(.16, "#FFC0ABFF");
            Color(.30, "#006C7FC8");
            Color(.70, "#006C7FC8");
            Color(.84, "#FF89C9FF");
            Color(1, "#FFACF2FF");
            art.Children.Add(
                new Microsoft.UI.Xaml.Shapes.Path
                {
                    Data = new PathGeometry { Figures = { curve } },
                    Stroke = stroke,
                    StrokeThickness = i % 7 == 0 ? 1.4 : .8,
                    Opacity = i % 7 == 0 ? .61 : .21,
                }
            );
        }
        return new Viewbox
        {
            Child = art,
            Stretch = Stretch.Fill,
            Height = 265,
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Top,
        };
    }
}
