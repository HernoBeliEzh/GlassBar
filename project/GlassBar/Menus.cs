using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace GlassBar;

internal static class Menus
{
    internal static void Try(FrameworkElement source, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            var t = Visual.Text(e.Message);
            t.TextWrapping = TextWrapping.Wrap;
            new Flyout { Content = t }.ShowAt(source);
        }
    }

    internal static void Search(Controller c, Button source) => Open(c, source, 1);

    internal static void Super(Controller c, FrameworkElement source) => Open(c, source, 0);

    internal static void Connections(Controller c, Button source) => Open(c, source, 2);

    private static void Open(Controller c, FrameworkElement source, int initial)
    {
        var body = Visual.Column(9);
        body.Width = 332;
        var fly = Visual.Flyout(body, c.Config.Colors);
        SettingsView? settings = null;
        void Colors()
        {
            Visual.Theme(body, c.Config.Colors);
            Visual.RecolorPopup(body, c.Config.Colors);
            settings?.ApplyColors();
        }
        void AppsChanged() => settings?.RefreshApps();
        void DisplaysChanged() => settings?.RefreshDisplays();
        c.PreferencesChanged += Colors;
        c.CatalogChanged += AppsChanged;
        c.DisplaysChanged += DisplaysChanged;
        var lifetime = new CancellationTokenSource();
        fly.Closed += (_, _) =>
        {
            c.PreferencesChanged -= Colors;
            c.CatalogChanged -= AppsChanged;
            c.DisplaysChanged -= DisplaysChanged;
            lifetime.Cancel();
            lifetime.Dispose();
        };
        ControlsPage controls = null!;
        controls = new ControlsPage(body, c.Config, Home, lifetime.Token);
        void Home()
        {
            settings = null;
            body.Children.Clear();
            var head = new Grid();
            var title = Visual.Text("Super", 24);
            head.Children.Add(title);
            var gear = Visual.Button(Visual.Icon("\uE713", 16), L.T("Настройки GlassBar"), () =>
            {
                body.Children.Clear();
                settings = new SettingsView(c, Home);
                body.Children.Add(settings.Root);
            });
            gear.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(gear);
            body.Children.Add(head);
            var power = Visual.Row(2);
            power.HorizontalAlignment = HorizontalAlignment.Right;
            power.Margin = new Thickness(0, 0, 42, 0);
            head.Children.Add(power);
            void Execute(Action action)
            {
                fly.Hide();
                Try(source, action);
            }
            power.Children.Add(
                Visual.Button(Visual.Icon("\uE72E"), L.T("Блокировка"), () =>
                    Execute(() =>
                    {
                        if (!Desktop.LockWorkStation())
                            throw new InvalidOperationException(
                                L.T("Не удалось заблокировать Windows.")
                            );
                    })
                )
            );
            power.Children.Add(Visual.Button(Visual.Icon("\uE7E8"), L.T("Питание"), PowerMenu));

            void PowerMenu()
            {
                body.Children.Clear();
                var header = Visual.Row(8);
                header.Children.Add(
                    Visual.Button(Visual.Icon("\uE72B"), L.T("Назад в Super"), Home)
                );
                header.Children.Add(Visual.Text(L.T("Питание"), 21));
                body.Children.Add(header);
                void Option(string glyph, string title, Action run)
                {
                    var row = Visual.Row(12);
                    row.Children.Add(Visual.Icon(glyph));
                    row.Children.Add(Visual.Text(title));
                    var button = Visual.Button(row, title, run);
                    button.HorizontalAlignment = HorizontalAlignment.Stretch;
                    button.HorizontalContentAlignment = HorizontalAlignment.Left;
                    button.Height = 40;
                    button.Background = Visual.GlassInset(c.Config.Colors);
                    body.Children.Add(button);
                }
                Option("\uE708", L.T("Сон"), () =>
                    Execute(() =>
                    {
                        if (!Desktop.SetSuspendState(false, false, false))
                            Visual.OpenUri("ms-settings:powersleep");
                    })
                );
                Option("\uE777", L.T("Перезагрузка"), () => Confirm(true));
                Option("\uE7E8", L.T("Выключение"), () => Confirm(false));
            }

            void Confirm(bool restart)
            {
                body.Children.Clear();
                string verb = restart ? L.T("Перезагрузить") : L.T("Выключить");
                body.Children.Add(
                    Visual.Text(
                        restart ? L.T("Перезагрузить компьютер?") : L.T("Выключить компьютер?"),
                        20
                    )
                );
                var note = Visual.Text(L.T("Сохраните изменения в открытых приложениях."));
                note.TextWrapping = TextWrapping.Wrap;
                body.Children.Add(note);
                var actions = Visual.Row(8);
                actions.Margin = new Thickness(0, 8, 0, 0);
                actions.HorizontalAlignment = HorizontalAlignment.Right;
                var cancel = Visual.Button(L.T("Отмена"), L.T("Отмена"), Home);
                cancel.Background = Visual.GlassInset(c.Config.Colors);
                cancel.Loaded += (_, _) => cancel.Focus(FocusState.Programmatic);
                actions.Children.Add(cancel);
                actions.Children.Add(
                    Visual.Button(verb, verb, () => Execute(() => Shutdown(restart ? "/r" : "/s")))
                );
                body.Children.Add(actions);
            }
            void Shutdown(string mode)
            {
                var info = new ProcessStartInfo(
                    Path.Combine(Environment.SystemDirectory, "shutdown.exe")
                )
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                info.ArgumentList.Add(mode);
                info.ArgumentList.Add("/t");
                info.ArgumentList.Add("0");
                Process.Start(info);
            }
            controls.QuickSettings(Home);
            AppList(false);
        }
        void AppList(bool focus)
        {
            var query = new TextBox
            {
                PlaceholderText = L.T("Поиск приложений"),
                CornerRadius = new CornerRadius(8),
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
                query,
                L.T("Поиск приложений")
            );
            body.Children.Add(query);
            var results = new ListView
            {
                Height = focus ? 300 : 240,
                ItemTemplate = (DataTemplate)Application.Current.Resources["AppResult"],
                SelectionMode = ListViewSelectionMode.Single,
                IsItemClickEnabled = true,
            };
            ScrollViewer.SetVerticalScrollBarVisibility(results, ScrollBarVisibility.Hidden);
            var region = new Grid { Height = results.Height };
            region.Children.Add(results);
            var empty = Visual.Column(10);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.VerticalAlignment = VerticalAlignment.Center;
            var hint = Visual.Text("");
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(hint);
            var clear = Visual.Button(L.T("Очистить запрос"), L.T("Очистить запрос"), () =>
            {
                query.Text = "";
                query.Focus(FocusState.Programmatic);
            });
            clear.HorizontalAlignment = HorizontalAlignment.Center;
            clear.Background = Visual.GlassInset(c.Config.Colors);
            empty.Children.Add(clear);
            region.Children.Add(empty);
            body.Children.Add(region);
            List<AppEntry> matches = [];
            void Filter()
            {
                bool loading = c.LoadingCatalog;
                matches = loading
                    ? []
                    : c
                        .Apps.Installed.Where(a =>
                            a.Name.Contains(
                                query.Text.Trim(),
                                StringComparison.CurrentCultureIgnoreCase
                            )
                        )
                        .ToList();
                results.ItemsSource = matches;
                results.Visibility = matches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                empty.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                hint.Text = loading ? L.T("Загрузка приложений…") : L.T("Приложения не найдены");
                clear.Visibility =
                    !loading && query.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

                if (matches.Count > 0)
                    results.SelectedIndex = 0;
            }
            void Launch(AppEntry app)
            {
                fly.Hide();
                Try(source, app.Launch);
            }
            results.ItemClick += (_, e) =>
            {
                if (e.ClickedItem is AppEntry app)
                    Launch(app);
            };
            results.ContainerContentChanging += (_, args) =>
            {
                if (args.InRecycleQueue || args.Item is not AppEntry app)
                    return;
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
                    args.ItemContainer,
                    app.Name
                );
                void Render(ListViewBase _, ContainerContentChangingEventArgs current)
                {
                    if (
                        current.InRecycleQueue
                        || current.Item is not AppEntry result
                        || current.ItemContainer.ContentTemplateRoot is not Grid line
                    )
                        return;
                    var host = (Grid)line.Children[0];
                    host.Children.Clear();
                    host.Children.Add(Visual.AppIcon(result, 21));
                    ((TextBlock)line.Children[1]).Text = result.Name;
                }
                if (args.ItemContainer.ContentTemplateRoot is Grid)
                    Render(results, args);
                else
                    args.RegisterUpdateCallback(Render);
                var entry = new MenuFlyout();
                var toggle = new MenuFlyoutItem();
                entry.Opening += (_, _) =>
                    toggle.Text = c.Config.IsPinned(app.Id) ? L.T("Открепить") : L.T("Закрепить");
                toggle.Click += (_, _) =>
                {
                    c.Config.SetPinned(app.Id, !c.Config.IsPinned(app.Id));
                    c.Save();
                };
                entry.Items.Add(toggle);
                args.ItemContainer.ContextFlyout = entry;
            };
            query.TextChanged += (_, _) => Filter();
            query.KeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Enter && results.SelectedItem is AppEntry app)
                {
                    e.Handled = true;
                    Launch(app);
                }
                if (e.Key is VirtualKey.Up or VirtualKey.Down && matches.Count > 0)
                {
                    e.Handled = true;
                    results.SelectedIndex = Math.Clamp(
                        results.SelectedIndex + (e.Key == VirtualKey.Down ? 1 : -1),
                        0,
                        matches.Count - 1
                    );
                    results.ScrollIntoView(results.SelectedItem);
                }
            };
            c.CatalogChanged += Filter;
            query.Unloaded += (_, _) => c.CatalogChanged -= Filter;
            c.UpdateCatalog();
            Filter();
            if (focus)
                fly.Opened += (_, _) => query.Focus(FocusState.Programmatic);
        }
        if (initial == 0)
            Home();
        else if (initial == 1)
            AppList(true);
        else
            controls.Overview();
        Action? release = null;
        fly.Opening += (_, _) => release = c.HoldForMenu(source);
        fly.Closed += (_, _) => release?.Invoke();
        fly.ShowAt(source);
    }
}
