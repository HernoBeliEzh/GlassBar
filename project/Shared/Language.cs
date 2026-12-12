using System.Globalization;

namespace GlassBar;

internal static class L
{
    internal static readonly string[] Codes = ["ru", "en", "de", "es", "fr", "it", "pt", "zh"];
    internal static readonly string[] Names =
    [
        "Русский",
        "English",
        "Deutsch",
        "Español",
        "Français",
        "Italiano",
        "Português",
        "简体中文",
    ];
    internal static string Code { get; private set; } = "ru";
    private static Dictionary<string, string> translations = new();

    internal static void Select(string? code)
    {
        if (string.IsNullOrEmpty(code))
            code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        int column = Array.IndexOf(Codes, code);
        if (column < 0)
            column = 1;
        translations = Read(column);
        Code = Codes[column];
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(
            Code == "zh" ? "zh-CN" : Code
        );
    }

    // Preview a language in setup without changing an already running dock.
    internal static Func<string, string> Preview(string code)
    {
        int column = Array.IndexOf(Codes, code);
        var strings = Read(column < 0 ? 1 : column);
        return key => strings.GetValueOrDefault(key, key);
    }

    private static Dictionary<string, string> Read(int column)
    {
        var entries = new Dictionary<string, string>();
        using var stream = typeof(L).Assembly.GetManifestResourceStream("GlassBar.languages")!;
        using var file = new StreamReader(stream);
        while (file.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            var cells = line.Split('|');
            if (cells.Length != Codes.Length || cells.Any(string.IsNullOrEmpty))
                throw new FormatException(cells[0]);
            entries.Add(cells[0], cells[column]);
        }
        return entries;
    }

    internal static string T(string key) => translations.GetValueOrDefault(key, key);
}
