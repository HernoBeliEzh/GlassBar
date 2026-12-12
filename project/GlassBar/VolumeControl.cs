using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using NAudio.CoreAudioApi;
using Windows.Media.Devices;

namespace GlassBar;

internal sealed class VolumeControl : IDisposable
{
    private readonly FontIcon icon = Visual.Icon("\uE767", 16);
    private readonly FontIcon speaker = Visual.Icon("\uE767", 18);
    private readonly TextBlock percent = Visual.Text("", 15);
    private readonly TextBlock device = Visual.Text("", 12);
    private readonly Slider slider = new()
    {
        Minimum = 0,
        Maximum = 100,
        StepFrequency = 1,
    };
    private readonly Button mute;
    private readonly StackPanel panel = Visual.Column(7);
    internal Button Button { get; }
    private readonly Microsoft.UI.Dispatching.DispatcherQueue queue =
        Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
    private MMDevice? output;
    private bool updating,
        listening;
    private Palette palette = Palette.All[0];

    private readonly StackPanel light = Visual.Column(6);
    private readonly Slider brightness = new()
    {
        Minimum = 0,
        Maximum = 100,
        StepFrequency = 1,
    };
    private readonly TextBlock lightPercent = Visual.Text("", 15);
    private readonly Grid lightRow = new()
    {
        ColumnSpacing = 10,
        CornerRadius = new CornerRadius(13),
        Padding = new Thickness(5, 2, 14, 2),
    };
    private int? pending;
    private bool writing,
        reading;
    private int generation,
        revision;
    private readonly Func<GlassBar.Shell.Display> screen;

    internal VolumeControl(Func<GlassBar.Shell.Display> screen)
    {
        this.screen = screen;
        var symbols = Visual.Row(4);
        symbols.Children.Add(icon);
        symbols.Children.Add(Visual.Icon("\uE70E", 9));
        Button = Visual.Button(symbols, L.T("Громкость"), Open);
        Button.CornerRadius = new CornerRadius(12);
        Button.Height = 28;
        Button.Padding = new Thickness(8, 0, 8, 0);
        Button.PointerWheelChanged += (_, e) =>
        {
            var wheel = e.GetCurrentPoint(Button).Properties;
            if (wheel.IsHorizontalMouseWheel || wheel.MouseWheelDelta == 0)
                return;
            e.Handled = true;
            Change(v =>
                SetLevel(v, v.MasterVolumeLevelScalar * 100 + 2 * Math.Sign(wheel.MouseWheelDelta))
            );
        };
        panel.Width = 270;
        var head = new Grid();
        head.Children.Add(Visual.Text(L.T("Громкость"), 19));
        percent.HorizontalAlignment = HorizontalAlignment.Right;
        percent.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        head.Children.Add(percent);
        panel.Children.Add(head);
        mute = Visual.Button(speaker, L.T("Выключить звук"), () => Change(v => v.Mute = !v.Mute));
        var row = new Grid
        {
            ColumnSpacing = 10,
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(5, 2, 14, 2),
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(mute);
        AutomationProperties.SetName(slider, L.T("Системная громкость"));
        Grid.SetColumn(slider, 1);
        row.Children.Add(slider);
        panel.Children.Add(row);
        slider.ValueChanged += (_, e) =>
        {
            if (!updating)
                Change(v => SetLevel(v, e.NewValue));
        };
        var settings = Visual.Button(Visual.Icon("\uE713", 14), L.T("Параметры звука"), () =>
            Visual.OpenUri("ms-settings:sound")
        );
        settings.HorizontalAlignment = HorizontalAlignment.Right;
        var footer = new Grid();
        device.Margin = new Thickness(5, 0, 35, 0);
        device.Opacity = .82;
        footer.Children.Add(device);
        footer.Children.Add(settings);
        panel.Children.Add(footer);
        panel.Children.Add(light);
        light.Visibility = Visibility.Collapsed;
        var header = new Grid();
        header.Children.Add(Visual.Text(L.T("Яркость"), 19));
        lightPercent.HorizontalAlignment = HorizontalAlignment.Right;
        lightPercent.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        header.Children.Add(lightPercent);
        light.Children.Add(header);
        lightRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        lightRow.ColumnDefinitions.Add(new ColumnDefinition());
        lightRow.Children.Add(
            Visual.Button(Visual.Icon("\uE706", 18), L.T("Параметры экрана"), () =>
                Visual.OpenUri("ms-settings:display")
            )
        );
        AutomationProperties.SetName(brightness, L.T("Яркость экрана"));
        Grid.SetColumn(brightness, 1);
        lightRow.Children.Add(brightness);
        light.Children.Add(lightRow);
        brightness.ValueChanged += (_, e) =>
        {
            if (reading || light.Visibility != Visibility.Visible)
                return;
            revision++;
            pending = (int)Math.Round(e.NewValue);
            lightPercent.Text = pending + "%";
            if (!writing)
                _ = WriteBrightness();
        };
        Button.Loaded += (_, _) =>
        {
            Listen();
        };
        Button.Unloaded += (_, _) => Disconnect();
    }

    private void Listen()
    {
        if (listening || Button.Visibility != Visibility.Visible)
            return;
        listening = true;
        MediaDevice.DefaultAudioRenderDeviceChanged += OnOutput;
        Connect();
    }

    private void OnOutput(object sender, DefaultAudioRenderDeviceChangedEventArgs args) =>
        queue.TryEnqueue(() =>
        {
            if (listening)
                Connect();
        });

    private void OnVolume(AudioVolumeNotificationData data) =>
        queue.TryEnqueue(() =>
        {
            if (listening)
                Update();
        });

    internal void Apply(Palette theme)
    {
        palette = theme;
        if (Button.Visibility != Visibility.Visible)
            Disconnect();
        else if (Button.IsLoaded)
            Listen();
        Button.Background = Visual.GlassInset(theme);
        Button.Foreground = Visual.Brush(theme.Ink);
        lightPercent.Foreground =
            percent.Foreground =
            speaker.Foreground =
                Visual.Brush(theme.Accent);
        lightRow.Background = Visual.GlassInset(theme);
        lightRow.BorderBrush = Visual.Brush(theme.Rim);
        lightRow.BorderThickness = new Thickness(.6);
        var track = (Grid)panel.Children[1];
        track.Background = Visual.GlassInset(theme);
        track.BorderBrush = Visual.Brush(theme.Rim);
        track.BorderThickness = new Thickness(.6);
        Visual.SliderTheme(brightness, theme);
        Visual.SliderTheme(slider, theme);
    }

    private void Open()
    {
        Listen();
        if (output == null)
            Connect();
        Update();
        if (panel.Parent != null)
            return;
        var menu = Visual.Flyout(panel, palette);
        menu.Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Top;
        var ticket = ++generation;
        light.Visibility = Visibility.Collapsed;
        menu.Closed += (_, _) =>
        {
            generation++;
            menu.Content = null;
        };
        menu.ShowAt(Button);
        _ = ReadBrightness(ticket);
    }

    private async Task ReadBrightness(int ticket)
    {
        var display = screen();
        while (ticket == generation && listening)
        {
            if (!writing)
            {
                var observed = revision;
                var value = await Task.Run(() => Brightness.Level(display));
                if (ticket != generation || !listening || value == null)
                    return;
                if (!writing && revision == observed)
                {
                    reading = true;
                    brightness.Value = value.Value;
                    brightness.IsEnabled = true;
                    lightPercent.Text = value + "%";
                    light.Visibility = Visibility.Visible;
                    reading = false;
                }
            }
            await Task.Delay(1800);
        }
    }

    private async Task WriteBrightness()
    {
        writing = true;
        var display = screen();
        try
        {
            while (pending is int level)
            {
                pending = null;
                var value = await Task.Run(() => Brightness.Level(display, level));
                if (value == null)
                {
                    pending = null;
                    lightPercent.Text = L.T("Недоступно");
                    brightness.IsEnabled = false;
                    break;
                }
                await Task.Delay(75);
            }
        }
        finally
        {
            writing = false;
        }
    }

    private static void SetLevel(AudioEndpointVolume v, double level)
    {
        level = Math.Clamp(level, 0, 100);
        v.MasterVolumeLevelScalar = (float)(level / 100);
        if (level > 0 && v.Mute)
            v.Mute = false;
    }

    private void Change(Action<AudioEndpointVolume> command)
    {
        if (output == null)
            Connect();
        if (output == null)
            return;
        try
        {
            command(output.AudioEndpointVolume);
            Update();
        }
        catch (Exception)
        {
            Connect();
        }
    }

    private void Connect()
    {
        Release();
        try
        {
            using var devices = new MMDeviceEnumerator();
            output = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            device.Text = output.FriendlyName;
            output.AudioEndpointVolume.OnVolumeNotification += OnVolume;
        }
        catch (Exception)
        {
            Release();
        }
        Update();
    }

    private void Update()
    {
        updating = true;
        try
        {
            var v = output?.AudioEndpointVolume;
            if (v == null)
            {
                Unavailable();
                return;
            }
            int value = (int)Math.Round(v.MasterVolumeLevelScalar * 100);
            bool muted = v.Mute;
            mute.IsEnabled = slider.IsEnabled = true;
            slider.Value = value;
            slider.Opacity = muted ? .56 : 1;
            var caption = muted ? L.T("Включить звук") : L.T("Выключить звук");
            icon.Glyph = speaker.Glyph = muted
                ? "\uE74F"
                : value switch
                {
                    0 => "\uE992",
                    < 34 => "\uE993",
                    < 67 => "\uE994",
                    _ => "\uE995",
                };
            percent.Text = (muted ? L.T("Без звука") + " · " : "") + value + "%";
            AutomationProperties.SetName(mute, caption);
            ToolTipService.SetToolTip(mute, caption);
            ToolTipService.SetToolTip(
                Button,
                L.T("Звук и яркость")
                    + " · "
                    + percent.Text
                    + "\n"
                    + L.T("Колёсико меняет громкость")
            );
        }
        catch (Exception)
        {
            Release();
            Unavailable();
        }
        finally
        {
            updating = false;
        }
    }

    private void Unavailable()
    {
        device.Text = L.T("Нет устройства вывода");
        icon.Glyph = speaker.Glyph = "\uE74F";
        percent.Text = "—";
        slider.Value = 0;
        mute.IsEnabled = slider.IsEnabled = false;
        ToolTipService.SetToolTip(Button, device.Text);
    }

    private void Release()
    {
        var old = output;
        output = null;
        if (old == null)
            return;
        try
        {
            old.AudioEndpointVolume.OnVolumeNotification -= OnVolume;
        }
        catch (Exception)
        { /* Endpoint disconnected. */
        }
        old.Dispose();
    }

    private void Disconnect()
    {
        if (!listening)
            return;
        listening = false;
        MediaDevice.DefaultAudioRenderDeviceChanged -= OnOutput;
        Release();
    }

    public void Dispose() => Disconnect();
}
