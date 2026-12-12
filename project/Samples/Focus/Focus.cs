using GlassBar.WidgetSdk;

public sealed class Focus : WidgetBase
{
    public override string Id => "demo.focus";
    public override string Name => "Focus";
    private const int Duration = 25 * 60;
    private int seconds = Duration;
    private bool running;

    protected override void Render() =>
        Publish(
            Name,
            $"{seconds / 60:00}:{seconds % 60:00}",
            new WidgetAction("toggle", running ? "Pause" : "Start", running ? "\uE769" : "\uE768")
        );

    protected override async Task OnShownAsync(CancellationToken lifetime)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(lifetime))
        {
            if (!running)
                continue;
            if (--seconds == 0)
                running = false;
            Render();
        }
    }

    public override Task InvokeAsync(string actionId)
    {
        if (actionId == "toggle")
        {
            if (seconds == 0)
                seconds = Duration;
            running = !running;
            Render();
        }
        return Task.CompletedTask;
    }
}
