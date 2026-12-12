using System.Runtime.InteropServices;
using GlassBar.Shell;
using Interop.UIAutomationClient;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Win32;

namespace GlassBar;

// Live membership and actions come from Explorer. Its icon cache is only
// used to draw an image for a currently existing notification button.
internal static class Tray
{
    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string name, nint title);

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string cls, nint title);

    private sealed record Item(
        string Label,
        IUIAutomationElement Element,
        IUIAutomationInvokePattern Action,
        byte[]? Image
    );

    private sealed record Cached(string Tooltip, string App, byte[] Bytes);

    private static nint Overflow => FindWindow("TopLevelWindowForOverflowXamlIsland", 0);
    private static nint Taskbar => FindWindow("Shell_TrayWnd", 0);

    private static IEnumerable<IUIAutomationElement> Buttons(nint window, string id)
    {
        if (window == 0)
            yield break;
        // The hidden Shell_TrayWnd itself has no UIA descendants.
        var bridge = FindWindowEx(
            window,
            0,
            "Windows.UI.Composition.DesktopWindowContentBridge",
            0
        );
        var client = new CUIAutomation8();
        var root = client.ElementFromHandle(bridge == 0 ? window : bridge);
        var condition = client.CreatePropertyCondition(
            UIA_PropertyIds.UIA_AutomationIdPropertyId,
            id
        );
        var buttons = root.FindAll(TreeScope.TreeScope_Descendants, condition);
        for (int i = 0; i < buttons.Length; i++)
        {
            var e = buttons.GetElement(i);
            if (e.CurrentClassName == "SystemTray.NormalButton")
                yield return e;
        }
    }

    private static bool ToggleNative()
    {
        foreach (var e in Buttons(Taskbar, "SystemTrayIcon"))
        {
            var name = e.CurrentName.Trim().ToLowerInvariant();
            if (
                !(
                    name.Contains("скрытые значки")
                    || name.Contains("скрытых значков")
                    || name.Contains("hidden icons")
                    || name.Contains("ausgeblendete symbole")
                    || name.Contains("icônes masquées")
                    || name.Contains("iconos ocultos")
                    || name.Contains("icone nascoste")
                    || name.Contains("ícones ocultos")
                    || name.Contains("隐藏的图标")
                )
            )
                continue;
            if (
                e.GetCurrentPattern(UIA_PatternIds.UIA_InvokePatternId)
                is IUIAutomationInvokePattern pattern
            )
            {
                pattern.Invoke();
                return true;
            }
        }
        return false;
    }

    private static async Task EnsureOverflow()
    {
        if (Overflow != 0 || !ToggleNative())
            return;
        // Explorer creates its overflow island lazily after sign-in.
        for (int i = 0; i < 35 && !ShellNative.IsWindowVisible(Overflow); i++)
            await Task.Delay(35).ConfigureAwait(false);
        if (ShellNative.IsWindowVisible(Overflow))
        {
            ToggleNative();
            await Task.Delay(120).ConfigureAwait(false);
        }
    }

    private static string Clean(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToLowerInvariant();

    private static List<Cached> Icons()
    {
        var items = new List<Cached>();
        try
        {
            using var keys = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
            if (keys == null)
                return items;
            foreach (string key in keys.GetSubKeyNames())
            {
                using var entry = keys.OpenSubKey(key);
                if (entry?.GetValue("IconSnapshot") is not byte[] { Length: > 8 and < 262144 } png)
                    continue;
                string tooltip = Clean(entry.GetValue("InitialTooltip") as string ?? "");
                string app = Path.GetFileNameWithoutExtension(
                        entry.GetValue("ExecutablePath") as string ?? ""
                    )
                    .ToLowerInvariant();
                items.Add(new(tooltip, app, png));
            }
        }
        catch (Exception e)
            when (e
                    is UnauthorizedAccessException
                        or IOException
                        or System.Security.SecurityException
            ) { }
        return items;
    }

    private static byte[]? Match(string name, List<Cached> cache)
    {
        var label = Clean(name);
        string app = label switch
        {
            _ when label.StartsWith("безопасность windows")
                    || label.StartsWith("windows security") => "securityhealthsystray",
            _ when label.StartsWith("диспетчер задач") || label.StartsWith("task manager") =>
                "taskmgr",
            _ when label.StartsWith("перезапустите устройство")
                    || label.StartsWith("restart your device") => "monotificationux",
            _ => "",
        };
        var best = cache
            .Where(i =>
                i.Tooltip.Length > 0
                && (
                    i.Tooltip == label
                    || label.StartsWith(i.Tooltip + " ")
                    || label.StartsWith(i.Tooltip + ":")
                )
            )
            .MaxBy(i => i.Tooltip.Length);
        best ??= cache
            .Where(i =>
                i.App.Length > 1
                && (i.App == app || label == i.App || label.StartsWith(i.App + " "))
            )
            .MaxBy(i => i.App.Length);
        return best?.Bytes;
    }

    private static List<Item> Read(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var icons = Icons();
        List<Item> items = [];
        foreach (
            var e in Buttons(Overflow, "NotifyItemIcon").Concat(Buttons(Taskbar, "NotifyItemIcon"))
        )
        {
            token.ThrowIfCancellationRequested();
            string name = e.CurrentName.Trim();
            if (
                name.Length > 0
                && e.GetCurrentPattern(UIA_PatternIds.UIA_InvokePatternId)
                    is IUIAutomationInvokePattern action
            )
                items.Add(new(name, e, action, Match(name, icons)));
        }
        return items;
    }

    private static async Task Draw(Grid tile, byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes).AsRandomAccessStream();
            var source = new BitmapImage { DecodePixelWidth = 48 };
            await source.SetSourceAsync(stream);
            tile.Children.Clear();
            tile.Children.Add(
                new Image { Source = source, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform }
            );
        }
        catch (Exception)
        { /* Leave the labelled fallback. */
        }
    }

    internal static async void Open(Button source, Palette theme)
    {
        // Initialize Explorer before showing our flyout, otherwise the native
        // popup takes focus and immediately closes the first GlassBar menu.
        if (Overflow == 0)
        {
            source.IsEnabled = false;
            try
            {
                await Task.Run(EnsureOverflow);
            }
            catch (Exception)
            { /* Promoted notification buttons may still be available. */
            }
            finally
            {
                source.IsEnabled = true;
            }
            if (!source.IsLoaded || source.ActualWidth <= 0)
                return;
        }
        var body = Visual.Column(10);
        body.Width = 256;
        var head = new Grid();
        head.Children.Add(Visual.Text(L.T("Системный трей"), 19));
        var settings = Visual.Button(Visual.Icon("\uE713", 15), L.T("Настройки трея Windows"), () =>
            Visual.OpenUri("ms-settings:taskbar")
        );
        settings.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(settings);
        body.Children.Add(head);
        var grid = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
        for (int i = 0; i < 5; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition());
        var message = Visual.Text(L.T("Загрузка значков…"), 13);
        message.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(message);
        body.Children.Add(
            new ScrollViewer
            {
                Content = grid,
                MaxHeight = 280,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            }
        );
        var menu = Visual.Flyout(body, theme);
        menu.Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Top;
        var native = Visual.Button(L.T("Открыть в Windows  ↗"), L.T("Открыть трей Windows"));
        native.HorizontalAlignment = HorizontalAlignment.Stretch;
        body.Children.Add(native);
        native.Click += async (_, _) =>
        {
            menu.Hide();
            await Task.Delay(160);
            try
            {
                if (await Task.Run(ToggleNative))
                    return;
            }
            catch (Exception) { }
            Visual.OpenUri("ms-settings:taskbar");
        };
        using var lifetime = new CancellationTokenSource();
        var token = lifetime.Token;
        menu.Closed += (_, _) =>
        {
            if (!token.IsCancellationRequested)
                lifetime.Cancel();
        };
        menu.ShowAt(source);
        try
        {
            var entries = await Task.Run(() => Read(token), token);
            if (token.IsCancellationRequested)
                return;
            message.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            message.Text = L.T("Нет доступных значков");
            int index = 0;
            foreach (var item in entries)
            {
                var tile = new Grid { Width = 22, Height = 22 };
                var letter = Visual.Text(
                    System
                        .Globalization.StringInfo.GetNextTextElement(item.Label)
                        .ToUpperInvariant(),
                    15
                );
                letter.HorizontalAlignment = HorizontalAlignment.Center;
                letter.Foreground = Visual.Brush(theme.Accent);
                tile.Children.Add(letter);
                var button = Visual.Button(tile, item.Label);
                button.Click += async (_, _) =>
                {
                    menu.Hide();
                    try
                    {
                        await Task.Run(item.Action.Invoke);
                    }
                    catch (Exception)
                    { /* A tray icon may disappear before the click. */
                    }
                };
                // Explorer forwards the context request to the owning application,
                // even for overflow icons with no on-screen rectangle.
                button.ContextRequested += async (_, e) =>
                {
                    e.Handled = true;
                    menu.Hide();
                    try
                    {
                        await Task.Run(() =>
                            ((IUIAutomationElement3)item.Element).ShowContextMenu()
                        );
                    }
                    catch (Exception)
                    {
                        if (source.IsLoaded)
                            Menus.Try(source, () =>
                                throw new InvalidOperationException(
                                    L.T("Меню значка недоступно. Попробуйте «Открыть в Windows».")
                                )
                            );
                    }
                };
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.Height = 44;
                button.CornerRadius = new CornerRadius(12);
                button.Background = Visual.GlassInset(theme);
                button.BorderThickness = new Thickness(.6);
                button.BorderBrush = Visual.Brush(theme.Rim);
                if (index % 5 == 0)
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(button, index / 5);
                Grid.SetColumn(button, index % 5);
                grid.Children.Add(button);
                if (item.Image != null)
                    _ = Draw(tile, item.Image);
                index++;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            message.Text = L.T("Не удалось получить значки. Откройте трей Windows.");
        }
        finally
        {
            if (!token.IsCancellationRequested)
                lifetime.Cancel();
        }
    }
}
