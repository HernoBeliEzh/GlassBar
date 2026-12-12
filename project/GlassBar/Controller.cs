using System.Diagnostics;
using GlassBar.Shell;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace GlassBar;

internal sealed partial class Controller
{
    internal Preferences Config { get; } = Preferences.Load();
    internal Applications Apps { get; } = new();
    internal event Action? CatalogChanged;
    internal event Action? PreferencesChanged;
    internal event Action? DisplaysChanged;
    private DateTime catalogRead;
    private bool readingCatalog;
    internal bool LoadingCatalog => readingCatalog && catalogRead == default;
    internal WidgetCatalog Widgets { get; } = new();
    internal IReadOnlyList<Display> Displays { get; private set; } = [];
    internal IReadOnlyList<OpenWindow> Windows { get; private set; } = [];
    private readonly Dictionary<string, BarWindow> bars = [];
    private readonly DispatcherQueue queue = DispatcherQueue.GetForCurrentThread();
    private readonly Window listener = new();
    private readonly List<nint> hooks = [];
    private readonly List<(EventWaitHandle Event, RegisteredWaitHandle Wait)> signals = [];
    private readonly Desktop.WinEvent onEvent;
    private readonly Desktop.Subclass onMessage;
    private readonly DispatcherQueueTimer settle;
    private readonly uint explorerRestart = ShellNative.RegisterWindowMessage("TaskbarCreated");
    private ShellSnapshot snapshot = null!;
    private SettingsWindow? settings;
    internal UpdateService Updates { get; } = new();
    private Process? guardProcess;

    private void ProtectShell()
    {
        if (snapshot != null)
            return;
        snapshot = ShellNative.Capture();
        ShellNative.Save(ShellNative.Journal, snapshot);
        string name = Program.Prefix + snapshot.Token;
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        var guard = new ProcessStartInfo(
            Path.Combine(AppContext.BaseDirectory, "GlassBar.Guard.exe")
        )
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        guard.ArgumentList.Add(Environment.ProcessId.ToString());
        guard.ArgumentList.Add(snapshot.Token);
        guard.ArgumentList.Add(name);
        guardProcess = Process.Start(guard);
        if (!ready.WaitOne(TimeSpan.FromSeconds(8)))
            throw new InvalidOperationException("GlassBar.Guard");
    }

    private void RestoreShell()
    {
        if (snapshot == null)
            return;
        ShellNative.Restore(snapshot.Token);
        if (
            EventWaitHandle.TryOpenExisting(
                Program.Prefix + snapshot.Token + ".restored",
                out var restored
            )
        )
        {
            using (restored)
                restored.Set();
            guardProcess?.WaitForExit(750);
        }
        snapshot = null!;
        guardProcess?.Dispose();
        guardProcess = null;
    }

    internal void SetEnabled(bool enabled)
    {
        if (stopping || enabled == Config.Enabled)
            return;
        Config.Enabled = enabled;
        try
        {
            Layout();
            Config.Save();
        }
        catch (Exception ex)
        {
            Program.Log(ex);
            Config.Enabled = false;
            Layout();
            Config.Save();
        }
        PreferencesChanged?.Invoke();
    }

    internal void ChangeLanguage(string language)
    {
        Config.Language = language;
        Config.Save();
        L.Select(language);
        Apps.Localize();
        ReleaseOverlays();
        Layout();
        settings?.Rebuild();
    }

    private void ReleaseOverlays()
    {
        CloseWidgets();
        foreach (var b in bars.Values)
            b.Release();
        bars.Clear();
    }

    private bool waitingForSetup;
    private bool stopping,
        layoutDirty,
        measuring;

    internal Controller()
    {
        onEvent = WindowEvent;
        onMessage = Message;
        settle = queue.CreateTimer();
        settle.Interval = TimeSpan.FromMilliseconds(90);
        settle.IsRepeating = false;
        settle.Tick += (_, _) =>
        {
            if (layoutDirty)
                Layout();
            else
                Refresh();
        };
    }

    internal void Start(bool showSettings)
    {
        L.Select(Config.Language);
        Apps.Localize();
        KeyboardWidget.Remember(Desktop.GetForegroundWindow());
        Visual.Quality = Config.Quality;
        Listen("settings", () => ShowSettings());
        Listen("exit", Stop);
        // Keep Explorer untouched until a new user completes setup. Upgrades
        // continue to run the existing dock with its saved preferences.
        waitingForSetup = showSettings && !Config.SetupCompleted && !Preferences.HasProfile;
        if (waitingForSetup)
            ShowSettings();
        else
            StartShell(showSettings);
    }

    internal void CompleteSetup(string language, QualityLevel quality)
    {
        if (stopping)
            return;
        Config.Quality = quality;
        Config.Language = language;
        Config.SetupCompleted = true;
        Config.Save();
        Visual.Quality = Config.Quality;
        L.Select(language);
        Apps.Localize();
        if (waitingForSetup)
        {
            waitingForSetup = false;
            StartShell(false);
        }
        else
        {
            ReleaseOverlays();
            Layout();
        }
        settings?.Rebuild();
    }

    private void StartShell(bool showSettings)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(listener);
        Desktop.SetWindowSubclass(hwnd, onMessage, 11, 0);
        Widgets.Discover();
        Layout();
        if (Program.Measure && bars.Values.All(bar => bar.Empty))
            queue.TryEnqueue(DispatcherQueuePriority.Low, Ready);
        foreach (
            var range in new (uint Min, uint Max)[]
            {
                (3, 3),
                (0x16, 0x17),
                (0x8001, 0x8003),
                (0x800B, 0x800C),
            }
        )
            hooks.Add(Desktop.SetWinEventHook(range.Min, range.Max, 0, onEvent, 0, 0, 2));
        if (Config.Visible("apps"))
            UpdateCatalog();
        if (!Program.Measure)
            Updates.Start(this);
        if (showSettings || bars.Count == 0)
            ShowSettings();
    }

    private void Listen(string name, Action action)
    {
        var signal = new EventWaitHandle(false, EventResetMode.AutoReset, Program.Prefix + name);
        var registration = ThreadPool.RegisterWaitForSingleObject(
            signal,
            (_, _) => queue.TryEnqueue(() => action()),
            null,
            Timeout.Infinite,
            false
        );
        signals.Add((signal, registration));
    }

    private async Task LoadApps()
    {
        if (readingCatalog || DateTime.UtcNow - catalogRead < TimeSpan.FromSeconds(30))
            return;
        readingCatalog = true;
        try
        {
            await Apps.LoadAsync();
            catalogRead = DateTime.UtcNow;
        }
        catch (Exception e)
        {
            Program.Log(e);
        }
        finally
        {
            readingCatalog = false;
        }
        if (!stopping)
        {
            Refresh();
            settings?.RefreshApps();
            CatalogChanged?.Invoke();
        }
    }

    internal void UpdateCatalog() => _ = LoadApps();

    private nint Message(nint hwnd, uint msg, nuint wp, nint lp, nuint id, nuint data)
    {
        if (msg == 0x7e || msg == explorerRestart)
        {
            Schedule(true);
        }
        if (msg == 0x16 && wp != 0 && snapshot != null)
            ShellNative.Restore(snapshot.Token);
        return Desktop.DefSubclassProc(hwnd, msg, wp, lp);
    }

    private void WindowEvent(
        nint hook,
        uint type,
        nint hwnd,
        int obj,
        int child,
        uint thread,
        uint time
    )
    {
        if (hwnd == 0 || obj != 0 || child != 0 || stopping)
            return;
        if (type == 3)
            KeyboardWidget.Remember(hwnd);
        if (!Config.Enabled)
            return;
        bool native =
            type == 0x8002
            && ShellNative.Class(hwnd) is ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
        queue.TryEnqueue(() => Schedule(native));
    }

    private void Schedule(bool layout)
    {
        if (stopping)
            return;
        layoutDirty |= layout;
        if (!settle.IsRunning)
            settle.Start();
    }

    internal Action? HoldForMenu(FrameworkElement source) =>
        bars.Values.Select(b => b.HoldForMenu(source)).FirstOrDefault(f => f != null);

    internal void PreviewDock()
    {
        foreach (var bar in bars.Values)
            bar.ApplyGeometry();
    }

    internal void Save(bool layout = false)
    {
        Config.Save();
        Visual.Quality = Config.Quality;
        RefreshWidgets();
        if (Config.Visible("apps") && catalogRead == default)
            UpdateCatalog();
        if (layout)
            Layout();
        else
        {
            foreach (var bar in bars.Values)
                bar.Apply();
            Refresh();
        }
        settings?.ApplyColors();
        PreferencesChanged?.Invoke();
    }

    private void Layout()
    {
        if (stopping)
            return;
        layoutDirty = false;
        Displays = ShellNative.Displays();
        if (!Config.Enabled)
        {
            ReleaseOverlays();
            RestoreShell();
            settings?.RefreshDisplays();
            DisplaysChanged?.Invoke();
            return;
        }
        ProtectShell();
        RestoreWidgets();
        var wanted = Displays.Where(x => Config.Mode(x) == PanelMode.Glass).ToDictionary(x => x.Id);
        // The current Super flyout belongs to a bar that is about to be destroyed.
        if (wanted.Count == 0 && bars.Count > 0 && Displays.Count > 0)
            ShowSettings(monitors: true);
        foreach (string key in bars.Keys.Except(wanted.Keys).ToArray())
        {
            bars[key].Release();
            bars.Remove(key);
        }
        var nativeWanted = Displays.Any(x => !x.Primary && Config.Mode(x) == PanelMode.Windows);
        if (nativeWanted)
            ShellNative.SetMulti(1);
        else
            ShellNative.SetMulti(snapshot.Multi);
        ShellNative.SetState(
            Displays.All(x => Config.Mode(x) == PanelMode.Windows)
                ? snapshot.State
                : snapshot.State | 1
        );
        var native = ShellNative.NativeBars();
        foreach (var d in Displays)
        {
            var mode = Config.Mode(d);
            if (
                native.TryGetValue(d.Monitor, out var hwnd)
                && ShellNative.IsWindowVisible(hwnd) != (mode == PanelMode.Windows)
            )
                ShellNative.ShowWindow(hwnd, mode == PanelMode.Windows ? 8 : 0);
        }
        foreach (var display in wanted.Values)
        {
            if (!bars.TryGetValue(display.Id, out var bar))
                bars[display.Id] = bar = new BarWindow(this, display);
            bar.Display = display;
            bar.Apply();
            bar.Position();
        }
        Refresh();
        settings?.RefreshDisplays();
        DisplaysChanged?.Invoke();
    }

    private void Refresh()
    {
        if (stopping)
            return;
        Windows = Config.Visible("apps") || settings != null ? Apps.Windows() : [];
        foreach (var window in floating.Values)
            window.CheckGame();
        foreach (var bar in bars.Values)
        {
            var local = Windows.Where(x =>
                DockLayout.Route(x.Monitor, Displays, Config.Mode) == bar.Display.Monitor
            );
            bar.UpdateWindows(local.ToArray());
            bar.Fullscreen(Suppress(bar.Display));
        }
    }

    internal bool Suppress(Display display)
    {
        if (!Config.HideInGames)
            return false;
        var window = Desktop.PresentationWindow(display);
        if (window == 0 || !Desktop.GetWindowRect(window, out var r))
            return false;
        Desktop.GetWindowThreadProcessId(window, out var pid);
        if (pid == Environment.ProcessId)
            return false;
        var app = Windows.FirstOrDefault(x => x.Handle == window)?.App ?? Apps.FromProcess(pid);
        var b = display.Bounds;
        if (Desktop.FrameBounds(window, 9, out var frame, 16) == 0)
            r = frame;
        bool framedMaximized =
            Desktop.IsZoomed(window) && (Desktop.GetWindowLongPtrW(window, -16) & 0x00c00000) != 0;
        bool fullscreen =
            !framedMaximized
            && r.Left <= b.Left
            && r.Top <= b.Top
            && r.Right >= b.Right
            && r.Bottom >= b.Bottom;
        return Config.GameHidden(app?.Id, app?.Executable, fullscreen);
    }

    internal void Ready()
    {
        if (!Program.Measure || measuring)
            return;
        measuring = true;
        ShellNative.Save(
            Path.Combine(ShellNative.Folder, "ready.json"),
            new
            {
                Pid = Environment.ProcessId,
                Milliseconds = (DateTime.Now - Program.Started).TotalMilliseconds,
            }
        );
    }

    internal void ShowSettings(bool monitors = false)
    {
        if (settings == null)
        {
            settings = new(this);
            settings.Closed += (_, _) =>
            {
                settings = null;
                if ((waitingForSetup || !Config.Enabled) && !stopping)
                    queue.TryEnqueue(() =>
                    {
                        if (settings == null)
                            Stop();
                    });
            };
        }
        if (monitors && Config.SetupCompleted)
            settings.ShowMonitors();
        if (
            Desktop.IsIconic(WinRT.Interop.WindowNative.GetWindowHandle(settings))
            && settings.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter
        )
            presenter.Restore();
        settings.Activate();
        Desktop.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(settings));
    }

    internal void Stop()
    {
        if (stopping)
            return;
        stopping = true;
        settle.Stop();
        Updates.Dispose();
        ReleaseOverlays();
        foreach (var hook in hooks)
            Desktop.UnhookWinEvent(hook);
        foreach (var signal in signals)
        {
            signal.Wait.Unregister(null);
            signal.Event.Dispose();
        }
        RestoreShell();
        settings?.Close();
        listener.Close();
        Application.Current.Exit();
    }
}
