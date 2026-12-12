using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GlassBar;

internal static class ApplicationMenu
{
    [DllImport("user32", SetLastError = true)]
    private static extern bool PostMessageW(nint window, uint message, nuint wp, nint lp);

    internal static void Open(Controller owner, Button source, AppEntry app, OpenWindow[] windows)
    {
        var panel = Visual.Column(3);
        panel.Width = 256;
        var menu = Visual.Flyout(panel, owner.Config.Colors);
        menu.Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Top;
        var heading = Visual.Row(10);
        heading.Margin = new Thickness(6, 0, 6, 6);
        heading.Children.Add(Visual.AppIcon(app, 22));
        var title = Visual.Text(app.Name, 16);
        title.MaxWidth = 206;
        title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        heading.Children.Add(title);
        panel.Children.Add(heading);
        Button ActionButton(object content, string label, Action run)
        {
            return Visual.Button(content, label, () =>
            {
                menu.Hide();
                Menus.Try(source, run);
            });
        }
        void Entry(string glyph, string label, Action run)
        {
            var row = Visual.Row(12);
            row.Children.Add(Visual.Icon(glyph, 15));
            row.Children.Add(Visual.Text(label));
            var button = ActionButton(row, label, run);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Height = 34;
            panel.Children.Add(button);
        }
        // Never send a close request to a handle since recycled by a different app.
        void ForLive(IEnumerable<OpenWindow> selected, Action<OpenWindow> action)
        {
            var current = owner
                .Apps.Windows()
                .Where(w => w.App.Id.Equals(app.Id, StringComparison.OrdinalIgnoreCase))
                .Select(w => w.Handle)
                .ToHashSet();
            foreach (var w in selected)
                if (current.Contains(w.Handle))
                    action(w);
        }
        static void Send(OpenWindow window, uint msg, nuint command = 0)
        {
            if (!PostMessageW(window.Handle, msg, command, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        static void Close(OpenWindow window) => Send(window, 0x0010); // WM_CLOSE respects save prompts
        if (windows.Length > 0)
        {
            var choices = Visual.Column(2);
            foreach (var window in windows)
            {
                var line = new Grid
                {
                    CornerRadius = new CornerRadius(9),
                    Background = Visual.GlassInset(owner.Config.Colors),
                };
                line.ColumnDefinitions.Add(new ColumnDefinition());
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var activate = ActionButton(Visual.Text(window.Title, 13), window.Title, () =>
                    ForLive([window], Applications.Activate)
                );
                activate.HorizontalContentAlignment = HorizontalAlignment.Left;
                activate.HorizontalAlignment = HorizontalAlignment.Stretch;
                line.Children.Add(activate);
                var close = ActionButton(
                    Visual.Icon("\uE711", 12),
                    L.T("Закрыть") + " · " + window.Title,
                    () => ForLive([window], Close)
                );
                close.Width = close.Height = 32;
                Grid.SetColumn(close, 1);
                line.Children.Add(close);
                choices.Children.Add(line);
            }
            panel.Children.Add(
                new ScrollViewer
                {
                    Content = choices,
                    MaxHeight = 155,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                }
            );
        }
        Entry(
            "\uE710",
            windows.Length == 0 ? L.T("Открыть") : L.T("Запустить ещё раз"),
            app.Launch
        );
        if (windows.Length > 0)
        {
            bool minimized = windows.All(w => Desktop.IsIconic(w.Handle));
            Entry(
                minimized ? "\uE923" : "\uE921",
                minimized ? L.T("Восстановить") : L.T("Свернуть"),
                () => ForLive(windows, w => Send(w, 0x0112, minimized ? 0xF120u : 0xF020u))
            );
            if (windows.Length == 1 && !minimized)
            {
                bool full = Desktop.IsZoomed(windows[0].Handle);
                Entry(
                    full ? "\uE923" : "\uE922",
                    full ? L.T("Восстановить") : L.T("Развернуть"),
                    () => ForLive(windows, w => Send(w, 0x0112, full ? 0xF120u : 0xF030u))
                );
            }
        }
        if (File.Exists(app.Executable))
            Entry("\uE838", L.T("Расположение файла"), () =>
            {
                var start = new System.Diagnostics.ProcessStartInfo("explorer.exe");
                start.Arguments = "/select,\"" + app.Executable + "\"";
                System.Diagnostics.Process.Start(start);
            });
        bool pinned = owner.Config.IsPinned(app.Id);
        Entry(pinned ? "\uE77A" : "\uE718", pinned ? L.T("Открепить") : L.T("Закрепить"), () =>
        {
            owner.Config.SetPinned(app.Id, !pinned);
            owner.Save();
        });
        Entry("\uED1A", L.T("Скрыть в панели"), () =>
        {
            owner.Config.Hidden.Add("app:" + app.Id);
            owner.Save();
        });
        if (windows.Length > 0)
            Entry(
                "\uE8BB",
                windows.Length == 1 ? L.T("Закрыть окно") : L.T("Закрыть все окна"),
                () => ForLive(windows, Close)
            );
        menu.ShowAt(source);
    }
}
