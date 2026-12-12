using System.Globalization;
using System.Runtime.InteropServices;
using GlassBar.WidgetSdk;
using Microsoft.UI.Dispatching;

namespace GlassBar;

// HKL belongs to the thread receiving input. Clicking an overlay can temporarily
// activate GlassBar, so remember the last external foreground window as well.
internal sealed class KeyboardWidget : IGlassWidget
{
    [DllImport("user32")]
    private static extern nint GetKeyboardLayout(uint thread);

    [DllImport("user32")]
    private static extern int GetKeyboardLayoutList(int count, [Out] nint[]? values);

    [DllImport("user32")]
    private static extern bool PostMessageW(nint h, uint msg, nint wp, nint lp);

    [DllImport("user32")]
    private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiInfo
    {
        public int size,
            flags;
        public nint active,
            focus,
            capture,
            menu,
            move,
            caret;
        public int l,
            t,
            r,
            b;
    }

    private static nint previous;

    internal static void Remember(nint hwnd)
    {
        if (hwnd == 0)
            return;
        if (
            Desktop.GetWindowThreadProcessId(hwnd, out int pid) != 0
            && pid != Environment.ProcessId
        )
            Interlocked.Exchange(ref previous, hwnd);
    }

    private static nint Target()
    {
        Remember(Desktop.GetForegroundWindow());
        return Interlocked.CompareExchange(ref previous, 0, 0);
    }

    public string Id => "glassbar.keyboard";
    public string Name => "Раскладка клавиатуры";
    public WidgetView View { get; private set; } = new("—", "", []);
    public event EventHandler? Changed;
    private readonly DispatcherQueueTimer timer = DispatcherQueue
        .GetForCurrentThread()
        .CreateTimer();

    public Task ShowAsync(WidgetTheme theme, CancellationToken lifetime)
    {
        timer.Interval = TimeSpan.FromMilliseconds(400);
        timer.Tick += Tick;
        timer.Start();
        Read();
        return Task.CompletedTask;
    }

    private void Tick(DispatcherQueueTimer timer, object args) => Read();

    private nint current;

    private void Read()
    {
        var hkl = GetKeyboardLayout(Desktop.GetWindowThreadProcessId(Target(), out _));
        if (hkl == current)
            return;
        current = hkl;
        string label = "—";
        try
        {
            label = CultureInfo
                .GetCultureInfo((int)(hkl & 0xffff))
                .TwoLetterISOLanguageName.ToUpperInvariant();
        }
        catch (CultureNotFoundException) { }
        View = new(label, "", []);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void Switch()
    {
        nint target = Target();
        uint thread = Desktop.GetWindowThreadProcessId(target, out _);
        int count = GetKeyboardLayoutList(0, null);
        if (thread == 0)
            return;
        if (count < 2)
        {
            ShowLanguageSettings();
            return;
        }
        var layouts = new nint[count];
        count = GetKeyboardLayoutList(count, layouts);
        if (count < 2)
            return;
        int index = Array.IndexOf(layouts, GetKeyboardLayout(thread), 0, count);
        var next = layouts[(index + 1) % count];
        var info = new GuiInfo { size = Marshal.SizeOf<GuiInfo>() };
        var focus = GetGUIThreadInfo(thread, ref info) && info.focus != 0 ? info.focus : target;
        Desktop.SetForegroundWindow(target);
        if (!PostMessageW(focus, 0x0050, 0, next))
            ShowLanguageSettings();
    }

    private static void ShowLanguageSettings()
    {
        try
        {
            Visual.OpenUri("ms-settings:regionlanguage");
        }
        catch (Exception e)
        {
            Program.Log(e);
        }
    }

    public Task InvokeAsync(string actionId)
    {
        Switch();
        return Task.CompletedTask;
    }

    public void ApplyTheme(WidgetTheme theme) { }

    public void Hide()
    {
        timer.Stop();
        timer.Tick -= Tick;
    }

    public void Dispose() => Hide();
}
