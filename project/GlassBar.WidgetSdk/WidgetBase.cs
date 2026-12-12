namespace GlassBar.WidgetSdk;

/// <summary>A small reactive API. Publish immutable snapshots from any thread.
/// The host owns rendering, dragging, localization context and lifetime cancellation.</summary>
public abstract class WidgetBase : IGlassWidget, IConfigurableWidget
{
    public abstract string Id { get; }
    public abstract string Name { get; }
    public virtual IReadOnlyList<WidgetOption> Options => [];
    public event EventHandler? Changed;
    private WidgetView view = new("", "", []);
    private IReadOnlyDictionary<string, bool> options = new Dictionary<string, bool>();
    public WidgetView View => Volatile.Read(ref view);
    protected WidgetTheme Theme { get; private set; } =
        new("", "#00000000", "#FFFFFFFF", "#FFFFFFFF");
    protected bool Visible { get; private set; }

    protected bool Option(string key) => options.GetValueOrDefault(key);

    protected void Publish(string title, string subtitle = "", params WidgetAction[] actions) =>
        Publish(new WidgetView(title, subtitle, actions));

    protected void Publish(WidgetView value)
    {
        Volatile.Write(ref view, value);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Configure(IReadOnlyDictionary<string, bool> values) => options = values;

    public void ApplyTheme(WidgetTheme theme)
    {
        Theme = theme;
        if (Visible)
            Render();
    }

    public Task ShowAsync(WidgetTheme theme, CancellationToken lifetime)
    {
        Theme = theme;
        Visible = true;
        Render();
        return OnShownAsync(lifetime);
    }

    protected abstract void Render();

    protected virtual Task OnShownAsync(CancellationToken lifetime) => Task.CompletedTask;

    public virtual Task InvokeAsync(string actionId) => Task.CompletedTask;

    protected virtual void OnHidden() { }

    public void Hide()
    {
        if (!Visible)
            return;
        Visible = false;
        OnHidden();
    }

    public virtual void Dispose() => Hide();
}
