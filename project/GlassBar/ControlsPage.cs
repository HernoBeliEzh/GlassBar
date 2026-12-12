using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.System.Power;
using Panel = Microsoft.UI.Xaml.Controls.Panel;

namespace GlassBar;

internal sealed class ControlsPage
{
    private readonly StackPanel root;
    private readonly Action back;
    private Action fromDetails;
    private readonly CancellationToken token;
    private readonly Preferences config;
    private Palette palette => config.Colors;
    private int page;

    internal ControlsPage(StackPanel root, Preferences p, Action back, CancellationToken token)
    {
        this.root = root;
        this.back = back;
        fromDetails = back;
        this.token = token;
        config = p;
    }

    private bool Current(int id) => id == page && !token.IsCancellationRequested;

    private static Button Link(string label, string uri) =>
        Visual.Button(label, label, () => Visual.OpenUri(uri));

    private int Header(string title, Action previous)
    {
        int id = ++page;
        root.Children.Clear();
        var row = Visual.Row(10);
        row.Children.Add(Visual.Button(Visual.Icon("\uE72B"), L.T("Назад"), previous));
        row.Children.Add(Visual.Text(title, 20));
        root.Children.Add(row);
        return id;
    }

    internal void Overview()
    {
        Header(L.T("Подключения"), back);
        QuickSettings(Overview);
    }

    private sealed class Tile
    {
        internal readonly Button Main;
        internal readonly Grid Frame = new()
        {
            Height = 54,
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
        };
        private readonly string label;
        private readonly Palette theme;
        private readonly FontIcon symbol;
        private readonly Border dot = new()
        {
            Width = 13,
            Height = 2,
            CornerRadius = new CornerRadius(1),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 6),
            IsHitTestVisible = false,
        };

        internal Tile(
            Panel parent,
            Palette theme,
            string glyph,
            string label,
            Action? details = null
        )
        {
            this.label = label;
            this.theme = theme;
            symbol = Visual.Icon(glyph, 19);
            Main = Visual.Button(symbol, label);
            Main.HorizontalAlignment = HorizontalAlignment.Stretch;
            Main.VerticalAlignment = VerticalAlignment.Stretch;
            Main.CornerRadius = Frame.CornerRadius;
            Frame.Children.Add(Main);
            Frame.Children.Add(dot);
            if (details != null)
            {
                var gear = Visual.Button(
                    Visual.Icon("\uE713", 11),
                    label is "Wi-Fi" or "Bluetooth"
                        ? L.T("Устройства и сети") + " · " + label
                        : L.T("Параметры") + " · " + label,
                    details
                );
                gear.HorizontalAlignment = HorizontalAlignment.Right;
                gear.VerticalAlignment = VerticalAlignment.Top;
                gear.Width = gear.Height = 23;
                gear.Padding = new Thickness(0);
                gear.CornerRadius = new CornerRadius(10);
                Frame.Children.Add(gear);
            }
            if (parent is Grid grid)
            {
                Grid.SetColumn(Frame, grid.ColumnDefinitions.Count);
                grid.ColumnDefinitions.Add(new ColumnDefinition());
            }
            else
            {
                Frame.Width = 46;
                Frame.Height = 38;
            }
            parent.Children.Add(Frame);
            State(null);
        }

        internal void State(bool? active)
        {
            bool on = active == true;
            var tint = Visual.Color(theme.Accent);
            tint.A = on ? (byte)68 : (byte)12;
            Main.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(tint);
            Frame.Background = Visual.GlassInset(theme);
            Frame.BorderBrush = Visual.Brush(on ? theme.Accent : theme.Rim);
            dot.Background = Visual.Brush(theme.Accent);
            dot.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            symbol.Foreground = Visual.Brush(theme.Ink);
            var hint = active switch
            {
                true => L.T("Включено"),
                false => L.T("Выключено"),
                _ => L.T("Параметры Windows"),
            };
            ToolTipService.SetToolTip(Main, label + " · " + hint);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(Main, hint);
        }
    }

    internal void QuickSettings(Action origin)
    {
        int id = ++page;
        fromDetails = origin;
        var row = new Grid { ColumnSpacing = 8 };
        root.Children.Add(row);
        RadioTile(row, RadioKind.WiFi, "Wi-Fi", id, WifiPage);
        RadioTile(row, RadioKind.Bluetooth, "Bluetooth", id, BluetoothPage);
        void Settings() => Visual.OpenUri(FlightMode.Settings);
        var flight = new Tile(row, palette, "\uE709", L.T("Режим полёта"), Settings);
        flight.Main.IsEnabled = false;
        _ = ReadFlight();
        async Task ReadFlight()
        {
            bool? state = await Task.Run(FlightMode.Read);
            if (!Current(id))
                return;
            flight.State(state);
            flight.Main.IsEnabled = true;
        }
        flight.Main.Click += async (_, _) =>
        {
            flight.Main.IsEnabled = false;
            try
            {
                var active = await Task.Run(FlightMode.Toggle);
                if (Current(id))
                    flight.State(active);
                await Task.Delay(350);
                if (Current(id))
                    await ReadFlight();
            }
            catch (Exception)
            {
                if (Current(id))
                    Settings();
            }
            finally
            {
                flight.Main.IsEnabled = true;
            }
        };
        if (PowerManager.BatteryStatus != BatteryStatus.NotPresent)
            Energy(row);
    }

    private void RadioTile(Panel row, RadioKind kind, string label, int id, Action? details = null)
    {
        string uri = kind == RadioKind.WiFi ? "ms-settings:network-wifi" : "ms-settings:bluetooth";
        var tile = new Tile(
            row,
            palette,
            kind == RadioKind.WiFi ? "\uE701" : "\uE702",
            label,
            details
        );
        var button = tile.Main;
        button.IsEnabled = false;
        _ = Bind();
        async Task Bind()
        {
            Radio? radio;
            try
            {
                radio = (await Radio.GetRadiosAsync()).FirstOrDefault(r => r.Kind == kind);
            }
            catch (Exception)
            {
                radio = null;
            }
            if (!Current(id))
                return;
            button.IsEnabled = true;
            void Sync() =>
                tile.State(
                    radio?.State switch
                    {
                        RadioState.On => true,
                        RadioState.Off => false,
                        _ => (bool?)null,
                    }
                );
            Sync();
            if (radio != null)
            {
                void Changed(Radio _, object args) =>
                    root.DispatcherQueue.TryEnqueue(() =>
                    {
                        if (Current(id))
                            Sync();
                    });
                radio.StateChanged += Changed;
                button.Unloaded += (_, _) => radio.StateChanged -= Changed;
            }
            button.Click += async (_, _) =>
            {
                button.IsEnabled = false;
                try
                {
                    if (
                        radio == null
                        || radio.State is not (RadioState.On or RadioState.Off)
                        || await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed
                        || await radio.SetStateAsync(
                            radio.State == RadioState.On ? RadioState.Off : RadioState.On
                        ) != RadioAccessStatus.Allowed
                    )
                        throw new UnauthorizedAccessException(
                            L.T("Доступ к радиомодулю ограничен.")
                        );
                }
                catch (Exception ex)
                {
                    if (Current(id))
                        Error(ex, uri);
                }
                finally
                {
                    button.IsEnabled = true;
                    if (Current(id))
                        Sync();
                }
            };
        }
    }

    [DllImport("powrprof")]
    private static extern uint PowerGetUserConfiguredACPowerMode(out Guid value);

    [DllImport("powrprof")]
    private static extern uint PowerGetUserConfiguredDCPowerMode(out Guid value);

    [DllImport("powrprof")]
    private static extern uint PowerSetUserConfiguredACPowerMode(ref Guid value);

    [DllImport("powrprof")]
    private static extern uint PowerSetUserConfiguredDCPowerMode(ref Guid value);

    private static readonly Guid Efficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");

    private void Energy(Grid row)
    {
        void Settings() => Visual.OpenUri("ms-settings:powersleep");
        var tile = new Tile(row, palette, "\uE8BE", L.T("Энергоэффективность"), Settings);
        bool Battery() => PowerManager.PowerSupplyStatus == PowerSupplyStatus.NotPresent;
        bool Read()
        {
            Guid mode;
            uint err = Battery()
                ? PowerGetUserConfiguredDCPowerMode(out mode)
                : PowerGetUserConfiguredACPowerMode(out mode);
            if (err != 0)
                throw new Win32Exception((int)err);
            return mode == Efficiency;
        }
        try
        {
            tile.State(Read());
        }
        catch (Exception)
        {
            tile.State(null);
        }
        tile.Main.Click += (_, _) =>
        {
            try
            {
                var next = Read() ? Guid.Empty : Efficiency;
                var code = Battery()
                    ? PowerSetUserConfiguredDCPowerMode(ref next)
                    : PowerSetUserConfiguredACPowerMode(ref next);
                if (code != 0)
                    throw new Win32Exception((int)code);
                tile.State(Read());
            }
            catch (Exception e)
            {
                Error(e, "ms-settings:powersleep");
            }
        };
    }

    private void ListArea(StackPanel list)
    {
        root.Children.Add(
            new ScrollViewer
            {
                Content = list,
                MaxHeight = 350,
                HorizontalScrollMode = ScrollMode.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            }
        );
    }

    private void Error(Exception err, string uri)
    {
        var panel = Visual.Column(6);
        panel.Width = 245;
        var text = Visual.Text(err.Message, 12);
        text.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(text);
        panel.Children.Add(Link(L.T("Открыть параметры Windows"), uri));
        if (root.IsLoaded)
            Visual.Flyout(panel, palette).ShowAt(root);
        else
            root.Children.Add(panel);
    }

    internal async void WifiPage()
    {
        int id = Header("Wi-Fi", fromDetails);
        var top = Visual.Row(6);
        root.Children.Add(top);
        var refresh = Visual.Button(Visual.Icon("\uE72C"), L.T("Обновить сети"));
        top.Children.Add(refresh);
        top.Children.Add(Link(L.T("Параметры Wi-Fi"), "ms-settings:network-wifi"));
        RadioTile((StackPanel)root.Children[0], RadioKind.WiFi, "Wi-Fi", id, null);
        var message = Visual.Text(L.T("Поиск сетей…"), 12);
        message.TextWrapping = TextWrapping.Wrap;
        root.Children.Add(message);
        var list = Visual.Column(6);
        ListArea(list);
        bool scan = false;
        refresh.Click += (_, _) => scan = true;
        var cards =
            new Dictionary<(Guid, string, int), (Network State, Border Card, TextBlock Status)>();
        try
        {
            using var wifi = new Wifi();
            while (Current(id))
            {
                bool requestScan = scan;
                scan = false;
                var rows = await Task.Run(() => wifi.List(requestScan), token);
                if (!Current(id))
                    return;
                if (rows.Length == 0)
                    message.Text = L.T("Сети не найдены");
                else if (
                    message.Text == L.T("Сети не найдены")
                    || message.Text == L.T("Поиск сетей…")
                )
                    message.Text = "";
                foreach (var key in cards.Keys.Except(rows.Select(n => n.Key)).ToArray())
                {
                    list.Children.Remove(cards[key].Card);
                    cards.Remove(key);
                }
                for (int index = 0; index < rows.Length; index++)
                {
                    var n = rows[index];
                    if (
                        !cards.TryGetValue(n.Key, out var existing)
                        || (existing.State with { Signal = n.Signal }) != n
                    )
                    {
                        if (existing.Card != null)
                            list.Children.Remove(existing.Card);
                        var created = NetworkRow(n, wifi, message, id);
                        existing = cards[n.Key] = (n, created.Card, created.Status);
                    }
                    existing.Status.Text = n.Status;
                    if (list.Children.IndexOf(existing.Card) == index)
                        continue;
                    list.Children.Remove(existing.Card);
                    list.Children.Insert(index, existing.Card);
                }
                await Task.Delay(2500, token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            if (Current(id))
            {
                message.Text = L.T("Список сетей недоступен");
                Error(e, Wifi.SettingsFor(e));
            }
        }
    }

    private (Border Card, TextBlock Status) NetworkRow(
        Network n,
        Wifi wifi,
        TextBlock message,
        int id
    )
    {
        var card = Visual.Column(4);
        var outline = new Border
        {
            Padding = new Thickness(10),
            CornerRadius = new CornerRadius(10),
            Background = Visual.Brush(
                Visual.Mode(palette) == ElementTheme.Light ? "#3BFFFFFF" : "#332E3340"
            ),
            Child = card,
        };
        var label = Visual.Text(n.Name, 15);
        card.Children.Add(label);
        var status = Visual.Text(n.Status, 12);
        card.Children.Add(status);
        if (!n.Connectable && !n.Connected || !n.Supported)
        {
            card.Children.Add(Link(L.T("Подключение в Windows"), "ms-settings:network-wifi"));
            return (outline, status);
        }
        var password = new PasswordBox
        {
            PlaceholderText = L.T("Пароль сети"),
            Visibility = Visibility.Collapsed,
        };
        card.Children.Add(password);
        var action = Visual.Button(
            n.Connected ? L.T("Отключиться") : L.T("Подключиться"),
            n.Connected ? L.T("Отключиться") : L.T("Подключиться")
        );
        card.Children.Add(action);
        action.Click += async (_, _) =>
        {
            if (
                n.Secure
                && !n.Connected
                && n.Profile.Length == 0
                && password.Visibility == Visibility.Collapsed
            )
            {
                password.Visibility = Visibility.Visible;
                password.Focus(FocusState.Programmatic);
                return;
            }
            try
            {
                wifi.Change(n, password.Password);
                password.Password = "";
                action.IsEnabled = false;
                message.Text = n.Connected ? L.T("Отключение…") : L.T("Подключение…");
                for (int attempt = 0; attempt < 15 && Current(id); attempt++)
                {
                    await Task.Delay(650, token);
                    if (!Current(id))
                        return;
                    bool connected = n.IsConnectedOn(wifi.List(false));
                    if (connected != n.Connected)
                    {
                        message.Text = connected ? L.T("Подключено") : L.T("Отключено");
                        return;
                    }
                }
                if (Current(id))
                    message.Text = L.T(
                        "Windows не подтвердила подключение. Проверьте пароль и доступность сети."
                    );
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                if (Current(id))
                    message.Text = e.Message;
            }
            finally
            {
                action.IsEnabled = true;
            }
        };
        return (outline, status);
    }

    internal void BluetoothPage()
    {
        int id = Header("Bluetooth", fromDetails);
        RadioTile((StackPanel)root.Children[0], RadioKind.Bluetooth, "Bluetooth", id, null);
        root.Children.Add(Link(L.T("Параметры Bluetooth"), "ms-settings:bluetooth"));
        var message = Visual.Text(L.T("Поиск устройств…"), 12);
        root.Children.Add(message);
        var list = Visual.Column(6);
        ListArea(list);
        var devices = new Dictionary<string, DeviceInformation>();
        var watchers = new List<DeviceWatcher>();
        void Draw()
        {
            if (!Current(id))
                return;
            list.Children.Clear();
            message.Text = devices.Count == 0 ? L.T("Поиск устройств…") : "";
            bool Connected(DeviceInformation d) =>
                d.Properties.TryGetValue("System.Devices.Aep.IsConnected", out var value)
                && value is true;
            foreach (
                var device in devices
                    .Values.Where(d => !string.IsNullOrWhiteSpace(d.Name))
                    .OrderByDescending(Connected)
                    .ThenByDescending(d => d.Pairing.IsPaired)
                    .ThenBy(d => d.Name)
            )
            {
                var block = Visual.Column(3);
                block.Children.Add(Visual.Text(device.Name));
                block.Children.Add(
                    Visual.Text(
                        Connected(device) ? L.T("Подключено")
                            : device.Pairing.IsPaired ? L.T("Сопряжено")
                            : L.T("Доступно"),
                        12
                    )
                );
                if (device.Pairing.IsPaired)
                    block.Children.Add(
                        Link(
                            Connected(device)
                                ? L.T("Управление подключением")
                                : L.T("Подключиться в Windows"),
                            "ms-settings:bluetooth"
                        )
                    );
                else
                {
                    var pair = Visual.Button(L.T("Сопрячь"), L.T("Сопрячь") + " " + device.Name);
                    block.Children.Add(pair);
                    pair.Click += async (_, _) =>
                    {
                        try
                        {
                            var result = await device.Pairing.PairAsync();
                            if (Current(id))
                                message.Text = result.Status
                                    is DevicePairingResultStatus.Paired
                                        or DevicePairingResultStatus.AlreadyPaired
                                    ? L.T("Сопряжено")
                                    : L.T("Сопряжение") + ": " + result.Status;
                        }
                        catch (Exception e)
                        {
                            if (Current(id))
                                Error(e, "ms-settings:bluetooth");
                        }
                    };
                }
                list.Children.Add(block);
            }
        }
        void Dispatch(Action change) =>
            root.DispatcherQueue.TryEnqueue(() =>
            {
                if (Current(id))
                {
                    change();
                    Draw();
                }
            });
        try
        {
            foreach (
                var protocol in new[]
                {
                    "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}",
                    "{bb7bb05e-5972-42b5-94fc-76eaa7084d49}",
                }
            )
            {
                var watcher = DeviceInformation.CreateWatcher(
                    $"System.Devices.Aep.ProtocolId:=\"{protocol}\"",
                    ["System.Devices.Aep.IsConnected"],
                    DeviceInformationKind.AssociationEndpoint
                );
                watcher.Added += (_, d) => Dispatch(() => devices[d.Id] = d);
                watcher.Updated += (_, u) =>
                    Dispatch(() =>
                    {
                        if (devices.TryGetValue(u.Id, out var d))
                            d.Update(u);
                    });
                watcher.Removed += (_, u) => Dispatch(() => devices.Remove(u.Id));
                watcher.EnumerationCompleted += (_, _) =>
                    root.DispatcherQueue.TryEnqueue(() =>
                    {
                        if (Current(id) && devices.Count == 0)
                            message.Text = L.T("Устройства не найдены");
                    });
                watcher.Stopped += (_, _) => { };
                watchers.Add(watcher);
                watcher.Start();
            }
        }
        catch (Exception e)
        {
            Error(e, "ms-settings:bluetooth");
        }
        list.Unloaded += (_, _) =>
        {
            foreach (var w in watchers)
                if (
                    w.Status
                    is DeviceWatcherStatus.Started
                        or DeviceWatcherStatus.EnumerationCompleted
                )
                    w.Stop();
        };
    }
}
