using System.Reflection;
using System.Runtime.Loader;
using GlassBar.Music;
using GlassBar.Shell;
using GlassBar.WidgetSdk;

namespace GlassBar;

internal sealed record WidgetDefinition(
    string Id,
    string Name,
    Func<IGlassWidget> Create,
    IReadOnlyList<WidgetOption>? Options = null
);

internal sealed class WidgetCatalog
{
    internal List<WidgetDefinition> Items { get; } =
    [
        new("glassbar.music", "Музыка", () => new MusicWidget(), MusicWidget.Settings),
        new("glassbar.cpu", "Загрузка CPU", () => new MeterWidget(false)),
        new("glassbar.gpu", "Загрузка GPU", () => new MeterWidget(true)),
        new("glassbar.keyboard", "Раскладка клавиатуры", () => new KeyboardWidget()),
    ];

    internal string DirectoryPath => Path.Combine(ShellNative.Folder, "Widgets");
    private readonly HashSet<string> loaded = new(StringComparer.OrdinalIgnoreCase);

    internal WidgetCatalog()
    {
        if (BatteryWidget.Available)
            Items.Add(new("glassbar.battery", "Заряд батареи", () => new BatteryWidget()));
    }

    private sealed class PluginContext(string file) : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver resolver = new(file);

        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name == typeof(IGlassWidget).Assembly.GetName().Name)
                return typeof(IGlassWidget).Assembly;
            var path = resolver.ResolveAssemblyToPath(name);
            if (path == null && name.Name != null)
            {
                var sibling = Path.Combine(Path.GetDirectoryName(file)!, name.Name + ".dll");
                if (File.Exists(sibling))
                    path = sibling;
            }
            return path == null ? null : LoadFromAssemblyPath(path);
        }
    }

    internal void Discover()
    {
        var root = DirectoryPath;
        Directory.CreateDirectory(root);
        foreach (var dir in Directory.GetDirectories(root))
        {
            var file = Path.Combine(dir, Path.GetFileName(dir) + ".dll");
            if (!File.Exists(file) || loaded.Contains(file))
                continue;
            try
            {
                var assembly = new PluginContext(file).LoadFromAssemblyPath(file);
                foreach (
                    var type in assembly
                        .GetExportedTypes()
                        .Where(t => typeof(IGlassWidget).IsAssignableFrom(t) && !t.IsAbstract)
                )
                {
                    IGlassWidget Create() => (IGlassWidget)Activator.CreateInstance(type)!;
                    using var sample = Create();
                    if (
                        !string.IsNullOrWhiteSpace(sample.Id)
                        && !new[]
                        {
                            "super",
                            "apps",
                            "search",
                            "tray",
                            "volume",
                            "connections",
                            "clock",
                        }.Contains(sample.Id, StringComparer.OrdinalIgnoreCase)
                        && !sample.Id.StartsWith("glassbar.", StringComparison.OrdinalIgnoreCase)
                        && !sample.Id.StartsWith("app:", StringComparison.OrdinalIgnoreCase)
                        && Items.All(x => !StringComparer.OrdinalIgnoreCase.Equals(x.Id, sample.Id))
                    )
                        Items.Add(
                            new(
                                sample.Id,
                                sample.Name,
                                Create,
                                (sample as IConfigurableWidget)?.Options.ToArray()
                            )
                        );
                }
                loaded.Add(file);
            }
            catch (Exception e)
            {
                Program.Log(e);
            }
        }
    }
}
