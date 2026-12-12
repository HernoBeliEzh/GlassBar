using GlassBar.WidgetSdk;
using Windows.System.Power;

namespace GlassBar;

internal sealed class BatteryWidget : IGlassWidget
{
    internal static bool Available => PowerManager.BatteryStatus != BatteryStatus.NotPresent;
    public string Id => "glassbar.battery";
    public string Name => "Заряд батареи";
    public event EventHandler? Changed;
    public WidgetView View { get; private set; } = new("—", "", []);

    public Task ShowAsync(WidgetTheme theme, CancellationToken lifetime)
    {
        PowerManager.RemainingChargePercentChanged += Update;
        PowerManager.BatteryStatusChanged += Update;
        Update(null, null);
        return Task.CompletedTask;
    }

    private void Update(object? sender, object? args)
    {
        var charge = PowerManager.RemainingChargePercent;
        View = new(
            charge is >= 0 and <= 100 ? $"{charge}%" : "—",
            PowerManager.BatteryStatus == BatteryStatus.Charging ? "Зарядка" : "Батарея",
            []
        );
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Hide()
    {
        PowerManager.RemainingChargePercentChanged -= Update;
        PowerManager.BatteryStatusChanged -= Update;
    }

    public void ApplyTheme(WidgetTheme theme) { }

    public Task InvokeAsync(string actionId) => Task.CompletedTask;

    public void Dispose() => Hide();
}

internal sealed class MeterWidget(bool gpu) : IGlassWidget
{
    public string Id => gpu ? "glassbar.gpu" : "glassbar.cpu";
    public string Name => gpu ? "Загрузка GPU" : "Загрузка CPU";
    public event EventHandler? Changed;
    public WidgetView View { get; private set; } = new("—", gpu ? "GPU" : "CPU", []);
    private CancellationTokenSource? active;

    public Task ShowAsync(WidgetTheme theme, CancellationToken lifetime)
    {
        active = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        var token = active.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                using var counter = new LoadCounter(gpu);
                counter.Read();
                await Task.Delay(350, token);
                while (!token.IsCancellationRequested)
                {
                    var percent = counter.Read();
                    if (token.IsCancellationRequested)
                        return;
                    string value = percent is int n ? $"{n}%" : "—";
                    if (View.Title != value)
                    {
                        View = View with { Title = value };
                        Changed?.Invoke(this, EventArgs.Empty);
                    }
                    await Task.Delay(1000, token);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e)
            {
                Program.Log(e);
            }
        });
        return Task.CompletedTask;
    }

    public void Hide()
    {
        active?.Cancel();
        active?.Dispose();
        active = null;
    }

    public void ApplyTheme(WidgetTheme theme) { }

    public Task InvokeAsync(string actionId) => Task.CompletedTask;

    public void Dispose() => Hide();
}
