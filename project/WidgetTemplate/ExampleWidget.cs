using GlassBar.WidgetSdk;

namespace WidgetTemplate;

public sealed class ExampleWidget : WidgetBase
{
    private int count;
    public override string Id => "example.counter";
    public override string Name => "Counter";
    public override IReadOnlyList<WidgetOption> Options => [new("label", "Show caption", true)];

    protected override void Render()
    {
        bool ru = Theme.Language == "ru";
        Publish(
            count.ToString(),
            Option("label") ? (ru ? "Счётчик" : Name) : "",
            new WidgetAction("add", ru ? "Прибавить один" : "Add one", "\uE710")
        );
    }

    public override Task InvokeAsync(string actionId)
    {
        if (actionId == "add")
        {
            count++;
            Render();
        }
        return Task.CompletedTask;
    }
}
