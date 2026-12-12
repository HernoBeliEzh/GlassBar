using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.UI.Dispatching;
using Velopack;
using Velopack.Sources;

namespace GlassBar;

internal sealed class UpdateService : IDisposable
{
    private readonly DispatcherQueueTimer timer = DispatcherQueue
        .GetForCurrentThread()
        .CreateTimer();
    private readonly CancellationTokenSource lifetime = new();
    private UpdateManager? manager;
    private UpdateInfo? release;
    private VelopackAsset? pending;
    private Controller owner = null!;
    internal event Action? Changed;
    internal bool Busy { get; private set; }
    internal bool Connected => manager != null;
    internal string Status { get; private set; } = "Источник обновлений не задан";
    internal bool Available => release != null || pending != null;
    internal string Version => (pending ?? release?.TargetFullRelease)?.Version.ToString() ?? "";
    internal static string Installed => typeof(Program).Assembly.GetName().Version!.ToString(3);

    internal void Start(Controller controller)
    {
        owner = controller;
        var repo = typeof(Program)
            .Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "GitHubRepository")
            ?.Value;
        if (
            string.IsNullOrEmpty(repo) || !Regex.IsMatch(repo, @"\A[A-Za-z0-9-]+/[A-Za-z0-9_.-]+\z")
        )
            return;
        try
        {
            var client = new UpdateManager(
                new GithubSource("https://github.com/" + repo, null, false)
            );
            if (!client.IsInstalled || client.IsPortable)
            {
                Status = "Установите GlassBar через Setup";
                return;
            }
            manager = client;
            pending = client.UpdatePendingRestart;
            timer.Interval = TimeSpan.FromHours(6);
            timer.Tick += Tick;
            timer.Start();
            _ = Run(false);
        }
        catch (Exception e)
        {
            Program.Log(e);
            Status = "Ошибка проверки";
        }
    }

    private void Tick(DispatcherQueueTimer sender, object args) => _ = Run(false);

    internal async Task Run(bool manual)
    {
        if (Busy || manager == null || lifetime.IsCancellationRequested)
            return;
        Busy = true;
        var token = lifetime.Token;
        try
        {
            if (pending == null && (!manual || release == null))
            {
                Status = "Проверка…";
                Changed?.Invoke();
                release = await manager.CheckForUpdatesAsync();
                token.ThrowIfCancellationRequested();
                Status = release == null ? "Установлена последняя версия" : "Доступно обновление";
            }
            if (!Available)
                return;
            Status = "Доступно обновление";
            if (!manual && (!owner.Config.AutoUpdate || owner.Displays.Any(owner.Suppress)))
                return;
            if (pending == null)
            {
                Status = "Загрузка…";
                Changed?.Invoke();
                await manager.DownloadUpdatesAsync(release!, null, token);
                pending = manager.UpdatePendingRestart ?? release!.TargetFullRelease;
            }
            token.ThrowIfCancellationRequested();
            Status = "Доступно обновление";
            if (!manual && (!owner.Config.AutoUpdate || owner.Displays.Any(owner.Suppress)))
                return;
            manager.WaitExitThenApplyUpdates(pending, true, true, manual ? [] : ["--background"]);
            owner.Stop();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            Program.Log(e);
            Status = "Ошибка проверки";
        }
        finally
        {
            Busy = false;
            if (!token.IsCancellationRequested)
                Changed?.Invoke();
        }
    }

    public void Dispose()
    {
        timer.Stop();
        timer.Tick -= Tick;
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
