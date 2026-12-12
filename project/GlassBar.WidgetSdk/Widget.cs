namespace GlassBar.WidgetSdk;

public sealed record WidgetTheme(string Name, string Glass, string Foreground, string Accent)
{
    public string Language { get; init; } = "en";
    public bool Fast { get; init; }

    /// <summary>Selected rendering profile: Fast, Balance or Perfect.</summary>
    public string Quality { get; init; } = "Perfect";
}

public sealed record WidgetAction(string Id, string Label, string Glyph);

public sealed record WidgetView(string Title, string Subtitle, IReadOnlyList<WidgetAction> Actions)
{
    /// <summary>Optional encoded image (e.g. a JPEG or PNG thumbnail), immutable for this view.</summary>
    public byte[]? Artwork { get; init; }
}

public sealed record WidgetOption(
    string Key,
    string Label,
    bool Default = false,
    string? Description = null
);

/// <summary>Optional. Keep the same keys across versions. Called before Show and after an edit.</summary>
public interface IConfigurableWidget
{
    IReadOnlyList<WidgetOption> Options { get; }
    void Configure(IReadOnlyDictionary<string, bool> values);
}

/// <summary>One instance per visible monitor. Changed may be raised on any thread.</summary>
public interface IGlassWidget : IDisposable
{
    string Id { get; }
    string Name { get; }
    event EventHandler? Changed;
    WidgetView View { get; }
    Task ShowAsync(WidgetTheme theme, CancellationToken lifetime);
    void ApplyTheme(WidgetTheme theme);
    Task InvokeAsync(string actionId);
    void Hide();
}
