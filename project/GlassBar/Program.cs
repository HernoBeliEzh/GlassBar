using System.Diagnostics;
using GlassBar.Shell;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace GlassBar;

internal static class Program
{
    internal static readonly string Prefix =
        @"Local\GlassBar." + Process.GetCurrentProcess().SessionId + ".";
    internal static readonly DateTime Started = Process.GetCurrentProcess().StartTime;
    private static Mutex? instance;
    internal static bool Measure;
    internal static bool EmptyBenchmark;

    [STAThread]
    static void Main(string[] args)
    {
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        if (args.Contains("--list-displays"))
        {
            ShellNative.Save(
                Path.Combine(ShellNative.Folder, "displays.json"),
                ShellNative.Displays().Select(d => d.Id).ToArray()
            );
            return;
        }
        instance = new Mutex(true, Prefix + "instance", out var first);
        if (!first)
        {
            if (args.Contains("--background"))
                return;
            string signal = args.Contains("--quit") ? "exit" : "settings";
            for (var i = 0; i < 50; i++)
            {
                if (EventWaitHandle.TryOpenExisting(Prefix + signal, out var evt))
                {
                    using (evt)
                        evt.Set();
                    break;
                }
                Thread.Sleep(50);
            }
            return;
        }
        try
        {
            ShellNative.Restore();
            if (args.Contains("--quit"))
                return;
            Measure = args.Contains("--measure");
            EmptyBenchmark = Measure && args.Contains("--empty");
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(parameters =>
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread())
                );
                _ = new GlassApplication(!Measure && !args.Contains("--background"));
            });
        }
        catch (Exception e)
        {
            Log(e);
        }
        finally
        {
            ShellNative.Restore();
            instance.ReleaseMutex();
        }
    }

    internal static void Log(Exception e)
    {
        try
        {
            Directory.CreateDirectory(ShellNative.Folder);
            File.AppendAllText(
                Path.Combine(ShellNative.Folder, "glassbar.log"),
                $"{DateTime.Now:s} {e}\n"
            );
        }
        catch (IOException) { }
    }
}

public sealed partial class GlassApplication : Application
{
    private readonly bool settingsAtLaunch;

    internal GlassApplication(bool settingsAtLaunch)
    {
        this.settingsAtLaunch = settingsAtLaunch;
        InitializeComponent();
        UnhandledException += (_, e) => Program.Log(e.Exception);
    }

    private Controller? controller;

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            controller = new Controller();
            controller.Start(settingsAtLaunch);
        }
        catch (Exception e)
        {
            Program.Log(e);
            controller?.Stop();
            Exit();
        }
    }
}
