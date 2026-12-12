using GlassBar.Shell;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace GlassBar;

internal sealed class SettingsView
{
    private readonly Controller owner;
    private readonly Grid frame = new() { Padding = new Thickness(22), ColumnSpacing = 24 };
    private readonly StackPanel menu = Visual.Column(4),
        page = Visual.Column(12);
    private readonly ScrollViewer scroll = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer savePreview;
    private readonly TextBlock headingTitle = Visual.Text(L.T("Настройки"), 22);
    private readonly Button exit;
    private readonly Button? backButton;
    private readonly bool compact;
    private int selected;
    private readonly List<Button> sections = [];
    private Grid? editor;
    private Action? refreshEditor,
        refreshGames;
    private readonly Border marker = new()
    {
        Width = 3,
        VerticalAlignment = VerticalAlignment.Top,
        HorizontalAlignment = HorizontalAlignment.Right,
        CornerRadius = new CornerRadius(2),
        Opacity = .62,
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
    };
    internal Grid Root => frame;
    internal static string[] Sections =>
        [
            L.T("Оформление"),
            L.T("Мониторы"),
            L.T("Панель"),
            L.T("Приложения"),
            L.T("Игры"),
            L.T("Виджеты"),
        ];

    internal SettingsView(Controller owner, Action? back = null)
    {
        this.owner = owner;
        savePreview = frame.DispatcherQueue.CreateTimer();
        savePreview.Interval = TimeSpan.FromMilliseconds(280);
        savePreview.IsRepeating = false;
        savePreview.Tick += (_, _) => owner.Config.Save();
        frame.Unloaded += (_, _) =>
        {
            if (savePreview.IsRunning)
            {
                savePreview.Stop();
                owner.Config.Save();
            }
        };
        compact = back != null;
        if (compact)
        {
            frame.Padding = new Thickness(0);
            frame.RowSpacing = 10;
            frame.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            frame.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        else
        {
            menu.Visibility = Visibility.Collapsed;
            frame.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
            frame.ColumnSpacing = 0;
            frame.ColumnDefinitions.Add(new ColumnDefinition());
        }
        frame.Children.Add(menu);
        scroll.Content = page;
        scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        if (compact)
        {
            Grid.SetRow(scroll, 1);
            scroll.MaxHeight = 340;
        }
        else
            Grid.SetColumn(scroll, 1);
        frame.Children.Add(scroll);
        Grid.SetRow(marker, Grid.GetRow(scroll));
        Grid.SetColumn(marker, Grid.GetColumn(scroll));
        frame.Children.Add(marker);
        scroll.ViewChanged += (_, _) => UpdateMarker();
        scroll.SizeChanged += (_, _) => UpdateMarker();
        page.SizeChanged += (_, _) => UpdateMarker();
        var heading = Visual.Row();
        if (back != null)
            heading.Children.Add(
                backButton = Visual.Button(Visual.Icon("\uE72B"), L.T("Назад в Super"), back)
            );
        heading.Children.Add(headingTitle);
        var header = new Grid();
        header.Children.Add(heading);
        if (compact)
        {
            var desktop = Visual.Button(Visual.Icon("\uE7F4", 16), "GlassBar Desktop", () =>
                owner.ShowSettings()
            );
            desktop.HorizontalAlignment = HorizontalAlignment.Right;
            desktop.Margin = new Thickness(0, 0, 85, 0);
            header.Children.Add(desktop);
        }
        menu.Children.Add(header);
        var nav = new Grid { RowSpacing = 2, ColumnSpacing = 3 };
        int cols = compact ? 3 : 1;
        for (int col = 0; col < cols; col++)
            nav.ColumnDefinitions.Add(new ColumnDefinition());
        menu.Children.Add(nav);
        for (int i = 0; i < Sections.Length; i++)
        {
            int index = i;
            var button = Visual.Button(Sections[i], Sections[i], () => Select(index));
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            if (i % cols == 0)
                nav.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(button, i / cols);
            Grid.SetColumn(button, i % cols);
            sections.Add(button);
            nav.Children.Add(button);
        }
        exit = Visual.Button(L.T("Выйти из GlassBar"), L.T("Выйти из GlassBar"), owner.Stop);
        if (compact)
        {
            exit.HorizontalAlignment = HorizontalAlignment.Right;
            exit.Content = L.T("Выйти");
            header.Children.Add(exit);
        }
        else
        {
            exit.Margin = new Thickness(0, 22, 0, 0);
            menu.Children.Add(exit);
        }
        ApplyColors();
        Select(0);
    }

    internal void ApplyColors()
    {
        var p = owner.Config.Colors;
        Visual.Theme(frame, p);
        frame.Background = compact ? null : Visual.Glass(p);
        if (!compact)
            frame.CornerRadius = new CornerRadius(18);
        var ink = Visual.Brush(p.Ink);
        marker.Background = Visual.Brush(p.Accent);
        exit.Foreground = headingTitle.Foreground = ink;
        if (backButton != null)
            backButton.Foreground = ink;
        foreach (var section in sections)
            section.Foreground = ink;
        UpdateNav();
    }

    private void UpdateMarker()
    {
        double height = scroll.ViewportHeight;
        bool show = selected != 3 && height > 0 && scroll.ScrollableHeight > 1;
        marker.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show)
            return;
        marker.Height = Math.Min(height, Math.Max(24, height * height / scroll.ExtentHeight));
        double offset = (height - marker.Height) * scroll.VerticalOffset / scroll.ScrollableHeight;
        marker.Margin = new Thickness(0, Math.Max(0, offset), 0, 0);
    }

    private void UpdateNav()
    {
        for (int i = 0; i < sections.Count; i++)
        {
            sections[i].Background =
                i == selected ? Visual.GlassInset(owner.Config.Colors) : Visual.Brush("#00000000");
            sections[i].CornerRadius = new CornerRadius(10);
        }
    }

    internal void RefreshDisplays()
    {
        if (selected == 1)
            Select(1);
    }

    internal void RefreshApps()
    {
        if (selected == 3)
            refreshEditor?.Invoke();
        if (selected == 4)
            refreshGames?.Invoke();
    }

    internal void Select(int index)
    {
        if (index != selected)
            scroll.ChangeView(null, 0, null, true);
        selected = index;
        refreshGames = null;
        scroll.Visibility = index == 3 ? Visibility.Collapsed : Visibility.Visible;
        if (editor != null)
            editor.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        marker.Visibility = Visibility.Collapsed;
        page.Margin = new Thickness(0, 0, index == 0 ? 0 : 9, 0);
        frame.DispatcherQueue.TryEnqueue(UpdateMarker);
        UpdateNav();
        page.Children.Clear();
        if (index != 3 && (!compact || index != 0))
            page.Children.Add(Visual.Text(Sections[index], 22));
        for (int i = 0; i < Sections.Length; i++)
            sections[i].FontWeight =
                i == selected
                    ? Microsoft.UI.Text.FontWeights.SemiBold
                    : Microsoft.UI.Text.FontWeights.Normal;
        switch (index)
        {
            case 0:
                Setting(L.T("Чистое стекло"), owner.Config.ClearGlass, value =>
                    owner.Config.ClearGlass = value
                );
                var swatches = new Grid { RowSpacing = 8, ColumnSpacing = 8 };
                page.Children.Add(swatches);
                for (int i = 0; i < 3; i++)
                    swatches.ColumnDefinitions.Add(new ColumnDefinition());
                for (int i = 0; i < 4; i++)
                    swatches.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                for (int i = 0; i < Palette.All.Length; i++)
                {
                    var p = Palette.All[i];
                    var stack = Visual.Column(8);
                    stack.Children.Add(
                        new Border
                        {
                            Height = 4,
                            Width = 28,
                            HorizontalAlignment = HorizontalAlignment.Left,
                            CornerRadius = new CornerRadius(2),
                            Background = Visual.Brush(p.Accent),
                        }
                    );
                    var label = Visual.Text(L.T(p.Name), 14);
                    label.Foreground = Visual.Brush(p.Ink);
                    stack.Children.Add(label);
                    var b = Visual.Button(stack, L.T(p.Name), () =>
                    {
                        owner.Config.Theme = p.Name;
                        owner.Save();
                        ApplyColors();
                        Select(0);
                    });
                    b.Background = Visual.Glass(p);
                    b.BorderBrush = Visual.Brush(p.Name == owner.Config.Theme ? p.Accent : p.Rim);
                    b.BorderThickness = new Thickness(p.Name == owner.Config.Theme ? 2 : 1);
                    b.HorizontalAlignment = HorizontalAlignment.Stretch;
                    b.HorizontalContentAlignment = HorizontalAlignment.Left;
                    b.Padding = compact ? new Thickness(10, 9, 10, 9) : new Thickness(12);
                    Grid.SetRow(b, i / 3);
                    Grid.SetColumn(b, i % 3);
                    swatches.Children.Add(b);
                }
                break;
            case 1:
                foreach (var display in owner.Displays)
                {
                    page.Children.Add(
                        Visual.Text(
                            (display.Primary ? L.T("Основной экран") : L.T("Дополнительный экран"))
                                + " · "
                                + display.Bounds.Width
                                + " × "
                                + display.Bounds.Height,
                            15
                        )
                    );
                    var combo = new ComboBox
                    {
                        ItemsSource = new[]
                        {
                            L.T("Без панели"),
                            "GlassBar",
                            L.T("Панель Windows"),
                        },
                        SelectedIndex = (int)owner.Config.Mode(display),
                        MinWidth = 185,
                    };
                    combo.SelectionChanged += (_, _) =>
                    {
                        if (combo.SelectedIndex < 0)
                            return;
                        owner.Config.Monitors[display.Id] = (PanelMode)combo.SelectedIndex;
                        owner.Save(true);
                    };
                    page.Children.Add(combo);
                }
                break;
            case 2:
                var quality = new ComboBox
                {
                    Header = L.T("Качество эффектов"),
                    ItemsSource = Enum.GetNames<QualityLevel>(),
                    SelectedIndex = (int)owner.Config.Quality,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                };
                quality.SelectionChanged += (_, _) =>
                {
                    if (
                        quality.SelectedIndex < 0
                        || (int)owner.Config.Quality == quality.SelectedIndex
                    )
                        return;
                    owner.Config.Quality = (QualityLevel)quality.SelectedIndex;
                    owner.Save();
                };
                page.Children.Add(quality);
                Setting(L.T("Сворачивать панель в линию"), owner.Config.AutoCollapse, value =>
                    owner.Config.AutoCollapse = value
                );
                LayoutOptions(false);
                Setting(L.T("Спектр музыки на линии"), owner.Config.MusicPulse, value =>
                    owner.Config.MusicPulse = value
                );
                LayoutOptions(true);
                page.Children.Add(Visual.Text(L.T("Элементы"), 17));
                foreach (
                    var item in new[]
                    {
                        ("apps", L.T("Значки приложений")),
                        ("search", L.T("Поиск приложений")),
                        ("tray", L.T("Системный трей")),
                        ("volume", L.T("Звук и яркость")),
                        ("connections", L.T("Подключения")),
                        ("clock", L.T("Часы")),
                    }
                )
                    Toggle(page, item.Item1, item.Item2);
                break;
            case 3:
                owner.UpdateCatalog();
                if (editor == null)
                    EditApps();
                refreshEditor?.Invoke();
                break;
            case 4:
                owner.UpdateCatalog();
                Games();
                break;
            case 5:
                Widgets();
                break;
        }
    }

    private void LayoutOptions(bool line)
    {
        var config = owner.Config;
        var section = Visual.Column(4);
        var toggle = Visual.Button(
            line ? L.T("Свёрнутая линия") : L.T("Развёрнутая панель"),
            line ? L.T("Свёрнутая линия") : L.T("Развёрнутая панель")
        );
        toggle.HorizontalAlignment = HorizontalAlignment.Stretch;
        toggle.Height = 38;
        toggle.Background = Visual.GlassInset(config.Colors);
        toggle.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var header = new Grid();
        var caption = Visual.Text((string)toggle.Content, 15);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(
            caption,
            Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw
        );
        header.Children.Add(caption);
        var chevron = Visual.Icon("\uE70D", 12);
        chevron.HorizontalAlignment = HorizontalAlignment.Right;
        header.Children.Add(chevron);
        toggle.Content = header;
        var content = Visual.Column(5);
        content.Visibility = Visibility.Collapsed;
        toggle.Click += (_, _) =>
        {
            bool open = content.Visibility == Visibility.Collapsed;
            content.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            chevron.Glyph = open ? "\uE70E" : "\uE70D";
            if (open && compact)
            {
                scroll.UpdateLayout();
                double top = section.TransformToVisual(page).TransformPoint(new(0, 0)).Y;
                scroll.ChangeView(null, top, null, true);
            }
        };
        section.Children.Add(toggle);
        section.Children.Add(content);
        page.Children.Add(section);
        var reset = new List<Action>();
        void SliderRow(
            string name,
            string units,
            int min,
            int max,
            int step,
            int value,
            int standard,
            Action<int> set
        )
        {
            var head = new Grid();
            var label = Visual.Text(value + units, 13);
            label.HorizontalAlignment = HorizontalAlignment.Right;
            label.Foreground = Visual.Brush(config.Colors.Accent);
            var fieldName = Visual.Text(name, 13);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(
                fieldName,
                Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw
            );
            head.Children.Add(fieldName);
            head.Children.Add(label);
            content.Children.Add(head);
            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                StepFrequency = step,
                Value = value,
                IsThumbToolTipEnabled = false,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, name);
            Visual.SliderTheme(slider, config.Colors);
            content.Children.Add(slider);
            reset.Add(() => slider.Value = standard);
            slider.ValueChanged += (_, e) =>
            {
                int v = (int)Math.Round(e.NewValue);
                set(v);
                label.Text = v + units;
                owner.PreviewDock();
                savePreview.Stop();
                savePreview.Start();
            };
        }
        if (line)
        {
            SliderRow(L.T("Ширина линии"), "", 120, 760, 10, config.LineWidth, 320, v =>
                config.LineWidth = v
            );
            SliderRow(L.T("Толщина линии"), "", 5, 20, 1, config.LineHeight, 9, v =>
                config.LineHeight = v
            );
            SliderRow(L.T("Непрозрачность линии"), "%", 20, 100, 1, config.LineOpacity, 75, v =>
                config.LineOpacity = v
            );
            SliderRow(L.T("Высота спектра"), "", 2, 32, 1, config.SpectrumHeight, 16, v =>
                config.SpectrumHeight = v
            );
            SliderRow(
                L.T("Время раскрытия"),
                L.T(" мс"),
                100,
                650,
                10,
                config.OpenDuration,
                320,
                v => config.OpenDuration = v
            );
        }
        else
        {
            SliderRow(L.T("Высота панели"), "", 38, 60, 1, config.DockHeight, 42, v =>
                config.DockHeight = v
            );
            SliderRow(L.T("Отступ снизу"), "", 0, 40, 1, config.DockGap, 9, v =>
                config.DockGap = v
            );
            SliderRow(L.T("Максимальная ширина"), "%", 55, 96, 1, config.DockWidthPercent, 78, v =>
                config.DockWidthPercent = v
            );
            SliderRow(L.T("Плотность оттенка"), "%", 35, 100, 1, config.Tint, 100, v =>
                config.Tint = v
            );
            SliderRow(L.T("Яркость бликов"), "%", 0, 100, 1, config.Shine, 65, v =>
                config.Shine = v
            );
            SliderRow(L.T("Свернуть через"), L.T(" с"), 1, 15, 1, config.IdleSeconds, 2, v =>
                config.IdleSeconds = v
            );
        }
        content.Children.Add(
            Visual.Button(
                L.T("Вернуть исходные значения"),
                line ? L.T("Сбросить линию") : L.T("Сбросить панель"),
                () => reset.ForEach(apply => apply())
            )
        );
    }

    private void Widgets()
    {
        foreach (var item in owner.Widgets.Items)
        {
            var block = Visual.Column(5);
            block.Background = Visual.Brush(
                Visual.Mode(owner.Config.Colors) == ElementTheme.Dark ? "#16FFFFFF" : "#0E30231D"
            );
            block.CornerRadius = new CornerRadius(10);
            block.Padding = new Thickness(10, 4, 10, 4);
            var head = new Grid();
            var toggle = new CheckBox
            {
                Content = L.T(item.Name),
                IsChecked = owner.Config.Visible(item.Id),
            };
            toggle.Click += (_, _) =>
            {
                if (toggle.IsChecked == true)
                    owner.Config.Hidden.Remove(item.Id);
                else
                    owner.Config.Hidden.Add(item.Id);
                owner.Save();
            };
            head.Children.Add(toggle);
            block.Children.Add(head);
            if (item.Options is { Count: > 0 })
            {
                var details = Visual.Column(4);
                details.Visibility = Visibility.Collapsed;
                var gear = Visual.Button(
                    Visual.Icon("\uE713", 15),
                    L.T("Настроить") + " · " + L.T(item.Name),
                    () =>
                        details.Visibility =
                            details.Visibility == Visibility.Visible
                                ? Visibility.Collapsed
                                : Visibility.Visible
                );
                gear.HorizontalAlignment = HorizontalAlignment.Right;
                head.Children.Add(gear);
                foreach (var option in item.Options)
                {
                    var setting = new CheckBox
                    {
                        Content = new TextBlock
                        {
                            Text = L.T(option.Label),
                            TextWrapping = TextWrapping.Wrap,
                        },
                        IsChecked = owner.Config.Option(item.Id, option),
                    };
                    setting.Click += (_, _) =>
                    {
                        owner.Config.WidgetSettings[item.Id + "/" + option.Key] =
                            setting.IsChecked == true;
                        owner.Save();
                    };
                    details.Children.Add(setting);
                    if (option.Description != null)
                    {
                        var hint = Visual.Text(L.T(option.Description), 12);
                        hint.TextWrapping = TextWrapping.Wrap;
                        hint.Opacity = .8;
                        hint.Margin = new Thickness(0, 0, 0, 6);
                        details.Children.Add(hint);
                    }
                }
                block.Children.Add(details);
            }
            if (owner.Config.Floating.ContainsKey(item.Id))
            {
                var back = Visual.Button(L.T("Вернуть на панель"), L.T("Вернуть на панель"), () =>
                {
                    if (owner.Detached(item.Id))
                        owner.DockWidget(item.Id);
                    else
                    {
                        owner.Config.Floating.Remove(item.Id);
                        owner.Save();
                    }
                    Select(5);
                });
                block.Children.Add(back);
            }
            page.Children.Add(block);
        }
        var actions = Visual.Row();
        var open = Visual.Button(L.T("Папка виджетов"), L.T("Открыть папку виджетов"));
        open.Click += (_, _) => Menus.Try(open, () => Visual.OpenUri(owner.Widgets.DirectoryPath));
        actions.Children.Add(open);
        var refresh = Visual.Button(L.T("Обновить"), L.T("Найти новые виджеты"));
        refresh.Click += (_, _) => Menus.Try(refresh, () =>
            {
                owner.Widgets.Discover();
                owner.Save();
                Select(5);
            });
        actions.Children.Add(refresh);
        page.Children.Add(actions);
        var note = Visual.Text(
            L.T(
                "Поместите папку расширения в каталог виджетов и нажмите «Обновить». Устанавливайте только проверенные DLL."
            ),
            12
        );
        note.TextWrapping = TextWrapping.Wrap;
        page.Children.Add(note);
    }

    private void Setting(string name, bool enabled, Action<bool> update)
    {
        var check = new CheckBox { Content = name, IsChecked = enabled };
        check.Click += (_, _) =>
        {
            update(check.IsChecked == true);
            owner.Save();
        };
        page.Children.Add(check);
    }

    private void Games()
    {
        Setting(L.T("Полностью скрывать панель в играх"), owner.Config.HideInGames, value =>
            owner.Config.HideInGames = value
        );
        var filter = new TextBox { PlaceholderText = L.T("Название приложения или путь к .exe") };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
            filter,
            L.T("Приложение для правила")
        );
        page.Children.Add(filter);
        var options = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            DisplayMemberPath = nameof(AppEntry.Name),
            PlaceholderText = L.T("Выберите приложение"),
        };
        page.Children.Add(options);
        var feedback = Visual.Text("", 13);
        feedback.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(
            feedback,
            Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite
        );
        page.Children.Add(feedback);
        AppEntry[] apps = [];
        var actions = Visual.Row();
        page.Children.Add(actions);
        var rules = Visual.Column(4);
        page.Children.Add(rules);
        void Draw()
        {
            rules.Children.Clear();
            foreach (var (id, rule) in owner.Config.GameRules)
            {
                var row = Visual.Row(4);
                var label = Visual.Text(
                    (
                        apps.FirstOrDefault(a =>
                            a.Id.Equals(id, StringComparison.OrdinalIgnoreCase)
                        )?.Name
                        ?? Path.GetFileName(id)
                    )
                        + (
                            rule == GameRule.Hide
                                ? " · " + L.T("скрывать")
                                : " · " + L.T("разрешить")
                        ),
                    12
                );
                label.MaxWidth = 212;
                row.Children.Add(label);
                row.Children.Add(
                    Visual.Button(
                        Visual.Icon("\uE711", 12),
                        L.T("Убрать правило") + " " + label.Text,
                        () =>
                        {
                            owner.Config.GameRules.Remove(id);
                            owner.Save();
                            Draw();
                        }
                    )
                );
                rules.Children.Add(row);
            }
        }
        var hide = Visual.Button(L.T("Скрывать"), L.T("Скрывать для приложения"));
        var allow = Visual.Button(L.T("Разрешить панель"), L.T("Разрешить для приложения"));
        actions.Children.Add(hide);
        actions.Children.Add(allow);
        string? selectedId = null;
        int revision = 0;
        hide.Click += (_, _) => Add(GameRule.Hide);
        allow.Click += (_, _) => Add(GameRule.Allow);
        void Status(string? id, string message = "")
        {
            selectedId = id;
            hide.IsEnabled = allow.IsEnabled = id != null;
            feedback.Text = message;
            feedback.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        void Selection()
        {
            if (options.SelectedItem is AppEntry entry)
                Status(entry.Id);
            else if (options.Items.Count == 0)
                Status(
                    null,
                    owner.LoadingCatalog
                        ? L.T("Загрузка приложений…")
                        : L.T("Приложения не найдены")
                );
            else
                Status(null);
        }
        async Task ValidatePath(string path, GameRule? submit = null)
        {
            int request = ++revision;
            if (
                !Path.IsPathFullyQualified(path)
                || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            )
            {
                Status(null, L.T("Укажите полный путь к файлу .exe"));
                return;
            }
            Status(null, L.T("Проверка файла…"));
            if (submit == null)
                await Task.Delay(150);
            if (request != revision)
                return;
            bool exists = await Task.Run(() => File.Exists(path));
            if (request != revision || !filter.IsLoaded)
                return;
            if (!exists)
            {
                Status(null, L.T("Файл не найден"));
                return;
            }
            Status(Path.GetFullPath(path));
            if (submit is GameRule rule)
                SaveRule(selectedId!, rule);
        }
        void Filter(string? keep = null)
        {
            ++revision;
            string query = filter.Text.Trim().Trim('"');
            bool path = query.IndexOfAny(['\\', '/', ':']) >= 0;
            options.Visibility = path ? Visibility.Collapsed : Visibility.Visible;
            if (path)
            {
                _ = ValidatePath(query);
                return;
            }
            var matches = apps.Where(a =>
                    a.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                )
                .ToArray();
            options.ItemsSource = matches;
            int index = Array.FindIndex(matches, item => item.Id == keep);
            options.SelectedIndex =
                index >= 0 ? index
                : query.Length > 0 && matches.Length > 0 ? 0
                : -1;
            Selection();
        }
        void Add(GameRule rule)
        {
            if (selectedId == null)
                return;
            if (options.Visibility == Visibility.Collapsed)
                _ = ValidatePath(selectedId, rule);
            else
                SaveRule(selectedId, rule);
        }
        void SaveRule(string id, GameRule rule)
        {
            owner.Config.GameRules[id] = rule;
            owner.Save();
            Draw();
        }
        options.SelectionChanged += (_, _) =>
        {
            if (options.Visibility == Visibility.Visible)
                Selection();
        };
        filter.TextChanged += (_, _) => Filter();
        filter.Unloaded += (_, _) => revision++;
        refreshGames = () =>
        {
            apps = owner
                .Apps.Installed.Concat(owner.Apps.Windows().Select(w => w.App))
                .DistinctBy(a => a.Id, StringComparer.OrdinalIgnoreCase)
                .OrderBy(a => a.Name)
                .ToArray();
            Filter(selectedId);
            Draw();
        };
        refreshGames();
    }

    private void Toggle(StackPanel parent, string id, string name)
    {
        var check = new CheckBox { Content = name, IsChecked = owner.Config.Visible(id) };
        check.Click += (_, _) =>
        {
            if (check.IsChecked == true)
                owner.Config.Hidden.Remove(id);
            else
                owner.Config.Hidden.Add(id);
            owner.Save();
        };
        parent.Children.Add(check);
    }

    private void EditApps()
    {
        // A bounded viewport keeps WinUI's virtualizing panel active. Never put this
        // list inside the page ScrollViewer, which measures with infinite height.
        editor = new Grid { RowSpacing = 10 };
        if (compact)
            editor.Height = 322;
        Grid.SetRow(editor, Grid.GetRow(scroll));
        Grid.SetColumn(editor, Grid.GetColumn(scroll));
        frame.Children.Add(editor);
        editor.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        editor.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        editor.RowDefinitions.Add(new RowDefinition());
        editor.Children.Add(Visual.Text(Sections[3], 22));
        var search = new TextBox { PlaceholderText = L.T("Найти приложение") };
        AutomationProperties.SetName(search, L.T("Найти приложение"));
        Grid.SetRow(search, 1);
        editor.Children.Add(search);
        var style = new Style(typeof(ListViewItem));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0, 0, 14, 0)));
        style.Setters.Add(
            new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch)
        );
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            ItemTemplate = (DataTemplate)Application.Current.Resources["AppSetting"],
            ItemContainerStyle = style,
        };
        Grid.SetRow(list, 2);
        editor.Children.Add(list);
        var empty = Visual.Text(L.T("Приложения не найдены"));
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetRow(empty, 2);
        editor.Children.Add(empty);
        void Render(ListViewBase _, ContainerContentChangingEventArgs args)
        {
            if (args.InRecycleQueue || args.Item is not AppEntry app)
                return;
            if (args.ItemContainer.ContentTemplateRoot is not Grid line)
            {
                if (args.Phase == 0)
                    args.RegisterUpdateCallback(Render);
                return;
            }
            var check = (CheckBox)line.Children[0];
            var pin = (Button)line.Children[1];
            // Handlers read the current row id, never a captured recycled item.
            if (line.Tag == null)
            {
                check.Click += (_, _) =>
                {
                    var id = (string)line.Tag!;
                    if (check.IsChecked == true)
                        owner.Config.Hidden.Remove("app:" + id);
                    else
                        owner.Config.Hidden.Add("app:" + id);
                    UpdateRow(line);
                    owner.Save();
                };
                pin.Click += (_, _) =>
                {
                    var id = (string)line.Tag!;
                    owner.Config.SetPinned(id, !owner.Config.IsPinned(id));
                    UpdateRow(line);
                    owner.Save();
                };
            }
            line.Tag = app.Id;
            ((TextBlock)check.Content).Text = app.Name;
            AutomationProperties.SetName(check, app.Name);
            ToolTipService.SetToolTip(check, app.Name);
            UpdateRow(line);
        }
        void UpdateRow(Grid line)
        {
            string id = (string)line.Tag;
            var check = (CheckBox)line.Children[0];
            var pin = (Button)line.Children[1];
            check.IsChecked = owner.Config.Visible("app:" + id);
            var pinned = owner.Config.IsPinned(id);
            var label = pinned ? L.T("Открепить") : L.T("Закрепить");
            ((FontIcon)pin.Content).Glyph = pinned ? "\uE77A" : "\uE718";
            pin.Foreground = Visual.Brush(
                pinned ? owner.Config.Colors.Accent : owner.Config.Colors.Ink
            );
            pin.Background = pinned
                ? Visual.GlassInset(owner.Config.Colors)
                : Visual.Brush("#00000000");
            AutomationProperties.SetName(pin, label);
            ToolTipService.SetToolTip(pin, label);
        }
        list.ContainerContentChanging += Render;
        AppEntry[] entries = [];
        void Fill()
        {
            string query = search.Text.Trim();
            var matches =
                query.Length == 0
                    ? entries
                    : entries
                        .Where(x =>
                            x.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                        )
                        .ToArray();
            list.ItemsSource = matches;
            empty.Text = owner.LoadingCatalog
                ? L.T("Загрузка приложений…")
                : L.T("Приложения не найдены");
            empty.Visibility = matches.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        search.TextChanged += (_, _) => Fill();
        refreshEditor = () =>
        {
            var next = owner
                .Apps.Installed.Concat(owner.Windows.Select(w => w.App))
                .Concat(
                    owner
                        .Config.Hidden.Where(x =>
                            x.StartsWith("app:", StringComparison.OrdinalIgnoreCase)
                        )
                        .Select(x => x[4..])
                        .Select(x =>
                            owner.Apps.Find(x)
                            ?? new AppEntry(x, Path.GetFileNameWithoutExtension(x), null)
                        )
                )
                .DistinctBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x.Name)
                .ToArray();
            if (entries.Length > 0 && next.SequenceEqual(entries))
            {
                if (list.ItemsPanelRoot != null)
                    foreach (var item in list.ItemsPanelRoot.Children.OfType<ListViewItem>())
                        if (item.ContentTemplateRoot is Grid { Tag: string } row)
                            UpdateRow(row);
                return;
            }
            entries = next;
            Fill();
        };
    }
}
